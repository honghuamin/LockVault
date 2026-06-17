using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using LockVault.UI.Views;

namespace LockVault.UI.Services;

/// <summary>
/// 基于 Avalonia Window.ShowDialog 的三选一确认对话框实现。
/// </summary>
public class ConfirmDialogService : IConfirmDialogService
{
    public async Task<bool?> ConfirmYesNoCancelAsync(string title, string message)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime
            is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var owner = desktop.MainWindow;
        if (owner == null) return null;

        var dialog = new ConfirmDialog();
        dialog.Setup(title, message);
        return await dialog.ShowDialog<bool?>(owner);
    }
}
