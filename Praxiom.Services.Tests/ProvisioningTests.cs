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

    [Fact, Trait("Category", "Unit")]
    public void ActivationFingerprintCoversCanonicalDataAndProofWithoutChangingLegacySignatures()
    {
        var legacy = Request();
        var canonical = Provisioning.Serialize(legacy);
        Assert.DoesNotContain("fingerprint", canonical);
        var exported = legacy.ForExport();
        var expected = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
        Assert.Equal(expected, exported.FingerprintSha256);
        var json = Provisioning.Serialize(exported);
        Assert.Equal(legacy, Provisioning.Parse<ActivationRequest>(canonical));
        Assert.Equal(exported, Provisioning.Parse<ActivationRequest>("  " + json.Replace(",", ",\n")));
        Assert.Throws<JsonException>(() => Provisioning.Parse<ActivationRequest>(json.Replace(expected, "BAD")));
        Assert.Throws<JsonException>(() => Provisioning.Parse<ActivationRequest>(json.Replace(legacy.Data.MachineId, "OTHER")));
        Assert.Throws<JsonException>(() => Provisioning.Parse<ActivationRequest>(
            Provisioning.Serialize(exported with { Proof = "different" })));
        var forged = (exported with { Data = exported.Data with { MachineId = "OTHER" } }).ForExport();
        Assert.Throws<CryptographicException>(() => Provisioning.Issue(forged, customer,
            keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery));
    }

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
            var backup = dir.CreateSubdirectory("backup").FullName;
            string ReadPrivate(string name) => (name switch
            {
                "license" => keys.License,
                "signer" => keys.Signer,
                "recovery" => keys.Recovery,
                _ => throw new InvalidOperationException()
            }).ExportPkcs8PrivateKeyPem();
            int Run(params string[] command) => ProvisioningCommands.Run(command, ReadPrivate);
            var request = FileIn("request.json", Provisioning.Serialize(Request()));
            var output = Path.Combine(dir.FullName, "license.dat");
            var archive = Path.Combine(dir.FullName, $"{customer:D}.recovery");
            string[] args = ["provision", "--customer-id", customer.ToString("D"), "--request", request,
                "--private-key", "license",
                "--provisioning-key", "signer",
                "--backup-directory", backup, "--recovery-private-key", "recovery",
                "--recovery-public-key", FileIn("recovery.pem", keys.Recovery.ExportSubjectPublicKeyInfoPem()),
                "--archive-directory", dir.FullName, "--output", output, "--request-sha256", "incorrect"];
            Assert.NotEqual(0, Run(args));
            Assert.False(File.Exists(output));
            Assert.False(File.Exists(archive));
            args[^1] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(request)));
            var recoveryPath = args[Array.IndexOf(args, "--recovery-public-key") + 1];
            File.WriteAllText(recoveryPath, "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----");
            Assert.NotEqual(0, Run(args));
            Assert.False(File.Exists(archive));
            File.WriteAllText(recoveryPath, keys.Recovery.ExportSubjectPublicKeyInfoPem());
            args[Array.IndexOf(args, "--recovery-private-key") + 1] = "signer";
            Assert.NotEqual(0, Run(args));
            Assert.False(File.Exists(output));
            Assert.False(File.Exists(archive));
            args[Array.IndexOf(args, "--recovery-private-key") + 1] = "recovery";
            Assert.Equal(0, Run(args));
            CryptographicOperations.ZeroMemory(Open(Provisioning.Parse<LicenseContainer>(File.ReadAllText(output))));
            var original = File.ReadAllBytes(archive);
            File.Delete(output);
            Assert.NotEqual(0, Run(args));
            Assert.Equal(original, File.ReadAllBytes(archive));
            Assert.False(File.Exists(output));
            var copy = Path.Combine(backup, Path.GetFileName(archive));
            Assert.Equal(original, File.ReadAllBytes(copy));
            var id = Provisioning.Parse<ProvisioningPayload>(File.ReadAllText(copy)).Data.DatabaseKeyId;
            var signer = FileIn("public.pem", keys.Signer.ExportSubjectPublicKeyInfoPem());
            string[] verify = ["verify-recovery", "--provisioning-public-key", signer,
                "--recovery-private-key", "recovery", "--archive-directory", backup];
            Assert.Equal(0, Run(verify));
            File.Delete(archive);
            Assert.NotEqual(0, Run(args));
            Assert.False(File.Exists(output));
            Assert.Equal(0, Run(["backup-recovery", ..verify.Skip(1), "--customer-id", customer.ToString(),
                "--key-id", id.ToString(), "--backup-directory", dir.FullName]));
            Assert.Equal(original, File.ReadAllBytes(archive));
            File.WriteAllText(copy, "{");
            Assert.NotEqual(0, Run(verify));
            File.WriteAllBytes(copy, original);
            var newRequest = FileIn("replacement.json", Provisioning.Serialize(Request("newuser")));
            string[] reissue = ["reissue", "--archive-directory", backup, "--customer-id", customer.ToString(),
                "--key-id", id.ToString(), "--private-key", "license", "--provisioning-key", "signer",
                "--recovery-private-key", "recovery", "--output", output, "--request", newRequest,
                "--request-sha256", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(newRequest)))];
            Assert.Equal(0, Run(reissue));
            var replacement = Provisioning.Parse<LicenseContainer>(File.ReadAllText(output));
            Assert.Equal(id, replacement.License.DatabaseKeyId);
            CryptographicOperations.ZeroMemory(Open(replacement, user: "newuser"));
            Assert.Equal(original, File.ReadAllBytes(copy));
        }
        finally { dir.Delete(true); }
    }

    [Fact, Trait("Category", "Unit")]
    public void RecoveryRequiresAuthenticatedMatchingArchiveAndPrivateKey()
    {
        var (container, archive) = Issue();
        var id = container.License.DatabaseKeyId;
        void Reject(ProvisioningPayload record, RSA? key = null) =>
            Assert.Throws<CryptographicException>(() =>
                Provisioning.VerifyRecovery(record, customer, id, keys.Signer, key ?? keys.Recovery));

        Provisioning.VerifyRecovery(archive, customer, id, keys.Signer, keys.Recovery);
        Reject(archive, keys.Machine);
        Reject(container.Provisioning, keys.Machine);
        Reject(archive with { Signature = container.Provisioning.Signature });
        Reject(archive with { Data = archive.Data with { Ciphertext = container.Provisioning.Data.Ciphertext } });
        Reject(archive with { Data = archive.Data with { LicenseDigest = "tampered" } });
        Reject(Issue().Archive);
        Assert.Throws<CryptographicException>(() =>
            Provisioning.VerifyRecovery(archive, Guid.NewGuid(), id, keys.Signer, keys.Recovery));
    }

    [Fact, Trait("Category", "Unit")]
    public void ReplacementPreservesOriginalKeyAndRejectsPriorMachineAndConflictingId()
    {
        var (container, archive) = Issue();
        using var recipient = RSA.Create(3072);
        var request = Provisioning.Request(Guid.NewGuid(), "replacement", User, recipient);
        LicenseContainer Renew(Guid id) => Provisioning.Reissue(request, customer, id,
            keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery, archive);
        Assert.Throws<CryptographicException>(() => Renew(Guid.NewGuid()));
        var renewed = Renew(container.License.DatabaseKeyId);
        Assert.Equal(container.License.DatabaseKeyId, renewed.License.DatabaseKeyId);
        Assert.Equal(customer, renewed.License.CustomerId);
        Assert.Throws<CryptographicException>(() => Open(renewed, recipient));
        Assert.Throws<CryptographicException>(() => Open(renewed, keys.Machine, "replacement"));
        var original = Open(container);
        var recovered = Open(renewed, recipient, "replacement");
        try { Assert.True(CryptographicOperations.FixedTimeEquals(original, recovered)); }
        finally
        {
            CryptographicOperations.ZeroMemory(original);
            CryptographicOperations.ZeroMemory(recovered);
        }
    }

    private static void Database(string path, byte[] key, bool create)
    {
        Span<byte> password = stackalloc byte[44];
        try
        {
            SQLitePCL.Batteries_V2.Init();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false,
                Mode = create ? Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate : Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
            }.ToString());
            connection.Open();
            System.Buffers.Text.Base64.EncodeToUtf8(key, password, out _, out var count);
            Assert.Equal(0, SQLitePCL.raw.sqlite3_key(connection.Handle!, password[..count]));
            using var command = connection.CreateCommand();
            if (create)
            {
                command.CommandText = "CREATE TABLE Sample(Value TEXT); INSERT INTO Sample VALUES('synthetic');";
                command.ExecuteNonQuery();
            }
            command.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", command.ExecuteScalar());
            command.CommandText = "SELECT Value FROM Sample";
            Assert.Equal("synthetic", command.ExecuteScalar());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact, Trait("Category", "Integration")]
    public void ReplacementReadsExistingSqlCipherDatabaseAfterOriginalKeyIsLost()
    {
        var dir = Directory.CreateTempSubdirectory("Praxiom-Recover-");
        try
        {
            var db = Path.Combine(dir.FullName, "sample.db");
            ProvisioningPayload archive;
            using (var lost = RSA.Create(3072))
            {
                var request = Provisioning.Request(Guid.NewGuid(), Machine, User, lost);
                var issued = Provisioning.Issue(request, customer, keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery);
                Database(db, Open(issued.Container, lost), true);
                archive = Provisioning.Parse<ProvisioningPayload>(Provisioning.Serialize(issued.Archive));
            }

            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => Database(db, RandomNumberGenerator.GetBytes(32), false));
            var renewed = Provisioning.Reissue(Provisioning.Request(Guid.NewGuid(), "replacement", User, keys.Machine),
                customer, archive.Data.DatabaseKeyId, keys.License.ExportPkcs8PrivateKeyPem(), keys.Signer, keys.Recovery, archive);
            Database(db, Open(renewed, keys.Machine, "replacement"), false);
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

    // Optional two-environment qualification. The source can run in an isolated Windows
    // container with only the public request and the synthetic exchange directory mounted.
    [WindowsFact, Trait("Category", "Integration"), Trait("OS", "Windows")]
    public void WindowsReplacementRecoversAfterSourceCngKeyDeletion()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        var machineScope = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        var mode = Environment.GetEnvironmentVariable("PRAXIOM_RECOVERY_QUALIFICATION");
        if (mode == "source")
        {
            Assert.True(machineScope);
            Produce(@"C:\exchange");
            return;
        }

        var dir = Directory.CreateTempSubdirectory("Praxiom-Exchange-");
        try
        {
            var id = Guid.NewGuid();
            using var key = ProvisioningCommands.CreateDeliveryKey(id, machineScope);
            try
            {
                using var rsa = new RSACng(key);
                var request = Provisioning.Request(id, Environment.MachineName, User, rsa);
                File.WriteAllText(Path.Combine(dir.FullName, "request.json"), Provisioning.Serialize(request));
                if (mode == "container")
                {
                    Assert.True(machineScope);
                    var start = new System.Diagnostics.ProcessStartInfo("docker")
                    {
                        UseShellExecute = false,
                        ArgumentList =
                        {
                            "run", "--rm", "--network", "none", "--user", "ContainerAdministrator",
                            "-e", "PRAXIOM_RECOVERY_QUALIFICATION=source",
                            "-v", $@"{dir.FullName}:C:\exchange",
                            "-v", $@"{Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)}:C:\tests:ro",
                            "mcr.microsoft.com/dotnet/sdk:10.0-nanoserver-ltsc2025",
                            "dotnet", "vstest", @"C:\tests\Praxiom.Services.Tests.dll",
                            "--Tests:" + nameof(WindowsReplacementRecoversAfterSourceCngKeyDeletion)
                        }
                    };
                    using var process = System.Diagnostics.Process.Start(start)!;
                    process.WaitForExit();
                    Assert.Equal(0, process.ExitCode);
                }
                else Produce(dir.FullName);

                string Read(string file) => File.ReadAllText(Path.Combine(dir.FullName, file));
                using var signer = RSA.Create();
                signer.ImportFromPem(Read("signer.pub"));
                var package = Provisioning.Parse<LicenseContainer>(Read("license.dat"));
                var secret = Provisioning.Open(package, Guid.Parse(Read("customer.id")), Environment.MachineName,
                    User, Read("issuer.pub"), signer, rsa);
                Database(Path.Combine(dir.FullName, "sample.db"), secret, false);
            }
            finally { key.Delete(); }
        }
        finally { dir.Delete(true); }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        void Produce(string folder)
        {
            var id = Guid.NewGuid();
            var db = Path.Combine(folder, "sample.db");
            var pem = keys.License.ExportPkcs8PrivateKeyPem();
            var replacement = Provisioning.Parse<ActivationRequest>(File.ReadAllText(Path.Combine(folder, "request.json")));
            var source = mode == "source" ? Environment.MachineName : Machine;
            Assert.NotEqual(source.ToUpperInvariant(), replacement.Data.MachineId.ToUpperInvariant());
            ProvisioningPayload archive;
            using (var original = ProvisioningCommands.CreateDeliveryKey(id, machineScope))
            {
                try
                {
                    using var recipient = new RSACng(original);
                    var request = Provisioning.Request(id, source, User, recipient);
                    var issued = Provisioning.Issue(request, customer, pem, keys.Signer, keys.Recovery);
                    Database(db, Open(issued.Container, recipient, source), true);
                    archive = issued.Archive;
                }
                finally { original.Delete(); }
            }
            Assert.Throws<CryptographicException>(() =>
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                using var missing = ProvisioningCommands.OpenDeliveryKey(id, machineScope);
            });
            var renewed = Provisioning.Reissue(replacement, customer, archive.Data.DatabaseKeyId,
                pem, keys.Signer, keys.Recovery, archive);
            File.WriteAllText(Path.Combine(folder, "customer.id"), customer.ToString());
            File.WriteAllText(Path.Combine(folder, "issuer.pub"), keys.License.ExportSubjectPublicKeyInfoPem());
            File.WriteAllText(Path.Combine(folder, "signer.pub"), keys.Signer.ExportSubjectPublicKeyInfoPem());
            File.WriteAllText(Path.Combine(folder, "license.dat"), Provisioning.Serialize(renewed));
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Windows CNG required.";
        }
    }
}
