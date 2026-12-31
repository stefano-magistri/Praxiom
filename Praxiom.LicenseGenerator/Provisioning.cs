using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Praxiom.Services.Licensing;

namespace Praxiom.LicenseGenerator;

internal sealed record ActivationData(int Version, Guid RequestId, string MachineId, string AllowedUsername, string PublicKey)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TrialEnvelope { get; init; }
}
internal sealed record ActivationRequest(ActivationData Data, string Proof)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FingerprintSha256 { get; init; }

    // The original typed {data, proof} document is canonical. Transport metadata is outside it.
    internal string Fingerprint() => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Provisioning.Serialize(this with { FingerprintSha256 = null }))));

    internal ActivationRequest ForExport() => this with { FingerprintSha256 = Fingerprint() };
}
internal sealed record SignedLicense(int Version, Guid CustomerId, Guid DatabaseKeyId, string Token);
internal sealed record KeyEnvelope(int Version, string Purpose, Guid CustomerId, Guid DatabaseKeyId,
    Guid RequestId, string RecipientKeyId, string LicenseDigest, string Algorithm, string Ciphertext);
internal sealed record ProvisioningPayload(KeyEnvelope Data, string Signature);
internal sealed record LicenseContainer(int ContainerVersion, SignedLicense License, ProvisioningPayload Provisioning);

internal static class Provisioning
{
    private const string Delivery = "Praxiom.Delivery";
    private const string Recovery = "Praxiom.Recovery";
    private const string Algorithm = "RSA-OAEP-256";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    public static T Parse<T>(string value) where T : class
    {
        if (value.Length > 65536) throw new JsonException("Oversized document.");
        var document = JsonSerializer.Deserialize<T>(value, Json) ?? throw new JsonException("Empty document.");
        if (document is ActivationRequest request && request.FingerprintSha256 != null &&
            request.FingerprintSha256 != request.Fingerprint())
            throw new JsonException("Activation fingerprint metadata mismatch.");
        return document;
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new CryptographicException("Invalid or incompatible provisioning data.");
    }

    private static string Id(RSA rsa) => Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()));
    private static string Digest(SignedLicense license) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(license))));

    // V1 signs the typed UTF-8 representation in declaration order, not the transport JSON.
    private static byte[] SigningBytes<T>(string domain, T data) =>
        Encoding.UTF8.GetBytes(domain + "\n" + Serialize(data));

    private static string Sign<T>(RSA key, string domain, T data) =>
        Convert.ToBase64String(key.SignData(SigningBytes(domain, data), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));

    private static byte[] Decode(string text)
    {
        var bytes = Convert.FromBase64String(text);
        Require(Convert.ToBase64String(bytes) == text);
        return bytes;
    }

    private static void Verify<T>(RSA key, string domain, T data, string signature)
    {
        Require(key.KeySize >= 3072 && key.VerifyData(SigningBytes(domain, data), Decode(signature),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }

    public static ActivationRequest Request(Guid requestId, string machine, string user, RSA recipient)
    {
        Require(recipient.KeySize >= 3072 && requestId != Guid.Empty &&
                !string.IsNullOrWhiteSpace(machine) && !string.IsNullOrWhiteSpace(user));
        var data = new ActivationData(1, requestId, LicenseNormalizer.NormalizeMachineId(machine),
            LicenseNormalizer.NormalizeUsername(user), Convert.ToBase64String(recipient.ExportSubjectPublicKeyInfo()));
        return new(data, Sign(recipient, "Praxiom.Activation", data));
    }

    // Bind the escrow to this exact request. A vendor recovery ciphertext or a
    // different machine's trial must never be accepted as a conversion request.
    private static byte[] TrialBinding(ActivationData data) =>
        SHA256.HashData(SigningBytes("Praxiom.Trial", data with { TrialEnvelope = null }));

    internal static ActivationRequest TrialRequest(Guid id, string machine, string user, RSA recipient,
        RSA recovery, byte[] key)
    {
        Require(key.Length == 32 && recovery.KeySize >= 3072 && Id(recipient) != Id(recovery));
        var data = Request(id, machine, user, recipient).Data with { Version = 2 };
        var bytes = new byte[64];
        try
        {
            TrialBinding(data).CopyTo(bytes, 0);
            key.CopyTo(bytes, 32);
            data = data with { TrialEnvelope = Convert.ToBase64String(recovery.Encrypt(bytes, RSAEncryptionPadding.OaepSHA256)) };
            return new(data, Sign(recipient, "Praxiom.Activation", data));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static byte[] InitialKey(ActivationData data, RSA recovery)
    {
        if (data.TrialEnvelope is null) return RandomNumberGenerator.GetBytes(32);
        var bytes = recovery.Decrypt(Decode(data.TrialEnvelope), RSAEncryptionPadding.OaepSHA256);
        try
        {
            Require(bytes.Length == 64 && CryptographicOperations.FixedTimeEquals(bytes.AsSpan(0, 32), TrialBinding(data)));
            return bytes[32..];
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    // New customers only. A renewal or reissue must never call this method to replace an existing key.
    public static (LicenseContainer Container, ProvisioningPayload Archive) Issue(ActivationRequest request,
        Guid customerId, string licensePrivatePem, RSA signer, RSA recovery) =>
        Package(request, customerId, licensePrivatePem, signer, recovery, null,
            request.Data.TrialEnvelope is null ? Guid.NewGuid() : request.Data.RequestId);

    public static LicenseContainer Reissue(ActivationRequest request, Guid customerId, Guid keyId,
        string licensePrivatePem, RSA signer, RSA recovery, ProvisioningPayload archive) =>
        Package(request, customerId, licensePrivatePem, signer, recovery, archive, keyId).Container;

    private static byte[] Recover(ProvisioningPayload archive, Guid customerId, Guid keyId, RSA signer, RSA recovery)
    {
        var data = archive.Data;
        Verify(signer, "Praxiom.Provisioning", data, archive.Signature);
        Require(data.Version == 1 && data.Purpose == Recovery && data.Algorithm == Algorithm &&
                customerId != Guid.Empty && data.CustomerId == customerId &&
                keyId != Guid.Empty && data.DatabaseKeyId == keyId && data.RequestId != Guid.Empty &&
                data.RecipientKeyId == Id(recovery) && recovery.KeySize >= 3072 && Id(signer) != Id(recovery));
        return Unwrap(data, recovery);
    }

    public static void VerifyRecovery(ProvisioningPayload archive, Guid customerId, Guid keyId, RSA signer, RSA recovery)
    {
        CryptographicOperations.ZeroMemory(Recover(archive, customerId, keyId, signer, recovery));
    }

    internal static void VerifyRequest(ActivationRequest request, RSA recipient)
    {
        var data = request.Data;
        Require(data.Version == (data.TrialEnvelope is null ? 1 : 2) &&
                data.RequestId != Guid.Empty &&
                !string.IsNullOrWhiteSpace(data.MachineId) && !string.IsNullOrWhiteSpace(data.AllowedUsername));
        var spki = Decode(data.PublicKey);
        recipient.ImportSubjectPublicKeyInfo(spki, out var read);
        Require(read == spki.Length);
        Verify(recipient, "Praxiom.Activation", data, request.Proof);
    }

    private static (LicenseContainer Container, ProvisioningPayload Archive) Package(ActivationRequest request,
        Guid customerId, string licensePrivatePem, RSA signer, RSA recovery, ProvisioningPayload? archive, Guid keyId)
    {
        var data = request.Data;
        Require(customerId != Guid.Empty && (archive is null || data.TrialEnvelope is null));
        using var recipient = RSA.Create();
        VerifyRequest(request, recipient);

        using var issuer = RSA.Create();
        issuer.ImportFromPem(licensePrivatePem);
        Require(signer.KeySize >= 3072 && recovery.KeySize >= 3072 &&
                new[] { Id(issuer), Id(signer), Id(recipient), Id(recovery) }.Distinct().Count() == 4);
        var license = new SignedLicense(1, customerId, keyId, LocalLicenseToken.CreateSignedLicense(
            new LicensePayload(LocalLicenseDefaults.ProductName, data.MachineId, data.AllowedUsername), licensePrivatePem));
        var key = archive is null ? InitialKey(data, recovery) :
            Recover(archive, customerId, keyId, signer, recovery);
        try
        {
            ProvisioningPayload Wrap(RSA target, string purpose)
            {
                var encrypted = target.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
                var envelope = new KeyEnvelope(1, purpose, customerId, keyId, data.RequestId,
                    Id(target), Digest(license), Algorithm, Convert.ToBase64String(encrypted));
                return new(envelope, Sign(signer, "Praxiom.Provisioning", envelope));
            }

            if (archive is null)
            {
                archive = Wrap(recovery, Recovery);
                var check = Recover(archive, customerId, keyId, signer, recovery);
                try { Require(CryptographicOperations.FixedTimeEquals(check, key)); }
                finally { CryptographicOperations.ZeroMemory(check); }
            }
            return (new LicenseContainer(1, license, Wrap(recipient, Delivery)), archive);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    // Trust anchors and the expected customer come from the caller, never from license.dat.
    // The caller owns and must clear the returned bytes. There is no installation side effect.
    public static byte[] Open(LicenseContainer container, Guid expectedCustomer, string machine, string user,
        string licensePublicPem, RSA trustedSigner, RSA recipient)
    {
        var license = container.License;
        var payload = container.Provisioning;
        var data = payload.Data;
        Require(container.ContainerVersion == 1 && license.Version == 1 && data.Version == 1 &&
                data.Purpose == Delivery && data.Algorithm == Algorithm &&
                data.CustomerId == expectedCustomer && expectedCustomer != Guid.Empty &&
                license.CustomerId == data.CustomerId && license.DatabaseKeyId == data.DatabaseKeyId &&
                data.DatabaseKeyId != Guid.Empty && data.RequestId != Guid.Empty);
        Verify(trustedSigner, "Praxiom.Provisioning", data, payload.Signature);
        using var issuer = RSA.Create();
        issuer.ImportFromPem(licensePublicPem);
        Require(recipient.KeySize >= 3072 && Id(trustedSigner) != Id(issuer) &&
                Id(trustedSigner) != Id(recipient) && Id(issuer) != Id(recipient) &&
                data.RecipientKeyId == Id(recipient) && data.LicenseDigest == Digest(license));
        Require(LocalLicenseValidator.ValidateToken(license.Token, LocalLicenseDefaults.ProductName,
            machine, user, licensePublicPem).IsValid);

        return Unwrap(data, recipient);
    }

    private static byte[] Unwrap(KeyEnvelope data, RSA recipient)
    {
        var key = recipient.Decrypt(Decode(data.Ciphertext), RSAEncryptionPadding.OaepSHA256);
        if (key.Length == 32) return key;
        CryptographicOperations.ZeroMemory(key);
        throw new CryptographicException("Invalid database key size.");
    }
}
