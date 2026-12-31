using System.Runtime.Versioning;
using System.Security.Cryptography;
using Praxiom.LicenseGenerator;
using static Praxiom.LicenseGenerator.ProvisioningCommands;

namespace Praxiom.Services.Tests;

[Trait("Category", "Integration")]
public sealed class VendorWorkflowTests(ProvisioningKeys keys) : IClassFixture<ProvisioningKeys>, IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("Praxiom-Vendor-");
    private string Primary => root.CreateSubdirectory("primary").FullName;
    private string Backup => root.CreateSubdirectory("backup").FullName;
    private VendorRegister Open() => new(Primary, Backup, keys.Signer, keys.Recovery);
    private ActivationRequest Request() => Provisioning.Request(Guid.NewGuid(), "Synthetic", "Operator", keys.Machine);
    public void Dispose() => root.Delete(true);

    [Fact]
    public void FriendlyNamesCannotDuplicateOrReassignExistingCustomers()
    {
        var request = Request();
        var (first, _) = Open().Issue([], "  Test   Clinic ", false, request, keys.License);
        Assert.Throws<OperatorError>(() => Open().Issue([first], "test clinic", false, Request(), keys.License));
        Assert.Throws<OperatorError>(() => Open().Issue([first], "Other", false, request, keys.License));
        Assert.Throws<OperatorError>(() => Open().Issue([], "Other", false, Request(), keys.License));
        Assert.Throws<OperatorError>(() => Open().Check([first with { KeyId = Guid.NewGuid() }]));
        var (second, _) = Open().Issue([first], "Other", false, Request(), keys.License);
        Assert.NotEqual(first.CustomerId, second.CustomerId);
        Assert.NotEqual(first.KeyId, second.KeyId);
        Assert.Equal(2, Open().Check([first, second]).Length);
    }

    [Fact]
    public void ImportedRegisterReissuesOriginalCustomerAndKey()
    {
        var (first, original) = Open().Issue([], "Clinic", false, Request(), keys.License);
        var imported = Open().Check([], id => id == first.CustomerId ? "Clinic" : throw new InvalidDataException());
        var (again, package) = Open().Issue(imported, "clinic", true, Request(), keys.License);
        Assert.Equal(first, again);
        Assert.Equal(first.KeyId, package.License.DatabaseKeyId);
        byte[] Unwrap(LicenseContainer payload) => Provisioning.Open(payload, first.CustomerId, "Synthetic", "Operator",
            keys.License.ExportSubjectPublicKeyInfoPem(), keys.Signer, keys.Machine);
        var before = Unwrap(original);
        var after = Unwrap(package);
        try { Assert.True(CryptographicOperations.FixedTimeEquals(before, after)); }
        finally
        {
            CryptographicOperations.ZeroMemory(before);
            CryptographicOperations.ZeroMemory(after);
        }
    }

    [Fact]
    public void BackupOnlyRepairsMissingCopiesAndRejectsCorruption()
    {
        var (customer, _) = Open().Issue([], "Clinic", false, Request(), keys.License);
        var path = Assert.Single(Directory.GetFiles(Backup));
        var saved = File.ReadAllBytes(path);
        File.Delete(path);
        Assert.Throws<OperatorError>(() => Open().Check([customer]));
        Assert.False(File.Exists(path));
        Open().Check([customer], repairBackup: true);
        Assert.Equal(saved, File.ReadAllBytes(path));
        File.WriteAllText(path, "{}");
        Assert.Throws<System.Text.Json.JsonException>(() => Open().Check([customer], repairBackup: true));
        Assert.Equal("{}", File.ReadAllText(path));
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("OS", "Windows")]
    public void SetupRequiresConsentAndCannotReplaceKeysOrCrossProfiles()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var rejected = new VendorConsole(root.FullName, true, _ => "NO");
        Assert.Throws<OperatorError>(() => rejected.Execute("configure"));
        Assert.Empty(Directory.GetFiles(Path.Combine(root.FullName, "QA")));
        new VendorConsole(root.FullName, true, _ => "GENERATE QA").Execute("configure");
        var profile = Path.Combine(root.FullName, "QA", "operator.dpapi");
        var files = Directory.GetFiles(Path.GetDirectoryName(profile)!).ToDictionary(f => f, File.ReadAllBytes);
        Assert.Equal(4, files.Count);
        rejected.Execute("configure");
        foreach (var (path, bytes) in files) Assert.Equal(bytes, File.ReadAllBytes(path));
        File.Copy(profile, Path.Combine(root.CreateSubdirectory("Production").FullName, "operator.dpapi"));
        Assert.ThrowsAny<CryptographicException>(() =>
            new VendorConsole(root.FullName, false, _ => "").Execute("verify"));
        File.Delete(profile);
        Assert.Throws<OperatorError>(() => new VendorConsole(root.FullName, true, _ => "GENERATE QA").Execute("configure"));
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("OS", "Windows")]
    public void GuidedIssuanceRequiresIndependentFingerprintAndReissuesByNumber()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var prompts = new Queue<string>();
        var console = new VendorConsole(root.FullName, true, _ => prompts.Dequeue());
        prompts.Enqueue("GENERATE QA");
        console.Execute("configure");
        var file = Path.Combine(root.FullName, "request.json");
        var hash = Save(file, Request());
        void Respond(params string[] values)
        {
            foreach (var value in values) prompts.Enqueue(value);
        }
        Respond("Test", file, "VERIFY", new string('0', 64));
        Assert.Throws<OperatorError>(() => console.Execute("create"));
        Assert.Empty(Directory.GetFiles(root.FullName, "*.recovery", SearchOption.AllDirectories));
        Respond("", "Test", "missing.json", file, "VERIFY", "bad", hash, "YES");
        console.Execute("create");
        Respond("0", "unknown", "1", file, "VERIFY", hash, "YES");
        console.Execute("reissue");
        console.Execute("verify");
        var packages = Directory.GetFiles(root.FullName, "license.dat", SearchOption.AllDirectories)
            .Select(f => Read<LicenseContainer>(f)).ToArray();
        Assert.Equal(2, packages.Length);
        Assert.Single(packages.Select(p => (p.License.CustomerId, p.License.DatabaseKeyId)).Distinct());
        Assert.Equal(2, Directory.GetFiles(root.FullName, "*.recovery", SearchOption.AllDirectories).Length);
        Assert.Empty(prompts);
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("OS", "Windows")]
    public void AuthenticatedTransferRequiresExplicitConfirmationAndStillChecksProof()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var file = Path.Combine(root.FullName, "request.json");
        var request = Request();
        Save(file, request.ForExport());
        var answers = new Queue<string>(["GENERATE QA", "Example", file, "TRUSTED", "NO"]);
        var messages = new List<string>();
        var console = new VendorConsole(root.FullName, true, prompt => { messages.Add(prompt); return answers.Dequeue(); });
        console.Execute("configure");
        Assert.Throws<OperatorError>(() => console.Execute("create"));
        var bad = Path.Combine(root.FullName, "tampered.json");
        Save(bad, request with { Proof = Convert.ToBase64String(new byte[384]) });
        foreach (var answer in new[] { "Example", bad })
            answers.Enqueue(answer);
        Assert.Throws<CryptographicException>(() => console.Execute("create"));
        Assert.Empty(Directory.GetFiles(root.FullName, "*.recovery", SearchOption.AllDirectories));
        Assert.Single(messages, m => m.Contains("new customer (new database key)"));
        foreach (var answer in new[] { "Example", file, "TRUSTED", "YES" })
            answers.Enqueue(answer);
        console.Execute("create");
        Assert.Contains(messages, m => m.Contains("new customer (new database key)"));
        Assert.Single(Directory.GetFiles(root.FullName, "license.dat", SearchOption.AllDirectories));
        foreach (var answer in new[] { "1", file, "TRUSTED", "YES" }) answers.Enqueue(answer);
        console.Execute("reissue");
        Assert.Empty(answers);
        Assert.DoesNotContain(messages, m => m.Contains("SHA-256"));
        var packages = Directory.GetFiles(root.FullName, "license.dat", SearchOption.AllDirectories)
            .Select(path => Read<LicenseContainer>(path).License).ToArray();
        Assert.Equal(2, packages.Length);
        Assert.Single(packages.Select(p => (p.CustomerId, p.DatabaseKeyId)).Distinct());
    }

    [Fact]
    public void ExportedTrialAcceptsAuthenticatedReadOrIndependentCodeAndRejectsWrongCode()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var trial = Provisioning.TrialRequest(Guid.NewGuid(), "Test", "Operator", keys.Machine, keys.Recovery, key);
            var path = Path.Combine(root.FullName, "request.json");
            var exported = trial.ForExport();
            var fileHash = Save(path, exported);
            Assert.Equal(exported, Read<ActivationRequest>(path));
            Assert.Equal(exported, Read<ActivationRequest>(path, trial.Fingerprint()));
            Assert.Equal(exported, Read<ActivationRequest>(path, fileHash));
            Assert.Throws<OperatorError>(() => Read<ActivationRequest>(path, new string('0', 64)));
            var (registered, _) = Open().Issue([], "Conversion", false, Read<ActivationRequest>(path), keys.License);
            Assert.Equal(trial.Data.RequestId, registered.KeyId);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Current-user DPAPI requires Windows.";
        }
    }
}
