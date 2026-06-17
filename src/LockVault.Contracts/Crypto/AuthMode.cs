namespace LockVault.Contracts.Crypto;

/// <summary>
/// 认证模式。决定 MasterKey 的保护方式。
/// </summary>
public enum AuthMode
{
    /// <summary>密码认证（Argon2id + AES-256-GCM）。</summary>
    Password,

    /// <summary>Windows DPAPI 认证（仅 Windows 平台）。</summary>
    WindowsDpapi,

    /// <summary>
    /// 密码保存模式：随机生成高强度密码加密 MasterKey（Argon2id + AES-256-GCM），
    /// 密码自动保存于配置文件中，解锁时无需用户输入。
    /// </summary>
    PasswordSaved,
}
