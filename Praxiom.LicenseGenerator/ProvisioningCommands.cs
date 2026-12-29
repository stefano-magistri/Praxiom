using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Praxiom.Services.Licensing;

namespace Praxiom.LicenseGenerator;

internal static class ProvisioningCommands
{
    private static string KeyName(Guid requestId) => $"Praxiom.Delivery.{requestId:N}";

    [SupportedOSPlatform("windows")]
    internal static CngKey CreateDeliveryKey(Guid requestId, bool machineScope)
    {
        var options = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            KeyCreationOptions = machineScope ? CngKeyCreationOptions.MachineKey : CngKeyCreationOptions.None,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Decryption | CngKeyUsages.Signing,
            Parameters = { new CngProperty("Length", BitConverter.GetBytes(3072), CngPropertyOptions.None) }
        };
        return CngKey.Create(CngAlgorithm.Rsa, KeyName(requestId), options);
    }

    [SupportedOSPlatform("windows")]
    internal static CngKey OpenDeliveryKey(Guid requestId, bool machineScope) =>
        CngKey.Open(KeyName(requestId), CngProvider.MicrosoftSoftwareKeyStorageProvider,
            machineScope ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None);

    private static void ImportPublicKey(RSA key, string path)
    {
        var pem = File.ReadAllText(path).AsSpan().Trim();
        var fields = PemEncoding.Find(pem);
        if (!pem[fields.Label].SequenceEqual("PUBLIC KEY") || pem[fields.Location].Length != pem.Length)
            throw new InvalidDataException();
        key.ImportFromPem(pem);
    }

    private static T Read<T>(string path, string? fingerprint = null) where T : class
    {
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException();
        var bytes = File.ReadAllBytes(path);
        if (fingerprint != null && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(fingerprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        return Provisioning.Parse<T>(new UTF8Encoding(false, true).GetString(bytes));
    }

    private static string Save<T>(string path, T data)
    {
        var bytes = Encoding.UTF8.GetBytes(Provisioning.Serialize(data));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static int Run(string[] args)
    {
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i + 1])) return 1;
                options.Add(args[i], args[i + 1]);
            }

            switch (args[0])
            {
                case "activation-request" when options.Count == 2 && OperatingSystem.IsWindows():
                {
                    var machine = new RegistryMachineIdProvider().GetMachineId() ?? "";
                    var requestId = Guid.NewGuid();
                    using var key = CreateDeliveryKey(requestId, machineScope: true);
                    string fingerprint;
                    try
                    {
                        using var rsa = new RSACng(key);
                        var request = Provisioning.Request(requestId, machine, options["--allowed-username"], rsa);
                        fingerprint = Save(options["--output"], request);
                    }
                    catch
                    {
                        key.Delete(); // Only this newly created, unissued request key.
                        throw;
                    }
                    Console.WriteLine($"Verify this activation request SHA-256 with the issuer: {fingerprint}");
                    return 0;
                }
                case "provision" when options.Count == 8:
                {
                    var customerId = Guid.ParseExact(options["--customer-id"], "D");
                    var request = Read<ActivationRequest>(options["--request"], options["--request-sha256"]);
                    var archive = Path.Combine(options["--archive-directory"], $"{customerId:D}.recovery");
                    var output = options["--output"];
                    if (File.Exists(output) || File.Exists(archive)) throw new IOException();
                    using var signer = RSA.Create();
                    signer.ImportFromPem(File.ReadAllText(options["--provisioning-key"]));
                    using var recovery = RSA.Create();
                    ImportPublicKey(recovery, options["--recovery-public-key"]);
                    var issued = Provisioning.Issue(request, customerId, File.ReadAllText(options["--private-key"]), signer, recovery);
                    // Recovery custody precedes distribution. Never overwrite either file on retry.
                    Save(archive, issued.Archive);
                    Save(output, issued.Container);
                    Console.WriteLine("New customer provisioned. Retain the offline recovery archive.");
                    return 0;
                }
                case "verify-provisioning" when options.Count == 4 && OperatingSystem.IsWindows():
                {
                    var container = Read<LicenseContainer>(options["--license-file"]);
                    using var signer = RSA.Create();
                    ImportPublicKey(signer, options["--provisioning-public-key"]);
                    using var key = OpenDeliveryKey(container.Provisioning.Data.RequestId, machineScope: true);
                    using var rsa = new RSACng(key);
                    var secret = Provisioning.Open(container, Guid.ParseExact(options["--customer-id"], "D"),
                        new RegistryMachineIdProvider().GetMachineId() ?? "", options["--allowed-username"],
                        LocalLicenseDefaults.PublicKeyPem, signer, rsa);
                    CryptographicOperations.ZeroMemory(secret);
                    Console.WriteLine("Provisioning verified. No installed secrets were changed.");
                    return 0;
                }
                default: return 1;
            }
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Provisioning failed. Check inputs, permissions and existing output files.");
            return 20;
        }
    }
}
