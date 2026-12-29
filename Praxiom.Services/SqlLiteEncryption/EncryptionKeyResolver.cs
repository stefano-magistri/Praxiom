using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace Praxiom.Services.SqlLiteEncryption;

/// <summary>
/// Resolves the SQLite encryption key from either Development configuration or the installed local secret store.
/// </summary>
public sealed class EncryptionKeyResolver(IConfiguration configuration, string environmentName, string? localKeyFilePath = null)
{
    private const string DevelopmentEnvironmentName = "Development";
    private const string ConfigKeyName = "EncryptionKey";
    private const string DpapiProtectionName = "DPAPI-LocalMachine";

    /// <summary>
    /// Gets the default installed key-store path used outside local development.
    /// </summary>
    public static string DefaultLocalKeyFilePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Praxiom",
            "secrets",
            "encryption-key.json");

    /// <summary>
    /// Resolves the encryption key using the same environment rules as application startup.
    /// </summary>
    public string Resolve(bool installed = false)
    {
        if (installed)
        {
            var path = GetLocalKeyFilePath();
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (!doc.RootElement.TryGetProperty(ConfigKeyName, out _) &&
                TryReadDpapiWrappedKey(doc.RootElement, out var stored, out _))
                return stored;
            throw new InvalidOperationException("Installed database requires its protected encryption key.");
        }

        var configuredKey = configuration[ConfigKeyName];
        if (configuredKey is not null)
            return configuredKey;

        var localKeyFilePath = GetLocalKeyFilePath();
        if (TryReadLocalKey(localKeyFilePath, out var encryptionKey, out var localStoreFailure))
            return encryptionKey;

        // Configuration may now provide the key in any environment. Development still falls back to local settings for local work.
        if (IsDevelopmentEnvironment())
            throw new InvalidOperationException(
                $"Encryption key was not found. Checked Development configuration key '{ConfigKeyName}' and local store '{localKeyFilePath}'. {localStoreFailure}");

        throw new InvalidOperationException(
            $"Encryption key was not found. Checked configuration key '{ConfigKeyName}' and local store '{localKeyFilePath}'. {localStoreFailure}");
    }

    /// <summary>
    /// Gets the effective path of the installed encryption-key file.
    /// </summary>
    public string GetLocalKeyFilePath()
    {
        return string.IsNullOrWhiteSpace(localKeyFilePath) ? DefaultLocalKeyFilePath : localKeyFilePath;
    }

    private bool IsDevelopmentEnvironment()
    {
        return string.Equals(environmentName, DevelopmentEnvironmentName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryReadLocalKey(string keyFilePath, out string encryptionKey, out string failureReason)
    {
        encryptionKey = string.Empty;

        if (!File.Exists(keyFilePath))
        {
            failureReason = "The local encryption key file does not exist.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(keyFilePath));
            if (!document.RootElement.TryGetProperty(ConfigKeyName, out var encryptionKeyElement))
                return TryReadDpapiWrappedKey(document.RootElement, out encryptionKey, out failureReason);

            encryptionKey = encryptionKeyElement.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(encryptionKey))
            {
                failureReason = "The local encryption key file contains an empty 'EncryptionKey' value.";
                return false;
            }

            failureReason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            failureReason = $"Failed to read the local encryption key file: {ex.Message}";
            return false;
        }
    }

    private static bool TryReadDpapiWrappedKey(JsonElement rootElement, out string encryptionKey, out string failureReason)
    {
        encryptionKey = string.Empty;

        // Installed secrets may be stored as a DPAPI LocalMachine payload rather than plain JSON.
        if (!rootElement.TryGetProperty("Protection", out var protectionElement) ||
            !rootElement.TryGetProperty("Payload", out var payloadElement))
        {
            failureReason = "The local encryption key file does not contain a supported secret payload.";
            return false;
        }

        if (!string.Equals(protectionElement.GetString(), DpapiProtectionName, StringComparison.Ordinal))
        {
            failureReason = "The local encryption key file uses an unsupported protection scheme.";
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            failureReason = "DPAPI-protected encryption keys are only supported on Windows.";
            return false;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(payloadElement.GetString() ?? string.Empty);
            var unprotectedBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.LocalMachine);
            try { encryptionKey = System.Text.Encoding.UTF8.GetString(unprotectedBytes); }
            finally { CryptographicOperations.ZeroMemory(unprotectedBytes); }

            if (string.IsNullOrWhiteSpace(encryptionKey))
            {
                failureReason = "The DPAPI-wrapped encryption key payload is empty.";
                return false;
            }

            failureReason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            failureReason = $"Failed to read the DPAPI-wrapped encryption key payload: {ex.Message}";
            return false;
        }
    }
}
