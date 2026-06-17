using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;

namespace LockVault.UI.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISessionService _session;
    private readonly ICryptoService _crypto;
    private readonly IStorageService _storage;

    // ── 安全 ──
    [ObservableProperty] private int _idleLockMinutes;
    [ObservableProperty] private bool _autoUnlock;

    /// <summary>当前认证模式（首次显示时从 session 读取，切换后本地更新）。</summary>
    private AuthMode _currentAuthMode;
    public AuthMode CurrentAuthMode
    {
        get => _currentAuthMode;
        private set
        {
            if (_currentAuthMode == value) return;
            _currentAuthMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPasswordMode));
        }
    }

    /// <summary>认证模式选项列表。</summary>
    public List<AuthModeOption> AuthModeOptions { get; }

    /// <summary>目标认证模式索引（ComboBox 绑定）。</summary>
    [ObservableProperty] private int _targetAuthModeIndex;

    /// <summary>选中的目标认证模式（从 Index 推导）。</summary>
    public AuthMode SelectedTargetAuthMode =>
        TargetAuthModeIndex >= 0 && TargetAuthModeIndex < AuthModeOptions.Count
            ? AuthModeOptions[TargetAuthModeIndex].Mode
            : CurrentAuthMode;

    /// <summary>切换模式时需要的新密码（仅切换到密码模式时需要）。</summary>
    [ObservableProperty] private string _switchPassword = string.Empty;

    /// <summary>切换模式时的确认密码。</summary>
    [ObservableProperty] private string _switchConfirmPassword = string.Empty;

    /// <summary>是否显示密码输入区域（仅切换到密码模式时）。</summary>
    [ObservableProperty] private bool _showSwitchPasswordFields;

    // ── 剪贴板 ──
    [ObservableProperty] private bool _clipboardEnabled = true;
    [ObservableProperty] private bool _clipboardAutoDecrypt = true;

    // ── 加密 ──
    [ObservableProperty] private int _memoryKB = 65536;
    [ObservableProperty] private int _iterations = 3;
    [ObservableProperty] private int _parallelism = 2;

    // ── 修改密码 ──
    [ObservableProperty] private string _newPassword = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private string? _passwordMessage;

    // ── 模式切换消息 ──
    [ObservableProperty] private string? _modeSwitchMessage;

    /// <summary>是否为密码模式（控制修改密码区域可见性）。</summary>
    public bool IsPasswordMode => CurrentAuthMode == AuthMode.Password;

    /// <summary>是否可以操作。</summary>
    public bool CanOperate => _session.State == AppState.Running;

    public SettingsViewModel(ISessionService session, ICryptoService crypto, IStorageService storage)
    {
        _session = session;
        _crypto = crypto;
        _storage = storage;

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

    /// <summary>
    /// 从 session 刷新当前认证模式。在视图显示前由 MainViewModel 调用。
    /// </summary>
    public void RefreshCurrentAuthMode()
    {
        CurrentAuthMode = _session.CurrentAuthMode ?? AuthMode.Password;
        TargetAuthModeIndex = AuthModeOptions.FindIndex(o => o.Mode == CurrentAuthMode);
        if (TargetAuthModeIndex < 0) TargetAuthModeIndex = 0;
        ShowSwitchPasswordFields = false;
        SwitchPassword = string.Empty;
        SwitchConfirmPassword = string.Empty;
        ModeSwitchMessage = null;
    }

    partial void OnTargetAuthModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedTargetAuthMode));
        ShowSwitchPasswordFields = SelectedTargetAuthMode == AuthMode.Password 
            && CurrentAuthMode != AuthMode.Password;
        ModeSwitchMessage = null;
    }

    /// <summary>切换认证模式。</summary>
    [RelayCommand]
    private async Task SwitchAuthModeAsync()
    {
        if (!CanOperate) return;
        ModeSwitchMessage = null;

        if (SelectedTargetAuthMode == CurrentAuthMode)
        {
            ModeSwitchMessage = "Already using this authentication mode.";
            return;
        }

        // 切换到密码模式需要提供密码
        if (SelectedTargetAuthMode == AuthMode.Password)
        {
            if (string.IsNullOrWhiteSpace(SwitchPassword))
            {
                ModeSwitchMessage = "Password cannot be empty.";
                return;
            }
            if (SwitchPassword.Length < 6)
            {
                ModeSwitchMessage = "Password must be at least 6 characters.";
                return;
            }
            if (SwitchPassword != SwitchConfirmPassword)
            {
                ModeSwitchMessage = "Passwords do not match.";
                return;
            }
        }

        var newAuthModeStr = SelectedTargetAuthMode switch
        {
            AuthMode.Password => "password",
            AuthMode.WindowsDpapi => "dpapi",
            AuthMode.PasswordSaved => "saved",
            _ => "password",
        };

        var result = _crypto.ChangeAuthMode(newAuthModeStr,
            SelectedTargetAuthMode == AuthMode.Password ? SwitchPassword : null);

        if (!result.IsSuccess)
        {
            ModeSwitchMessage = result.Message ?? result.ErrorCode.ToString();
            return;
        }

        var modeResult = result.Value!;

        // 更新配置并保存
        var configResult = await _storage.LoadConfigAsync();
        if (configResult.IsSuccess)
        {
            var config = configResult.EnsureSuccess();
            config.Crypto.AuthMode = newAuthModeStr;
            config.Crypto.EncryptedMasterKey = modeResult.EncryptedMasterKey;
            config.Crypto.Salt = modeResult.Salt;
            config.Crypto.SavedPassword = modeResult.SavedPassword;
            config.Security.AuthMode = newAuthModeStr;
            config.Security.AutoUnlock = SelectedTargetAuthMode != AuthMode.Password;

            await _storage.SaveConfigAsync(config);
        }

        CurrentAuthMode = SelectedTargetAuthMode;
        OnPropertyChanged(nameof(IsPasswordMode));
        ModeSwitchMessage = "Authentication mode switched successfully.";
        SwitchPassword = string.Empty;
        SwitchConfirmPassword = string.Empty;
        ShowSwitchPasswordFields = false;
    }

    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        if (!CanOperate) return;
        if (!IsPasswordMode)
        {
            PasswordMessage = "Password change is only available in Password mode.";
            return;
        }
        if (string.IsNullOrWhiteSpace(NewPassword))
        {
            PasswordMessage = "Password cannot be empty.";
            return;
        }
        if (NewPassword != ConfirmPassword)
        {
            PasswordMessage = "Passwords do not match.";
            return;
        }

        var result = _crypto.ChangePassword(NewPassword);
        if (result.IsSuccess)
        {
            // 保存新的 encryptedMasterKey
            var configResult = await _storage.LoadConfigAsync();
            if (configResult.IsSuccess)
            {
                var config = configResult.EnsureSuccess();
                config.Crypto.EncryptedMasterKey = result.Value!;
                await _storage.SaveConfigAsync(config);
            }
        }

        PasswordMessage = result.IsSuccess ? "Password changed successfully." : result.Message;

        NewPassword = string.Empty;
        ConfirmPassword = string.Empty;
    }
}
