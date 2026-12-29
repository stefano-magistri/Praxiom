using System.Security.Cryptography;
using System.Text.Json;
using System.Security.Principal;
using Praxiom.LicenseGenerator;
using Praxiom.Services.Licensing;

namespace Praxiom.Services.Tests;

public sealed class ProvisioningKeys : IDisposable
{
    public RSA License { get; } = RSA.Create(2048);
    public RSA Signer { get; } = RSA.Create(3072);
    public RSA Machine { get; } = RSA.Create(3072);
    public RSA Recovery { get; } = RSA.Create(3072);

    public void Dispose()
    {
        License.Dispose();
        Signer.Dispose();
        Machine.Dispose();
        Recovery.Dispose();
    }
}

public sealed class ProvisioningTests(ProvisioningKeys keys) : IClassFixture<ProvisioningKeys>
{
    private const string Machine = "synthetic-machine";
    private const string User = @"TEST\doctor";
    private readonly Guid customer = Guid.NewGuid();

    private ActivationRequest Request(string user = User) => Provisioning.Request(Guid.NewGuid(), Machine, user, keys.Machine);

    private (LicenseContainer Container, ProvisioningPayload Archive) Issue(Guid? id = null, string user = User) =>
        Provisioning.Issue(Request(user), id ?? customer, keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery);

    private byte[] Open(LicenseContainer container, RSA? recipient = null, string machine = Machine, string user = User) =>
        Provisioning.Open(container, customer, machine, user, keys.License.ExportSubjectPublicKeyInfoPem(),
            keys.Signer, recipient ?? keys.Machine);

    [Fact, Trait("Category", "Unit")]
    public void CustomerAndOfflineRecoveryReceiveTheSameRandomKey()
    {
        var (container, archive) = Issue();
        var parsed = Provisioning.Parse<LicenseContainer>(Provisioning.Serialize(container));
        var delivered = Open(parsed);
        var recovered = keys.Recovery.Decrypt(Convert.FromBase64String(archive.Data.Ciphertext), RSAEncryptionPadding.OaepSHA256);
        try
        {
            Assert.Equal(32, delivered.Length);
            Assert.True(CryptographicOperations.FixedTimeEquals(delivered, recovered));
            Assert.Equal(customer, archive.Data.CustomerId);
            Assert.Equal(container.Provisioning.Data.DatabaseKeyId, archive.Data.DatabaseKeyId);
            Assert.False(Provisioning.Serialize(container).Contains(Convert.ToBase64String(delivered), StringComparison.Ordinal));
            Assert.Throws<CryptographicException>(() => Open(container with { Provisioning = archive }, keys.Recovery));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(delivered);
            CryptographicOperations.ZeroMemory(recovered);
        }
    }

    [Fact, Trait("Category", "Unit")]
    public void SameWindowsIdentityDoesNotDetermineCustomerKeys()
    {
        var first = Issue().Container;
        var otherId = Guid.NewGuid();
        var second = Issue(otherId).Container;
        var a = Open(first);
        var b = Provisioning.Open(second, otherId, Machine, User, keys.License.ExportSubjectPublicKeyInfoPem(),
            keys.Signer, keys.Machine);
        try
        {
            Assert.False(CryptographicOperations.FixedTimeEquals(a, b));
            Assert.NotEqual(first.License.DatabaseKeyId, second.License.DatabaseKeyId);
            Assert.Throws<CryptographicException>(() => Open(second));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(a);
            CryptographicOperations.ZeroMemory(b);
        }
    }

    [Fact, Trait("Category", "Unit")]
    public void IndependentlySerializedPartsPreserveTheOriginalLicenseToken()
    {
        var package = Issue().Container;
        var license = Provisioning.Parse<SignedLicense>(Provisioning.Serialize(package.License));
        var payload = Provisioning.Parse<ProvisioningPayload>(Provisioning.Serialize(package.Provisioning));
        Assert.StartsWith("DIOL1.", license.Token);
        Assert.True(LocalLicenseValidator.ValidateToken(license.Token, "Praxiom", Machine, User,
            keys.License.ExportSubjectPublicKeyInfoPem()).IsValid);
        CryptographicOperations.ZeroMemory(Open(new LicenseContainer(1, license, payload), user: @" test\DOCTOR "));
    }

    [Fact, Trait("Category", "Unit")]
    public void RecipientKeyMachineUsernameAndBothTrustAnchorsAreRequired()
    {
        var package = Issue().Container;
        Assert.Throws<CryptographicException>(() => Open(package, keys.Recovery));
        Assert.Throws<CryptographicException>(() => Open(package, machine: "another"));
        Assert.Throws<CryptographicException>(() => Open(package, user: "another"));
        Assert.Throws<CryptographicException>(() => Provisioning.Open(package, customer, Machine, User,
            keys.Recovery.ExportSubjectPublicKeyInfoPem(), keys.Signer, keys.Machine));
        Assert.Throws<CryptographicException>(() => Provisioning.Open(package, customer, Machine, User,
            keys.License.ExportSubjectPublicKeyInfoPem(), keys.Recovery, keys.Machine));
    }

    [Fact, Trait("Category", "Unit")]
    public void RejectsSubstitutionEvenWhenBothTokensAreValid()
    {
        var a = Issue().Container;
        var b = Issue().Container;
        var other = Issue(user: "other").Container;
        Assert.Throws<CryptographicException>(() => Open(a with { Provisioning = b.Provisioning }));
        Assert.Throws<CryptographicException>(() => Open(a with { License = b.License }));
        Assert.Throws<CryptographicException>(() => Open(a with { License = a.License with { Token = other.License.Token } }, user: "other"));
    }

    [Fact, Trait("Category", "Unit")]
    public void RejectsModifiedRequestAndReusedSigningOrRecoveryKeys()
    {
        var request = Request();
        var pem = keys.License.ExportPkcs8PrivateKeyPem();
        var changed = request with { Data = request.Data with { MachineId = "different" } };
        Assert.Throws<CryptographicException>(() => Provisioning.Issue(changed, customer, pem, keys.Signer, keys.Recovery));
        Assert.Throws<CryptographicException>(() => Provisioning.Issue(request, customer, pem, keys.Signer, keys.Signer));
        Assert.Throws<CryptographicException>(() => Provisioning.Issue(request, customer,
            keys.Signer.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery));
    }

    [Fact, Trait("Category", "Unit")]
    public void RejectsModifiedCiphertextMetadataSignatureAndUnknownVersions()
    {
        var package = Issue().Container;
        var payload = package.Provisioning;
        var data = payload.Data;
        foreach (var modified in new[]
        {
            data with { Ciphertext = Convert.ToBase64String(new byte[384]) },
            data with { RequestId = Guid.NewGuid() },
            data with { Algorithm = "unsupported" },
            data with { Version = 2 }
        })
            Assert.Throws<CryptographicException>(() => Open(package with { Provisioning = payload with { Data = modified } }));
        Assert.Throws<CryptographicException>(() => Open(package with { Provisioning = payload with { Signature = Convert.ToBase64String(new byte[384]) } }));
        Assert.Throws<CryptographicException>(() => Open(package with { ContainerVersion = 2 }));
        Assert.Throws<CryptographicException>(() => Open(package with { License = package.License with { Version = 2 } }));
    }

    [Fact, Trait("Category", "Unit")]
    public void StrictParsingRejectsDuplicateUnknownNullMissingAndMalformedFields()
    {
        var container = Issue().Container;
        var json = Provisioning.Serialize(container);
        foreach (var bad in new[] { "{", "{}", "null", json + "{}",
            json.Insert(1, "\"containerVersion\":1,"), json.Insert(1, "\"unknown\":true,"),
            json.Replace(Provisioning.Serialize(container.License), "null") })
            Assert.Throws<JsonException>(() => Provisioning.Parse<LicenseContainer>(bad));
    }

    [Fact, Trait("Category", "Integration")]
    public void VendorCommandVerifiesFingerprintAndNeverOverwritesTheOfflineArchive()
    {
        var dir = Directory.CreateTempSubdirectory("Praxiom-Issue-");
        try
        {
            string FileIn(string name, string contents)
            {
                var path = Path.Combine(dir.FullName, name);
                File.WriteAllText(path, contents);
                return path;
            }
            var request = FileIn("request.json", Provisioning.Serialize(Request()));
            var output = Path.Combine(dir.FullName, "license.dat");
            var archive = Path.Combine(dir.FullName, $"{customer:D}.recovery");
            string[] args = ["provision", "--customer-id", customer.ToString("D"), "--request", request,
                "--private-key", FileIn("test.pem", keys.License.ExportPkcs8PrivateKeyPem()),
                "--provisioning-key", FileIn("signer.pem", keys.Signer.ExportPkcs8PrivateKeyPem()),
                "--recovery-public-key", FileIn("recovery.pem", keys.Recovery.ExportSubjectPublicKeyInfoPem()),
                "--archive-directory", dir.FullName, "--output", output, "--request-sha256", "incorrect"];
            Assert.NotEqual(0, ProvisioningCommands.Run(args));
            Assert.False(File.Exists(output));
            Assert.False(File.Exists(archive));
            args[^1] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(request)));
            var recoveryPath = args[Array.IndexOf(args, "--recovery-public-key") + 1];
            File.WriteAllText(recoveryPath, keys.Recovery.ExportPkcs8PrivateKeyPem());
            Assert.NotEqual(0, ProvisioningCommands.Run(args));
            Assert.False(File.Exists(archive));
            File.WriteAllText(recoveryPath, keys.Recovery.ExportSubjectPublicKeyInfoPem());
            Assert.Equal(0, ProvisioningCommands.Run(args));
            CryptographicOperations.ZeroMemory(Open(Provisioning.Parse<LicenseContainer>(File.ReadAllText(output))));
            var original = File.ReadAllBytes(archive);
            File.Delete(output);
            Assert.NotEqual(0, ProvisioningCommands.Run(args));
            Assert.Equal(original, File.ReadAllBytes(archive));
            Assert.False(File.Exists(output));
        }
        finally { dir.Delete(true); }
    }

    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void SoftwareCngKeyPersistsWithoutExportAndReceivesTheProvisionedKey()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var id = Guid.NewGuid();
        // The CLI always requests machine scope. Exercise it on elevated Windows runners.
        using var identity = WindowsIdentity.GetCurrent();
        var machineScope = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        using var created = ProvisioningCommands.CreateDeliveryKey(id, machineScope);
        try
        {
            using var recipient = new RSACng(created);
            var request = Provisioning.Request(id, Machine, User, recipient);
            var issued = Provisioning.Issue(request, customer, keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery);
            using var reopened = ProvisioningCommands.OpenDeliveryKey(id, machineScope);
            Assert.Equal(machineScope, reopened.IsMachineKey);
            Assert.Equal(CngExportPolicies.None, reopened.ExportPolicy);
            using var receiver = new RSACng(reopened);
            CryptographicOperations.ZeroMemory(Open(issued.Container, receiver));
        }
        finally { created.Delete(); }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Windows CNG required.";
        }
    }
}
