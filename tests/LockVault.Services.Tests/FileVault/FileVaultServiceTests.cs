using System.Text;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Core.Crypto;
using LockVault.Services.FileVault;
using LockVault.Storage;
using LockVault.Storage.Database;
using Microsoft.Data.Sqlite;
using ContractsCryptoConfig = LockVault.Contracts.Crypto.CryptoConfig;

namespace LockVault.Services.Tests.FileVault;

/// <summary>
/// FileVaultService 集成测试 —— 原地加锁/解锁模型。
/// </summary>
public class FileVaultServiceTests : IDisposable
{
    private readonly string _vaultDir;
    private readonly string _sourceDir;
    private readonly FileVaultService _service;
    private readonly StorageService _storage;
    private readonly CryptoService _crypto;
    private const string SessionId = "test-session";

    public FileVaultServiceTests()
    {
        _vaultDir = Path.Combine(Path.GetTempPath(), $"LockVault-Test-FV-{Guid.NewGuid():N}");
        _sourceDir = Path.Combine(Path.GetTempPath(), $"LockVault-Test-Src-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_vaultDir);
        Directory.CreateDirectory(_sourceDir);

        var config = new ContractsCryptoConfig();
        _crypto = new CryptoService();
        _crypto.CreateVault(config, "test-password");

        _storage = new StorageService(_vaultDir);
        var dbFactory = new DatabaseFactory(_storage.DatabasePath);
        dbFactory.CreateConnection().Dispose();

        _service = new FileVaultService(_crypto, dbFactory, _storage, SessionId);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _crypto.Dispose();
        try { Directory.Delete(_vaultDir, recursive: true); } catch { }
        try { Directory.Delete(_sourceDir, recursive: true); } catch { }
    }

    private string CreateSourceFile(string name, string content)
    {
        var path = Path.Combine(_sourceDir, name);
        File.WriteAllText(path, content, Encoding.UTF8);
        return path;
    }

    // ── Add & Lock ──

    [Fact]
    public async Task AddAndLockAsync_ValidFile_CreatesLvAndDeletesOriginal()
    {
        var sourcePath = CreateSourceFile("doc.txt", "Hello, FileVault!");
        Assert.True(File.Exists(sourcePath));

        var result = await _service.AddAndLockAsync(sourcePath);
        Assert.True(result.IsSuccess, result.Message);
        var file = result.EnsureSuccess();

        Assert.NotEmpty(file.Id);
        Assert.Equal("doc.txt", file.Name);
        Assert.Equal(VaultFileStatus.Locked, file.Status);
        Assert.Equal(sourcePath + ".lv", file.EncryptedPath);

        Assert.False(File.Exists(sourcePath));
        Assert.True(File.Exists(sourcePath + ".lv"));
    }

    [Fact]
    public async Task AddAndLockAsync_NonExistentFile_ReturnsNotFound()
    {
        var result = await _service.AddAndLockAsync(Path.Combine(_sourceDir, "nonexistent.txt"));
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task AddAndLockAsync_EmptyPath_ReturnsInvalidArgument()
    {
        var result = await _service.AddAndLockAsync("");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public async Task AddAndLockAsync_DuplicatePath_ReturnsInvalidArgument()
    {
        var sourcePath = CreateSourceFile("dup.txt", "first");
        var r1 = await _service.AddAndLockAsync(sourcePath);
        Assert.True(r1.IsSuccess);

        File.WriteAllText(sourcePath, "second attempt");
        var r2 = await _service.AddAndLockAsync(sourcePath);
        Assert.False(r2.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, r2.ErrorCode);
    }

    // ── List / Search ──

    [Fact]
    public async Task ListAsync_ReturnsAddedFiles()
    {
        var p1 = CreateSourceFile("a.txt", "aaa");
        var p2 = CreateSourceFile("b.txt", "bbb");
        await _service.AddAndLockAsync(p1);
        await _service.AddAndLockAsync(p2);

        var result = await _service.ListAsync();
        Assert.True(result.IsSuccess);
        Assert.True(result.EnsureSuccess().Count >= 2);
    }

    [Fact]
    public async Task SearchAsync_WithKeyword_FiltersByName()
    {
        await _service.AddAndLockAsync(CreateSourceFile("report-2024.txt", "r1"));
        await _service.AddAndLockAsync(CreateSourceFile("report-2025.txt", "r2"));
        await _service.AddAndLockAsync(CreateSourceFile("invoice.txt", "i1"));

        var result = await _service.SearchAsync("report");
        Assert.True(result.IsSuccess);
        var list = result.EnsureSuccess();
        Assert.Equal(2, list.Count);
        Assert.All(list, f => Assert.Contains("report", f.Name));
    }

    [Fact]
    public async Task SearchAsync_EmptyKeyword_ReturnsAll()
    {
        await _service.AddAndLockAsync(CreateSourceFile("x1.txt", "a"));
        await _service.AddAndLockAsync(CreateSourceFile("x2.txt", "b"));

        var result = await _service.SearchAsync("");
        Assert.True(result.IsSuccess);
        Assert.True(result.EnsureSuccess().Count >= 2);
    }

    // ── Unlock / Lock 往返 ──

    [Fact]
    public async Task UnlockAsync_RestoresOriginalFile()
    {
        var sourcePath = CreateSourceFile("unlock-me.txt", "return me");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        var result = await _service.UnlockAsync(id);
        Assert.True(result.IsSuccess, result.Message);
        var fileDto = result.EnsureSuccess();
        Assert.Equal(VaultFileStatus.Unlocked, fileDto.Status);
        Assert.Null(fileDto.EncryptedPath);

        Assert.True(File.Exists(sourcePath));
        Assert.False(File.Exists(sourcePath + ".lv"));
    }

    [Fact]
    public async Task UnlockAsync_AlreadyUnlocked_ReturnsError()
    {
        var sourcePath = CreateSourceFile("unlocked.txt", "already");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        await _service.UnlockAsync(id);
        var second = await _service.UnlockAsync(id);
        Assert.False(second.IsSuccess);
    }

    [Fact]
    public async Task LockAsync_UnlockedFile_ReEncryptsAndDeletesOriginal()
    {
        var sourcePath = CreateSourceFile("relock.txt", "will be relocked");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        await _service.UnlockAsync(id);
        // 此时明文存在，.lv 已删
        Assert.True(File.Exists(sourcePath));

        var result = await _service.LockAsync(id);
        Assert.True(result.IsSuccess, result.Message);
        var dto = result.EnsureSuccess();
        Assert.Equal(VaultFileStatus.Locked, dto.Status);
        Assert.NotNull(dto.EncryptedPath);

        // 明文删除，.lv 重新生成
        Assert.False(File.Exists(sourcePath));
        Assert.True(File.Exists(sourcePath + ".lv"));
    }

    [Fact]
    public async Task LockAsync_AlreadyLocked_ReturnsError()
    {
        var sourcePath = CreateSourceFile("still-locked.txt", "x");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        var result = await _service.LockAsync(id);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileAlreadyLocked, result.ErrorCode);
    }

    // ── Remove ──

    [Fact]
    public async Task RemoveAsync_LockedFile_RestoresAndDeletes()
    {
        var sourcePath = CreateSourceFile("remove-me.txt", "bye");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        var result = await _service.RemoveAsync(id);
        Assert.True(result.IsSuccess);

        Assert.True(File.Exists(sourcePath));
        Assert.False(File.Exists(sourcePath + ".lv"));
        var list = await _service.ListAsync();
        Assert.DoesNotContain(list.EnsureSuccess(), f => f.Id == id);
    }

    [Fact]
    public async Task RemoveAsync_UnlockedFile_KeepsOriginal()
    {
        var sourcePath = CreateSourceFile("keep-me.txt", "keep");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;
        await _service.UnlockAsync(id);

        var result = await _service.RemoveAsync(id);
        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(sourcePath));
        var list = await _service.ListAsync();
        Assert.DoesNotContain(list.EnsureSuccess(), f => f.Id == id);
    }

    // ── 打开解密目录（解密到工作区） ──

    [Fact]
    public async Task OpenDecryptedDirAsync_FirstCall_DecryptsToWorkspace()
    {
        // 在 CI/无头环境 Process.Start 可能失败，但工作区副本应已生成
        var sourcePath = CreateSourceFile("peek.txt", "peek content");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        try { await _service.OpenDecryptedDirAsync(id); }
        catch { /* Process.Start 在某些环境抛异常，忽略；关注工作区副本 */ }

        var wsDir = _storage.GetFileWorkspaceDir(SessionId, id);
        var wsFile = Path.Combine(wsDir, "peek.txt");
        Assert.True(File.Exists(wsFile));
        var content = await File.ReadAllTextAsync(wsFile);
        Assert.Equal("peek content", content);
    }

    [Fact]
    public async Task OpenDecryptedDirAsync_Unlocked_ReturnsError()
    {
        var sourcePath = CreateSourceFile("uo.txt", "u");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;
        await _service.UnlockAsync(id);

        var result = await _service.OpenDecryptedDirAsync(id);
        Assert.False(result.IsSuccess);
    }

    // ── 变更检测 ──

    [Fact]
    public async Task HasUnsyncedChangesAsync_ModifiedWorkspace_ReturnsTrue()
    {
        var sourcePath = CreateSourceFile("dirty.txt", "clean");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        try { await _service.OpenDecryptedDirAsync(id); }
        catch { }

        // 修改工作区副本
        var wsDir = _storage.GetFileWorkspaceDir(SessionId, id);
        await File.WriteAllTextAsync(Path.Combine(wsDir, "dirty.txt"), "dirty!");

        var result = await _service.HasUnsyncedChangesAsync();
        Assert.True(result.IsSuccess);
        Assert.True(result.EnsureSuccess());
    }

    [Fact]
    public async Task HasUnsyncedChangesAsync_Unmodified_ReturnsFalse()
    {
        var sourcePath = CreateSourceFile("clean.txt", "unchanged");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        try { await _service.OpenDecryptedDirAsync(id); }
        catch { }

        var result = await _service.HasUnsyncedChangesAsync();
        Assert.True(result.IsSuccess);
        Assert.False(result.EnsureSuccess());
    }

    [Fact]
    public async Task HasUnsyncedChangesAsync_NoViewedFiles_ReturnsFalse()
    {
        var sourcePath = CreateSourceFile("never-viewed.txt", "x");
        await _service.AddAndLockAsync(sourcePath);

        var result = await _service.HasUnsyncedChangesAsync();
        Assert.True(result.IsSuccess);
        Assert.False(result.EnsureSuccess());
    }

    // ── AutoSync ──

    [Fact]
    public async Task AutoSyncAsync_ApplyChanges_ReEncryptsAndCleansWorkspace()
    {
        var sourcePath = CreateSourceFile("sync1.txt", "original");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        try { await _service.OpenDecryptedDirAsync(id); }
        catch { }

        var wsDir = _storage.GetFileWorkspaceDir(SessionId, id);
        var wsFile = Path.Combine(wsDir, "sync1.txt");
        await File.WriteAllTextAsync(wsFile, "synced content");

        await _service.AutoSyncAsync(applyChanges: true);

        // 工作区副本已清理
        Assert.False(File.Exists(wsFile));

        // .lv 已更新：重新解密验证
        var lvPath = sourcePath + ".lv";
        var lvBytes = await File.ReadAllBytesAsync(lvPath);
        var dec = _crypto.DecryptLv(lvBytes);
        Assert.Equal("synced content", Encoding.UTF8.GetString(dec.EnsureSuccess().Plaintext));
    }

    [Fact]
    public async Task AutoSyncAsync_DiscardChanges_KeepsLvAndClearsWorkspace()
    {
        var sourcePath = CreateSourceFile("sync2.txt", "keep me");
        var addResult = await _service.AddAndLockAsync(sourcePath);
        var id = addResult.EnsureSuccess().Id;

        try { await _service.OpenDecryptedDirAsync(id); }
        catch { }

        var wsDir = _storage.GetFileWorkspaceDir(SessionId, id);
        var wsFile = Path.Combine(wsDir, "sync2.txt");
        await File.WriteAllTextAsync(wsFile, "should be discarded");

        await _service.AutoSyncAsync(applyChanges: false);

        Assert.False(File.Exists(wsFile));

        // .lv 仍是原始内容（加密可能加 BOM，trim 后再比较）
        var lvPath = sourcePath + ".lv";
        var lvBytes = await File.ReadAllBytesAsync(lvPath);
        var dec = _crypto.DecryptLv(lvBytes);
        var result = Encoding.UTF8.GetString(dec.EnsureSuccess().Plaintext).TrimStart('\uFEFF');
        Assert.Equal("keep me", result);
    }
}
