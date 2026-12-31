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

    internal static void ImportPublicKey(RSA key, string path)
    {
        var pem = File.ReadAllText(path).AsSpan().Trim();
        var fields = PemEncoding.Find(pem);
        if (!pem[fields.Label].SequenceEqual("PUBLIC KEY") || pem[fields.Location].Length != pem.Length)
            throw new InvalidDataException();
        key.ImportFromPem(pem);
    }

    internal static T Read<T>(string path, string? fingerprint = null) where T : class
    {
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException();
        var bytes = File.ReadAllBytes(path);
        var document = Provisioning.Parse<T>(new UTF8Encoding(false, true).GetString(bytes));
        if (fingerprint != null &&
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(fingerprint, StringComparison.OrdinalIgnoreCase) &&
            !(document is ActivationRequest activation && activation.Fingerprint().Equals(fingerprint, StringComparison.OrdinalIgnoreCase)))
            throw new OperatorError("Activation fingerprint mismatch. Confirm the request independently.");
        return document;
    }

    internal static string Save<T>(string path, T data)
    {
        var bytes = Encoding.UTF8.GetBytes(Provisioning.Serialize(data));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal sealed class OperatorError(string message) : Exception(message);

    // Each immutable signed envelope is the register entry. Reject renamed, conflicting or unreadable records.
    internal static Dictionary<Guid, ProvisioningPayload> Register(string directory, RSA signer, RSA recovery)
    {
        var entries = new Dictionary<Guid, ProvisioningPayload>();
        var ids = new HashSet<Guid>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.recovery"))
        {
            var entry = Read<ProvisioningPayload>(path);
            var data = entry.Data;
            if (Path.GetFileName(path) != $"{data.CustomerId:D}.recovery" ||
                !entries.TryAdd(data.CustomerId, entry) || !ids.Add(data.DatabaseKeyId))
                throw new OperatorError("Conflicting register entries. Check customer and key IDs.");
            Provisioning.VerifyRecovery(entry, data.CustomerId, data.DatabaseKeyId, signer, recovery);
        }
        return entries;
    }

    internal static void StoreVerified(string directory, ProvisioningPayload entry, RSA signer, RSA recovery)
    {
        var data = entry.Data;
        var path = Path.Combine(directory, $"{data.CustomerId:D}.recovery");
        Save(path, entry);
        var persisted = Read<ProvisioningPayload>(path);
        if (persisted != entry) throw new OperatorError("Recovery copy mismatch. Retain the original.");
        Provisioning.VerifyRecovery(persisted, data.CustomerId, data.DatabaseKeyId, signer, recovery);
    }

    private static void Vendor(string command, Dictionary<string, string> options, Func<string, string> readPrivate)
    {
        var directory = options["--archive-directory"];
        using var signer = RSA.Create();
        if (command is "verify-recovery" or "backup-recovery")
            ImportPublicKey(signer, options["--provisioning-public-key"]);
        else
            signer.ImportFromPem(readPrivate(options["--provisioning-key"]));
        using var recovery = RSA.Create();
        recovery.ImportFromPem(readPrivate(options["--recovery-private-key"]));
        var entries = Register(directory, signer, recovery);
        if (command == "verify-recovery")
        {
            if (entries.Count == 0) throw new OperatorError("Empty register. Check the archive directory.");
            foreach (var (id, entry) in entries)
                Console.WriteLine($"Verified customer {id:D}, database key ID {entry.Data.DatabaseKeyId:D}.");
            return;
        }

        var customer = Guid.ParseExact(options["--customer-id"], "D");
        entries.TryGetValue(customer, out var existing);
        var keyId = command == "provision" ? Guid.Empty : Guid.ParseExact(options["--key-id"], "D");
        if (command != "provision" && (existing is null || existing.Data.DatabaseKeyId != keyId))
            throw new OperatorError("Customer or key ID mismatch. Check the register and offline backup.");
        if (command == "backup-recovery")
        {
            var target = options["--backup-directory"];
            var copies = Register(target, signer, recovery);
            if (copies.ContainsKey(customer) || copies.Values.Any(e => e.Data.DatabaseKeyId == keyId))
                throw new OperatorError("The backup already contains this customer or key ID.");
            StoreVerified(target, existing!, signer, recovery);
            Console.WriteLine("Encrypted recovery copy verified.");
            return;
        }

        var output = options["--output"];
        if (File.Exists(output) || Path.GetExtension(output).Equals(".recovery", StringComparison.OrdinalIgnoreCase))
            throw new OperatorError("Choose a new licence output file outside the register.");
        var request = Read<ActivationRequest>(options["--request"], options["--request-sha256"]);
        var licensePem = readPrivate(options["--private-key"]);
        LicenseContainer package;
        if (command == "reissue")
        {
            package = Provisioning.Reissue(request, customer, keyId, licensePem, signer, recovery, existing!);
        }
        else
        {
            var backup = options["--backup-directory"];
            using var trusted = RSA.Create();
            ImportPublicKey(trusted, options["--recovery-public-key"]);
            if (!trusted.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(recovery.ExportSubjectPublicKeyInfo()))
                throw new OperatorError("Recovery key pair mismatch. Check the trusted public key.");
            var copies = Register(backup, signer, recovery);
            if (existing != null || copies.ContainsKey(customer))
                throw new OperatorError("Already registered. Use reissue with the recorded key ID.");
            if (Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(backup)), StringComparison.OrdinalIgnoreCase) ||
                entries.Count != copies.Count || entries.Any(e => !copies.TryGetValue(e.Key, out var copy) || copy != e.Value))
                throw new OperatorError("Use separate, matching registers. Reconcile missing backups first.");
            var issued = Provisioning.Issue(request, customer, licensePem, signer, recovery);
            if (entries.Values.Any(e => e.Data.DatabaseKeyId == issued.Archive.Data.DatabaseKeyId))
                throw new OperatorError("Database key ID conflict.");
            StoreVerified(directory, issued.Archive, signer, recovery);
            StoreVerified(backup, issued.Archive, signer, recovery);
            package = issued.Container;
        }
        Save(output, package);
        Console.WriteLine($"Licence written for customer {customer:D}, database key ID {package.License.DatabaseKeyId:D}.");
    }

    internal static int Run(string[] args, Func<string, string>? readPrivate = null)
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
                        Save(options["--output"], request.ForExport());
                        fingerprint = request.Fingerprint();
                    }
                    catch
                    {
                        key.Delete(); // Only this newly created, unissued request key.
                        throw;
                    }
                    Console.WriteLine($"Verify this activation request SHA-256 with the issuer: {fingerprint}");
                    return 0;
                }
                case "provision" when options.Count == 10:
                case "reissue" when options.Count == 9:
                case "verify-recovery" when options.Count == 3:
                case "backup-recovery" when options.Count == 6:
                    Vendor(args[0], options, readPrivate ?? File.ReadAllText);
                    return 0;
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
        catch (Exception error)
        {
            Console.Error.WriteLine(error switch
            {
                OperatorError known => known.Message,
                CryptographicException => "Authentication or decryption failed. Verify keys, recipient and signed files.",
                System.Text.Json.JsonException or InvalidDataException or FormatException => "Invalid document, UUID or key format.",
                UnauthorizedAccessException => "Access denied. Check elevation and file permissions.",
                IOException => "File operation failed. Keep existing archives, check paths and verify both copies before retrying.",
                _ => "Provisioning failed. Check command options and key access."
            });
            return 20;
        }
    }
}
