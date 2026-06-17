namespace LockVault.Contracts.Crypto;

/// <summary>
/// 加密配置段。对应设计文档 V2 §4.2–§4.4 与 V1 vault.config.json crypto。
/// </summary>
public sealed class CryptoConfig
{
    /// <summary>认证模式。默认 "password" 保持向后兼容。</summary>
    public string AuthMode { get; set; } = "password";

    /// <summary>加密算法。固定 "AES-256-GCM"。</summary>
    public string Algorithm { get; set; } = "AES-256-GCM";

    /// <summary>密钥派生函数。固定 "Argon2id"。</summary>
    public string Kdf { get; set; } = "Argon2id";

    /// <summary>Argon2id 参数。</summary>
    public Argon2Params Argon2 { get; set; } = new();

    /// <summary>密钥派生 salt（Base64，16B）。随配置持久化，每 vault 唯一。</summary>
    public string Salt { get; set; } = "";

    /// <summary>用 KEK 加密后的 MasterKey（Base64）。</summary>
    public string EncryptedMasterKey { get; set; } = "";

    /// <summary>
    /// 保存的密码（仅 PasswordSaved 模式有效）。
    /// 创建 vault 时自动生成随机密码并保存于此，解锁时自动读取。
    /// </summary>
    public string SavedPassword { get; set; } = "";
}
