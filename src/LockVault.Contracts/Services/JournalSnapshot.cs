using LockVault.Contracts;

namespace LockVault.Contracts.Services;

/// <summary>
/// Journal 文件快照。对应设计文档 V2 §9.1。
/// </summary>
public sealed record JournalSnapshot(
    int SchemaVersion,
    string SessionId,
    string CreatedAt,
    string State,
    IReadOnlyList<JournalFileEntry> UnlockedFiles);

/// <summary>
/// Journal 中的单个文件条目。
/// </summary>
public sealed record JournalFileEntry(
    string Id,
    string Name,
    string WorkspacePath,
    string BaselineHash);
