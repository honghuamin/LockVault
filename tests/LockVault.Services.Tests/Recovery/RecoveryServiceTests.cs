using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Core.Crypto;
using LockVault.Services.FileVault;
using LockVault.Services.Recovery;
using LockVault.Storage;
using LockVault.Storage.Database;
using Microsoft.Data.Sqlite;
using ContractsCryptoConfig = LockVault.Contracts.Crypto.CryptoConfig;

namespace LockVault.Services.Tests.Recovery;

/// <summary>
/// RecoveryService 测试（简化版 —— 新模型无需 journal 追踪）。
/// </summary>
public class RecoveryServiceTests : IDisposable
{
    private readonly string _vaultDir;
    private readonly RecoveryService _recovery;
    private readonly FileVaultService _fileVault;
    private readonly StorageService _storage;
    private const string SessionId = "rec-test";

    public RecoveryServiceTests()
    {
        _vaultDir = Path.Combine(Path.GetTempPath(), $"LockVault-Test-Rec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_vaultDir);

        var config = new ContractsCryptoConfig();
        var crypto = new CryptoService();
        crypto.CreateVault(config, "test-password");

        _storage = new StorageService(_vaultDir);
        var dbFactory = new DatabaseFactory(_storage.DatabasePath);
        dbFactory.CreateConnection().Dispose();

        _fileVault = new FileVaultService(crypto, dbFactory, _storage, SessionId);
        _recovery = new RecoveryService(_storage, _fileVault, SessionId);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_vaultDir, recursive: true); } catch { }
    }

    [Fact]
    public void RequiresRecovery_NoJournal_ReturnsFalse()
    {
        Assert.False(_recovery.RequiresRecovery());
    }

    [Fact]
    public async Task LoadJournalAsync_NoJournal_ReturnsNotFound()
    {
        var result = await _recovery.LoadJournalAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task AutoRecoverAsync_AlwaysSucceeds()
    {
        var result = await _recovery.AutoRecoverAsync();
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task DiscardAsync_AlwaysSucceeds()
    {
        var result = await _recovery.DiscardAsync();
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ResumeAsync_AlwaysSucceeds()
    {
        var result = await _recovery.ResumeAsync();
        Assert.True(result.IsSuccess);
    }
}
