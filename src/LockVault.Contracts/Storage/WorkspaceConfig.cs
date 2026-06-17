namespace LockVault.Contracts.Storage;

/// <summary>
/// 工作区配置段。对应 V1 vault.config.json workspace。
/// V2 §5.3：明文工作区强制使用系统临时目录，此处的 path 保留兼容但不生效。
/// </summary>
public sealed class WorkspaceConfig
{
    /// <summary>工作区路径（V2 用系统临时目录覆盖，保留字段兼容）。</summary>
    public string Path { get; set; } = "";

    /// <summary>退出时自动加锁所有文件。</summary>
    public bool AutoLockOnExit { get; set; } = true;
}
