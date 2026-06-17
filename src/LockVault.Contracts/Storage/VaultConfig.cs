using LockVault.Contracts.Crypto;

namespace LockVault.Contracts.Storage;

/// <summary>
/// vault.config.json 的根配置模型。对应设计文档 V1 §4 + V2 §5.4（LoadConfigAsync 返回此类型）。
/// </summary>
public sealed class VaultConfig
{
    /// <summary>配置结构版本（对应 V2 §15.1 schemaVersion）。</summary>
    public int SchemaVersion { get; set; } = LockVaultConstants.CurrentSchemaVersion;

    /// <summary>LVF/DB 数据格式版本（对应 V2 §15.1 vaultVersion）。</summary>
    public int VaultVersion { get; set; } = LockVaultConstants.CurrentVaultVersion;

    /// <summary>Vault 唯一标识（UUID 字符串）。</summary>
    public string VaultId { get; set; } = "";

    /// <summary>设备唯一标识（UUID 字符串）。</summary>
    public string DeviceId { get; set; } = "";

    /// <summary>存储配置。</summary>
    public StorageConfig Storage { get; set; } = new();

    /// <summary>加密配置。</summary>
    public CryptoConfig Crypto { get; set; } = new();

    /// <summary>安全配置。</summary>
    public SecurityConfig Security { get; set; } = new();

    /// <summary>剪贴板配置。</summary>
    public ClipboardConfig Clipboard { get; set; } = new();

    /// <summary>工作区配置。</summary>
    public WorkspaceConfig Workspace { get; set; } = new();
}
