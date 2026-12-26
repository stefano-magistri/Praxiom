using DottoressaIorio.Services.Backup;
using Microsoft.Extensions.DependencyInjection;

namespace DottoressaIorio.Services.Tests;

[Trait("Category", "Unit")]
public class OnlineBackupOptionsTests
{
    [Fact]
    public void DefaultRegistration_UsesSystemUserProfileForDiscovery()
    {
        using var provider = new ServiceCollection().AddOnlineSqliteBackup().BuildServiceProvider();
        var options = provider.GetRequiredService<OnlineBackupOptions>();

        // Compare the profile path only. Do not probe any actual OneDrive directory.
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), options.GetUserProfilePath());
        Assert.Equal(Path.Combine("Praxiom", "_db_backup"), options.OneDriveBackupRelativePath);
    }

    [Fact]
    public void DefaultRetentionCount_IsThirty()
    {
        var options = new OnlineBackupOptions();

        Assert.Equal(30, options.RetentionCount);
    }
}
