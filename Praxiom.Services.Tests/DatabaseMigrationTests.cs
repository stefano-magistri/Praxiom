using Praxiom.LicenseGenerator;
using Praxiom.Data;
using Praxiom.Services.SqlLiteEncryption;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Praxiom.Services.Tests;

[Trait("Category", "Integration")]
public sealed class DatabaseMigrationTests : IDisposable
{
    private const string Initial = "20240109081735_InitialCreation";
    private const string BeforeUniqueTitles = "20240513094925_PatientNotes";
    private const string BeforeTrial = "20260308165125_AddClinicSettings";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("Praxiom.Migrations-");

    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void MigrationPickerRejectsInstalledFilesAndUsedOrMissingDestinations()
    {
        var source = Path.Combine(root.FullName, "legacy.db");
        File.WriteAllText(source, "synthetic");
        var installed = root.CreateSubdirectory("installed").FullName;
        var active = Path.Combine(installed, "app.db");
        File.WriteAllText(active, "installed");
        var output = Path.Combine(root.FullName, "unused");
        HistoricalMigration.ValidatePaths(source, output, installed);
        Assert.False(Directory.Exists(output));
        foreach (var invalid in new[] { source, installed, root.FullName, Path.Combine(output, "nested"), Path.Combine(installed, "new") })
            Assert.Throws<HistoricalMigration.Failure>(() => HistoricalMigration.ValidatePaths(source, invalid, installed));
        Assert.Throws<HistoricalMigration.Failure>(() => HistoricalMigration.ValidatePaths(active, output, installed));
        Assert.Throws<HistoricalMigration.Failure>(() => HistoricalMigration.ValidatePaths(output, source, installed));
        Assert.Equal("installed", File.ReadAllText(active));
    }

    // Rebuild the provider between stages so no pooled handle or tracked entity survives a restart.
    private void WithDatabase(Action<ApplicationDbContext> action, string key = "")
    {
        using var provider = new ServiceCollection()
            .AddSqlLiteDbEncryption<ApplicationDbContext>(key, root.FullName)
            .BuildServiceProvider();
        using var scope = provider.CreateScope();
        action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    [Fact]
    public void HistoricalExport_UnwritableDatabaseFailsWithoutPlaintextFallback()
    {
        var key = Guid.NewGuid().ToString("N");
        WithDatabase(db => db.GetService<IMigrator>().Migrate(BeforeUniqueTitles), key);
        using var factory = new SqlLiteDbEncryptionService(key, root.FullName);
        using (var connection = factory.CreateConnection())
        {
            var blocked = root.CreateSubdirectory("blocked.db");
            var failure = Assert.Throws<SqliteException>(() =>
                HistoricalMigration.Export(connection, blocked.FullName, Guid.NewGuid().ToString("N")));
            Assert.Equal(14, failure.SqliteErrorCode);
            Assert.Empty(blocked.GetFileSystemInfos());
        }
        Assert.Equal(0, DatabaseCheck.Verify(factory.GetDatabasePath(), key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HistoricalExport_ReopensWithCustomerKeyOnly_AndPreservesEveryRow(bool current)
    {
        var old = Guid.NewGuid().ToString("N");
        var customer = Guid.NewGuid().ToString("N");
        var source = Path.Combine(root.FullName, "cold.db");
        var output = Path.Combine(root.FullName, "verified");
        WithDatabase(db =>
        {
            if (current) db.Database.Migrate();
            else db.GetService<IMigrator>().Migrate(BeforeUniqueTitles);
            db.Database.OpenConnection();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; PRAGMA wal_checkpoint(TRUNCATE)");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Patients (PatientId, FirstName, LastName, DateOfBirth, Notes, CreatedDate, Deleted)
                VALUES (17, 'Test', 'Legacy', '1980-02-03', 'Note è', '2024-01-01', 0),
                       (18, 'Test', 'Archive', '1981-02-03', NULL, '2024-01-01', 1);
                INSERT INTO Therapies (TherapyId, PatientId, Description, CreatedDate, Deleted)
                VALUES (5, 17, '<p>Test</p>', '2024-01-01', 0), (7, 18, 'Old', '2024-01-01', 1);
                INSERT INTO TherapyTemplates (Title, Description, CreatedDate, Deleted)
                VALUES ('Title', 'Keep', '2024-01-01', 0), ('Title', 'Archive', '2024-01-01', 1);
                """);
            db.Database.ExecuteSqlRaw("UPDATE sqlite_sequence SET seq=77 WHERE name='Patients'");
            if (current) db.Database.ExecuteSqlRaw("UPDATE ClinicSettings SET TrialStartUtc='2025-02-01', ClinicName='Synthetic'");
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                File.Copy(Path.Combine(root.FullName, "app.db") + suffix, source + suffix);
        }, old);
        var originals = Directory.GetFiles(root.FullName, "cold.db*").ToDictionary(x => x, File.ReadAllBytes);
        var counts = HistoricalMigration.Migrate(source, output, old, customer);
        Assert.Equal(new HistoricalMigration.Counts(2, 2, 2), counts);
        foreach (var pair in originals) Assert.Equal(pair.Value, File.ReadAllBytes(pair.Key));
        var restored = Path.Combine(root.FullName, "restore.db");
        File.Copy(Assert.Single(Directory.GetFiles(output)), restored);
        Assert.NotEqual(0, DatabaseCheck.Verify(restored, old));
        Assert.Equal(0, DatabaseCheck.Verify(restored, customer));
        using var factory = new SqlLiteDbEncryptionService(customer);
        using var connection = factory.CreateConnectionForPath(restored);
        using var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        Assert.Equal(6, context.Database.GetAppliedMigrations().Count());
        using var sequence = connection.CreateCommand();
        sequence.CommandText = "SELECT seq FROM sqlite_sequence WHERE name='Patients'";
        Assert.Equal(77L, sequence.ExecuteScalar());
        Assert.Equal("Note è", context.Patients.Single(p => p.PatientId == 17).Notes);
        Assert.Equal(new[] { 17, 18 }, context.Therapies.IgnoreQueryFilters().OrderBy(t => t.TherapyId).Select(t => t.PatientId));
        Assert.Equal(2, context.TherapyTemplates.IgnoreQueryFilters().Count());
        var clinic = context.ClinicSettings.Single();
        Assert.Equal(current ? new DateTime(2025, 2, 1) : (DateTime?)null, clinic.TrialStartUtc);
        if (current) Assert.Equal("Synthetic", clinic.ClinicName);
    }

    [Theory]
    [InlineData("key", "key incorrect")]
    [InlineData("damage", "damaged")]
    [InlineData("plain", "Plaintext")]
    [InlineData("duplicates", "Duplicate active")]
    [InlineData("history", "Unsupported migration")]
    [InlineData("index", "EF migration failed")]
    [InlineData("journal", "unresolved journal")]
    [InlineData("wal", "WAL")]
    public void HistoricalExport_RefusesUnsafeInputsAndDiscardsPartialWork(string scenario, string reason)
    {
        var key = Guid.NewGuid().ToString("N");
        WithDatabase(db =>
        {
            db.GetService<IMigrator>().Migrate(BeforeUniqueTitles);
            if (scenario == "duplicates") db.Database.ExecuteSqlRaw("""
                INSERT INTO TherapyTemplates (Title,Description,CreatedDate,Deleted)
                VALUES ('A','B','2024-02-01',0), ('A','C','2024-03-01',0)
                """);
            if (scenario == "history") db.Database.ExecuteSqlRaw("DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE '202401%'");
            if (scenario == "index") db.Database.ExecuteSqlRaw("CREATE INDEX IX_TherapyTemplates_Title ON TherapyTemplates(Title)");
        }, key);
        var source = Path.Combine(root.FullName, "app.db");
        if (scenario == "plain") File.WriteAllBytes(source, "SQLite format 3\0"u8.ToArray());
        if (scenario == "damage") File.WriteAllBytes(source, new byte[512]);
        if (scenario is "journal" or "wal") File.WriteAllBytes(source + "-" + scenario, new byte[33]);
        var bytes = File.ReadAllBytes(source);
        var failure = Assert.Throws<HistoricalMigration.Failure>(() =>
            HistoricalMigration.Migrate(source, Path.Combine(root.FullName, "out"), scenario == "key" ? "wrong" : key, "different"));
        Assert.Contains(reason, failure.Message);
        Assert.Equal(bytes, File.ReadAllBytes(source));
        Assert.Empty(root.GetDirectories());
    }

    [Fact]
    public void RestorePreflight_CheckpointsEncryptedV090AndRejectsWrongKeyOrDamage()
    {
        var key = Guid.NewGuid().ToString("N");
        var copy = Path.Combine(root.FullName, "snapshot.db");
        WithDatabase(db =>
        {
            db.GetService<IMigrator>().Migrate(BeforeUniqueTitles);
            db.Database.OpenConnection();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Patients (PatientId, FirstName, LastName, DateOfBirth, CreatedDate, Deleted)
                VALUES (17, 'Test', 'Legacy', '1980-02-03', '2024-01-01', 0)
                """);
            var source = Path.Combine(root.FullName, "app.db");
            File.Copy(source, copy);
            File.Copy(source + "-wal", copy + "-wal");
        }, key);

        Assert.Equal(0, DatabaseCheck.Verify(copy, key));
        var standalone = Path.Combine(root.FullName, "offline.db");
        File.Copy(copy, standalone);
        Assert.NotEqual(0, DatabaseCheck.Verify(standalone, "incorrect"));
        using var factory = new SqlLiteDbEncryptionService(key, root.FullName);
        using (var connection = factory.CreateConnectionForPath(standalone))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT LastName FROM Patients WHERE PatientId=17";
            Assert.Equal("Legacy", command.ExecuteScalar());
        }
        using (var file = File.OpenWrite(standalone)) file.SetLength(1024);
        Assert.NotEqual(0, DatabaseCheck.Verify(standalone, key));
    }

    [Fact]
    public void RestorePreflight_RejectsAnUnknownMigrationEvenOnAnIntactDatabase()
    {
        WithDatabase(db => db.Database.Migrate());
        var path = Path.Combine(root.FullName, "app_unencrypted.db");
        Assert.Equal(0, DatabaseCheck.Verify(path, null));
        WithDatabase(db => db.Database.ExecuteSqlRaw(
            "INSERT INTO __EFMigrationsHistory VALUES ('20990101000000_Unknown', '99.0')"));
        Assert.Equal(24, DatabaseCheck.Verify(path, null));
    }

    [Fact]
    public void MigrationChain_PreservesReleasedIdentifiersInOrder()
    {
        string[] released =
        [
            Initial,
            "20240513080151_UpdatePatientEmailNullable",
            BeforeUniqueTitles,
            "20260226181459_AddUniqueIndexOnTherapyTemplateTitle",
            BeforeTrial,
            "20260310194953_AddTrialStartUtcToClinicSettings"
        ];

        WithDatabase(db => Assert.Equal(released, db.Database.GetMigrations().Take(released.Length)));
    }

    [Fact]
    public void EmptyDatabase_MigratesToCurrentModelAndSeedsOneClinic()
    {
        WithDatabase(db =>
        {
            Assert.Empty(db.Database.GetAppliedMigrations());
            db.Database.Migrate();
            Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
            Assert.Empty(db.Database.GetPendingMigrations());
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Empty(db.Patients.IgnoreQueryFilters());
            Assert.Empty(db.Therapies.IgnoreQueryFilters());
            Assert.Empty(db.TherapyTemplates.IgnoreQueryFilters());
            var clinic = Assert.Single(db.ClinicSettings);
            Assert.Equal(1, clinic.Id);
            Assert.Null(clinic.TrialStartUtc);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialDatabase_UpgradeAndReopen_PreservesPatientAndTherapies(bool encrypted)
    {
        var key = encrypted ? "synthetic-migration-key" : "";
        WithDatabase(db =>
        {
            db.GetService<IMigrator>().Migrate(Initial);
            // Use the original schema, before nullable email and patient notes.
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Patients (PatientId, FirstName, LastName, DateOfBirth, Email, CreatedDate, Deleted)
                VALUES (17, 'Test', 'Legacy', '1980-02-03', 'legacy@example.invalid', '2024-01-01', 0);
                INSERT INTO Therapies (TherapyId, Description, PatientId, CreatedDate, Deleted)
                VALUES (31, 'First', 17, '2024-01-02', 0), (42, 'Second', 17, '2024-01-03', 0);
                """);
        }, key);

        WithDatabase(db =>
        {
            Assert.Equal(Initial, Assert.Single(db.Database.GetAppliedMigrations()));
            db.Database.Migrate();
        }, key);

        WithDatabase(db =>
        {
            Assert.Empty(db.Database.GetPendingMigrations());
            var patient = Assert.Single(db.Patients.Include(p => p.Therapies));
            Assert.Equal(17, patient.PatientId);
            Assert.Equal("Test", patient.FirstName);
            Assert.Equal("Legacy", patient.LastName);
            Assert.Equal(new DateTime(1980, 2, 3), patient.DateOfBirth);
            Assert.Equal("legacy@example.invalid", patient.Email);
            Assert.Null(patient.Notes);
            Assert.Equal(new[] { (31, "First"), (42, "Second") },
                patient.Therapies.OrderBy(t => t.TherapyId).Select(t => (t.TherapyId, t.Description)));
            using var check = db.Database.GetDbConnection().CreateCommand();
            check.CommandText = "PRAGMA foreign_key_check";
            Assert.Null(check.ExecuteScalar());
            check.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", check.ExecuteScalar());
        }, key);

        if (encrypted)
        {
            using var unkeyed = new SqlLiteDbEncryptionService(null, root.FullName);
            var error = Assert.Throws<SqliteException>(() =>
            {
                using var connection = unkeyed.CreateConnectionForPath(Path.Combine(root.FullName, "app.db"));
            });
            Assert.Equal(26, error.SqliteErrorCode);
        }
    }

    [Fact]
    public void ClinicUpgrade_ThenRepeatedMigration_PreservesCustomSettingsAndPersistedTrial()
    {
        var trial = new DateTime(2025, 3, 2, 15, 37, 11, DateTimeKind.Utc);
        string[] history = [];
        WithDatabase(db =>
        {
            db.GetService<IMigrator>().Migrate(BeforeTrial);
            Assert.Equal(1, db.Database.ExecuteSqlRaw("""
                UPDATE ClinicSettings SET ClinicName = 'Synthetic Clinic', FooterText = 'Custom footer' WHERE Id = 1
                """));
            db.Database.Migrate();
            var clinic = Assert.Single(db.ClinicSettings);
            Assert.Null(clinic.TrialStartUtc);
            Assert.Equal("Synthetic Clinic", clinic.ClinicName);
            clinic.TrialStartUtc = trial;
            db.SaveChanges();
            history = db.Database.GetAppliedMigrations().ToArray();
        });
        WithDatabase(db =>
        {
            db.Database.Migrate();
            Assert.Equal(history, db.Database.GetAppliedMigrations());
            var clinic = Assert.Single(db.ClinicSettings);
            Assert.Equal(1, clinic.Id);
            Assert.Equal("Synthetic Clinic", clinic.ClinicName);
            Assert.Equal("Custom footer", clinic.FooterText);
            Assert.Equal(trial, clinic.TrialStartUtc);
        });
    }

    [Fact]
    public void UniqueTitleUpgrade_RetainsLowestActiveIdAndAllowsReuseOnlyAfterSoftDelete()
    {
        WithDatabase(db =>
        {
            db.GetService<IMigrator>().Migrate(BeforeUniqueTitles);
            db.Database.ExecuteSqlRaw("""
                INSERT INTO TherapyTemplates (Id, Title, Description, CreatedDate, EditDate, Deleted)
                VALUES (1, 'Plan', 'Archived', '2024-01-01', NULL, 1),
                       (2, 'Plan', 'Keep', '2024-01-02', NULL, 0),
                       (3, 'Plan', 'Duplicate', '2024-01-03', NULL, 0),
                       (4, 'Plan', 'Edited', '2024-01-04', '2024-02-01', 0),
                       (5, 'Other', 'Independent', '2024-01-05', NULL, 0);
                """);
            db.Database.Migrate();
            var rows = db.TherapyTemplates.IgnoreQueryFilters().AsNoTracking().OrderBy(t => t.Id).ToArray();
            Assert.Equal(new[] { "Archived", "Keep", "Duplicate", "Edited", "Independent" },
                rows.Select(t => t.Description));
            Assert.Equal(new[] { true, false, true, true, false }, rows.Select(t => t.Deleted));
            Assert.Null(rows[0].EditDate);
            Assert.NotNull(rows[2].EditDate);
            Assert.Equal(new DateTime(2024, 2, 1), rows[3].EditDate);
            const string insert = """
                INSERT INTO TherapyTemplates (Title, Description, CreatedDate, Deleted)
                VALUES ('Plan', 'Replacement', '2024-03-01', 0)
                """;
            var conflict = Assert.Throws<SqliteException>(() => db.Database.ExecuteSqlRaw(insert));
            Assert.Equal(2067, conflict.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
            Assert.Equal(1, db.Database.ExecuteSqlRaw("UPDATE TherapyTemplates SET Deleted = 1 WHERE Id = 2"));
            Assert.Equal(1, db.Database.ExecuteSqlRaw(insert));
            Assert.Equal("Replacement", db.TherapyTemplates.Single(t => t.Title == "Plan").Description);
        });
    }
}
