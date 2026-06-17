namespace LockVault.Contracts.Storage;

/// <summary>
/// 存储配置段。对应设计文档 V2 §5.2 与 V1 vault.config.json storage。
/// </summary>
public sealed class StorageConfig
{
    /// <summary>存储模式。</summary>
    public string Mode { get; set; } = "portable"; // serialized as string: portable/system/custom

    /// <summary>SQLite 数据库相对路径（相对 directory）。</summary>
    public string DbPath { get; set; } = LockVaultConstants.DatabaseFileName;

    /// <summary>存储根目录。custom 模式为绝对路径，其他模式可为空。</summary>
    public string Directory { get; set; } = "";
}
