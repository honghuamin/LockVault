using Microsoft.Data.Sqlite;

namespace LockVault.Storage.Database;

/// <summary>
/// SQLite 连接工厂。对应设计文档 V2 §5.4（IDatabaseFactory 在 Storage 项目中实现，
/// 而非 Contracts，因为返回类型 SqliteConnection 是存储层的具体依赖）。
/// </summary>
public interface IDatabaseFactory
{
    /// <summary>创建新的数据库连接。调用方负责 <c>using</c> 释放。</summary>
    SqliteConnection CreateConnection();
}
