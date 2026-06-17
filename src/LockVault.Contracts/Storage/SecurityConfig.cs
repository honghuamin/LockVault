namespace LockVault.Contracts.Storage;

/// <summary>
/// 安全配置段。对应设计文档 V1 vault.config.json security + V2 §10.3（idleLockMinutes）。
/// </summary>
public sealed class SecurityConfig
{
    /// <summary>认证模式：password / dpapi / none。默认 "password" 保持向后兼容。</summary>
    public string AuthMode { get; set; } = "password";

    /// <summary>是否启用自动解锁（DPAPI/Keychain）。V2 默认关闭。</summary>
    public bool AutoUnlock { get; set; } = false;

    /// <summary>解锁方法。固定 "password"。</summary>
    public string UnlockMethod { get; set; } = "password";

    /// <summary>闲置自动锁定超时（分钟），0 = 关闭。V2 §10.3，默认关闭。</summary>
    public int IdleLockMinutes { get; set; } = 0;

    /// <summary>用恢复密钥加密后的 MasterKey（Base64，预留）。</summary>
    public string EncryptedWithRecovery { get; set; } = "";
}
