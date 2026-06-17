namespace LockVault.UI.Services;

/// <summary>
/// 三选一确认对话框抽象（是/否/取消）。
/// 便于 VM 调用与单元测试替换。
/// </summary>
public interface IConfirmDialogService
{
    /// <summary>
    /// 弹出三选一确认框。返回值：
    /// true = 是；false = 否；null = 取消。
    /// </summary>
    Task<bool?> ConfirmYesNoCancelAsync(string title, string message);
}
