using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace LockVault.UI.Views;

/// <summary>
/// 三选一确认对话框。关闭后通过 Result 属性取结果。
/// </summary>
public partial class ConfirmDialog : Window
{
    /// <summary>true=是；false=否；null=取消（默认）。</summary>
    public bool? Result { get; private set; } = null;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public void Setup(string title, string message)
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnYes(object? sender, RoutedEventArgs e) => Close(true);
    private void OnNo(object? sender, RoutedEventArgs e) => Close(false);
    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
