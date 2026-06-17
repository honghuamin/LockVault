namespace LockVault.Contracts.Services;

/// <summary>
/// 应用全局状态。对应设计文档 V2 §10.1 状态机。
/// </summary>
public enum AppState
{
    /// <summary>启动中。</summary>
    Boot,

    /// <summary>首次运行（无 vault 配置）。</summary>
    FirstRun,

    /// <summary>已锁定（等待密码）。</summary>
    Locked,

    /// <summary>运行中（已解锁）。</summary>
    Running,

    /// <summary>恢复模式（检测到残留 journal）。</summary>
    Recovery,

    /// <summary>错误状态。</summary>
    Error,
}
