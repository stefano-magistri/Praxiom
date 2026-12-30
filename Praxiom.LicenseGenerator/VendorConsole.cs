using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Praxiom.Services.Licensing;
using static Praxiom.LicenseGenerator.ProvisioningCommands;

namespace Praxiom.LicenseGenerator;

[SupportedOSPlatform("windows")]
internal sealed class VendorConsole(string home, bool qa, Func<string, string> ask)
{
    private sealed record Profile(string Environment, string Primary, string Backup, string[] PrivateFiles, Customer[] Customers);
    private readonly string root = Path.Combine(home, qa ? "QA" : "Production");
    private string EnvironmentName => qa ? "QA" : "Production";
    private string ProfilePath => Path.Combine(root, "operator.dpapi");
    private static readonly string[] Roles = ["licence", "provisioning", "recovery"];

    internal static int Run(string operation)
    {
        try
        {
            static string Prompt(string prompt)
            {
                Console.Write(prompt + " > ");
                return Console.ReadLine()?.Trim() ?? throw new OperatorError("Cancelled.");
            }
            var mode = operation == "simulation-public" ? "QA" : Prompt("Environment (QA or Production)");
            if (mode != "QA" && mode != "Production") throw new OperatorError("Select QA or Production explicitly.");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local)) throw new OperatorError("Windows LocalAppData is unavailable.");
            var home = Path.Combine(local, "Praxiom", "Vendor");
            new VendorConsole(home, mode == "QA", Prompt).Execute(operation);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error switch
            {
                OperatorError known => known.Message,
                IOException => "Check offline media, file permissions and other operator sessions. Verify both registers before retrying.",
                CryptographicException => "Key, signature or recovery validation failed. Check the Windows account and original keys.",
                _ => "Invalid configuration or request. Check the profile, file formats and access permissions."
            });
            return 20;
        }
    }

    private string External(string prompt)
    {
        var supplied = ask(prompt).Trim('"');
        if (!Path.IsPathFullyQualified(supplied)) throw new OperatorError("Enter a full local path.");
        var path = Path.GetFullPath(supplied);
        for (var parent = new DirectoryInfo(path); parent != null; parent = parent.Parent)
            if (parent.FullName.Equals(Path.GetFullPath(home), StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(Path.Combine(parent.FullName, ".git")) || File.Exists(Path.Combine(parent.FullName, ".git"))
                || parent.LinkTarget != null)
                throw new OperatorError("Use an external path outside Git, vendor profiles and linked directories.");
        return path;
    }

    private byte[] Entropy(string role) => Encoding.UTF8.GetBytes($"Praxiom.Vendor.{EnvironmentName}.{role}.v1");

    private void Protect(string path, string role, byte[] data, bool update = false)
    {
        var bytes = ProtectedData.Protect(data, Entropy(role), DataProtectionScope.CurrentUser);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(true);
        }
        File.Move(temp, path, overwrite: update);
    }

    private byte[] ReadProtected(string path, string role) =>
        ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(role), DataProtectionScope.CurrentUser);

    private Profile Configure()
    {
        if (!qa)
        {
            var primary = External("Existing primary register folder");
            var backup = External("Existing separate offline backup folder");
            if (!Directory.Exists(primary) || !Directory.Exists(backup) ||
                Path.TrimEndingDirectorySeparator(primary).Equals(Path.TrimEndingDirectorySeparator(backup), StringComparison.OrdinalIgnoreCase))
                throw new OperatorError("Mount two distinct register directories.");
            return new(EnvironmentName, primary, backup,
                Roles.Select(role => External($"Existing offline {role} private PEM file")).ToArray(), []);
        }

        if (Directory.EnumerateFileSystemEntries(root).Any())
            throw new OperatorError("Existing QA material found. Restore the original profile. No keys generated.");
        if (ask("Type GENERATE QA to create three persistent simulation-only keys") != "GENERATE QA")
            throw new OperatorError("Cancelled. No QA keys generated.");
        foreach (var role in Roles)
        {
            using var key = RSA.Create(3072);
            var bytes = key.ExportPkcs8PrivateKey();
            try { Protect(Path.Combine(root, role + ".dpapi"), role, bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        return new(EnvironmentName, Directory.CreateDirectory(Path.Combine(root, "register")).FullName,
            Directory.CreateDirectory(Path.Combine(root, "backup")).FullName, [], []);
    }

    private void Load(Profile profile, int index, RSA key)
    {
        var role = Roles[index];
        if (qa)
        {
            var bytes = ReadProtected(Path.Combine(root, role + ".dpapi"), role);
            try { key.ImportPkcs8PrivateKey(bytes, out _); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        else
        {
            var pem = File.ReadAllText(profile.PrivateFiles[index]);
            var fields = PemEncoding.Find(pem);
            if (pem[fields.Label] is not ("RSA PRIVATE KEY" or "PRIVATE KEY"))
                throw new OperatorError($"Select an existing {role} private PEM.");
            key.ImportFromPem(pem);
            using var trusted = RSA.Create();
            if (index == 0) trusted.ImportFromPem(LocalLicenseDefaults.PublicKeyPem);
            else ImportPublicKey(trusted, Path.Combine("Setup", "Trust", role + ".pub"));
            if (!trusted.ExportSubjectPublicKeyInfo().SequenceEqual(key.ExportSubjectPublicKeyInfo()))
                throw new OperatorError($"The {role} key does not match the production public key.");
        }
    }

    internal void Execute(string operation)
    {
        if (operation is not ("configure" or "create" or "reissue" or "verify" or "simulation-public")
            || (!qa && operation == "simulation-public")) throw new OperatorError("Unsupported vendor command.");
        Directory.CreateDirectory(home);
        using var lease = new FileStream(Path.Combine(home, EnvironmentName + ".lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        Directory.CreateDirectory(root);
        var configured = File.Exists(ProfilePath);
        if (!configured && operation != "configure") throw new OperatorError("Run Configure Vendor Environment first.");
        var existing = configured ? Provisioning.Parse<Profile>(Encoding.UTF8.GetString(ReadProtected(ProfilePath, "operator"))) : null;
        if (existing != null && existing.Environment != EnvironmentName) throw new OperatorError("Wrong vendor profile.");
        if (!qa && Roles.Skip(1).Any(role => !File.Exists(Path.Combine("Setup", "Trust", role + ".pub"))))
            throw new OperatorError("Production requires reviewed Setup/Trust/provisioning.pub and recovery.pub.");
        var profile = existing ?? Configure();
        using var license = RSA.Create();
        using var signer = RSA.Create();
        using var recovery = RSA.Create();
        Load(profile, 0, license);
        Load(profile, 1, signer);
        Load(profile, 2, recovery);
        var anchors = new[] { license, signer, recovery }.Select(k => k.ExportSubjectPublicKeyInfoPem()).ToArray();
        if (anchors.Distinct().Count() != 3 || signer.KeySize < 3072 || recovery.KeySize < 3072)
            throw new OperatorError("Use three distinct, compatible keys.");
        if (operation == "simulation-public")
        {
            Console.WriteLine(Provisioning.Serialize(anchors));
            return;
        }

        Console.WriteLine($"Praxiom vendor — {EnvironmentName}");
        var register = new VendorRegister(profile.Primary, profile.Backup, signer, recovery);
        var repair = (operation is "verify" or "configure") && register.MissingBackup &&
            ask("Type BACKUP to restore missing secondary copies, or Enter to cancel") == "BACKUP";
        var customers = register.Check(profile.Customers,
            operation == "configure" ? id => ask($"Name for existing customer {id:D}") : null, repair);
        void Remember(Customer[] list) => Protect(ProfilePath, "operator",
            Encoding.UTF8.GetBytes(Provisioning.Serialize(profile with { Customers = list })), configured);

        Console.WriteLine($"Verified {customers.Length} customer(s) in both registers.");
        for (var i = 0; i < customers.Length; i++) Console.WriteLine($"{i + 1}. {customers[i].Name}");
        if (operation == "configure")
        {
            if (!configured || customers.Length != profile.Customers.Length) Remember(customers);
            Console.WriteLine("Vendor configuration verified. Existing keys preserved.");
            return;
        }
        if (operation == "verify") return;

        var reissue = operation == "reissue";
        string name;
        if (reissue)
        {
            if (!int.TryParse(ask("Existing customer number"), out var number) || number < 1 || number > customers.Length)
                throw new OperatorError("Choose a listed customer.");
            name = customers[number - 1].Name;
        }
        else
        {
            name = VendorRegister.FriendlyName(ask("New customer name"));
            if (customers.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new OperatorError("Already registered. Choose Reissue Customer Licence.");
        }

        var file = ask("Paste or drag the activation request file here").Trim('"');
        var fingerprint = ask("Enter the full SHA-256 confirmed separately with the customer");
        var request = Read<ActivationRequest>(file, fingerprint);
        if (request.Data.MachineId.Any(char.IsControl) || request.Data.AllowedUsername.Any(char.IsControl))
            throw new OperatorError("Invalid identity in request.");
        if (ask($"Confirm {EnvironmentName} {operation} for {name}, machine {request.Data.MachineId}, user {request.Data.AllowedUsername}. Type YES") != "YES")
            throw new OperatorError("Cancelled.");
        var output = Directory.CreateDirectory(Path.Combine(root, "outbox", $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"));
        var (customer, package) = register.Issue(customers, name, reissue, request, license);
        if (!reissue) Remember([.. customers, customer]);
        var path = Path.Combine(output.FullName, "license.dat");
        Save(path, package);
        Console.WriteLine($"{EnvironmentName} licence for {name} ready at {path}");
    }
}
