namespace LockVault.Contracts;

/// <summary>
/// VaultFile 的数据传输对象。对应设计文档 V2 §3.6 与 §7.3。
/// </summary>
/// <param name="Id">Guid 字符串。</param>
/// <param name="Name">文件名（明文）。</param>
/// <param name="OriginalPath">入库前原路径（可选）。</param>
/// <param name="EncryptedPath">.lv 加密文件路径（Locked 时存在，Unlocked 时为 null）。</param>
/// <param name="Status">文件状态。</param>
/// <param name="Size">文件大小（字节）。</param>
/// <param name="UpdatedAt">更新时间（ISO8601 UTC）。</param>
public sealed record VaultFileDto(
    string Id,
    string Name,
    string? OriginalPath,
    string? EncryptedPath,
    VaultFileStatus Status,
    long Size,
    DateTime UpdatedAt)
{
    /// <summary>是否处于 Locked 状态（供 XAML 按钮显隐绑定，避免 Converter）。</summary>
    public bool IsLocked => Status == VaultFileStatus.Locked;

    /// <summary>是否处于 Unlocked 状态（供 XAML 按钮显隐绑定）。</summary>
    public bool IsUnlocked => Status == VaultFileStatus.Unlocked;
}
