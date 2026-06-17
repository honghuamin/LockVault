namespace LockVault.Contracts;

/// <summary>
/// 错误码枚举。对应设计文档 V2 §3.5 与 §13.1。
/// 业务可预期错误用 <see cref="Result{T}"/>.Fail 返回，不抛异常。
/// </summary>
public enum ErrorCode
{
    /// <summary>成功（无错误）。</summary>
    None = 0,

    // —— 通用 ——
    /// <summary>参数非法（空名、空内容等）。</summary>
    InvalidArgument,

    /// <summary>资源不存在。</summary>
    NotFound,

    /// <summary>文件/DB 读写底层错误。</summary>
    IoFailure,

    /// <summary>未解锁/密钥不可用。</summary>
    Unauthorized,

    // —— 加密 ——
    /// <summary>密码错误导致解密 MasterKey 失败。</summary>
    InvalidPassword,

    /// <summary>GCM tag 校验失败（数据被篡改或密码错）。</summary>
    IntegrityCheckFailed,

    /// <summary>LVF Version 不被支持。</summary>
    UnsupportedVersion,

    /// <summary>LVF 结构损坏（魔数错、长度不足）。</summary>
    CorruptedData,

    // —— 文件保险箱 ——
    /// <summary>对已加锁文件再次调用加锁。</summary>
    FileAlreadyLocked,

    /// <summary>对已解锁文件再次调用解锁。</summary>
    FileAlreadyUnlocked,

    /// <summary>workspace 文件被外部改动且无法判定。</summary>
    FileModifiedOutside,

    /// <summary>有未加锁文件时尝试退出。</summary>
    WorkspaceDirty,

    // —— 恢复 ——
    /// <summary>检测到残留 journal。</summary>
    JournalExists,

    /// <summary>需要进入恢复模式。</summary>
    RecoveryRequired,

    // —— 配置 ——
    /// <summary>配置文件结构非法。</summary>
    ConfigInvalid,

    /// <summary>配置文件缺失。</summary>
    ConfigMissing,

    // —— 平台 ——
    /// <summary>当前平台不支持该能力。</summary>
    PlatformNotSupported,
}
