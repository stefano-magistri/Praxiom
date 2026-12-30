using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Praxiom.LicenseGenerator;
using Praxiom.Services.Licensing;
using Praxiom.Services.SqlLiteEncryption;

namespace Praxiom.Services.Tests;

public sealed class InstallerProvisioningTests(ProvisioningKeys keys) : IClassFixture<ProvisioningKeys>
{
    private const string Machine = "SYNTHETIC";
    private const string User = @"TEST\operator";

    [Fact, Trait("Category", "Unit")]
    public void TrialEscrowCannotBeSubstitutedOrPassedToReissue()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var trial = Provisioning.TrialRequest(Guid.NewGuid(), Machine, User, keys.Machine, keys.Recovery, key);
            var pem = keys.License.ExportPkcs8PrivateKeyPem();
            var customer = Guid.NewGuid();
            var issued = Provisioning.Issue(trial, customer, pem, keys.Signer, keys.Recovery);
            var delivered = Provisioning.Open(issued.Container, customer, Machine, User,
                keys.License.ExportSubjectPublicKeyInfoPem(), keys.Signer, keys.Machine);
            try { Assert.True(CryptographicOperations.FixedTimeEquals(key, delivered)); }
            finally { CryptographicOperations.ZeroMemory(delivered); }
            Assert.Throws<CryptographicException>(() => Provisioning.Issue(
                trial with { Data = trial.Data with { TrialEnvelope = issued.Archive.Data.Ciphertext } },
                customer, pem, keys.Signer, keys.Recovery));
            Assert.Throws<CryptographicException>(() => Provisioning.Reissue(trial, customer, trial.Data.RequestId,
                pem, keys.Signer, keys.Recovery, issued.Archive));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void TrialConversionAndRepairPreserveKeyDespiteConfigurationOverride()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var lab = new Lab(keys);
        lab.Setup.Prepare(lab.Root, null);
        var request = lab.Export();
        Assert.Throws<CryptographicException>(() => lab.Setup.MigrationPassword());
        Assert.NotNull(request.Data.TrialEnvelope);
        Assert.Equal(request, lab.Setup.Export());
        var original = lab.Resolve(lab.Root);
        Assert.False(original == Lab.Override);
        var path = lab.Issue(request);
        lab.Setup.Prepare(null, path);
        var converted = lab.Stage();
        lab.Setup.Prepare(converted, path);
        Assert.True(original == lab.Resolve(converted));
        Assert.True(original == lab.At(converted).MigrationPassword());
        Assert.True(LocalLicenseValidator.ValidateFile(Path.Combine(converted, "license.dat"),
            LocalLicenseDefaults.ProductName, Machine, User, keys.License.ExportSubjectPublicKeyInfoPem()).IsValid);
        var repair = lab.Stage();
        lab.At(converted).Prepare(repair, null);
        Assert.True(original == lab.Resolve(repair));
        Assert.Equal(File.ReadAllBytes(Path.Combine(converted, "license.dat")), File.ReadAllBytes(Path.Combine(repair, "license.dat")));
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void LicensedStageRejectsTamperingAndDifferentCustomerWithoutChangingInstalledSecret()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var lab = new Lab(keys);
        var request = lab.Export();
        var path = lab.Issue(request);
        lab.Setup.Prepare(lab.Root, path);
        var original = lab.Resolve(lab.Root);
        var package = Provisioning.Parse<LicenseContainer>(File.ReadAllText(path));
        var repair = lab.Stage();
        lab.Setup.Prepare(repair, path);
        Assert.True(original == lab.Resolve(repair));
        var wrong = lab.Issue(request);
        Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(lab.Stage(), wrong));
        File.WriteAllText(path, Provisioning.Serialize(package with
        {
            Provisioning = package.Provisioning with { Signature = Convert.ToBase64String(new byte[384]) }
        }));
        Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(lab.Stage(), path));
        Assert.True(original == lab.Resolve(lab.Root));
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void MissingSecretCannotCreateReplacementForActiveOrPreservedDatabase()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var lab = new Lab(keys);
        var path = lab.Issue(lab.Export());
        foreach (var folder in new[] { lab.Root, Directory.CreateDirectory(Path.Combine(lab.Root, "_db_backup")).FullName })
        {
            var file = Path.Combine(folder, "app.db");
            File.WriteAllText(file, "synthetic");
            Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(lab.Stage(), null));
            Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(lab.Stage(), path));
            Assert.Throws<FileNotFoundException>(() => lab.Resolve(lab.Root));
            Assert.Equal("synthetic", File.ReadAllText(file));
            File.Delete(file);
        }
    }

    [SupportedOSPlatform("windows")]
    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void BackupPreflightRejectsWrongCustomerAndAllowsRetryWithoutInstalling()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var lab = new Lab(keys);
        var request = lab.Export();
        var license = lab.Issue(request);
        var stage = lab.Stage();
        lab.Setup.Prepare(stage, license);
        var file = Path.Combine(stage, "app.db");
        using (var factory = new SqlLiteDbEncryptionService(lab.Resolve(stage), stage))
        using (var db = factory.CreateConnectionForPath(file))
        using (var context = new Praxiom.Data.ApplicationDbContext(
            new DbContextOptionsBuilder<Praxiom.Data.ApplicationDbContext>().UseSqlite(db).Options))
            context.Database.Migrate();
        var original = File.ReadAllBytes(file);
        Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(null, lab.Issue(request), file));
        Assert.Throws<CryptographicException>(() => lab.Setup.Prepare(null, null, file));
        lab.Setup.Prepare(null, license, file);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Empty(Directory.GetFiles(lab.Root, "*", SearchOption.AllDirectories));
    }

    [SupportedOSPlatform("windows")]
    private sealed class Lab(ProvisioningKeys keys) : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("Praxiom-Setup-");
        private readonly List<Guid> ids = [];
        public const string Override = "synthetic-config-value";
        public string Root { get; } = CreateRoot();
        private static string CreateRoot()
        {
            var root = Directory.CreateTempSubdirectory("Praxiom-Install-");
            root.CreateSubdirectory("secrets");
            return root.FullName;
        }
        public string Stage() => directory.CreateSubdirectory(Guid.NewGuid().ToString()).CreateSubdirectory("secrets").Parent!.FullName;
        public InstallerProvisioning Setup => At(Root);
        public InstallerProvisioning At(string root) => new(root, Machine, User,
            keys.License.ExportSubjectPublicKeyInfoPem(), keys.Signer, keys.Recovery, false);
        public ActivationRequest Export()
        {
            var request = Setup.Export();
            ids.Add(request.Data.RequestId);
            return request;
        }
        public string Issue(ActivationRequest request)
        {
            var output = Path.Combine(directory.FullName, Guid.NewGuid().ToString());
            var issued = Provisioning.Issue(request, Guid.NewGuid(), keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery);
            File.WriteAllText(output, Provisioning.Serialize(issued.Container));
            return output;
        }
        public string Resolve(string root)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["EncryptionKey"] = Override }).Build();
            return new EncryptionKeyResolver(config, "Development", Path.Combine(root, "secrets", "encryption-key.json"))
                .Resolve(installed: true);
        }
        public void Dispose()
        {
            foreach (var id in ids)
            {
                using var key = ProvisioningCommands.OpenDeliveryKey(id, false);
                key.Delete();
            }
            directory.Delete(true);
            Directory.Delete(Root, true);
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Windows DPAPI and CNG required.";
        }
    }
}
