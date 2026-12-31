using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Praxiom.Data;
using Praxiom.Services.SqlLiteEncryption;

namespace Praxiom.LicenseGenerator;

internal static class HistoricalMigration
{
    internal sealed class Failure(string message) : Exception(message);

    [SupportedOSPlatform("windows")]
    internal static int Run(string source, string destination)
    {
        try
        {
            var customer = InstallerProvisioning.InstalledMigrationPassword();
            if (!File.Exists(source)) throw new Failure("Source database unavailable. Check the cold copy path and permissions.");
            if (Console.IsInputRedirected) throw new Failure("Use an interactive console.");
            Console.WriteLine("Use the original EncryptionKey from the old DottoressaIorio installation.");
            Console.WriteLine("Check its appsettings.json, environment-specific settings or deployment overrides. Do not assume the development key matches.");
            Console.Write("Original DottoressaIorio EncryptionKey (hidden, Esc to cancel): ");
            var buffer = new char[1024];
            try
            {
                var length = 0;
                while (true)
                {
                    var key = Console.ReadKey(intercept: true);
                    if (key.Key == ConsoleKey.Enter) break;
                    if (key.Key == ConsoleKey.Escape) return 1;
                    if (key.Key == ConsoleKey.Backspace && length > 0) length--;
                    if (!char.IsControl(key.KeyChar)) buffer[length++] = key.KeyChar;
                }
                Console.WriteLine();
                SQLitePCL.Batteries_V2.Init();
                Migrate(source, destination, new string(buffer, 0, length), customer);
                Console.WriteLine("Verified encrypted app.db ready. Installed database unchanged.");
                return 0;
            }
            finally { Array.Clear(buffer); }
        }
        catch (Failure error) { Console.Error.WriteLine(error.Message); }
        catch (UnauthorizedAccessException) { Console.Error.WriteLine("Access denied. Check elevation and directory permissions."); }
        catch (IOException) { Console.Error.WriteLine("File or console unavailable. Check locks, destination space and path permissions."); }
        catch { Console.Error.WriteLine("Migration aborted. Check the installed helper, provisioning and console environment."); }
        return 20;
    }

    internal sealed record Counts(long Patients, long Therapies, long Templates);

    internal static void ValidatePaths(string source, string destination, string installation)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installation)) + Path.DirectorySeparatorChar;
        foreach (var path in new[] { source, destination })
        {
            Require(Path.IsPathFullyQualified(path) && !Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase),
                "Choose paths outside the installation.");
            for (var folder = Directory.GetParent(path); folder != null; folder = folder.Parent)
                Require(!folder.Attributes.HasFlag(FileAttributes.ReparsePoint), "Choose a local directory without links.");
        }
        Require(File.Exists(source) && !File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint),
            "Source unavailable.");
        Require(Directory.GetParent(destination) is { Exists: true } && !Path.Exists(destination),
            "Choose an unused destination.");
    }

    internal static Counts Migrate(string source, string destination, string historical, string customer,
        IProgress<string>? progress = null)
    {
        Require(!string.IsNullOrWhiteSpace(historical) && !string.IsNullOrWhiteSpace(customer)
            && historical != customer, "Distinct non-empty keys required.");
        var target = new DirectoryInfo(destination);
        Require(target.Parent is { Exists: true } && !Path.Exists(target.FullName),
            "Choose a new directory under an existing protected folder.");
        var stage = Directory.CreateDirectory(Path.Combine(target.Parent!.FullName, ".migration-" + Guid.NewGuid().ToString("N")));
        var copy = Path.Combine(stage.FullName, "source.db");
        var output = Path.Combine(stage.FullName, "app.db");
        var phase = "Source unavailable. Stop all writers and check the database and WAL.";
        try
        {
            Counts counts;
            progress?.Report("Copia del database e del registro delle modifiche");
            Snapshot(source, copy);
            progress?.Report("Verifica della chiave originale, integrità e struttura");
            phase = "Historical key incorrect or snapshot damaged.";
            using var oldFactory = new SqlLiteDbEncryptionService(historical);
            using var newFactory = new SqlLiteDbEncryptionService(customer);
            using (var old = oldFactory.CreateConnectionForPath(copy))
            {
                Checkpoint(old, copy);
                CheckDatabase(old);
                using var context = Context(old);
                var applied = context.Database.GetAppliedMigrations().ToArray();
                var chain = context.Database.GetMigrations().ToArray();
                Require(chain.Length == 6 && applied.Length is >= 3 and <= 6 &&
                    applied.SequenceEqual(chain.Take(applied.Length)), "Unsupported migration history.");
                Require(Scalar(old, """
                    SELECT 1 FROM sqlite_schema WHERE type IN ('trigger','view')
                    OR (type='table' AND name NOT IN ('Patients','Therapies','TherapyTemplates',
                        'ClinicSettings','sqlite_sequence','__EFMigrationsHistory','__EFMigrationsLock'))
                    """) == null && (Scalar(old, "SELECT 1 FROM sqlite_schema WHERE name='ClinicSettings'") != null)
                    == (applied.Length >= 5), "Unexpected source schema.");
                CheckShape(context, old, applied.Length);
                Require(Scalar(old, """
                    SELECT 1 FROM TherapyTemplates WHERE Deleted=0 GROUP BY Title HAVING COUNT(*)>1 LIMIT 1
                    """) == null, "Duplicate active therapy template titles. Stop for clinical review.");
                phase = "Encrypted export failed.";
                progress?.Report("Esportazione nel database cifrato del cliente");
                Export(old, output, customer);
                progress?.Report("Applicazione delle migrazioni di Praxiom");
                phase = "EF migration failed. No output published.";
                using (var upgraded = newFactory.CreateConnectionForPath(output))
                {
                    Scalar(upgraded, "PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF");
                    using var db = Context(upgraded);
                    db.Database.Migrate();
                    Checkpoint(upgraded, output);
                }
                phase = "Post-migration verification failed.";
                using var result = newFactory.CreateConnectionForPath(output);
                progress?.Report("Verifica di integrità, relazioni e confronto dei dati");
                CheckDatabase(result);
                using var final = Context(result);
                Require(final.Database.GetAppliedMigrations().SequenceEqual(chain), phase);
                CheckShape(final, result, chain.Length);
                Compare(old, result, "Patients", "PatientId");
                Compare(old, result, "Therapies", "TherapyId");
                Compare(old, result, "TherapyTemplates", "Id");
                counts = new((long)Scalar(result, "SELECT COUNT(*) FROM Patients")!,
                    (long)Scalar(result, "SELECT COUNT(*) FROM Therapies")!,
                    (long)Scalar(result, "SELECT COUNT(*) FROM TherapyTemplates")!);
                if (applied.Length >= 5)
                    Compare(old, result, "ClinicSettings", "Id");
                Require(Equals(Scalar(result, "SELECT COUNT(*) FROM ClinicSettings"), 1L)
                    && Equals(Scalar(result, "SELECT COUNT(*) FROM ClinicSettings WHERE Id=1"), 1L)
                    && (applied.Length == 6 || Scalar(result, "SELECT 1 FROM ClinicSettings WHERE TrialStartUtc IS NOT NULL") == null),
                    "Unexpected clinic settings or trial state.");
            }
            try
            {
                using var rejected = oldFactory.CreateConnectionForPath(output);
                throw new Failure("Historical key still accepted.");
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 26) { }
            File.Delete(copy);
            Require(stage.GetFileSystemInfos() is [{ Name: "app.db" }], "Unexpected sidecar files.");
            phase = "Unable to publish verified output.";
            Directory.Move(stage.FullName, target.FullName);
            return counts;
        }
        catch (Failure) { throw; }
        catch { throw new Failure(phase); }
        finally
        {
            if (Directory.Exists(stage.FullName)) Directory.Delete(stage.FullName, recursive: true);
        }
    }

    internal static void Export(SqliteConnection old, string output, string customer)
    {
        using var attach = old.CreateCommand();
        attach.CommandText = "ATTACH DATABASE $path AS converted KEY $password";
        attach.Parameters.AddWithValue("$path", output);
        attach.Parameters.AddWithValue("$password", customer);
        attach.ExecuteNonQuery();
        Scalar(old, "SELECT sqlcipher_export('converted')");
        // Preserve AUTOINCREMENT high-water marks even when the highest ID was removed.
        Scalar(old, """
            DELETE FROM converted.sqlite_sequence;
            INSERT INTO converted.sqlite_sequence SELECT * FROM main.sqlite_sequence;
            DETACH DATABASE converted;
            """);
    }

    private static void CheckShape(ApplicationDbContext context, SqliteConnection db, int version)
    {
        var tables = new[] { "Patients", "Therapies", "TherapyTemplates", "ClinicSettings" };
        foreach (var table in tables.Take(version >= 5 ? 4 : 3))
        {
            var expected = context.Model.GetEntityTypes().Single(t => t.GetTableName() == table)
                .GetProperties().Select(p => p.GetColumnName()).ToHashSet();
            if (version == 5) expected.Remove("TrialStartUtc");
            using var command = db.CreateCommand();
            command.CommandText = $"PRAGMA table_xinfo({table})";
            using var rows = command.ExecuteReader();
            while (rows.Read()) Require(expected.Remove(rows.GetString(1)), "Unexpected column.");
            Require(expected.Count == 0, "Missing required column.");
        }
        Require(Scalar(db, """
            SELECT 1 FROM pragma_foreign_key_list('Therapies')
            WHERE "table"='Patients' AND "from"='PatientId' AND "to"='PatientId'
            """) != null, "Missing therapy relationship.");
        if (version >= 4)
            Require(Scalar(db, """
                SELECT 1 FROM pragma_index_list('TherapyTemplates')
                WHERE name='IX_TherapyTemplates_Title' AND "unique"=1 AND partial=1
                """) != null, "Missing unique template index.");
    }

    private static void Snapshot(string source, string copy)
    {
        // Never open the original with SQLite. Hold the cold files exclusively and rebuild SHM.
        using var database = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.None);
        Require(database.Length > 0 && !File.Exists(source + "-journal"), "Empty database or unresolved journal.");
        Span<byte> header = stackalloc byte[16];
        database.ReadExactly(header);
        Require(!header.SequenceEqual("SQLite format 3\0"u8), "Plaintext SQLite is not a historical encrypted backup.");
        database.Position = 0;
        using var dest = File.Open(copy, FileMode.CreateNew);
        database.CopyTo(dest);
        FileStream wal;
        try { wal = File.Open(source + "-wal", FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (FileNotFoundException) { return; }
        using (wal)
        using (var frames = File.Open(copy + "-wal", FileMode.CreateNew))
            wal.CopyTo(frames);
    }

    private static ApplicationDbContext Context(SqliteConnection db) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(db).Options);

    private static void Checkpoint(SqliteConnection db, string path)
    {
        Scalar(db, "PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF");
        var wal = new FileInfo(path + "-wal");
        if (wal.Exists && wal.Length > 0)
        {
            var length = wal.Length;
            var size = (long)Scalar(db, "PRAGMA page_size")!;
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(PASSIVE)";
            using var reader = command.ExecuteReader();
            Require(reader.Read() && reader.GetInt32(0) == 0 && reader.GetInt32(1) > 0
                && length == 32 + (size + 24) * reader.GetInt32(1), "Incomplete or ambiguous WAL.");
        }
        Require(Equals(Scalar(db, "PRAGMA wal_checkpoint(TRUNCATE)"), 0L), "Checkpoint failed.");
    }

    private static void CheckDatabase(SqliteConnection db)
    {
        Scalar(db, "PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF");
        Require(Equals(Scalar(db, "PRAGMA integrity_check"), "ok")
            && Scalar(db, "PRAGMA foreign_key_check") == null, "Integrity or foreign key check failed.");
    }

    private static void Compare(SqliteConnection old, SqliteConnection result, string table, string id)
    {
        using var left = old.CreateCommand();
        using var right = result.CreateCommand();
        left.CommandText = right.CommandText = $"SELECT * FROM {table} ORDER BY {id}";
        using var before = left.ExecuteReader();
        using var after = right.ExecuteReader();
        const string mismatch = "Record comparison failed.";
        var count = 0;
        while (before.Read())
        {
            Require(after.Read(), mismatch);
            for (var i = 0; i < before.FieldCount; i++)
                Require(Equals(before[i], after[before.GetName(i)]), mismatch);
            count++;
        }
        Require(!after.Read(), mismatch);
        Console.WriteLine($"{table}: {count} rows matched including archived records.");
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Require(bool valid, string error)
    {
        if (!valid) throw new Failure(error);
    }
}
