using Praxiom.LicenseGenerator;
using Praxiom.Services.Licensing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

if (args is ["setup-request" or "setup-check" or "setup-stage", ..])
    return OperatingSystem.IsWindows() ? InstallerProvisioning.Run(args) : 1;

if (args is ["check-db", var database, var secretFile])
    return DatabaseCheck.Run(database, secretFile);

if (args.Length > 0 && args[0] is "activation-request" or "provision" or "reissue" or "verify-recovery" or "backup-recovery" or "verify-provisioning")
{
    var exitCode = ProvisioningCommands.Run(args);
    if (exitCode == 1) PrintUsage();
    return exitCode;
}

var command = LicenseToolCommand.Parse(args);
if (command is null)
{
    PrintUsage();
    return 1;
}

switch (command)
{
    case CreateLicenseCommand create:
        return RunCreate(create);
    case ValidateLicenseCommand validate:
        return RunValidate(validate);
    case WriteSecretCommand writeSecret:
        try { return RunWriteSecret(writeSecret); }
        catch
        {
            Console.Error.WriteLine("Unable to protect the database key.");
            return 11;
        }
    default:
        PrintUsage();
        return 1;
}

static int RunCreate(CreateLicenseCommand options)
{
    var privateKeyPem = File.ReadAllText(options.PrivateKeyPath);
    var payload = new LicensePayload(
        options.ProductName,
        options.MachineId,
        options.AllowedUsername);

    var token = LocalLicenseToken.CreateSignedLicense(payload, privateKeyPem);

    var outputDirectory = Path.GetDirectoryName(options.OutputPath);
    if (!string.IsNullOrWhiteSpace(outputDirectory))
    {
        Directory.CreateDirectory(outputDirectory);
    }

    File.WriteAllText(options.OutputPath, token);
    Console.WriteLine($"License file written to {options.OutputPath}");
    return 0;
}

static int RunValidate(ValidateLicenseCommand options)
{
    var machineId = options.MachineId ?? GetMachineGuid();
    var result = LocalLicenseValidator.ValidateFile(
        options.LicensePath,
        options.ProductName,
        machineId,
        options.AllowedUsername,
        LocalLicenseDefaults.PublicKeyPem);

    Console.WriteLine(result.Failure);
    return result.Failure switch
    {
        LicenseValidationFailure.None => 0,
        LicenseValidationFailure.MissingLicenseFile => 2,
        LicenseValidationFailure.WrongMachine => 3,
        LicenseValidationFailure.WrongUser => 4,
        LicenseValidationFailure.WrongProduct => 5,
        LicenseValidationFailure.InvalidSignature => 6,
        LicenseValidationFailure.MalformedLicenseFile => 6,
        LicenseValidationFailure.MissingMachineId => 7,
        LicenseValidationFailure.MissingAllowedUsername => 8,
        _ => 9
    };
}

static int RunWriteSecret(WriteSecretCommand options)
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("DPAPI local-machine protection is supported only on Windows.");
        return 10;
    }

    var outputDirectory = Path.GetDirectoryName(options.SecretPath);
    if (!string.IsNullOrWhiteSpace(outputDirectory))
    {
        Directory.CreateDirectory(outputDirectory);
    }

    var rawBytes = Convert.FromBase64String(Environment.GetEnvironmentVariable("PRAXIOM_SETUP_KEY") ?? "");
    if (string.IsNullOrWhiteSpace(Encoding.UTF8.GetString(rawBytes))) return 12;
    var protectedBytes = ProtectedData.Protect(rawBytes, null, DataProtectionScope.LocalMachine);
    var payload = new ProtectedSecretPayload("v1", "DPAPI-LocalMachine", Convert.ToBase64String(protectedBytes));

    File.WriteAllText(options.SecretPath, JsonSerializer.Serialize(payload));
    Console.WriteLine($"Secret file written to {options.SecretPath}");
    return 0;
}

static void PrintUsage()
{
    Console.WriteLine("""
                      Usage:
                        activation-request --allowed-username "<MACHINE\user>" --output "<request.json>"
                        provision --request "<request.json>" --request-sha256 "<verified fingerprint>"
                          --customer-id "<UUID>" --private-key "<licence signing PEM>"
                          --provisioning-key "<separate signing PEM>" --recovery-public-key "<vendor public PEM>"
                          --recovery-private-key "<recovery PEM>" --archive-directory "<register>"
                          --backup-directory "<second register>" --output "<license.dat>"
                        reissue --request "<request.json>" --request-sha256 "<verified fingerprint>"
                          --customer-id "<UUID>" --key-id "<UUID>" --private-key "<licence signing PEM>"
                          --provisioning-key "<signing PEM>" --recovery-private-key "<recovery PEM>"
                          --archive-directory "<register>" --output "<license.dat>"
                        verify-recovery --archive-directory "<register>" --provisioning-public-key "<signer public PEM>"
                          --recovery-private-key "<recovery PEM>"
                        backup-recovery --archive-directory "<register>" --provisioning-public-key "<signer public PEM>"
                          --recovery-private-key "<recovery PEM>" --customer-id "<UUID>" --key-id "<UUID>"
                          --backup-directory "<second register>"
                        verify-provisioning --license-file "<license.dat>" --customer-id "<UUID>"
                          --allowed-username "<MACHINE\user>" --provisioning-public-key "<trusted public PEM>"

                        dotnet run --project Praxiom.LicenseGenerator -- create ^
                          --machine-id "<MachineGuid>" ^
                          --allowed-username "<MACHINE\\username>" ^
                          --private-key "<path-to-private-key.pem>" ^
                          --output "<path-to-license.dat>" ^
                          [--product-name "Praxiom"]

                        dotnet run --project Praxiom.LicenseGenerator -- validate ^
                          --license-file "<path-to-license.dat>" ^
                          --allowed-username "<MACHINE\\username>" ^
                          [--machine-id "<MachineGuid>"] ^
                          [--product-name "Praxiom"]

                        dotnet run --project Praxiom.LicenseGenerator -- write-secret ^
                          --secret-file "<path-to-secret.json>"
                      """);
}

static string GetMachineGuid()
{
    if (!OperatingSystem.IsWindows())
    {
        return string.Empty;
    }

    using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", writable: false);
    return key?.GetValue("MachineGuid")?.ToString() ?? string.Empty;
}

internal abstract record LicenseToolCommand
{
    public static LicenseToolCommand? Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        return args[0] switch
        {
            "create" => CreateLicenseCommand.Parse(args[1..]),
            "validate" => ValidateLicenseCommand.Parse(args[1..]),
            "write-secret" => WriteSecretCommand.Parse(args[1..]),
            _ => CreateLicenseCommand.Parse(args)
        };
    }
}

internal sealed record ProtectedSecretPayload(string Format, string Protection, string Payload);

internal sealed record CreateLicenseCommand(
    string MachineId,
    string AllowedUsername,
    string PrivateKeyPath,
    string OutputPath,
    string ProductName) : LicenseToolCommand
{
    public new static CreateLicenseCommand? Parse(string[] args)
    {
        string? machineId = null;
        string? allowedUsername = null;
        string? privateKeyPath = null;
        string? outputPath = null;
        var productName = LocalLicenseDefaults.ProductName;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--machine-id":
                    machineId = ReadValue(args, ref i);
                    break;
                case "--allowed-username":
                    allowedUsername = ReadValue(args, ref i);
                    break;
                case "--private-key":
                    privateKeyPath = ReadValue(args, ref i);
                    break;
                case "--output":
                    outputPath = ReadValue(args, ref i);
                    break;
                case "--product-name":
                    productName = ReadValue(args, ref i);
                    break;
                default:
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(machineId) ||
            string.IsNullOrWhiteSpace(allowedUsername) ||
            string.IsNullOrWhiteSpace(privateKeyPath) ||
            string.IsNullOrWhiteSpace(outputPath) ||
            string.IsNullOrWhiteSpace(productName))
        {
            return null;
        }

        return new CreateLicenseCommand(machineId, allowedUsername, privateKeyPath, outputPath, productName);
    }

    private static string? ReadValue(string[] args, ref int index)
    {
        index++;
        return index < args.Length ? args[index] : null;
    }
}

internal sealed record ValidateLicenseCommand(
    string LicensePath,
    string AllowedUsername,
    string ProductName,
    string? MachineId) : LicenseToolCommand
{
    public new static ValidateLicenseCommand? Parse(string[] args)
    {
        string? licensePath = null;
        string? allowedUsername = null;
        string? machineId = null;
        var productName = LocalLicenseDefaults.ProductName;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--license-file":
                    licensePath = ReadValue(args, ref i);
                    break;
                case "--allowed-username":
                    allowedUsername = ReadValue(args, ref i);
                    break;
                case "--machine-id":
                    machineId = ReadValue(args, ref i);
                    break;
                case "--product-name":
                    productName = ReadValue(args, ref i);
                    break;
                default:
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(licensePath) ||
            string.IsNullOrWhiteSpace(allowedUsername) ||
            string.IsNullOrWhiteSpace(productName))
        {
            return null;
        }

        return new ValidateLicenseCommand(licensePath, allowedUsername, productName, machineId);
    }

    private static string? ReadValue(string[] args, ref int index)
    {
        index++;
        return index < args.Length ? args[index] : null;
    }
}

internal sealed record WriteSecretCommand(string SecretPath) : LicenseToolCommand
{
    public new static WriteSecretCommand? Parse(string[] args) =>
        args is ["--secret-file", var path] && !string.IsNullOrWhiteSpace(path)
            ? new WriteSecretCommand(path) : null;
}
