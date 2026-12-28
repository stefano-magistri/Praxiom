using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Praxiom.Data;
using Praxiom.Services.SqlLiteEncryption;

internal static class DatabaseCheck
{
    // Operate only on offline copies. Never expose the resolved key to the caller.
    internal static int Run(string path, string secret)
    {
        try
        {
            if (new FileInfo(path).Length == 0) return 20;
            SQLitePCL.Batteries_V2.Init();
            var key = secret == "-" ? null :
                new EncryptionKeyResolver(new ConfigurationBuilder().Build(), "Production", secret).Resolve();
            return Verify(path, key);
        }
        catch
        {
            Console.Error.WriteLine("Unable to open database or protected configuration.");
            return 26;
        }
    }

    internal static int Verify(string path, string? key)
    {
        try
        {
            using var factory = new SqlLiteDbEncryptionService(key);
            using var connection = factory.CreateConnectionForPath(path);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA wal_checkpoint(TRUNCATE)";
            if (Convert.ToInt32(command.ExecuteScalar()) != 0) return 21;
            command.CommandText = "PRAGMA integrity_check";
            if (!Equals(command.ExecuteScalar(), "ok")) return 22;
            command.CommandText = "PRAGMA foreign_key_check";
            using (var rows = command.ExecuteReader())
                if (rows.Read()) return 23;

            using var context = new ApplicationDbContext(
                new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
            var applied = context.Database.GetAppliedMigrations().ToArray();
            if (applied.Length == 0 || !context.Database.GetMigrations().Take(applied.Length).SequenceEqual(applied))
                return 24;

            // Historical databases may lack the later clinic and trial columns.
            command.CommandText = "SELECT PatientId, FirstName, LastName FROM Patients LIMIT 0; " +
                "SELECT TherapyId, PatientId, Description FROM Therapies LIMIT 0; " +
                "SELECT Id, Title FROM TherapyTemplates LIMIT 0";
            if (applied.Contains("20260308165125_AddClinicSettings"))
                command.CommandText += "; SELECT Id FROM ClinicSettings LIMIT 0";
            if (applied.Contains("20260310194953_AddTrialStartUtcToClinicSettings"))
                command.CommandText += "; SELECT TrialStartUtc FROM ClinicSettings LIMIT 0";
            command.ExecuteNonQuery();
            return 0;
        }
        catch
        {
            Console.Error.WriteLine("Database unreadable, damaged or incompatible with this installation.");
            return 25;
        }
    }
}
