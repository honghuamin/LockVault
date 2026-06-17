using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;

namespace LockVault.UI.ViewModels;

public partial class ClipboardViewModel : ObservableObject
{
    private readonly ISessionService _session;
    private readonly IClipboardService _clipboard;
    private readonly IStorageService _storage;

    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private string _plaintext = string.Empty;
    [ObservableProperty] private string _encryptedText = string.Empty;
    [ObservableProperty] private string? _statusMessage;

    // ── 监听状态 ──
    private DispatcherTimer? _monitorTimer;
    private string? _lastClipboardText;
    private bool _isSelfWriting;   // 防循环标志
    private bool _isInitializing;  // 初始化中，跳过 OnIsEnabledChanged 副作用

    public bool CanOperate => _session.State == AppState.Running;

    public ClipboardViewModel(ISessionService session, IClipboardService clipboard, IStorageService storage)
    {
        _session = session;
        _clipboard = clipboard;
        _storage = storage;

        // 从配置文件读取剪贴板监控开关
        _isInitializing = true;
        LoadConfigAndStart();
        _isInitializing = false;
    }

    /// <summary>
    /// IsEnabled 切换时：启停定时器 + 持久化到配置。
    /// </summary>
    partial void OnIsEnabledChanged(bool value)
    {
        if (_isInitializing) return;

        if (value)
            StartMonitoring();
        else
            StopMonitoring();

        SaveConfigAsync();
    }

    /// <summary>
    /// 加密明文 → ENC1:Base64Url(LVF) → 写入剪贴板，同时显示在密文输入框。
    /// </summary>
    [RelayCommand]
    private async Task EncryptToClipboardAsync()
    {
        if (!CanOperate) return;
        if (string.IsNullOrWhiteSpace(Plaintext))
        {
            StatusMessage = "请输入明文。";
            return;
        }

        var result = await _clipboard.EncryptToClipboardAsync(Plaintext, LvContentType.Text);
        if (result.IsSuccess)
        {
            var cipher = result.EnsureSuccess();
            EncryptedText = cipher;

            // 写入系统剪贴板（设置防循环标志）
            _isSelfWriting = true;
            try
            {
                await SetClipboardTextAsync(cipher);
                _lastClipboardText = cipher;
            }
            finally
            {
                _isSelfWriting = false;
            }

            StatusMessage = "已加密并写入剪贴板。";
        }
        else
        {
            StatusMessage = result.Message;
        }
    }

    /// <summary>
    /// 解析 ENC1: 密文 → 解密 → 显示明文 → 写入剪贴板。
    /// </summary>
    [RelayCommand]
    private async Task DecryptFromClipboardAsync()
    {
        if (!CanOperate) return;
        if (string.IsNullOrWhiteSpace(EncryptedText))
        {
            StatusMessage = "请输入密文（ENC1:...）。";
            return;
        }

        var result = await _clipboard.DecryptFromClipboardAsync(EncryptedText);
        if (result.IsSuccess)
        {
            var plaintext = result.EnsureSuccess();
            Plaintext = plaintext;

            // 写入系统剪贴板
            _isSelfWriting = true;
            try
            {
                await SetClipboardTextAsync(plaintext);
            }
            finally
            {
                _isSelfWriting = false;
            }

            StatusMessage = "解密成功，明文已写入剪贴板。";
        }
        else
        {
            StatusMessage = result.Message;
        }
    }

    // ── 配置持久化 ──

    private void LoadConfigAndStart()
    {
        try
        {
            if (File.Exists(_storage.VaultConfigPath))
            {
                var json = File.ReadAllText(_storage.VaultConfigPath);
                var config = JsonSerializer.Deserialize<VaultConfig>(json);
                if (config?.Clipboard != null)
                    IsEnabled = config.Clipboard.Enabled;
            }
        }
        catch
        {
            // 配置读取失败用默认值 true
        }

        if (IsEnabled)
            StartMonitoring();
    }

    private async void SaveConfigAsync()
    {
        try
        {
            var loadResult = await _storage.LoadConfigAsync();
            if (!loadResult.IsSuccess) return;

            var config = loadResult.EnsureSuccess();
            config.Clipboard.Enabled = IsEnabled;
            await _storage.SaveConfigAsync(config);
        }
        catch
        {
            // 保存失败静默忽略
        }
    }

    // ── 剪贴板监听 ──

    private void StartMonitoring()
    {
        StopMonitoring(); // 先停旧定时器，确保新建

        _monitorTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(500),
            DispatcherPriority.Background,
            OnMonitorTick);
        _monitorTimer.Start();

        StatusMessage = "剪贴板监听已启动。";
    }

    private void StopMonitoring()
    {
        _monitorTimer?.Stop();
        _monitorTimer = null;
        _lastClipboardText = null;
        StatusMessage = "剪贴板监听已停止。";
    }

    private async void OnMonitorTick(object? sender, EventArgs e)
    {
        if (_isSelfWriting) return;
        if (!CanOperate) return;

        try
        {
            var currentText = await GetClipboardTextAsync();
            if (currentText == null || currentText == _lastClipboardText)
                return;

            _lastClipboardText = currentText;

            // 检查是否以 ENC1: 开头
            if (!currentText.StartsWith(LockVaultConstants.ClipboardPrefix, StringComparison.Ordinal))
                return;

            // 自动解密
            var result = await _clipboard.DecryptFromClipboardAsync(currentText);
            if (result.IsSuccess)
            {
                EncryptedText = currentText;
                Plaintext = result.EnsureSuccess();
                StatusMessage = "检测到 ENC1: 密文，已自动解密。";
            }
            else
            {
                StatusMessage = $"检测到 ENC1: 前缀但解密失败：{result.Message}";
            }
        }
        catch
        {
            // 剪贴板读取失败静默忽略
        }
    }

    // ── 剪贴板访问（Avalonia 依赖，由 UI 层负责）──

    private static async Task SetClipboardTextAsync(string text)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            && desktop.MainWindow is { } window)
        {
            await window.Clipboard!.SetTextAsync(text);
        }
    }

    private static async Task<string?> GetClipboardTextAsync()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            && desktop.MainWindow is { } window)
        {
            return await window.Clipboard!.GetTextAsync();
        }
        return null;
    }
}
