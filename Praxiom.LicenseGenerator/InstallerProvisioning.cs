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
    internal void Prepare(string? stage, string? licensePath, string? backup = null)
    {
        Check(!string.IsNullOrWhiteSpace(machine) && !string.IsNullOrWhiteSpace(user));
        Check(backup == null || (stage == null && !string.IsNullOrWhiteSpace(licensePath)));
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
            if (backup != null)
            {
                VerifyBackup(backup, Encoding.UTF8.GetString(password));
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

    internal void VerifyBackup(string backup, string password)
    {
        Check(!Path.GetFullPath(backup).Equals(Path.Combine(root, "app.db"), StringComparison.OrdinalIgnoreCase));
        Check(new FileInfo(backup).Length > 0 && !File.Exists(backup + "-journal"));
        var work = Directory.CreateTempSubdirectory("Praxiom-Preflight-");
        try
        {
            var copy = Path.Combine(work.FullName, "backup.db");
            File.Copy(backup, copy);
            if (File.Exists(backup + "-wal")) File.Copy(backup + "-wal", copy + "-wal");
            SQLitePCL.Batteries_V2.Init();
            Check(DatabaseCheck.Verify(copy, password) == 0);
        }
        finally { work.Delete(true); }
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

    internal string MigrationPassword(bool reportFailure = false)
    {
        var validation = LocalLicenseValidator.ValidateFile(Path.Combine(root, "license.dat"),
            LocalLicenseDefaults.ProductName, machine, user, issuer);
        if (reportFailure && !validation.IsValid)
            throw new HistoricalMigration.Failure($"Installed licence rejected ({validation.Failure}). Check the matching installer, machine and Windows user.");
        Check(validation.IsValid);
        var (secret, binding) = Existing();
        Check(binding is { Trial: null } && binding.CustomerId != Guid.Empty);
        var password = Unprotect(secret.Payload);
        try { return Encoding.UTF8.GetString(password); }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    internal static string MigrationTrust()
    {
        try
        {
            using var license = RSA.Create();
            license.ImportFromPem(LocalLicenseDefaults.PublicKeyPem);
            using var signer = Anchor("ProvisioningSigner");
            using var recovery = Anchor("RecoveryRecipient");
            var pins = new[] { license, signer, recovery }
                .Select(key => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())).ToArray();
            Check(pins.Distinct().Count() == 3);
            return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(".", pins))));
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or InvalidOperationException or FormatException)
        {
            throw new HistoricalMigration.Failure("Missing or invalid installer trust anchors. Use the matching PraxiomMigration executable, not a direct publish.");
        }
    }

    internal static string InstalledMigrationPassword()
    {
        var trust = MigrationTrust();
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (!new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            throw new HistoricalMigration.Failure("Run as Administrator under the licensed Windows account.");

        var root = Path.GetDirectoryName(Path.GetDirectoryName(EncryptionKeyResolver.DefaultLocalKeyFilePath))!;
        // Older installations predate the public trust receipt. Their signed licence still
        // has to validate against this utility and the protected customer binding is mandatory.
        var receipt = Path.Combine(root, "_setup", "migration-trust.sha256");
        if (File.Exists(receipt) && File.ReadAllText(receipt).Trim() != trust)
            throw new HistoricalMigration.Failure("Installer trust mismatch. Use the utility paired with this installation.");
        if (!File.Exists(Path.Combine(root, "license.dat")))
            throw new HistoricalMigration.Failure("A licensed Praxiom installation is required. Trial installations cannot migrate.");
        if (!File.Exists(EncryptionKeyResolver.DefaultLocalKeyFilePath))
            throw new HistoricalMigration.Failure("Installed protected key missing. Recover the original customer provisioning before migrating.");

        using var signer = Anchor("ProvisioningSigner");
        using var recovery = Anchor("RecoveryRecipient");
        var machine = new RegistryMachineIdProvider().GetMachineId() ?? "";
        var setup = new InstallerProvisioning(root, machine, identity.Name, LocalLicenseDefaults.PublicKeyPem, signer, recovery, true);
        try { return setup.MigrationPassword(reportFailure: true); }
        catch (Exception e) when (e is CryptographicException or JsonException or FormatException or InvalidDataException)
        {
            throw new HistoricalMigration.Failure("Invalid licensed customer binding or DPAPI secret. Verify the original provisioned installation.");
        }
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
                    Write(path, Provisioning.Serialize(setup.Export().ForExport()));
                    break;
                case ["setup-check", _, var container, var backup]:
                    setup.Prepare(null, container, backup);
                    break;
                case ["setup-installed", _]:
                    setup.MigrationPassword();
                    break;
                case ["setup-installed", _, var existingBackup]:
                    setup.VerifyBackup(existingBackup, setup.MigrationPassword());
                    break;
                case ["setup-check", _, var package]:
                    if (!File.Exists(package)) return 2;
                    var token = Provisioning.Parse<LicenseContainer>(Read(package)).License.Token;
                    var result = LocalLicenseValidator.ValidateToken(token, LocalLicenseDefaults.ProductName,
                        new RegistryMachineIdProvider().GetMachineId() ?? "", args[1], LocalLicenseDefaults.PublicKeyPem);
                    if (!result.IsValid) return result.Failure switch
                    {
                        LicenseValidationFailure.WrongMachine => 3,
                        LicenseValidationFailure.WrongUser => 4,
                        _ => 6
                    };
                    setup.Prepare(null, package);
                    break;
                case ["setup-stage", _, var stage]:
                    setup.Prepare(stage, Environment.GetEnvironmentVariable("licenseFile"));
                    break;
                default: return 1;
            }
            return 0;
        }
        catch (JsonException) { return 6; }
        catch
        {
            Console.Error.WriteLine("Provisioning failed. Check the original protected key, licence and activation request.");
            return 20;
        }
    }
}
