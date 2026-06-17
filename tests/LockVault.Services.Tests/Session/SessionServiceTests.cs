using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Core.Crypto;
using LockVault.Services.FileVault;
using LockVault.Services.Recovery;
using LockVault.Services.Session;
using LockVault.Storage;
using LockVault.Storage.Database;
using Microsoft.Data.Sqlite;
using ContractsAuthMode = LockVault.Contracts.Crypto.AuthMode;

namespace LockVault.Services.Tests.Session;

/// <summary>
/// SessionService 集成测试。覆盖设计文档 V2 第 10 章状态机生命周期。
/// </summary>
public class SessionServiceTests : IDisposable
{
    private readonly string _vaultDir;
    private readonly StorageService _storage;
    private readonly CryptoService _crypto;
    private readonly DatabaseFactory _dbFactory;
    private SessionService? _session;

    public SessionServiceTests()
    {
        _vaultDir = Path.Combine(Path.GetTempPath(), $"LockVault-Test-Session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_vaultDir);

        _storage = new StorageService(_vaultDir);
        _crypto = new CryptoService();
        _dbFactory = new DatabaseFactory(_storage.DatabasePath);
        _dbFactory.CreateConnection().Dispose();
    }

    public void Dispose()
    {
        try { _crypto.Dispose(); } catch { }
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_vaultDir, recursive: true); } catch { }
    }

    private SessionService CreateSession()
    {
        var fileVault = new FileVaultService(_crypto, _dbFactory, _storage, "session-test");
        var recovery = new RecoveryService(_storage, fileVault, "session-test");
        _session = new SessionService(_storage, _crypto, fileVault, recovery);
        return _session;
    }

    // ── Boot 状态 ──

    [Fact]
    public async Task BootAsync_NoConfig_TransitionsToFirstRun()
    {
        var session = CreateSession();
        var states = new List<AppState>();
        session.StateChanged += (_, s) => states.Add(s);

        var result = await session.BootAsync();
        Assert.True(result.IsSuccess);
        Assert.Equal(AppState.FirstRun, session.State);
        Assert.Contains(AppState.FirstRun, states);
    }

    [Fact]
    public async Task BootAsync_WithConfig_TransitionsToLocked()
    {
        // 先创建一个 vault
        var session1 = CreateSession();
        await session1.BootAsync();
        await session1.CreateVaultAsync("password123", ContractsAuthMode.Password);
        await session1.LockAsync();

        // 用新 session 启动
        var session2 = CreateSession();
        var result = await session2.BootAsync();
        Assert.True(result.IsSuccess, $"Boot 应成功：{result.Message}");
        Assert.Equal(AppState.Locked, session2.State);
    }

    [Fact]
    public async Task BootAsync_WithStaleJournal_TransitionsToRecovery()
    {
        // 创建 vault 并解锁一个文件，产生 journal
        var session1 = CreateSession();
        await session1.BootAsync();
        await session1.CreateVaultAsync("password123", ContractsAuthMode.Password);

        // 写入一个虚假 journal 文件
        await File.WriteAllTextAsync(_storage.JournalPath, """{"schemaVersion":1,"sessionId":"test","createdAt":"","state":"ACTIVE","unlockedFiles":[]}""");

        await session1.LockAsync();

        var session2 = CreateSession();
        var result = await session2.BootAsync();
        Assert.True(result.IsSuccess);
        Assert.Equal(AppState.Recovery, session2.State);
    }

    // ── CreateVault ──

    [Fact]
    public async Task CreateVaultAsync_FromFirstRun_TransitionsToRunning()
    {
        var session = CreateSession();
        await session.BootAsync();
        Assert.Equal(AppState.FirstRun, session.State);

        var result = await session.CreateVaultAsync("my-password", ContractsAuthMode.Password);
        Assert.True(result.IsSuccess, $"创建 vault 应成功：{result.Message}");
        Assert.Equal(AppState.Running, session.State);
        Assert.True(File.Exists(_storage.VaultConfigPath));
    }

    [Fact]
    public async Task CreateVaultAsync_EmptyPassword_ReturnsInvalidArgument()
    {
        var session = CreateSession();
        await session.BootAsync();

        var result = await session.CreateVaultAsync("", ContractsAuthMode.Password);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
        Assert.Equal(AppState.FirstRun, session.State); // 状态不变
    }

    [Fact]
    public async Task CreateVaultAsync_FromLocked_ReturnsUnauthorized()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("password", ContractsAuthMode.Password);
        await session.LockAsync();

        var result = await session.CreateVaultAsync("new-password", ContractsAuthMode.Password);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, result.ErrorCode);
    }

    // ── Unlock ──

    [Fact]
    public async Task UnlockAsync_ValidPassword_TransitionsToRunning()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("correct-password", ContractsAuthMode.Password);
        await session.LockAsync();
        Assert.Equal(AppState.Locked, session.State);

        var result = await session.UnlockAsync("correct-password");
        Assert.True(result.IsSuccess, $"解锁应成功：{result.Message}");
        Assert.Equal(AppState.Running, session.State);
    }

    [Fact]
    public async Task UnlockAsync_WrongPassword_ReturnsInvalidPassword()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("correct-password", ContractsAuthMode.Password);
        await session.LockAsync();

        var result = await session.UnlockAsync("wrong-password");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidPassword, result.ErrorCode);
        Assert.Equal(AppState.Locked, session.State); // 状态不变
    }

    [Fact]
    public async Task UnlockAsync_FromRunning_ReturnsUnauthorized()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("password", ContractsAuthMode.Password);

        var result = await session.UnlockAsync("password"); // 已是 Running
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, result.ErrorCode);
    }

    // ── Lock ──

    [Fact]
    public async Task LockAsync_FromRunning_TransitionsToLocked()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("password", ContractsAuthMode.Password);

        await session.LockAsync();
        Assert.Equal(AppState.Locked, session.State);
    }

    [Fact]
    public async Task LockAndUnlock_WorksMultipleTimes()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("password", ContractsAuthMode.Password);

        for (int i = 0; i < 3; i++)
        {
            await session.LockAsync();
            Assert.Equal(AppState.Locked, session.State);

            var unlockResult = await session.UnlockAsync("password");
            Assert.True(unlockResult.IsSuccess);
            Assert.Equal(AppState.Running, session.State);
        }
    }

    // ── Shutdown ──

    [Fact]
    public async Task ShutdownAsync_FromRunning_TransitionsToLocked()
    {
        var session = CreateSession();
        await session.BootAsync();
        await session.CreateVaultAsync("password", ContractsAuthMode.Password);

        var result = await session.ShutdownAsync();
        Assert.True(result.IsSuccess, $"关闭应成功：{result.Message}");
        Assert.Equal(AppState.Locked, session.State);
    }

    // ── StateChanged 事件 ──

    [Fact]
    public async Task StateChanged_FiresOnEveryTransition()
    {
        var session = CreateSession();
        var states = new List<AppState>();
        session.StateChanged += (_, s) => states.Add(s);

        await session.BootAsync();             // Boot → FirstRun
        await session.CreateVaultAsync("pwd", ContractsAuthMode.Password); // FirstRun → Running
        await session.LockAsync();             // Running → Locked
        await session.UnlockAsync("pwd");      // Locked → Running
        await session.ShutdownAsync();         // Running → Locked

        Assert.Contains(AppState.FirstRun, states);
        Assert.Contains(AppState.Running, states);
        Assert.Contains(AppState.Locked, states);
    }

    // ── SessionId ──

    [Fact]
    public void SessionId_IsUniquePerInstance()
    {
        var s1 = CreateSession();
        var s2 = CreateSession();
        Assert.NotEqual(s1.SessionId, s2.SessionId);
    }
}
