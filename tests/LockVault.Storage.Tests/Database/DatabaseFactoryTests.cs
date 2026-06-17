using Microsoft.Data.Sqlite;
using LockVault.Storage.Database;

namespace LockVault.Storage.Tests.Database;

/// <summary>
/// DatabaseFactory 单元测试。覆盖设计文档 V2 §5.5 的 schema 初始化。
/// </summary>
public class DatabaseFactoryTests : IDisposable
{
    private readonly string _dbPath;

    public DatabaseFactoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"LockVault-Test-db-{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    [Fact]
    public void CreateConnection_ReturnsOpenConnection()
    {
        var factory = new DatabaseFactory(_dbPath);
        using var connection = factory.CreateConnection();

        Assert.Equal(System.Data.ConnectionState.Open, connection.State);
    }

    [Fact]
    public void CreateConnection_FirstCall_InitializesSchema()
    {
        var factory = new DatabaseFactory(_dbPath);
        using var connection = factory.CreateConnection();

        // 验证表存在
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='VaultNote';";
        var result = cmd.ExecuteScalar();
        Assert.Equal("VaultNote", result);
    }

    [Fact]
    public void CreateConnection_FirstCall_CreatesBothTables()
    {
        var factory = new DatabaseFactory(_dbPath);
        using var connection = factory.CreateConnection();

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;";

        var tables = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            tables.Add(reader.GetString(0));

        Assert.Contains("VaultFile", tables);
        Assert.Contains("VaultNote", tables);
    }

    [Fact]
    public void CreateConnection_FirstCall_CreatesIndexes()
    {
        var factory = new DatabaseFactory(_dbPath);
        using var connection = factory.CreateConnection();

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='index' AND name LIKE 'IX_Vault%' ORDER BY name;";

        var indexes = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            indexes.Add(reader.GetString(0));

        Assert.Contains("IX_VaultNote_Name", indexes);
        Assert.Contains("IX_VaultFile_Status", indexes);
    }

    [Fact]
    public void CreateConnection_SecondCall_DoesNotThrow()
    {
        var factory = new DatabaseFactory(_dbPath);

        using var conn1 = factory.CreateConnection();
        conn1.Close();

        // 第二次连接不应抛异常（schema 不应重复初始化报错）
        using var conn2 = factory.CreateConnection();
        Assert.Equal(System.Data.ConnectionState.Open, conn2.State);
    }

    [Fact]
    public void CreateConnection_MultipleConnections_AllWork()
    {
        var factory = new DatabaseFactory(_dbPath);

        using var conn1 = factory.CreateConnection();
        using var conn2 = factory.CreateConnection();

        Assert.Equal(System.Data.ConnectionState.Open, conn1.State);
        Assert.Equal(System.Data.ConnectionState.Open, conn2.State);
    }

    [Fact]
    public void CreateConnection_WalMode_IsEnabled()
    {
        var factory = new DatabaseFactory(_dbPath);
        using var connection = factory.CreateConnection();

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        var result = cmd.ExecuteScalar()?.ToString();

        Assert.Equal("wal", result); // WAL 模式已启用
    }
}
