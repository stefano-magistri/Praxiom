using DottoressaIorio.Services.Backup;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace DottoressaIorio.Services.Tests;

[Collection(nameof(ProcessEnvironmentCollection))]
public class OnlineBackupServiceIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public Task TriggerBackupAsync_CreatesConsistentBackupFromLiveDatabase() =>
        VerifyIsolatedBackupAsync(mirrorEnabled: true);

    [Fact]
    [Trait("Category", "Integration")]
    public Task TriggerBackupAsync_MirroringDisabled_ConfinesRetentionToTestDirectories() =>
        VerifyIsolatedBackupAsync(mirrorEnabled: false);

    private static async Task VerifyIsolatedBackupAsync(bool mirrorEnabled)
    {
        string[] driveVariables = ["OneDriveConsumer", "OneDriveCommercial", "OneDrive"];
        using var environment = new ProcessEnvironmentScope(driveVariables);
        var tempRoot = Directory.CreateTempSubdirectory("praxiom-backup-").FullName;

        try
        {
            var drive = Directory.CreateDirectory(Path.Combine(tempRoot, "drive")).FullName;
            var mirror = Directory.CreateDirectory(Path.Combine(drive, "mirror")).FullName;
            foreach (var name in driveVariables)
            {
                Environment.SetEnvironmentVariable(name, drive);
                Assert.Equal(drive, Environment.GetEnvironmentVariable(name));
            }

            var options = new OnlineBackupOptions
            {
                AppRootPath = tempRoot,
                // Retention discovers OneDrive even when copying is off. A fully qualified
                // second argument to Path.Combine overrides every profile fallback.
                OneDriveBackupRelativePath = mirror,
                EnableOneDriveMirror = mirrorEnabled,
                RetentionCount = 10,
                DebounceWindow = TimeSpan.FromMinutes(15)
            };

            Assert.True(Path.IsPathFullyQualified(options.OneDriveBackupRelativePath));
            Assert.Equal(mirror, Path.Combine(tempRoot, options.OneDriveBackupRelativePath));
            Assert.Equal(Path.Combine(tempRoot, "_db_backup"), options.BackupDirectoryPath);
            Assert.Equal(Path.Combine(tempRoot, "_runtime"), options.RuntimeDirectoryPath);
            Assert.Equal("app_backup_", options.BackupFilePrefix);
            Assert.Equal(Path.Combine(options.RuntimeDirectoryPath, "last-backup.txt"), options.LastBackupFilePath);
            Assert.Equal(Path.Combine(options.RuntimeDirectoryPath, "backup-consecutive-failures.txt"),
                options.ConsecutiveFailureFilePath);
            foreach (var path in new[] { tempRoot, drive, mirror, options.BackupDirectoryPath, options.RuntimeDirectoryPath })
            {
                var directory = Directory.CreateDirectory(path);
                Assert.False(directory.Attributes.HasFlag(FileAttributes.ReparsePoint), $"Unsafe directory: {path}");
            }

            if (!mirrorEnabled)
            {
                // Exercise both retention passes with a known oldest file. The mirror
                // receives no new copy, but the service still prunes existing files.
                var oldest = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                foreach (var directory in new[] { options.BackupDirectoryPath, mirror })
                {
                    for (var i = 0; i <= options.RetentionCount; i++)
                    {
                        var file = Path.Combine(directory, $"app_backup_fixture_{i}.db");
                        await File.WriteAllTextAsync(file, "retention fixture");
                        File.SetLastWriteTimeUtc(file, oldest.AddDays(i));
                    }
                }
            }

            var sourceDbPath = Path.Combine(tempRoot, "source.db");
            await SeedSourceDatabaseAsync(sourceDbPath);
            var stateStore = new FileOnlineBackupStateStore(options);
            var connectionFactory = new TestSqliteBackupConnectionFactory(sourceDbPath);
            var service = new OnlineBackupService(connectionFactory, stateStore, options, NullLogger<OnlineBackupService>.Instance);

            var result = await service.TriggerBackupAsync("integration-test");

            Assert.Equal(OnlineBackupOutcome.Succeeded, result.Outcome);
            Assert.NotNull(result.BackupPath);
            Assert.Equal(options.BackupDirectoryPath, Path.GetDirectoryName(result.BackupPath));
            Assert.True(File.Exists(result.BackupPath));
            var mirroredFile = Path.Combine(mirror, Path.GetFileName(result.BackupPath));
            if (mirrorEnabled)
            {
                Assert.Equal(await File.ReadAllBytesAsync(result.BackupPath), await File.ReadAllBytesAsync(mirroredFile));
            }
            else
            {
                Assert.False(File.Exists(mirroredFile));
                foreach (var directory in new[] { options.BackupDirectoryPath, mirror })
                {
                    Assert.False(File.Exists(Path.Combine(directory, "app_backup_fixture_0.db")));
                    Assert.True(File.Exists(Path.Combine(directory, $"app_backup_fixture_{options.RetentionCount}.db")));
                    Assert.Equal(options.RetentionCount, Directory.GetFiles(directory, "app_backup_*.db").Length);
                }
            }

            await using var backupConnection = new SqliteConnection($"Data Source={result.BackupPath};Pooling=False");
            await backupConnection.OpenAsync();
            await using var countCommand = backupConnection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM Patients;";
            var count = Convert.ToInt32(await countCommand.ExecuteScalarAsync());

            Assert.Equal(1, count);
            Assert.True(File.Exists(options.LastBackupFilePath));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static async Task SeedSourceDatabaseAsync(string sourceDbPath)
    {
        await using var connection = new SqliteConnection($"Data Source={sourceDbPath};Pooling=False");
        await connection.OpenAsync();

        await using var createCommand = connection.CreateCommand();
        createCommand.CommandText = "CREATE TABLE Patients (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);";
        await createCommand.ExecuteNonQueryAsync();

        await using var insertCommand = connection.CreateCommand();
        insertCommand.CommandText = "INSERT INTO Patients (Name) VALUES ('Alice');";
        await insertCommand.ExecuteNonQueryAsync();
    }

    private sealed class TestSqliteBackupConnectionFactory(string sourceDbPath) : ISqliteBackupConnectionFactory
    {
        public SqliteConnection CreateSourceConnection()
        {
            var connection = new SqliteConnection($"Data Source={sourceDbPath};Pooling=False");
            connection.Open();
            return connection;
        }

        public SqliteConnection CreateDestinationConnection(string destinationPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            var connection = new SqliteConnection($"Data Source={destinationPath};Pooling=False");
            connection.Open();
            return connection;
        }
    }
}
