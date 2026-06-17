namespace LockVault.Contracts.Storage;

/// <summary>
/// 剪贴板配置段。对应设计文档 V2 §8.3 与 V1 vault.config.json clipboard。
/// </summary>
public sealed class ClipboardConfig
{
    /// <summary>是否启用剪贴板监听。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>检测到 ENC1 是否自动解密替换。</summary>
    public bool AutoDecrypt { get; set; } = true;

    /// <summary>解密模式：silent = 静默替换。</summary>
    public string Mode { get; set; } = "silent";

    /// <summary>防循环：忽略自身写入。</summary>
    public bool PreventLoop { get; set; } = true;
}
