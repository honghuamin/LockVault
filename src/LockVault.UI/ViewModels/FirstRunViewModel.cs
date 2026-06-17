using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;

namespace LockVault.UI.ViewModels;

public partial class FirstRunViewModel : ObservableObject
{
    private readonly ISessionService _session;

    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isBusy;

    /// <summary>选中的认证模式索引，用于 ComboBox 绑定。</summary>
    [ObservableProperty] private int _selectedAuthModeIndex;

    /// <summary>可选的认证模式列表。</summary>
    public List<AuthModeOption> AuthModeOptions { get; }

    /// <summary>当前选中模式（从 Index 推导）。</summary>
    public AuthMode SelectedAuthMode =>
        SelectedAuthModeIndex >= 0 && SelectedAuthModeIndex < AuthModeOptions.Count
            ? AuthModeOptions[SelectedAuthModeIndex].Mode
            : AuthMode.Password;

    /// <summary>是否显示密码输入区域（仅密码模式）。</summary>
    public bool ShowPasswordFields => SelectedAuthMode == AuthMode.Password;

    /// <summary>当前选中模式的描述文本。</summary>
    public string SelectedAuthModeDescription => SelectedAuthMode switch
    {
        AuthMode.Password => "Protect your vault with a master password (Argon2id + AES-256-GCM).",
        AuthMode.WindowsDpapi => "Use your Windows account to protect the vault. No password needed.",
        AuthMode.PasswordSaved => "A random strong password is auto-generated and saved in config. "
            + "MasterKey is encrypted with Argon2id + AES-256-GCM (same as password mode). "
            + "No user input needed for unlock.",
        _ => "",
    };

    public FirstRunViewModel(ISessionService session)
    {
        _session = session;

        var options = new List<AuthModeOption>
        {
            new("Password Login", AuthMode.Password),
            new("Password Saved (Auto-Unlock)", AuthMode.PasswordSaved),
        };

        if (OperatingSystem.IsWindows())
        {
            options.Add(new("Windows Authentication (DPAPI)", AuthMode.WindowsDpapi));
        }

        AuthModeOptions = options;
    }

    partial void OnSelectedAuthModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedAuthMode));
        OnPropertyChanged(nameof(ShowPasswordFields));
        OnPropertyChanged(nameof(SelectedAuthModeDescription));
        ErrorMessage = null;
    }

    [RelayCommand]
    private async Task CreateVaultAsync()
    {
        ErrorMessage = null;

        if (SelectedAuthMode == AuthMode.Password)
        {
            if (string.IsNullOrWhiteSpace(Password))
            {
                ErrorMessage = "Password cannot be empty.";
                return;
            }

            if (Password.Length < 6)
            {
                ErrorMessage = "Password must be at least 6 characters.";
                return;
            }

            if (Password != ConfirmPassword)
            {
                ErrorMessage = "Passwords do not match.";
                return;
            }
        }

        IsBusy = true;
        var result = await _session.CreateVaultAsync(
            SelectedAuthMode == AuthMode.Password ? Password : null,
            SelectedAuthMode);

        if (!result.IsSuccess)
        {
            ErrorMessage = result.Message ?? result.ErrorCode.ToString();
        }

        Password = string.Empty;
        ConfirmPassword = string.Empty;
        IsBusy = false;
    }
}

/// <summary>认证模式选项（用于 UI 绑定）。</summary>
public record AuthModeOption(string DisplayName, AuthMode Mode);
