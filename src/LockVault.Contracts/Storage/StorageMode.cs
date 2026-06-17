namespace LockVault.Contracts.Storage;

/// <summary>
/// 存储模式。对应设计文档 V2 §5.2。
/// </summary>
public enum StorageMode
{
    /// <summary>便携模式：路径相对应用程序目录。</summary>
    Portable,

    /// <summary>系统模式：存储于平台标准应用数据目录。</summary>
    System,

    /// <summary>自定义模式：用户指定绝对路径。</summary>
    Custom,
}
