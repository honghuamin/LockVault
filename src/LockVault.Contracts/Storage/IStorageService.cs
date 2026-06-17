using LockVault.Contracts;

namespace LockVault.Contracts.Storage;

/// <summary>
/// 存储与路径管理服务。对应设计文档 V2 第 5 章 §5.4。
/// 负责路径解析、配置读写。
/// </summary>
public interface IStorageService
{
    /// <summary>vault.config.json 绝对路径。</summary>
    string VaultConfigPath { get; }

    /// <summary>SQLite 数据库 vault.db 绝对路径。</summary>
    string DatabasePath { get; }

    /// <summary>崩溃恢复 journal.json 绝对路径。</summary>
    string JournalPath { get; }

    /// <summary>.lv 加密文件存放目录。</summary>
    string EncryptedFileDir { get; }

    /// <summary>获取指定 session 的明文工作区根目录（vault 根目录下，非系统临时目录）。</summary>
    string GetWorkspaceDir(string sessionId);

    /// <summary>获取指定 fileId 的工作区子目录（避免同名文件冲突）。</summary>
    string GetFileWorkspaceDir(string sessionId, string fileId);

    /// <summary>
    /// 加载 vault.config.json 并反序列化。
    /// 文件不存在 → <see cref="ErrorCode.ConfigMissing"/>。
    /// 结构非法 → <see cref="ErrorCode.ConfigInvalid"/>。
    /// </summary>
    Task<Result<VaultConfig>> LoadConfigAsync(CancellationToken ct = default);

    /// <summary>
    /// 将 <paramref name="config"/> 序列化并写回 vault.config.json。
    /// </summary>
    Task<Result> SaveConfigAsync(VaultConfig config, CancellationToken ct = default);
}
