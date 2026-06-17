using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Services;
using LockVault.UI.Services;

namespace LockVault.UI.ViewModels;

public partial class FileVaultViewModel : ObservableObject
{
    private readonly IFileVaultService _fileService;
    private readonly ISessionService _session;
    private readonly IConfirmDialogService _dialog;

    [ObservableProperty] private ObservableCollection<VaultFileDto> _files = new();
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string _searchText = string.Empty;

    private bool _hasLoadedOnce;

    public bool CanOperate => _session.State == AppState.Running;

    public FileVaultViewModel(
        IFileVaultService fileService,
        ISessionService session,
        IConfirmDialogService dialog)
    {
        _fileService = fileService;
        _session = session;
        _dialog = dialog;
    }

    /// <summary>页面激活时调用：首次自动加载列表（不重复加载）。</summary>
    public async Task ActivateAsync()
    {
        if (!_hasLoadedOnce)
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (!CanOperate) return;
        var result = await _fileService.ListAsync();
        if (result.IsSuccess)
        {
            Files = new ObservableCollection<VaultFileDto>(result.EnsureSuccess());
            _hasLoadedOnce = true;
        }
    }

    /// <summary>搜索按钮：按文件名过滤，空关键字 = 全部。</summary>
    [RelayCommand]
    private async Task SearchAsync()
    {
        if (!CanOperate) return;
        var result = await _fileService.SearchAsync(
            string.IsNullOrWhiteSpace(SearchText) ? null : SearchText);
        if (result.IsSuccess)
            Files = new ObservableCollection<VaultFileDto>(result.EnsureSuccess());
    }

    /// <summary>Add &amp; Lock：选择文件 → 加密 → 删原文件 → 写 .lv → 入库</summary>
    [RelayCommand]
    private async Task AddAndLockAsync()
    {
        if (!CanOperate) return;
        var window = Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow : null;
        if (window == null) return;

        var files = await window.StorageProvider.OpenFilePickerAsync(
            new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Select files to add and lock",
                AllowMultiple = true
            });

        if (files == null || files.Count == 0) return;

        foreach (var file in files)
        {
            var result = await _fileService.AddAndLockAsync(file.Path.LocalPath);
            StatusMessage = result.IsSuccess
                ? $"Locked: {Path.GetFileName(file.Path.LocalPath)}"
                : $"Failed: {result.Message}";
        }
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>Lock（Unlocked → Locked）：不选文件，直接对当前明文加锁。</summary>
    [RelayCommand]
    private async Task LockAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.LockAsync(file.Id);
        StatusMessage = result.IsSuccess ? $"Locked: {file.Name}" : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>Unlock（Locked → Unlocked）：还原明文到原目录并删 .lv。</summary>
    [RelayCommand]
    private async Task UnlockAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.UnlockAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Unlocked: original file restored." : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>打开原目录。</summary>
    [RelayCommand]
    private async Task OpenOriginalDirAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.OpenOriginalDirAsync(file.Id);
        if (!result.IsSuccess) StatusMessage = result.Message;
    }

    /// <summary>打开解密目录（仅 Locked，首次会解密一份到工作区）。</summary>
    [RelayCommand]
    private async Task OpenDecryptedDirAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.OpenDecryptedDirAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Opened decrypted directory." : result.Message;
    }

    /// <summary>Remove。</summary>
    [RelayCommand]
    private async Task RemoveAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.RemoveAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Removed." : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// 离开页面前的检查。返回 true 表示可以离开。
    /// 若有未同步变更则弹三选一：是=保存并清理；否=丢弃并清理；取消=阻止离开。
    /// </summary>
    public async Task<bool> CheckBeforeLeaveAsync()
    {
        var changesResult = await _fileService.HasUnsyncedChangesAsync();
        if (!changesResult.IsSuccess || !changesResult.EnsureSuccess())
        {
            // 无变更：静默清理工作区副本后允许离开
            await _fileService.AutoSyncAsync(applyChanges: false);
            return true;
        }

        // 有变更：弹三选一
        var choice = await _dialog.ConfirmYesNoCancelAsync(
            "文件已变更",
            "解密文件夹中有文件被修改，是否更新加密文件？");

        if (choice == null)
        {
            // 取消：阻止离开
            return false;
        }

        // 是 → 保存；否 → 丢弃。两种都清理工作区。
        await _fileService.AutoSyncAsync(applyChanges: choice.Value);
        return true;
    }
}
