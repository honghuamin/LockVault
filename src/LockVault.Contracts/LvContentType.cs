namespace LockVault.Contracts;

/// <summary>
/// LVF 内容类型（V1 Type 字段）。对应设计文档 V2 §3.1。
/// </summary>
public enum LvContentType : byte
{
    /// <summary>多行文本。</summary>
    Text = 0x01,

    /// <summary>合法 JSON（服务层不强制校验合法性）。</summary>
    Json = 0x02,

    /// <summary>敏感凭据（密码/令牌），UI 默认掩码显示。</summary>
    Secret = 0x03,
}
