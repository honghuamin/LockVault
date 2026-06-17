namespace LockVault.Contracts;

/// <summary>
/// 全局常量：LVF 文件头魔数、版本、前缀、文件名约定、密钥/标签尺寸。
/// 对应设计文档 V2 §3.1 与 §3.3。
/// </summary>
public static class LockVaultConstants
{
    /// <summary>LVF 文件头魔数，ASCII "LVLT"。</summary>
    public const string Magic = "LVLT";

    /// <summary>LVF 当前版本。</summary>
    public const byte CurrentVersion = 1;

    /// <summary>剪贴板密文前缀。</summary>
    public const string ClipboardPrefix = "ENC1:";

    /// <summary>配置文件名。</summary>
    public const string ConfigFileName = "vault.config.json";

    /// <summary>SQLite 数据库文件名。</summary>
    public const string DatabaseFileName = "vault.db";

    /// <summary>崩溃恢复 journal 文件名。</summary>
    public const string JournalFileName = "journal.json";

    /// <summary>加密文件扩展名。</summary>
    public const string EncryptedFileExt = ".lv";

    /// <summary>配置 schema 当前版本。</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>LVF 数据格式版本（独立于配置 schema）。</summary>
    public const int CurrentVaultVersion = 1;

    /// <summary>AES-GCM nonce 字节数。</summary>
    public const int NonceSize = 12;

    /// <summary>AES-GCM 认证 tag 字节数。</summary>
    public const int TagSize = 16;

    /// <summary>LVF 定长文件头字节数：Magic(4) + Version(1) + Type(1) + Nonce(12) + Tag(16)。</summary>
    public const int HeaderSize = 34;

    /// <summary>Argon2id salt 字节数（128-bit，RFC 9106 建议）。</summary>
    public const int SaltSize = 16;

    /// <summary>MasterKey / KEK 字节数（AES-256）。</summary>
    public const int KeySize = 32;

    /// <summary>文件保险箱单文件上限（默认 256MB，对应附录 A-2）。</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    /// <summary>Magic 的 ASCII 字节序列，用于 LVF 头部写入与校验。</summary>
    public static ReadOnlySpan<byte> MagicBytes => "LVLT"u8;
}
