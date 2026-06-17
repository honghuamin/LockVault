namespace LockVault.Contracts.Crypto;

/// <summary>
/// <see cref="ICryptoService.ChangeAuthMode"/> 返回的结果。
/// 包含调用方持久化配置所需的所有字段。
/// </summary>
public sealed class ChangeAuthModeResult
{
    /// <summary>新的 EncryptedMasterKey（Base64）。</summary>
    public string EncryptedMasterKey { get; init; } = "";

    /// <summary>新的 Salt（Base64，仅 Password/PasswordSaved 模式有效）。</summary>
    public string Salt { get; init; } = "";

    /// <summary>保存的密码（仅 PasswordSaved 模式有效）。</summary>
    public string SavedPassword { get; init; } = "";
}
