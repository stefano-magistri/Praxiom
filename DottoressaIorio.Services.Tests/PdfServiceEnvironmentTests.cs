using System.Runtime.InteropServices;
using DottoressaIorio.Services.Pdf;

namespace DottoressaIorio.Services.Tests;

[Collection(nameof(ProcessEnvironmentCollection))]
[Trait("Category", "Integration")]
public class PdfServiceEnvironmentTests
{
    [Fact]
    public void GetDefaultPlaywrightBrowsersPath_WhenAzureAndHomeIsSet_ReturnsHomeScopedPath()
    {
        var originalAspNetCoreEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var originalDotNetEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var originalHome = Environment.GetEnvironmentVariable("HOME");

        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Azure");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("HOME", @"C:\home");

            var path = PlaywrightLauncher.GetDefaultPlaywrightBrowsersPath();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Assert.Equal(@"C:\home\ms-playwright", path);
            }
            else
            {
                Assert.Null(path);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", originalAspNetCoreEnvironment);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", originalDotNetEnvironment);
            Environment.SetEnvironmentVariable("HOME", originalHome);
        }
    }

    [Fact]
    public void GetDefaultPlaywrightBrowsersPath_WhenProduction_ReturnsProgramDataPath()
    {
        var originalAspNetCoreEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var originalDotNetEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var originalHome = Environment.GetEnvironmentVariable("HOME");

        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("HOME", null);

            var path = PlaywrightLauncher.GetDefaultPlaywrightBrowsersPath();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Assert.Equal(@"C:\ProgramData\Praxiom\ms-playwright", path);
            }
            else
            {
                Assert.Null(path);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", originalAspNetCoreEnvironment);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", originalDotNetEnvironment);
            Environment.SetEnvironmentVariable("HOME", originalHome);
        }
    }

    [Fact]
    public void GetDefaultPlaywrightBrowsersPath_WhenDevelopment_ReturnsNull()
    {
        var originalAspNetCoreEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var originalDotNetEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var originalHome = Environment.GetEnvironmentVariable("HOME");

        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("HOME", @"C:\home");

            var path = PlaywrightLauncher.GetDefaultPlaywrightBrowsersPath();

            Assert.Null(path);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", originalAspNetCoreEnvironment);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", originalDotNetEnvironment);
            Environment.SetEnvironmentVariable("HOME", originalHome);
        }
    }

    [Fact]
    public void GetPlaywrightInstallCommand_WhenPwshMissing_UsesWindowsPowerShell()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");

        try
        {
            Environment.SetEnvironmentVariable("PATH", @"C:\Windows\System32");

            var command = PlaywrightLauncher.GetPlaywrightInstallCommand(@"C:\app");

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Assert.Equal("powershell", command.FileName);
                Assert.Contains(@"-File ""C:\app\playwright.ps1"" install chromium", command.Arguments, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal("bash", command.FileName);
                Assert.Contains(@"""C:\app/playwright.sh"" install chromium", command.Arguments, StringComparison.Ordinal);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }
}
