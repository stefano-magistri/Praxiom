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
