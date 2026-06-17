using System.Text.Json;
using LockVault.Contracts;
using LockVault.Contracts.Storage;

namespace LockVault.Storage;

/// <summary>
/// 存储与路径管理服务实现。对应设计文档 V2 第 5 章。
/// 构造函数接收 vault 根目录（由外部按 storage.mode 解析）。
/// </summary>
public sealed class StorageService : IStorageService
{
    private readonly string _vaultRoot;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// 创建存储服务。
    /// </summary>
    /// <param name="vaultRootDirectory">vault 根目录（绝对路径）。外部根据 storage.mode 解析此路径。</param>
    public StorageService(string vaultRootDirectory)
    {
        _vaultRoot = vaultRootDirectory ?? throw new ArgumentNullException(nameof(vaultRootDirectory));
    }

    /// <inheritdoc/>
    public string VaultConfigPath => Path.Combine(_vaultRoot, LockVaultConstants.ConfigFileName);

    /// <inheritdoc/>
    public string DatabasePath => Path.Combine(_vaultRoot, LockVaultConstants.DatabaseFileName);

    /// <inheritdoc/>
    public string JournalPath => Path.Combine(_vaultRoot, LockVaultConstants.JournalFileName);

    /// <inheritdoc/>
    public string EncryptedFileDir => Path.Combine(_vaultRoot, "files");

    /// <inheritdoc/>
    public string GetWorkspaceDir(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new ArgumentException("sessionId cannot be empty.", nameof(sessionId));

        // Workspace under vault root, not system temp
        return Path.Combine(_vaultRoot, "workspace", sessionId);
    }

    /// <summary>Get the subdirectory for a specific file's workspace.</summary>
    public string GetFileWorkspaceDir(string sessionId, string fileId)
    {
        return Path.Combine(GetWorkspaceDir(sessionId), fileId);
    }

    /// <inheritdoc/>
    public async Task<Result<VaultConfig>> LoadConfigAsync(CancellationToken ct = default)
    {
        if (!File.Exists(VaultConfigPath))
            return Result<VaultConfig>.Fail(ErrorCode.ConfigMissing, $"配置文件不存在：{VaultConfigPath}");

        try
        {
            var json = await File.ReadAllTextAsync(VaultConfigPath, ct);
            var config = JsonSerializer.Deserialize<VaultConfig>(json, JsonOptions);
            if (config == null)
                return Result<VaultConfig>.Fail(ErrorCode.ConfigInvalid, "配置文件内容为空或无法解析。");

            return Result<VaultConfig>.Ok(config);
        }
        catch (JsonException ex)
        {
            return Result<VaultConfig>.Fail(ErrorCode.ConfigInvalid, $"配置文件 JSON 解析失败：{ex.Message}");
        }
        catch (IOException ex)
        {
            return Result<VaultConfig>.Fail(ErrorCode.IoFailure, $"读取配置文件失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public async Task<Result> SaveConfigAsync(VaultConfig config, CancellationToken ct = default)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));

        try
        {
            // 确保目录存在
            var dir = Path.GetDirectoryName(VaultConfigPath);
            if (dir != null) Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(config, JsonOptions);
            await File.WriteAllTextAsync(VaultConfigPath, json, ct);
            return Result.Ok();
        }
        catch (IOException ex)
        {
            return Result.Fail(ErrorCode.IoFailure, $"写入配置文件失败：{ex.Message}");
        }
    }

    // ── 静态工具方法 ──

    /// <summary>
    /// 根据 storage.mode 解析 vault 根目录。
    /// portable = AppContext.BaseDirectory；system = 平台数据目录；custom = 用户指定路径。
    /// </summary>
    public static string ResolveVaultRoot(StorageConfig storage)
    {
        var mode = storage.Mode?.ToLowerInvariant() ?? "portable";

        return mode switch
        {
            "portable" => AppContext.BaseDirectory,
            "system" => GetSystemVaultDir(),
            "custom" => string.IsNullOrEmpty(storage.Directory)
                ? throw new ArgumentException("custom 模式下必须提供 storage.directory。")
                : storage.Directory,
            _ => throw new ArgumentException($"不支持的存储模式：{storage.Mode}"),
        };
    }

    private static string GetSystemVaultDir()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LockVault");

        if (OperatingSystem.IsMacOS())
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "LockVault");

        // Linux / others
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdg))
            return Path.Combine(xdg, "LockVault");

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "LockVault");
    }
}
