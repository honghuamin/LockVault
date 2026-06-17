using LockVault.Contracts;
using LockVault.Contracts.Storage;
using LockVault.Storage;

namespace LockVault.Storage.Tests;

/// <summary>
/// StorageService 单元测试。覆盖设计文档 V2 第 5 章核心逻辑。
/// </summary>
public class StorageServiceTests : IDisposable
{
    private readonly string _tempDir;

    public StorageServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"LockVault-Test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private StorageService CreateService()
    {
        return new StorageService(_tempDir);
    }

    // ── 路径解析 ──

    [Fact]
    public void VaultConfigPath_ReturnsConfigFileInVaultRoot()
    {
        var service = CreateService();
        Assert.Equal(Path.Combine(_tempDir, LockVaultConstants.ConfigFileName), service.VaultConfigPath);
    }

    [Fact]
    public void DatabasePath_ReturnsDbFileInVaultRoot()
    {
        var service = CreateService();
        Assert.Equal(Path.Combine(_tempDir, LockVaultConstants.DatabaseFileName), service.DatabasePath);
    }

    [Fact]
    public void JournalPath_ReturnsJournalFileInVaultRoot()
    {
        var service = CreateService();
        Assert.Equal(Path.Combine(_tempDir, LockVaultConstants.JournalFileName), service.JournalPath);
    }

    [Fact]
    public void EncryptedFileDir_ReturnsFilesSubdirectory()
    {
        var service = CreateService();
        Assert.Equal(Path.Combine(_tempDir, "files"), service.EncryptedFileDir);
    }

    [Fact]
    public void GetWorkspaceDir_ReturnsVaultSubdirectoryWithSessionId()
    {
        var service = CreateService();
        var sessionId = "abc-123";
        var workspaceDir = service.GetWorkspaceDir(sessionId);

        Assert.Contains("LockVault", workspaceDir);
        Assert.Contains(sessionId, workspaceDir);
        Assert.StartsWith(_tempDir, workspaceDir);
    }

    [Fact]
    public void GetFileWorkspaceDir_ReturnsSubdirectoryPerFile()
    {
        var service = CreateService();
        var sessionId = "abc-123";
        var fileId = "file-guid";
        var result = service.GetFileWorkspaceDir(sessionId, fileId);

        Assert.StartsWith(_tempDir, result);
        Assert.EndsWith(fileId, result);
    }

    [Fact]
    public void GetWorkspaceDir_EmptySessionId_ThrowsArgumentException()
    {
        var service = CreateService();
        Assert.Throws<ArgumentException>(() => service.GetWorkspaceDir(""));
    }

    // ── 配置读写 ──

    [Fact]
    public async Task SaveConfigAsync_WritesValidJson()
    {
        var service = CreateService();
        var config = new VaultConfig
        {
            VaultId = "test-vault-id",
            DeviceId = "test-device-id",
        };

        var saveResult = await service.SaveConfigAsync(config);
        Assert.True(saveResult.IsSuccess, $"保存应成功：{saveResult.Message}");
        Assert.True(File.Exists(service.VaultConfigPath));
    }

    [Fact]
    public async Task SaveAndLoad_RoundTrip_PreservesData()
    {
        var service = CreateService();
        var original = new VaultConfig
        {
            SchemaVersion = 1,
            VaultVersion = 1,
            VaultId = "vault-001",
            DeviceId = "device-001",
            Storage = new StorageConfig { Mode = "portable", DbPath = "vault.db" },
            Security = new SecurityConfig { AutoUnlock = false, IdleLockMinutes = 5 },
            Clipboard = new ClipboardConfig { Enabled = true, AutoDecrypt = false },
        };
        original.Crypto.Salt = "test-salt-base64";
        original.Crypto.EncryptedMasterKey = "test-key-base64";

        var saveResult = await service.SaveConfigAsync(original);
        Assert.True(saveResult.IsSuccess);

        var loadResult = await service.LoadConfigAsync();
        Assert.True(loadResult.IsSuccess);
        var loaded = loadResult.EnsureSuccess();

        Assert.Equal(original.VaultId, loaded.VaultId);
        Assert.Equal(original.DeviceId, loaded.DeviceId);
        Assert.Equal(original.Storage.Mode, loaded.Storage.Mode);
        Assert.Equal(original.Storage.DbPath, loaded.Storage.DbPath);
        Assert.Equal(original.Security.IdleLockMinutes, loaded.Security.IdleLockMinutes);
        Assert.Equal(original.Clipboard.AutoDecrypt, loaded.Clipboard.AutoDecrypt);
        Assert.Equal(original.Crypto.Salt, loaded.Crypto.Salt);
        Assert.Equal(original.Crypto.EncryptedMasterKey, loaded.Crypto.EncryptedMasterKey);
    }

    [Fact]
    public async Task LoadConfigAsync_FileNotExists_ReturnsConfigMissing()
    {
        var service = CreateService();
        var result = await service.LoadConfigAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigMissing, result.ErrorCode);
    }

    [Fact]
    public async Task LoadConfigAsync_InvalidJson_ReturnsConfigInvalid()
    {
        var service = CreateService();
        await File.WriteAllTextAsync(service.VaultConfigPath, "{ invalid json }");

        var result = await service.LoadConfigAsync();
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.ErrorCode);
    }

    [Fact]
    public async Task SaveConfigAsync_CreatesDirectoryIfMissing()
    {
        // 删除临时目录以测试自动创建
        Directory.Delete(_tempDir, recursive: true);
        var service = CreateService(); // 构造函数不创建目录

        var result = await service.SaveConfigAsync(new VaultConfig());
        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(service.VaultConfigPath));
    }

    // ── ResolveVaultRoot ──

    [Fact]
    public void ResolveVaultRoot_Portable_ReturnsAppContextBaseDirectory()
    {
        var storage = new StorageConfig { Mode = "portable" };
        var root = StorageService.ResolveVaultRoot(storage);
        Assert.Equal(AppContext.BaseDirectory, root);
    }

    [Fact]
    public void ResolveVaultRoot_System_ReturnsSystemAppDataDirectory()
    {
        var storage = new StorageConfig { Mode = "system" };
        var root = StorageService.ResolveVaultRoot(storage);
        Assert.Contains("LockVault", root);
        Assert.NotEqual(AppContext.BaseDirectory, root);
    }

    [Fact]
    public void ResolveVaultRoot_Custom_ReturnsSpecifiedDirectory()
    {
        var customPath = Path.Combine(_tempDir, "custom-vault");
        var storage = new StorageConfig { Mode = "custom", Directory = customPath };
        var root = StorageService.ResolveVaultRoot(storage);
        Assert.Equal(customPath, root);
    }

    [Fact]
    public void ResolveVaultRoot_CustomWithoutDirectory_ThrowsArgumentException()
    {
        var storage = new StorageConfig { Mode = "custom", Directory = "" };
        Assert.Throws<ArgumentException>(() => StorageService.ResolveVaultRoot(storage));
    }

    [Fact]
    public void ResolveVaultRoot_InvalidMode_ThrowsArgumentException()
    {
        var storage = new StorageConfig { Mode = "invalid" };
        Assert.Throws<ArgumentException>(() => StorageService.ResolveVaultRoot(storage));
    }

    [Fact]
    public void ResolveVaultRoot_NullMode_DefaultsToPortable()
    {
        var storage = new StorageConfig { Mode = null! };
        var root = StorageService.ResolveVaultRoot(storage);
        Assert.Equal(AppContext.BaseDirectory, root);
    }
}
