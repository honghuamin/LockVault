using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using LockVault.UI.ViewModels;
using LockVault.UI.Views;

namespace LockVault.UI;

public partial class MainWindow : Window
{
    // 标志位：用户已确认关闭，避免 Closing 再次拦截
    private bool _isClosingConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isClosingConfirmed) return;

        // 仅当当前视图是 FileVault 且有变更时才拦截
        if (DataContext is not MainViewModel mainVm) return;
        if (mainVm.CurrentView is not FileVaultView fileVaultView) return;
        if (fileVaultView.DataContext is not FileVaultViewModel fileVm) return;

        // 先取消关闭，做异步检查
        e.Cancel = true;

        var canLeave = await fileVm.CheckBeforeLeaveAsync();
        if (canLeave)
        {
            _isClosingConfirmed = true;
            Close();
        }
        // 否则保持打开（用户选了取消）
    }
}
