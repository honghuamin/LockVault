using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.UI.Services;
using LockVault.UI.ViewModels;

namespace LockVault.UI.Tests.FileVault;

/// <summary>
/// FileVaultViewModel.CheckBeforeLeaveAsync 的逻辑分支测试。
/// 用假 service 注入，避免依赖真实加密/DB/文件系统。
/// </summary>
public class CheckBeforeLeaveTests
{
    private static FileVaultViewModel CreateVm(
        FakeFileVaultService file,
        FakeDialogService dialog)
    {
        var session = new FakeSessionService { State = AppState.Running };
        return new FileVaultViewModel(file, session, dialog);
    }

    [Fact]
    public async Task NoChanges_ReturnsTrueAndCallsAutoSyncDiscard()
    {
        var file = new FakeFileVaultService { HasChanges = false };
        var dialog = new FakeDialogService();
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.Null(dialog.LastChoice);          // 没弹窗
        Assert.False(file.LastApplyChanges!.Value); // 用 discard 清理工作区
    }

    [Fact]
    public async Task Changes_ChooseYes_ReturnsTrueAndApplies()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = true };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.True(file.LastApplyChanges!.Value); // 保存并清理
    }

    [Fact]
    public async Task Changes_ChooseNo_ReturnsTrueAndDiscards()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = false };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.False(file.LastApplyChanges!.Value); // 丢弃并清理
    }

    [Fact]
    public async Task Changes_ChooseCancel_ReturnsFalseAndNoAutoSync()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = null };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.False(canLeave);
        Assert.Null(file.LastApplyChanges); // 没调 AutoSync
    }

    // ── 假实现 ──

    private sealed class FakeSessionService : ISessionService
    {
        public AppState State { get; set; }
#pragma warning disable CS0067
        public event EventHandler<AppState>? StateChanged;
#pragma warning restore CS0067
        public string SessionId => "test";
        public AuthMode? CurrentAuthMode => AuthMode.Password;
        public Task<Result> BootAsync(CancellationToken ct = default) => Task.FromResult(Result.Ok());
        public Task<Result> CreateVaultAsync(string? password, AuthMode mode, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());
        public Task<Result> UnlockAsync(string? password = null, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());
        public Task LockAsync() => Task.CompletedTask;
        public Task<Result> ShutdownAsync(CancellationToken ct = default) => Task.FromResult(Result.Ok());
    }

    private sealed class FakeFileVaultService : IFileVaultService
    {
        public bool HasChanges { get; set; }
        public bool? LastApplyChanges { get; private set; }

        public Task<Result<IReadOnlyList<VaultFileDto>>> ListAsync(CancellationToken ct = default)
            => Task.FromResult(Result<IReadOnlyList<VaultFileDto>>.Ok(Array.Empty<VaultFileDto>()));

        public Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default)
            => Task.FromResult(Result<IReadOnlyList<VaultFileDto>>.Ok(Array.Empty<VaultFileDto>()));

        public Task<Result<VaultFileDto>> AddAndLockAsync(string sourcePath, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result<VaultFileDto>> UnlockAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result> RemoveAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default)
            => Task.FromResult(Result<bool>.Ok(HasChanges));

        public Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default)
        {
            LastApplyChanges = applyChanges;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDialogService : IConfirmDialogService
    {
        public bool? Choice { get; set; }       // 注入要返回的选择
        public bool? LastChoice { get; private set; }

        public Task<bool?> ConfirmYesNoCancelAsync(string title, string message)
        {
            LastChoice = Choice;
            return Task.FromResult(Choice);
        }
    }
}
