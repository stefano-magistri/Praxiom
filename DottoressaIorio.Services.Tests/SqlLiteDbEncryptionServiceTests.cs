using DottoressaIorio.Services.SqlLiteEncryption;
using Microsoft.Data.Sqlite;
using DottoressaIorio.Data;
using DottoressaIorio.Models;
using DottoressaIorio.Repositories;
using DottoressaIorio.Services.Patients;
using DottoressaIorio.Services.Backup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using SQLitePCL;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DottoressaIorio.Services.Tests;

/// <summary>
/// Tests database connections and key resolution using synthetic secrets.
/// </summary>
public class SqlLiteDbEncryptionServiceTests
{
    static SqlLiteDbEncryptionServiceTests()
    {
        raw.SetProvider(new SQLite3Provider_e_sqlcipher());
        Batteries_V2.Init();
    }

    /// <summary>
    /// When no encryption key is provided, the service should point to the unencrypted DB file.
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void GetConnectionString_NoEncryptionKey_UsesUnencryptedDatabase()
    {
        // Arrange
        var service = new SqlLiteDbEncryptionService(null);

        // Act
        var cnStr = service.GetConnectionString();

        // Assert
        var builder = new SqliteConnectionStringBuilder(cnStr);
        Assert.Equal("app_unencrypted.db", Path.GetFileName(builder.DataSource));
        Assert.True(string.IsNullOrEmpty(builder.Password));
    }

    /// <summary>
    /// When an encryption key is provided, the service should use the encrypted database file.
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void GetConnectionString_WithEncryptionKey_UsesEncryptedDatabase()
    {
        // Arrange
        var service = new SqlLiteDbEncryptionService("myKey");

        // Act
        var cnStr = service.GetConnectionString();

        // Assert
        var builder = new SqliteConnectionStringBuilder(cnStr);
        Assert.Equal("app.db", Path.GetFileName(builder.DataSource));
        Assert.True(string.IsNullOrEmpty(builder.Password));
    }

    /// <summary>
    /// CreateConnection should successfully open a SQLite connection without throwing.
    /// </summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void CreateConnection_NoEncryptionKey_DoesNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            using var service = new SqlLiteDbEncryptionService(null, root);
            using var conn = service.CreateConnection();
            Assert.NotNull(conn);
            Assert.Equal(System.Data.ConnectionState.Open, conn.State);
        }
        finally
        {
            DeleteDirectoryIfExists(root);
        }
    }

    /// <summary>
    /// CreateConnection should open a SQLCipher-enabled connection when a key is provided.
    /// </summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void CreateConnection_WithEncryptionKey_CreatesEncryptedDatabase()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            using var service = new SqlLiteDbEncryptionService("key123", tempDir);
            using (var conn = service.CreateConnection())
            {
                Assert.Equal(System.Data.ConnectionState.Open, conn.State);
                using var command = conn.CreateCommand();
                command.CommandText = "CREATE TABLE IF NOT EXISTS __test (id INTEGER PRIMARY KEY);";
                command.ExecuteNonQuery();
            }

            var appDbPath = Path.Combine(tempDir, "app.db");
            Assert.True(File.Exists(appDbPath));

            var header = ReadAsciiHeader(appDbPath);
            Assert.DoesNotContain("SQLite format 3", header);

            using (var keyedConnection = new SqliteConnection($"Data Source={appDbPath};Mode=ReadWrite;Pooling=false"))
            {
                keyedConnection.Open();
                using (var keyCommand = keyedConnection.CreateCommand())
                {
                    keyCommand.CommandText = "PRAGMA key = 'key123';";
                    keyCommand.ExecuteNonQuery();
                }

                using var command = keyedConnection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master;";
                _ = command.ExecuteScalar();
            }

            using var plainConnection = new SqliteConnection($"Data Source={appDbPath};Mode=ReadWrite;Pooling=false");
            var ex = Assert.Throws<SqliteException>(() =>
            {
                plainConnection.Open();
                using var command = plainConnection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master;";
                _ = command.ExecuteScalar();
            });
            Assert.Equal(26, ex.SqliteErrorCode);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_LocalStoragePresent_ReturnsStoredKey()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            Directory.CreateDirectory(Path.GetDirectoryName(keyFilePath)!);
            File.WriteAllText(keyFilePath, """{"EncryptionKey":"stored-key"}""");

            var resolver = new EncryptionKeyResolver(new ConfigurationBuilder().Build(), "Production", keyFilePath);

            var encryptionKey = resolver.Resolve();

            Assert.Equal("stored-key", encryptionKey);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_NonDevelopmentWithoutConfiguredOrLocalKey_ThrowsClearError()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            var resolver = new EncryptionKeyResolver(new ConfigurationBuilder().Build(), "Production", keyFilePath);

            var ex = Assert.Throws<InvalidOperationException>(() => resolver.Resolve());

            Assert.Contains(keyFilePath, ex.Message);
            Assert.Contains("Checked configuration key 'EncryptionKey'", ex.Message);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_DevelopmentWithoutLocalStorage_FallsBackToConfiguration()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EncryptionKey"] = "dev-config-key" })
                .Build();

            var resolver = new EncryptionKeyResolver(configuration, "Development", keyFilePath);

            var encryptionKey = resolver.Resolve();

            Assert.Equal("dev-config-key", encryptionKey);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_ProductionExplicitEmptyConfiguration_DisablesEncryption()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            Directory.CreateDirectory(Path.GetDirectoryName(keyFilePath)!);
            File.WriteAllText(keyFilePath, """{"EncryptionKey":"stored-key"}""");

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EncryptionKey"] = string.Empty })
                .Build();

            var resolver = new EncryptionKeyResolver(configuration, "Production", keyFilePath);

            var encryptionKey = resolver.Resolve();

            Assert.Equal(string.Empty, encryptionKey);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_DevelopmentExplicitEmptyConfiguration_OverridesLocalStorage()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            Directory.CreateDirectory(Path.GetDirectoryName(keyFilePath)!);
            File.WriteAllText(keyFilePath, """{"EncryptionKey":"stored-key"}""");

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EncryptionKey"] = string.Empty })
                .Build();

            var resolver = new EncryptionKeyResolver(configuration, "Development", keyFilePath);

            var encryptionKey = resolver.Resolve();

            Assert.Equal(string.Empty, encryptionKey);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ResolveKey_MovedKeySource_StillOpensExistingEncryptedDatabase()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var appRoot = Path.Combine(tempDir, "app-root");
            Directory.CreateDirectory(appRoot);

            using var originalService = new SqlLiteDbEncryptionService("moved-key", appRoot);
            using (var connection = originalService.CreateConnection())
            {
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE IF NOT EXISTS __moved_key_test (id INTEGER PRIMARY KEY);";
                command.ExecuteNonQuery();
            }

            var keyFilePath = Path.Combine(tempDir, "secrets", "encryption-key.json");
            Directory.CreateDirectory(Path.GetDirectoryName(keyFilePath)!);
            File.WriteAllText(keyFilePath, """{"EncryptionKey":"moved-key"}""");

            var resolver = new EncryptionKeyResolver(new ConfigurationBuilder().Build(), "Production", keyFilePath);
            using var reopenedService = new SqlLiteDbEncryptionService(resolver.Resolve(), appRoot);

            using var reopenedConnection = reopenedService.CreateConnection();
            using var verifyCommand = reopenedConnection.CreateCommand();
            verifyCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='__moved_key_test';";
            var result = Convert.ToInt32(verifyCommand.ExecuteScalar());

            Assert.Equal(1, result);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatientSearch_ShouldMatchUnicodeAcrossReopenedContextConnections(bool encrypted)
    {
        var root = CreateTempDirectory();
        try
        {
            using var provider = new ServiceCollection()
                .AddSqlLiteDbEncryption<ApplicationDbContext>(encrypted ? "synthetic-search-key" : "", root)
                .AddScoped<PatientRepository>()
                .BuildServiceProvider();
            var birth = new DateTime(1980, 1, 1);
            using (var setup = provider.CreateScope())
            {
                var db = setup.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                db.AddRange(
                    new Patient { FirstName = "NICOLÒ", LastName = "ABBÀ", DateOfBirth = birth },
                    new Patient { FirstName = "Nicolo", LastName = "Abba", DateOfBirth = birth });
                await db.SaveChangesAsync();
            }

            using (var search = provider.CreateScope())
            {
                var repository = search.ServiceProvider.GetRequiredService<PatientRepository>();
                var page = await repository.SearchPatientPageAsync("lò  bà", 0, 10);
                Assert.Equal(1, page.TotalCount);
                Assert.Equal("NICOLÒ", Assert.Single(page.Patients).FirstName);
                Assert.True(await repository.PatientExistsAsync(new Patient
                {
                    FirstName = "Nicolò", LastName = "Abbà", DateOfBirth = birth
                }));
            }

            using var export = provider.CreateScope();
            var patients = await export.ServiceProvider.GetRequiredService<PatientRepository>()
                .SearchPatientsWithTherapiesAsync("  abbà   nicolò  ");
            var csv = Encoding.UTF8.GetString(new PatientCsvExportService().GenerateCsv(patients));
            Assert.Contains("NICOLÒ;ABBÀ;01/01/1980;", csv);
            Assert.DoesNotContain("Nicolo;Abba;", csv);
        }
        finally
        {
            DeleteDirectoryIfExists(root);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void EncryptedContexts_ReuseReleasedHandlesAndKeepConcurrentScopesSeparate()
    {
        var root = CreateTempDirectory();
        try
        {
            using var provider = new ServiceCollection()
                .AddSqlLiteDbEncryption<ApplicationDbContext>("test;'key", root)
                .BuildServiceProvider();
            static SqliteConnection GetConnection(IServiceScope scope) =>
                (SqliteConnection)scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                    .Database.GetDbConnection();

            sqlite3? handle;
            using (var initial = provider.CreateScope())
            {
                var connection = GetConnection(initial);
                handle = connection.Handle;
                Assert.NotNull(handle);
                using var create = connection.CreateCommand();
                create.CommandText = "CREATE TABLE sample (id INTEGER PRIMARY KEY)";
                create.ExecuteNonQuery();
            }

            using var first = provider.CreateScope();
            var reused = GetConnection(first);
            Assert.Same(handle, reused.Handle);
            using var second = provider.CreateScope();
            var concurrent = GetConnection(second);
            Assert.NotSame(reused.Handle, concurrent.Handle);
            using (var transaction = reused.BeginTransaction())
            {
                using var insert = reused.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO sample VALUES (1)";
                insert.ExecuteNonQuery();
                transaction.Rollback();
            }
            using var write = concurrent.CreateCommand();
            write.CommandText = "INSERT INTO sample VALUES (1)";
            Assert.Equal(1, write.ExecuteNonQuery());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void EncryptedBackup_CanBeMovedAndRestoredAfterPoolShutdown()
    {
        var root = CreateTempDirectory();
        try
        {
            var backup = Path.Combine(root, "backup.db");
            var moved = Path.Combine(root, "restore.db");
            const string key = "test-backup";
            string database;
            using (var service = new SqlLiteDbEncryptionService(key, root))
            {
                database = service.GetDatabasePath();
                using var live = service.CreateContextConnection();
                using var command = live.CreateCommand();
                command.CommandText = "CREATE TABLE sample (id INTEGER); INSERT INTO sample VALUES (42)";
                command.ExecuteNonQuery();
                var factory = new SqliteBackupConnectionFactory(service);
                using (var source = factory.CreateSourceConnection())
                using (var destination = factory.CreateDestinationConnection(backup))
                    source.BackupDatabase(destination);

                File.Move(backup, moved);
                command.CommandText = "DELETE FROM sample";
                command.ExecuteNonQuery();
            }

            File.Move(moved, database, overwrite: true);
            Assert.False(ReadAsciiHeader(database).StartsWith("SQLite format", StringComparison.Ordinal));
            using var restarted = new SqlLiteDbEncryptionService(key, root);
            using var restored = restarted.CreateContextConnection();
            using var read = restored.CreateCommand();
            read.CommandText = "SELECT id FROM sample";
            Assert.Equal(42L, read.ExecuteScalar());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void IncorrectKey_DedicatedAndPooledConnectionsFailWithoutChangingDatabase()
    {
        var root = CreateTempDirectory();
        try
        {
            const string key = "synthetic-correct-key";
            using var original = new SqlLiteDbEncryptionService(key, root);
            using (var connection = original.CreateContextConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE sample (id INTEGER PRIMARY KEY); INSERT INTO sample VALUES (37);";
                command.ExecuteNonQuery();
            }

            // Leave the correct pool available to catch accidental cross-key handle reuse.
            var path = original.GetDatabasePath();
            var before = Snapshot(path);
            Assert.NotEmpty(before);
            using (var wrong = new SqlLiteDbEncryptionService("synthetic-incorrect-key", root))
            {
                var dedicated = Assert.Throws<SqliteException>(() => { using var c = wrong.CreateConnection(); });
                Assert.Equal(26, dedicated.SqliteErrorCode);
                var pooled = Assert.Throws<SqliteException>(() => { using var c = wrong.CreateContextConnection(); });
                Assert.Equal(26, pooled.SqliteErrorCode);
            }
            Assert.Equal(before, Snapshot(path));
            using var reopened = new SqlLiteDbEncryptionService(key, root);
            using var fresh = reopened.CreateConnection();
            using var read = fresh.CreateCommand();
            read.CommandText = "SELECT id FROM sample";
            Assert.Equal(37L, read.ExecuteScalar());

            static byte[] Snapshot(string path)
            {
                // SQLite retains a writable handle in the pool, even with no active transaction.
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bytes = new byte[checked((int)stream.Length)];
                stream.ReadExactly(bytes);
                return bytes;
            }
        }
        finally
        {
            DeleteDirectoryIfExists(root);
        }
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("{", "Failed to read the local encryption key file")]
    [InlineData("""{"EncryptionKey":"  "}""", "empty 'EncryptionKey'")]
    [InlineData("""{"Protection":"DPAPI-LocalMachine"}""", "does not contain a supported secret payload")]
    [InlineData("""{"Payload":"AQID"}""", "does not contain a supported secret payload")]
    [InlineData("""{"Protection":"unknown","Payload":"AQID"}""", "unsupported protection scheme")]
    public void ResolveKey_InvalidLocalSecret_RejectsFile(string json, string reason)
    {
        WithLocalSecret(json, resolver =>
        {
            var error = Assert.Throws<InvalidOperationException>(() => resolver.Resolve());
            Assert.Contains(resolver.GetLocalKeyFilePath(), error.Message);
            Assert.Contains(reason, error.Message);
        });
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("invalid-base64!")]
    [InlineData("AQID")]
    public void ResolveKey_InvalidDpapiPayload_RejectsFile(string payload)
    {
        WithLocalSecret(DpapiJson(payload), resolver =>
        {
            var error = Assert.Throws<InvalidOperationException>(() => resolver.Resolve());
            Assert.Contains(OperatingSystem.IsWindows()
                ? "Failed to read the DPAPI-wrapped encryption key payload"
                : "only supported on Windows", error.Message);
        });
    }

    [WindowsFact]
    [Trait("Category", "Integration")]
    [Trait("OS", "Windows")]
    public void ResolveKey_MachineProtectedSecret_RoundTripsUtf8AndRejectsBlankKey()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();

        const string key = "synthetic-chiave-è;'42";
        foreach (var value in new[] { key, "  " })
        {
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.LocalMachine);
            WithLocalSecret(DpapiJson(Convert.ToBase64String(bytes)), resolver =>
            {
                if (value == key)
                    Assert.Equal(key, resolver.Resolve());
                else
                    Assert.Contains("payload is empty", Assert.Throws<InvalidOperationException>(() => resolver.Resolve()).Message);
            });
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "DPAPI LocalMachine requires Windows.";
        }
    }

    private static string DpapiJson(string payload) =>
        JsonSerializer.Serialize(new { Format = "v1", Protection = "DPAPI-LocalMachine", Payload = payload });

    private static void WithLocalSecret(string json, Action<EncryptionKeyResolver> verify)
    {
        var root = CreateTempDirectory();
        try
        {
            var path = Path.Combine(root, "encryption-key.json");
            File.WriteAllText(path, json);
            verify(new EncryptionKeyResolver(new ConfigurationBuilder().Build(), "Production", path));
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            DeleteDirectoryIfExists(root);
        }
    }

    private static string ReadAsciiHeader(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[16];
        _ = stream.Read(buffer, 0, buffer.Length);
        return System.Text.Encoding.ASCII.GetString(buffer);
    }

    private static string CreateTempDirectory()
    {
        return Directory.CreateTempSubdirectory("Praxiom.Encryption-").FullName;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (!Directory.Exists(path))
            return;

        Directory.Delete(path, recursive: true);
    }
}
