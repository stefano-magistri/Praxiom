using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Praxiom.Services.Licensing;
using Praxiom.Services.SqlLiteEncryption;

namespace Praxiom.LicenseGenerator;

[SupportedOSPlatform("windows")]
internal sealed class InstallerProvisioning(string root, string machine, string user, string issuer,
    RSA signer, RSA recovery, bool machineScope)
{
    private sealed record Identity(int Version, Guid CustomerId, Guid KeyId, string Digest, ActivationRequest? Trial);
    private sealed record Secret(string Format, string Protection, string Payload, string? Binding = null);
    private string SecretPath => Path.Combine(root, "secrets", "encryption-key.json");

    private static void Check(bool valid)
    {
        if (!valid) throw new CryptographicException("Incompatible installation or provisioning.");
    }

    private static string Read(string path)
    {
        Check(new FileInfo(path).Length is > 0 and <= 65536);
        return File.ReadAllText(path, new UTF8Encoding(false, true));
    }

    private static void Write(string path, string text)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(Encoding.UTF8.GetBytes(text));
        file.Flush(true);
    }

    private static string Protect(byte[] bytes) =>
        Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.LocalMachine));

    private static byte[] Unprotect(string value) =>
        ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.LocalMachine);

    private (Secret Secret, Identity? Binding) Existing()
    {
        var secret = JsonSerializer.Deserialize<Secret>(Read(SecretPath),
            new JsonSerializerOptions { AllowDuplicateProperties = false, UnmappedMemberHandling =
                System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow }) ?? throw new InvalidDataException();
        Check(secret.Format == "v1" && secret.Protection == "DPAPI-LocalMachine");
        var password = Unprotect(secret.Payload);
        try
        {
            Check(password.Length > 0);
            if (secret.Binding is null) return (secret, null); // Historical DPAPI installation, repair only.
            var binding = Provisioning.Parse<Identity>(Encoding.UTF8.GetString(Unprotect(secret.Binding)));
            Check(binding.Version == 1 && binding.KeyId != Guid.Empty &&
                binding.Digest == Convert.ToHexString(SHA256.HashData(password)) &&
                (binding.CustomerId == Guid.Empty) == (binding.Trial != null));
            return (secret, binding);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    internal ActivationRequest Export()
    {
        if (File.Exists(SecretPath) && Existing().Binding?.Trial is { } trial)
        {
            Check(trial.Data.MachineId == LicenseNormalizer.NormalizeMachineId(machine) &&
                  trial.Data.AllowedUsername == LicenseNormalizer.NormalizeUsername(user));
            using var stored = ProvisioningCommands.OpenDeliveryKey(trial.Data.RequestId, machineScope);
            using var recipient = new RSACng(stored);
            Check(trial.Data.PublicKey == Convert.ToBase64String(recipient.ExportSubjectPublicKeyInfo()));
            return trial;
        }
        var id = Guid.NewGuid();
        using var key = ProvisioningCommands.CreateDeliveryKey(id, machineScope);
        using var rsa = new RSACng(key);
        return Provisioning.Request(id, machine, user, rsa);
    }

    // Only write inside the installer transaction's fresh staging directory.
    // A null stage performs the same licensed preflight without installing anything.
    internal void Prepare(string? stage, string? licensePath)
    {
        Check(!string.IsNullOrWhiteSpace(machine) && !string.IsNullOrWhiteSpace(user));
        var installed = File.Exists(SecretPath);
        var localLicense = Path.Combine(root, "license.dat");
        if (!installed)
        {
            Check(!Directory.Exists(SecretPath) && !File.Exists(localLicense));
            foreach (var folder in new[] { root, Path.Combine(root, "_db_backup") })
                if (Directory.Exists(folder))
                    Check(!Directory.EnumerateFiles(folder, "*.db*").Any());
        }

        var (secret, binding) = installed ? Existing() : (null, null);
        if (string.IsNullOrEmpty(licensePath) && installed)
        {
            Check(stage != null);
            if (File.Exists(localLicense))
            {
                Check(LocalLicenseValidator.ValidateFile(localLicense, LocalLicenseDefaults.ProductName,
                    machine, user, issuer).IsValid);
                Write(Path.Combine(stage!, "license.dat"), Read(localLicense));
            }
            else Check(binding is null || binding.CustomerId == Guid.Empty);
            File.Copy(SecretPath, Path.Combine(stage!, "secrets", "encryption-key.json"));
            return;
        }

        LicenseContainer? package = null;
        byte[] key;
        if (!string.IsNullOrEmpty(licensePath))
        {
            package = Provisioning.Parse<LicenseContainer>(Read(licensePath));
            var license = package.License;
            Check(!installed || binding != null && binding.KeyId == license.DatabaseKeyId &&
                  (binding.CustomerId == Guid.Empty || binding.CustomerId == license.CustomerId));
            using var delivery = ProvisioningCommands.OpenDeliveryKey(package.Provisioning.Data.RequestId, machineScope);
            using var rsa = new RSACng(delivery);
            key = Provisioning.Open(package, binding is { Trial: null } ? binding.CustomerId : license.CustomerId,
                machine, user, issuer, signer, rsa);
        }
        else
        {
            Check(stage != null && !installed);
            key = RandomNumberGenerator.GetBytes(32);
        }

        var password = new byte[44];
        try
        {
            System.Buffers.Text.Base64.EncodeToUtf8(key, password, out _, out _);
            if (secret != null)
            {
                var previous = Unprotect(secret.Payload);
                try { Check(CryptographicOperations.FixedTimeEquals(password, previous)); }
                finally { CryptographicOperations.ZeroMemory(previous); }
            }
            if (stage is null) return;
            ActivationRequest? trial = null;
            if (package is null)
            {
                var id = Guid.NewGuid();
                using var delivery = ProvisioningCommands.CreateDeliveryKey(id, machineScope);
                using var rsa = new RSACng(delivery);
                trial = Provisioning.TrialRequest(id, machine, user, rsa, recovery, key);
            }
            else Write(Path.Combine(stage, "license.dat"), package.License.Token);
            var identity = new Identity(1, package?.License.CustomerId ?? Guid.Empty,
                package?.License.DatabaseKeyId ?? trial!.Data.RequestId, Convert.ToHexString(SHA256.HashData(password)), trial);
            var output = new Secret("v1", "DPAPI-LocalMachine", secret?.Payload ?? Protect(password),
                Protect(Encoding.UTF8.GetBytes(Provisioning.Serialize(identity))));
            Write(Path.Combine(stage, "secrets", "encryption-key.json"), JsonSerializer.Serialize(output));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    private static RSA Anchor(string name)
    {
        var encoded = typeof(InstallerProvisioning).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == name).Value!;
        var bytes = Convert.FromBase64String(encoded);
        var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(bytes, out var read);
        Check(read == bytes.Length && rsa.KeySize >= 3072);
        return rsa;
    }

    internal string MigrationPassword()
    {
        Check(LocalLicenseValidator.ValidateFile(Path.Combine(root, "license.dat"),
            LocalLicenseDefaults.ProductName, machine, user, issuer).IsValid);
        var (secret, binding) = Existing();
        Check(binding is { Trial: null } && binding.CustomerId != Guid.Empty);
        var password = Unprotect(secret.Payload);
        try { return Encoding.UTF8.GetString(password); }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    internal static string InstalledMigrationPassword()
    {
        using var signer = Anchor("ProvisioningSigner");
        using var recovery = Anchor("RecoveryRecipient");
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new InstallerProvisioning(Path.GetDirectoryName(Path.GetDirectoryName(
            EncryptionKeyResolver.DefaultLocalKeyFilePath))!, new RegistryMachineIdProvider().GetMachineId() ?? "",
            identity.Name, LocalLicenseDefaults.PublicKeyPem, signer, recovery, true).MigrationPassword();
    }

    internal static int Run(string[] args)
    {
        try
        {
            using var signer = Anchor("ProvisioningSigner");
            using var recovery = Anchor("RecoveryRecipient");
            Check(!signer.ExportSubjectPublicKeyInfo().SequenceEqual(recovery.ExportSubjectPublicKeyInfo()));
            var setup = new InstallerProvisioning(Path.GetDirectoryName(Path.GetDirectoryName(
                EncryptionKeyResolver.DefaultLocalKeyFilePath))!, new RegistryMachineIdProvider().GetMachineId() ?? "",
                args[1], LocalLicenseDefaults.PublicKeyPem, signer, recovery, true);
            switch (args)
            {
                case ["setup-request", _, var path]:
                    Write(path, Provisioning.Serialize(setup.Export()));
                    break;
                case ["setup-check", _, var package]:
                    setup.Prepare(null, package);
                    break;
                case ["setup-stage", _, var stage]:
                    setup.Prepare(stage, Environment.GetEnvironmentVariable("licenseFile"));
                    break;
                default: return 1;
            }
            return 0;
        }
        catch
        {
            Console.Error.WriteLine("Provisioning failed. Check the original protected key, licence and activation request.");
            return 20;
        }
    }
}
