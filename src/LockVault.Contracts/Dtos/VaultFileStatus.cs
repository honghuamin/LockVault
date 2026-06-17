namespace LockVault.Contracts;

/// <summary>
/// 文件保险箱条目状态。对应设计文档 V2 §7.2 状态机。
/// </summary>
public enum VaultFileStatus
{
    /// <summary>已加锁：明文不在 workspace，只有 .lv 文件。</summary>
    Locked,

    /// <summary>已解锁：明文在 workspace，hash 等于入库基线。</summary>
    Unlocked,

    /// <summary>已修改：workspace 明文 hash ≠ 基线（用户编辑过）。</summary>
    Modified,
}
