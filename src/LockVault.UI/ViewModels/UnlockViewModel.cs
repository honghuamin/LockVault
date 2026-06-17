using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;

namespace LockVault.UI.ViewModels;

public partial class UnlockViewModel : ObservableObject
{
    private readonly ISessionService _session;

    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isBusy;

    /// <summary>当前 vault 的认证模式。</summary>
    public AuthMode AuthMode => _session.CurrentAuthMode ?? AuthMode.Password;

    /// <summary>是否显示密码输入框（仅密码模式）。</summary>
    public bool ShowPasswordField => AuthMode == AuthMode.Password;

    /// <summary>解锁按钮文本。</summary>
    public string UnlockButtonText => AuthMode switch
    {
        AuthMode.WindowsDpapi => "Unlock with Windows Authentication",
        AuthMode.PasswordSaved => "Unlock (Auto-Fill Password)",
        _ => "Unlock",
    };

    /// <summary>解锁页面标题文本。</summary>
    public string UnlockPromptText => AuthMode switch
    {
        AuthMode.WindowsDpapi => "Click below to unlock with your Windows account.",
        AuthMode.PasswordSaved => "Password is saved — click below to unlock automatically.",
        _ => "Enter password to unlock",
    };

    public UnlockViewModel(ISessionService session)
    {
        _session = session;
    }

    /// <summary>刷新模式相关的 UI 绑定（在显示前由 MainViewModel 调用）。</summary>
    public void RefreshAuthMode()
    {
        OnPropertyChanged(nameof(AuthMode));
        OnPropertyChanged(nameof(ShowPasswordField));
        OnPropertyChanged(nameof(UnlockButtonText));
        OnPropertyChanged(nameof(UnlockPromptText));
    }

    [RelayCommand]
    private async Task UnlockAsync()
    {
        ErrorMessage = null;

        if (AuthMode == AuthMode.Password && string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = "Please enter your password.";
            return;
        }

        IsBusy = true;

        var result = await _session.UnlockAsync(
            AuthMode == AuthMode.Password ? Password : null);

        if (!result.IsSuccess)
        {
            ErrorMessage = result.Message ?? result.ErrorCode.ToString();
        }

        Password = string.Empty;
        IsBusy = false;
    }
}
