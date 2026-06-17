namespace LockVault.Contracts;

/// <summary>
/// VaultNote 的数据传输对象。对应设计文档 V2 §3.6 与 §6.2。
/// </summary>
/// <param name="Id">Guid 字符串。</param>
/// <param name="Name">明文名称（可搜索）。</param>
/// <param name="Type">内容类型。</param>
/// <param name="ContentPreview">可选：明文前 N 字符预览（仅解锁后，用于列表）。</param>
/// <param name="CreatedAt">创建时间（ISO8601 UTC）。</param>
/// <param name="UpdatedAt">更新时间（ISO8601 UTC）。</param>
public sealed record VaultNoteDto(
    string Id,
    string Name,
    LvContentType Type,
    string? ContentPreview,
    DateTime CreatedAt,
    DateTime UpdatedAt);
