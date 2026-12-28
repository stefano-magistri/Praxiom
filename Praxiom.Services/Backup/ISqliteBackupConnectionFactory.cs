using Microsoft.Data.Sqlite;

namespace Praxiom.Services.Backup;

public interface ISqliteBackupConnectionFactory
{
    SqliteConnection CreateSourceConnection();
    SqliteConnection CreateDestinationConnection(string destinationPath);
}
