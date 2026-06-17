using Microsoft.Data.Sqlite;
using LockVault.Storage.Database;

namespace LockVault.Storage.Database;

/// <summary>
/// SQLite 数据库工厂实现。对应设计文档 V2 §5.4–§5.5。
/// 每次 CreateConnection 返回新连接；首次调用时自动初始化 schema。
/// </summary>
public sealed class DatabaseFactory : IDatabaseFactory
{
    private readonly string _connectionString;
    private bool _schemaInitialized;

    /// <param name="databasePath">vault.db 绝对路径。</param>
    public DatabaseFactory(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    /// <inheritdoc/>
    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        // 首次连接时初始化 schema
        if (!_schemaInitialized)
        {
            InitializeSchema(connection);
            _schemaInitialized = true;
        }

        return connection;
    }

    private static void InitializeSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = Schema.All;
        command.ExecuteNonQuery();
    }
}
