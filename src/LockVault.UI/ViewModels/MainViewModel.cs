using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts.Services;
using LockVault.UI.Views;

namespace LockVault.UI.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly ISessionService _session;
    private readonly UnlockViewModel _unlockVm;
    private readonly SettingsViewModel _settingsVm;
    private readonly VaultNoteViewModel _noteVm;

    [ObservableProperty] private Control? _currentView;
    [ObservableProperty] private bool _isPaneOpen = true;
    [ObservableProperty] private AppState _appState;

    private readonly Dictionary<string, Control> _views = new();

    public MainViewModel(ISessionService session,
        UnlockViewModel unlockVm, VaultNoteViewModel noteVm,
        FileVaultViewModel fileVm, RecoveryViewModel recoveryVm,
        SettingsViewModel settingsVm, ClipboardViewModel clipboardVm,
        FirstRunViewModel firstRunVm)
    {
        _session = session;
        _unlockVm = unlockVm;
        _settingsVm = settingsVm;
        _noteVm = noteVm;

        _views["FirstRun"] = new FirstRunView { DataContext = firstRunVm };
        _views["Unlock"] = new UnlockView { DataContext = unlockVm };
        _views["VaultNote"] = new VaultNoteView { DataContext = noteVm };
        _views["FileVault"] = new FileVaultView { DataContext = fileVm };
        _views["Recovery"] = new RecoveryView { DataContext = recoveryVm };
        _views["Settings"] = new SettingsView { DataContext = settingsVm };
        _views["Clipboard"] = new ClipboardView { DataContext = clipboardVm };

        _session.StateChanged += OnStateChanged;
    }

    public async Task InitializeAsync()
    {
        var result = await _session.BootAsync();
        HandleState(_session.State);
    }

    private void OnStateChanged(object? sender, AppState state)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() => HandleState(state));
    }

    private void HandleState(AppState state)
    {
        AppState = state;

        switch (state)
        {
            case AppState.FirstRun:
                CurrentView = _views["FirstRun"];
                IsPaneOpen = false;
                break;

            case AppState.Locked:
                // 刷新解锁视图的认证模式信息
                _unlockVm.RefreshAuthMode();
                CurrentView = _views["Unlock"];
                IsPaneOpen = false;
                break;

            case AppState.Running:
                IsPaneOpen = true;
                NavigateTo("VaultNote");
                break;

            case AppState.Recovery:
                CurrentView = _views["Recovery"];
                IsPaneOpen = false;
                break;

            case AppState.Error:
                _unlockVm.RefreshAuthMode();
                CurrentView = _views["Unlock"];
                IsPaneOpen = false;
                break;
        }
    }

    [RelayCommand]
    private async Task NavigateAsync(string viewName)
    {
        if (_session.State != AppState.Running) return;

        // 离开 FileVault 前做变更检查
        if (CurrentView is FileVaultView && viewName != "FileVault")
        {
            var fileVm = _views.TryGetValue("FileVault", out var fv) && fv.DataContext is FileVaultViewModel vm
                ? vm : null;
            if (fileVm != null && !await fileVm.CheckBeforeLeaveAsync())
                return; // 用户取消，留在 FileVault
        }

        if (_views.TryGetValue(viewName, out var view))
        {
            if (viewName == "Settings")
                _settingsVm.RefreshCurrentAuthMode();
            if (viewName == "VaultNote")
                _ = _noteVm.ActivateAsync();
            if (viewName == "FileVault" && view.DataContext is FileVaultViewModel fvm)
                _ = fvm.ActivateAsync();
            CurrentView = view;
        }
    }

    private void NavigateTo(string viewName)
    {
        if (_views.TryGetValue(viewName, out var view))
        {
            if (viewName == "VaultNote")
                _ = _noteVm.ActivateAsync();
            CurrentView = view;
        }
    }

    [RelayCommand]
    private async Task LockAsync()
    {
        // 锁定会话前，若在 FileVault 则做变更检查
        if (CurrentView is FileVaultView fileVaultView
            && fileVaultView.DataContext is FileVaultViewModel fileVm
            && !await fileVm.CheckBeforeLeaveAsync())
            return; // 用户取消，不锁定

        await _session.LockAsync();
        _unlockVm.RefreshAuthMode();
        CurrentView = _views["Unlock"];
        IsPaneOpen = false;
    }
}
