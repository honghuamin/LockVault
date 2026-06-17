using LockVault.Contracts;

namespace LockVault.Contracts.Services;

/// <summary>
/// 文件保险箱服务 —— 原地加锁/解锁模式。
///
/// 两种持久状态：
/// - Locked：原文件被删除，相同路径下存在加密文件（原文件名.lv）。可「查看」（解密到临时工作区）。
/// - Unlocked：原文件以明文存在，未加密（仅 DB 记录）。保留在列表仅为方便下次 Lock。
///
/// 临时工作区（解密副本）机制只对 Locked 状态生效。
/// </summary>
public interface IFileVaultService
{
    /// <summary>列出所有保险箱文件。</summary>
    Task<Result<IReadOnlyList<VaultFileDto>>> ListAsync(CancellationToken ct = default);

    /// <summary>按文件名关键字搜索（null/空 = 全部）。大小写不敏感、子串匹配。</summary>
    Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default);

    /// <summary>
    /// 添加并加锁：读取源文件 → 在原路径生成 .lv 加密文件 → 删除原文件 → 写 DB。
    /// </summary>
    Task<Result<VaultFileDto>> AddAndLockAsync(string sourcePath, CancellationToken ct = default);

    /// <summary>
    /// 加锁（Unlocked → Locked）：读 OriginalPath 明文 → 加密写回 .lv → 删除明文 → 状态变 Locked。
    /// 语义等同「不选文件的 Add & Lock」。
    /// </summary>
    Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 解锁（Locked → Unlocked）：解密 .lv → 明文写回 OriginalPath → 删除 .lv → 清理工作区副本 → 状态变 Unlocked。
    /// </summary>
    Task<Result<VaultFileDto>> UnlockAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 打开原目录：用系统资源管理器打开文件所在目录。
    /// Locked 时打开 .lv 所在目录；Unlocked 时打开 OriginalPath 所在目录。
    /// </summary>
    Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 打开解密目录（仅 Locked）：若临时工作区无副本则先解密一份并记入「已查看」，再用资源管理器打开该子目录。
    /// 首次解密失败则不记入「已查看」。
    /// </summary>
    Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 移除：Locked 则先解密还原明文 → 删 .lv → 删 DB → 清理工作区；Unlocked 则仅删 DB（原文件保留）。
    /// </summary>
    Task<Result> RemoveAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 检测是否存在未同步的变更：遍历「已查看」且仍为 Locked 的文件，比较工作区副本与 .lv 解密内容。
    /// 任一不同则返回 true。
    /// </summary>
    Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// 同步所有已查看文件：
    /// applyChanges=true → 逐个重新加密覆盖 .lv，删除工作区副本；
    /// applyChanges=false → 仅删除工作区副本（丢弃修改）。
    /// 单个文件失败不阻塞整体流程。在离开页面/关闭程序且用户已决策后调用。
    /// </summary>
    Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default);
}
