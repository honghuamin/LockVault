using System.Text.Json;
using LockVault.Contracts;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;

namespace LockVault.Services.Recovery;

/// <summary>
/// 崩溃恢复服务（简化版）。
/// 在新的原地加锁模型中，文件始终以加密形式存储，无需 journal 追踪。
/// 保留接口以便后续扩展。
/// </summary>
public sealed class RecoveryService : IRecoveryService
{
    private readonly IStorageService _storage;
    private readonly IFileVaultService _fileVault;
    private readonly string _sessionId;

    public RecoveryService(IStorageService storage, IFileVaultService fileVault, string sessionId)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _fileVault = fileVault ?? throw new ArgumentNullException(nameof(fileVault));
        _sessionId = sessionId ?? throw new ArgumentNullException(nameof(sessionId));
    }

    public bool RequiresRecovery() => File.Exists(_storage.JournalPath);

    public async Task<Result<JournalSnapshot>> LoadJournalAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_storage.JournalPath))
            return Result<JournalSnapshot>.Fail(ErrorCode.NotFound, "journal 文件不存在。");
        try
        {
            var json = await File.ReadAllTextAsync(_storage.JournalPath, ct);
            var snapshot = JsonSerializer.Deserialize<JournalSnapshot>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            if (snapshot == null)
                return Result<JournalSnapshot>.Fail(ErrorCode.CorruptedData, "journal 文件为空。");
            return Result<JournalSnapshot>.Ok(snapshot);
        }
        catch (Exception ex)
        {
            return Result<JournalSnapshot>.Fail(ErrorCode.IoFailure, ex.Message);
        }
    }

    public async Task<Result> AutoRecoverAsync(CancellationToken ct = default)
    {
        // 新版模型：文件始终加密，只需清理残留 journal
        await DeleteJournalAsync();
        return Result.Ok();
    }

    public async Task<Result> DiscardAsync(CancellationToken ct = default)
    {
        await DeleteJournalAsync();
        return Result.Ok();
    }

    public Task<Result> ResumeAsync(CancellationToken ct = default)
        => Task.FromResult(Result.Ok());

    public Task<Result> RegisterUnlockedAsync(VaultFileDto file, CancellationToken ct = default)
        => Task.FromResult(Result.Ok());

    public Task<Result> UnregisterLockedAsync(string fileId, CancellationToken ct = default)
        => Task.FromResult(Result.Ok());

    private async Task DeleteJournalAsync()
    {
        try
        {
            if (File.Exists(_storage.JournalPath))
                File.Delete(_storage.JournalPath);
            var tmpPath = _storage.JournalPath + ".tmp";
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
            await Task.CompletedTask;
        }
        catch { }
    }
}
