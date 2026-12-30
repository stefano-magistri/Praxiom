using Praxiom.Services.Backup;
using Praxiom.Services.SqlLiteEncryption;
using Praxiom.Data;
using Microsoft.EntityFrameworkCore;
using Moq;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Praxiom.Services.Tests;

[Collection(nameof(ProcessEnvironmentCollection))]
[Trait("Category", "Integration")]
public class OnlineBackupServiceIntegrationTests
{
    [Fact]
    public Task TriggerBackupAsync_CreatesConsistentBackupFromLiveDatabase() =>
        VerifyIsolatedBackupAsync(mirrorEnabled: true);

    [Fact]
    public Task TriggerBackupAsync_MirroringDisabled_ConfinesRetentionToTestDirectories() =>
        VerifyIsolatedBackupAsync(mirrorEnabled: false);

    private static async Task InSandboxAsync(bool mirrorEnabled, Func<OnlineBackupOptions, Task> test, int retention = 10, TimeSpan? debounce = null)
    {
        string[] driveVariables = ["OneDriveConsumer", "OneDriveCommercial", "OneDrive"];
        using var environment = new ProcessEnvironmentScope(driveVariables);
        var tempRoot = Directory.CreateTempSubdirectory("praxiom-backup-").FullName;

        try
        {
            // Discovery also searches siblings of the current profile, so isolate the parent too.
            var profiles = Directory.CreateDirectory(Path.Combine(tempRoot, "profiles")).FullName;
            var profile = Directory.CreateDirectory(Path.Combine(profiles, "user")).FullName;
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
                GetUserProfilePath = () => profile,
                // Retention discovers OneDrive even when copying is off. A fully qualified
                // second argument to Path.Combine overrides every profile fallback.
                OneDriveBackupRelativePath = mirror,
                EnableOneDriveMirror = mirrorEnabled,
                RetentionCount = retention,
                DebounceWindow = debounce ?? TimeSpan.FromMinutes(15)
            };

            Assert.True(Path.IsPathFullyQualified(options.OneDriveBackupRelativePath));
            Assert.Equal(mirror, Path.Combine(tempRoot, options.OneDriveBackupRelativePath));
            Assert.Equal(Path.Combine(tempRoot, "_db_backup"), options.BackupDirectoryPath);
            Assert.Equal(Path.Combine(tempRoot, "_runtime"), options.RuntimeDirectoryPath);
            Assert.Equal("app_backup_", options.BackupFilePrefix);
            Assert.Equal(Path.Combine(options.RuntimeDirectoryPath, "last-backup.txt"), options.LastBackupFilePath);
            Assert.Equal(Path.Combine(options.RuntimeDirectoryPath, "backup-consecutive-failures.txt"),
                options.ConsecutiveFailureFilePath);
            Assert.Equal(profile, options.GetUserProfilePath());
            foreach (var path in new[] { tempRoot, profiles, profile, drive, mirror, options.BackupDirectoryPath, options.RuntimeDirectoryPath })
            {
                var directory = Directory.CreateDirectory(path);
                Assert.False(directory.Attributes.HasFlag(FileAttributes.ReparsePoint), $"Unsafe directory: {path}");
            }

            Assert.Null(options.PreferredWindowsUsername);
            Assert.Same(typeof(IOnlineBackupService).Assembly, typeof(OnlineBackupService).Assembly);
            Assert.NotSame(typeof(OnlineBackupServiceIntegrationTests).Assembly, typeof(OnlineBackupService).Assembly);
            await test(options);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
            Assert.False(Directory.Exists(tempRoot));
        }
    }

    private static Task VerifyIsolatedBackupAsync(bool mirrorEnabled) =>
        InSandboxAsync(mirrorEnabled, async options =>
        {
            var tempRoot = options.AppRootPath;
            var mirror = options.OneDriveBackupRelativePath;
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
            var connectionFactory = new TestSqliteBackupConnectionFactory(sourceDbPath);
            var service = CreateService(options, connectionFactory);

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
        });

    [Fact]
    public Task SameSecond_PreservesEachLocalSnapshotAndIndependentMirrorHistory() =>
        InSandboxAsync(true, async options =>
        {
            var source = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(source);
            var clock = new Mock<TimeProvider>();
            clock.Setup(c => c.GetUtcNow()).Returns(new DateTimeOffset(2026, 12, 30, 15, 22, 22, TimeSpan.Zero));
            var service = new OnlineBackupService(new TestSqliteBackupConnectionFactory(source),
                new FileOnlineBackupStateStore(options), options, NullLogger<OnlineBackupService>.Instance)
                { Clock = clock.Object };

            var mirror = options.OneDriveBackupRelativePath;
            var first = await service.TriggerBackupAsync("first");
            Assert.Equal(OnlineBackupOutcome.Succeeded, first.Outcome);
            Assert.NotNull(first.BackupPath);
            Assert.Equal("app_backup_20261230152222.db", Path.GetFileName(first.BackupPath));
            var original = File.ReadAllBytes(first.BackupPath);
            var occupied = Path.Combine(mirror, "app_backup_20261230152222_1.db");
            File.WriteAllText(occupied, "independent history");

            using (var db = new TestSqliteBackupConnectionFactory(source).CreateSourceConnection())
            using (var command = db.CreateCommand())
            {
                command.CommandText = "INSERT INTO Patients (Name) VALUES ('Bob')";
                command.ExecuteNonQuery();
            }

            var second = await service.TriggerBackupAsync("second");
            Assert.Equal(OnlineBackupOutcome.Succeeded, second.Outcome);
            Assert.NotNull(second.BackupPath);
            Assert.NotEqual(first.BackupPath, second.BackupPath);
            Assert.Equal(original, File.ReadAllBytes(first.BackupPath));
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(mirror, Path.GetFileName(first.BackupPath))));
            Assert.Equal("independent history", File.ReadAllText(occupied));
            var newest = File.ReadAllBytes(second.BackupPath);
            Assert.NotEqual(original, newest);
            Assert.Equal(newest, File.ReadAllBytes(Path.Combine(mirror, "app_backup_20261230152222_1_1.db")));
            Assert.Equal(2, Directory.GetFiles(options.BackupDirectoryPath).Length);
            Assert.Equal(3, Directory.GetFiles(mirror).Length);
        }, debounce: TimeSpan.Zero);

    private static OnlineBackupService CreateService(OnlineBackupOptions options,
        ISqliteBackupConnectionFactory factory, IOnlineBackupStateStore? store = null) =>
        new(factory, store ?? new FileOnlineBackupStateStore(options), options, NullLogger<OnlineBackupService>.Instance);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(5, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 5)]
    public Task Retention_AfterCopy_KeepsNewestFilesWithinEachLimit(int localCount, int mirrorCount) =>
        InSandboxAsync(true, async options =>
        {
            var source = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(source);
            var local = options.BackupDirectoryPath;
            var mirror = options.OneDriveBackupRelativePath;
            var localFiles = SeedHistory(local, localCount, "local");
            var mirrorFiles = SeedHistory(mirror, mirrorCount, "mirror");
            var service = CreateService(options, new TestSqliteBackupConnectionFactory(source));
            var result = await service.TriggerBackupAsync("retention");
            Assert.Equal(OnlineBackupOutcome.Succeeded, result.Outcome);
            Assert.NotNull(result.BackupPath);
            var name = Path.GetFileName(result.BackupPath);
            Assert.Equal(File.ReadAllBytes(result.BackupPath), File.ReadAllBytes(Path.Combine(mirror, name)));
            VerifyFiles(local, localFiles);
            VerifyFiles(mirror, mirrorFiles);

            void VerifyFiles(string directory, string[] history)
            {
                Assert.Equal("unrelated", File.ReadAllText(Path.Combine(directory, "other.db")));
                Assert.Equal("unrelated", File.ReadAllText(Path.Combine(directory, "app_backup_notes.txt")));
                var actual = Directory.GetFiles(directory, "app_backup_*.db");
                Assert.Equal(Math.Min(history.Length + 1, options.RetentionCount), actual.Length);
                var expected = history.TakeLast(options.RetentionCount - 1).Append(Path.Combine(directory, name));
                Assert.Equal(expected.Order(), actual.Order());
            }
        }, retention: 3);

    private static string[] SeedHistory(string directory, int count, string label)
    {
        File.WriteAllText(Path.Combine(directory, "other.db"), "unrelated");
        File.WriteAllText(Path.Combine(directory, "app_backup_notes.txt"), "unrelated");
        var history = new string[count];
        for (var i = 0; i < count; i++)
        {
            // Put names in the opposite order to timestamps.
            var path = Path.Combine(directory, $"app_backup_{label}_{count - i}.db");
            File.WriteAllText(path, label);
            File.SetLastWriteTimeUtc(path, new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i));
            history[i] = path;
        }
        return history;
    }

    [Fact]
    public Task MirrorUnavailable_LocalBackupAndSuccessStateSurvive() =>
        InSandboxAsync(true, async options =>
        {
            var source = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(source);
            // A file where a directory is required fails deterministically even for administrators.
            var mirror = options.OneDriveBackupRelativePath;
            Directory.Delete(mirror);
            File.WriteAllText(mirror, "blocked");
            var result = await CreateService(options, new TestSqliteBackupConnectionFactory(source))
                .TriggerBackupAsync("mirror unavailable");
            Assert.Equal(OnlineBackupOutcome.Succeeded, result.Outcome);
            Assert.NotNull(result.BackupPath);
            Assert.Equal("blocked", File.ReadAllText(mirror));
            Assert.NotNull((await new FileOnlineBackupStateStore(options).ReadAsync()).LastSuccessfulBackupUtc);
            AssertPatient(result.BackupPath);
        });

    [Fact]
    public Task LocalDestinationFailure_PersistsFailuresRecommendsFallbackAndRecovers() =>
        InSandboxAsync(false, async options =>
        {
            var source = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(source);
            var original = File.ReadAllBytes(source);
            var factory = new TestSqliteBackupConnectionFactory(source);
            var lastSuccess = DateTimeOffset.UtcNow.AddHours(-1);
            await new FileOnlineBackupStateStore(options).WriteSuccessAsync(lastSuccess);
            Directory.Delete(options.BackupDirectoryPath);
            File.WriteAllText(options.BackupDirectoryPath, "blocked");
            for (var i = 1; i <= options.FallbackConsecutiveFailuresThreshold; i++)
            {
                var failure = await CreateService(options, factory).TriggerBackupAsync("blocked destination");
                Assert.Equal(OnlineBackupOutcome.Failed, failure.Outcome);
                Assert.Null(failure.BackupPath);
                Assert.Equal(i == options.FallbackConsecutiveFailuresThreshold, failure.ColdCopyFallbackRecommended);
                var state = await new FileOnlineBackupStateStore(options).ReadAsync();
                Assert.Equal(i, state.ConsecutiveFailures);
                Assert.Equal(lastSuccess, state.LastSuccessfulBackupUtc);
                Assert.Equal(original, File.ReadAllBytes(source));
            }
            AssertPatient(source);
            Assert.Equal("blocked", File.ReadAllText(options.BackupDirectoryPath));
            File.Delete(options.BackupDirectoryPath);
            var recovery = await CreateService(options, factory).TriggerBackupAsync("recovery");
            Assert.Equal(OnlineBackupOutcome.Succeeded, recovery.Outcome);
            Assert.False(recovery.ColdCopyFallbackRecommended);
            Assert.NotNull(recovery.BackupPath);
            AssertPatient(recovery.BackupPath);
            var recovered = await new FileOnlineBackupStateStore(options).ReadAsync();
            Assert.True(recovered.LastSuccessfulBackupUtc > lastSuccess);
            Assert.Equal(0, recovered.ConsecutiveFailures);
            Assert.Equal("0", File.ReadAllText(options.ConsecutiveFailureFilePath));
        });

    [Fact]
    public Task DestinationOpenFails_ReleasesSourceAndPreservesPreviousBackup() =>
        InSandboxAsync(true, async options =>
        {
            var path = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(path);
            var original = File.ReadAllBytes(path);
            var previous = Path.Combine(options.BackupDirectoryPath, "app_backup_previous.db");
            File.Copy(path, previous);
            var factory = new Mock<ISqliteBackupConnectionFactory>(MockBehavior.Strict);
            using var source = new TestSqliteBackupConnectionFactory(path).CreateSourceConnection();
            factory.Setup(f => f.CreateSourceConnection()).Returns(source);
            factory.Setup(f => f.CreateDestinationConnection(It.IsAny<string>()))
                .Throws(new IOException("Synthetic destination failure"));

            var result = await CreateService(options, factory.Object).TriggerBackupAsync("open failure");
            Assert.Equal(OnlineBackupOutcome.Failed, result.Outcome);
            Assert.Contains("Synthetic destination failure", result.Reason);
            Assert.Equal(System.Data.ConnectionState.Closed, source.State);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(original, File.ReadAllBytes(previous));
            Assert.Empty(Directory.GetFiles(options.OneDriveBackupRelativePath));
            Assert.False(File.Exists(options.LastBackupFilePath));
        }, retention: 1);

    private static void AssertPatient(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT Name FROM Patients WHERE Id = 1";
        Assert.Equal("Alice", query.ExecuteScalar());
    }

    [Fact]
    public Task ConcurrentRequests_SecondWaitsThenDebouncesAgainstPersistedSuccess() =>
        InSandboxAsync(false, async options =>
        {
            var source = Path.Combine(options.AppRootPath, "source.db");
            await SeedSourceDatabaseAsync(source);
            var store = new FileOnlineBackupStateStore(options);
            var firstRead = new TaskCompletionSource<OnlineBackupState>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new Mock<IOnlineBackupStateStore>(MockBehavior.Strict);
            gate.SetupSequence(s => s.ReadAsync(It.IsAny<CancellationToken>()))
                .Returns(firstRead.Task).Returns(() => store.ReadAsync());
            gate.Setup(s => s.WriteSuccessAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
                .Returns((DateTimeOffset time, CancellationToken token) => store.WriteSuccessAsync(time, token));
            var service = CreateService(options, new TestSqliteBackupConnectionFactory(source), gate.Object);
            var first = service.TriggerBackupAsync("first");
            var second = service.TriggerBackupAsync("second");
            var waiting = !second.IsCompleted;
            var readsBeforeRelease = gate.Invocations.Count;
            firstRead.SetResult(await store.ReadAsync());
            var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(waiting);
            Assert.Equal(1, readsBeforeRelease);
            Assert.Equal(OnlineBackupOutcome.Succeeded, results[0].Outcome);
            Assert.Equal(OnlineBackupOutcome.Skipped, results[1].Outcome);
            Assert.Contains("debounced", results[1].Reason);
            Assert.Null(results[1].BackupPath);
            gate.Verify(s => s.WriteSuccessAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(results[0].BackupPath, Assert.Single(Directory.GetFiles(options.BackupDirectoryPath)));
        });

    [Fact]
    public Task EncryptedOnlineBackup_RestoresCommittedRelationshipsDuringActiveWrite() =>
        InSandboxAsync(true, async options =>
        {
            const string key = "synthetic-recovery-key";
            using var encryption = new SqlLiteDbEncryptionService(key, options.AppRootPath);
            var service = CreateService(options, new SqliteBackupConnectionFactory(encryption));
            using var writer = encryption.CreateConnection();
            using var database = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(writer).Options);
            database.Database.Migrate();
            using var journal = writer.CreateCommand();
            journal.CommandText = "PRAGMA journal_mode=WAL";
            Assert.Equal("wal", journal.ExecuteScalar());
            database.Database.ExecuteSqlRaw("""
                INSERT INTO Patients (PatientId, FirstName, LastName, DateOfBirth, CreatedDate, Deleted)
                VALUES (17, 'Synthetic', 'Patient', '1980-01-01', '2025-01-01', 0);
                INSERT INTO Therapies (TherapyId, PatientId, Description, CreatedDate, Deleted)
                VALUES (32, 17, 'Committed', '2025-01-02', 0);
                """);

            OnlineBackupResult result;
            using (var transaction = database.Database.BeginTransaction())
            {
                database.Database.ExecuteSqlRaw("""
                    UPDATE Patients SET FirstName = 'Later' WHERE PatientId = 17;
                    INSERT INTO Therapies (TherapyId, PatientId, Description, CreatedDate, Deleted)
                    VALUES (33, 17, 'Later therapy', '2025-01-03', 0);
                    """);
                // The writer has uncommitted changes throughout the online copy.
                result = await service.TriggerBackupAsync("live encrypted database");
                transaction.Commit();
            }
            Assert.Equal(OnlineBackupOutcome.Succeeded, result.Outcome);
            Assert.NotNull(result.BackupPath);
            Assert.Equal("Later", database.Patients.Single().FirstName);
            Assert.Equal(2, database.Therapies.Count());

            var mirror = Path.Combine(options.OneDriveBackupRelativePath, Path.GetFileName(result.BackupPath));
            Assert.Equal(File.ReadAllBytes(result.BackupPath), File.ReadAllBytes(mirror));
            var restoreRoot = Directory.CreateDirectory(Path.Combine(options.AppRootPath, "restore")).FullName;
            using var restored = new SqlLiteDbEncryptionService(key, restoreRoot);
            File.Copy(mirror, restored.GetDatabasePath());
            using var plain = new SqlLiteDbEncryptionService(null, restoreRoot);
            var error = Assert.Throws<SqliteException>(() =>
            {
                using var unkeyed = plain.CreateConnectionForPath(restored.GetDatabasePath());
            });
            Assert.Equal(26, error.SqliteErrorCode);
            using var connection = restored.CreateConnection();
            using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", check.ExecuteScalar());
            check.CommandText = "PRAGMA foreign_key_check";
            Assert.Null(check.ExecuteScalar());
            using var reopened = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection).Options);
            Assert.Empty(reopened.Database.GetPendingMigrations());
            var patient = Assert.Single(reopened.Patients.Include(p => p.Therapies));
            Assert.Equal(17, patient.PatientId);
            Assert.Equal("Synthetic", patient.FirstName);
            Assert.Equal("Patient", patient.LastName);
            var therapy = Assert.Single(patient.Therapies);
            Assert.Equal(32, therapy.TherapyId);
            Assert.Equal(17, therapy.PatientId);
            Assert.Equal("Committed", therapy.Description);
        });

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
