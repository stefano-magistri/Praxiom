using Microsoft.Data.Sqlite;

namespace DottoressaIorio.Services.SqlLiteEncryption;

public sealed class SqlLiteDbEncryptionService(string? key, string? databaseRootPath = null) : IDisposable
{
    private const string EncryptedDbPath = "app.db";
    private const string UnencryptedDbPath = "app_unencrypted.db";
    private string? pooledConnectionString;

    /// <summary>
    ///     Returns the unpooled connection settings without the encryption key.
    /// </summary>
    public string GetConnectionString() => UnpooledSettings(GetDatabasePath()).ToString();

    /// <summary>
    ///     Opens a dedicated connection for operations such as online backup.
    /// </summary>
    public SqliteConnection CreateConnection() => CreateConnectionForPath(GetDatabasePath());

    public SqliteConnection CreateConnectionForPath(string dbPath)
        => OpenConnection(dbPath, UnpooledSettings(dbPath).ToString(), key);

    // Only EF contexts lease pooled handles. Backup and restore files must be
    // immediately movable after their connections close.
    internal SqliteConnection CreateContextConnection()
    {
        if (string.IsNullOrWhiteSpace(key))
            return CreateConnection();

        // The provider keys each physical connection once and separates pools by password.
        var path = GetDatabasePath();
        var connectionString = LazyInitializer.EnsureInitialized(ref pooledConnectionString, () => new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Password = key,
            Pooling = true
        }.ToString());
        return OpenConnection(path, connectionString, manualKey: null);
    }

    public void Dispose()
    {
        if (pooledConnectionString is null)
            return;

        using var pool = new SqliteConnection(pooledConnectionString);
        SqliteConnection.ClearPool(pool);
    }

    private SqliteConnection OpenConnection(string dbPath, string connectionString, string? manualKey)
    {
        if (!string.IsNullOrWhiteSpace(key) && !File.Exists(dbPath))
            CreateEmptyEncryptedDatabase(dbPath, key);

        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            if (!string.IsNullOrWhiteSpace(manualKey))
                ExecuteNonQuery(connection, $"PRAGMA key = '{EscapeSqlLiteral(manualKey)}';");
            EnsureReadable(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public string GetDatabasePath()
    {
        var fileName = string.IsNullOrEmpty(key) ? UnencryptedDbPath : EncryptedDbPath;
        var rootPath = string.IsNullOrWhiteSpace(databaseRootPath) ? AppContext.BaseDirectory : databaseRootPath;
        return Path.Combine(rootPath, fileName);
    }

    private static SqliteConnectionStringBuilder UnpooledSettings(string dbPath) =>
        new() { DataSource = dbPath, Pooling = false };

    private static void EnsureReadable(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master;";
        _ = cmd.ExecuteScalar();
    }

    private static void ExecuteNonQuery(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string EscapeSqlLiteral(string value)
    {
        return value.Replace("'", "''");
    }

    private static void CreateEmptyEncryptedDatabase(string dbPath, string key)
    {
        using var bootstrapConnection = new SqliteConnection("Data Source=:memory:;Mode=Memory;Pooling=false");
        bootstrapConnection.Open();
        ExecuteNonQuery(
            bootstrapConnection,
            $"ATTACH DATABASE '{EscapeSqlLiteral(dbPath)}' AS encrypted KEY '{EscapeSqlLiteral(key)}';");
        ExecuteNonQuery(bootstrapConnection, "DETACH DATABASE encrypted;");
    }

}
