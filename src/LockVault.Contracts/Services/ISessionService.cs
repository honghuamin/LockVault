using LockVault.Contracts;
using LockVault.Contracts.Crypto;

namespace LockVault.Contracts.Services;

/// <summary>
/// 会话服务 —— 应用全局状态机。对应设计文档 V2 第 10 章 §10.2。
/// 管理从 Boot → FirstRun/Locked → Running → Shutdown 的完整生命周期。
/// </summary>
public interface ISessionService
{
    /// <summary>当前应用状态。</summary>
    AppState State { get; }

    /// <summary>状态变更事件。</summary>
    event EventHandler<AppState>? StateChanged;

    /// <summary>当前会话 ID（用于 workspace 目录命名）。</summary>
    string SessionId { get; }

    /// <summary>当前 vault 的认证模式（仅在 vault 已加载时有效）。</summary>
    AuthMode? CurrentAuthMode { get; }

    /// <summary>
    /// 启动：加载配置 → 检查 vault 状态 → 确定初始 AppState。
    /// 无配置 → FirstRun；有配置 + journal → Recovery；有配置 → Locked。
    /// </summary>
    Task<Result> BootAsync(CancellationToken ct = default);

    /// <summary>
    /// 创建新 vault（仅 FirstRun 状态有效）。
    /// <paramref name="password"/> 仅在 <paramref name="mode"/> 为 Password 时需要。
    /// </summary>
    Task<Result> CreateVaultAsync(string? password, AuthMode mode, CancellationToken ct = default);

    /// <summary>
    /// 解锁 vault（Locked → Running）。
    /// <paramref name="password"/> 仅在密码认证模式下需要，DPAPI/None 模式可传 null。
    /// </summary>
    Task<Result> UnlockAsync(string? password = null, CancellationToken ct = default);

    /// <summary>锁定 vault（Running → Locked）。清零密钥。</summary>
    Task LockAsync();

    /// <summary>关闭：加锁所有文件 → 清理 journal → 锁定 → 清理 workspace。</summary>
    Task<Result> ShutdownAsync(CancellationToken ct = default);
}
