using LockVault.Contracts;

namespace LockVault.Contracts.Services;

/// <summary>
/// 崩溃恢复服务。对应设计文档 V2 第 9 章 §9.4。
/// 通过 journal.json 检测上次未正常退出，并提供恢复选项。
/// </summary>
public interface IRecoveryService
{
    /// <summary>journal.json 是否存在（即是否需要进入恢复模式）。</summary>
    bool RequiresRecovery();

    /// <summary>加载 journal 文件并返回快照。</summary>
    Task<Result<JournalSnapshot>> LoadJournalAsync(CancellationToken ct = default);

    /// <summary>自动加锁：逐个 LockAsync 所有未加锁文件（Modified 的会重加密）。</summary>
    Task<Result> AutoRecoverAsync(CancellationToken ct = default);

    /// <summary>放弃更改：删除 workspace 明文，不重加密（Modified 的更改丢失）。需二次确认。</summary>
    Task<Result> DiscardAsync(CancellationToken ct = default);

    /// <summary>继续编辑：不动 workspace，恢复正常 UI。</summary>
    Task<Result> ResumeAsync(CancellationToken ct = default);

    /// <summary>文件解锁时调用，登记到 journal。</summary>
    Task<Result> RegisterUnlockedAsync(VaultFileDto file, CancellationToken ct = default);

    /// <summary>文件加锁时调用，从 journal 注销。</summary>
    Task<Result> UnregisterLockedAsync(string fileId, CancellationToken ct = default);
}
