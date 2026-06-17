using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Services;

namespace LockVault.UI.ViewModels;

public partial class RecoveryViewModel : ObservableObject
{
    private readonly IRecoveryService _recovery;
    private readonly ISessionService _session;

    [ObservableProperty] private string? _journalInfo;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _isBusy;

    public RecoveryViewModel(IRecoveryService recovery, ISessionService session)
    {
        _recovery = recovery;
        _session = session;
    }

    public async Task LoadJournalAsync()
    {
        var result = await _recovery.LoadJournalAsync();
        if (result.IsSuccess)
        {
            var snapshot = result.EnsureSuccess();
            JournalInfo = $"检测到未正常退出（{snapshot.CreatedAt}）\n"
                + $"未加锁文件数：{snapshot.UnlockedFiles.Count}\n"
                + $"会话 ID：{snapshot.SessionId}";
        }
        else
        {
            JournalInfo = "未检测到需要恢复的文件。";
        }
    }

    [RelayCommand]
    private async Task AutoRecoverAsync()
    {
        IsBusy = true;
        var result = await _recovery.AutoRecoverAsync();
        StatusMessage = result.IsSuccess ? "✅ 恢复完成，所有文件已加锁。" : $"❌ {result.Message}";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        IsBusy = true;
        var result = await _recovery.DiscardAsync();
        StatusMessage = result.IsSuccess ? "⚠ 已放弃更改，明文已删除。" : $"❌ {result.Message}";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task ResumeAsync()
    {
        IsBusy = true;
        var result = await _recovery.ResumeAsync();
        StatusMessage = result.IsSuccess ? "📝 继续编辑。" : $"❌ {result.Message}";
        IsBusy = false;
    }
}
