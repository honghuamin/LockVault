using Microsoft.Data.Sqlite;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;
using LockVault.Storage.Database;

namespace LockVault.Services.FileVault;

/// <summary>
/// 文件保险箱服务 —— 原地加锁/解锁模式。
/// 临时工作区使用 vault 根目录下 workspace/&lt;sessionId&gt;/&lt;fileId&gt;/ 子目录，按文件隔离。
/// </summary>
public sealed class FileVaultService : IFileVaultService
{
    private readonly ICryptoService _crypto;
    private readonly IDatabaseFactory _dbFactory;
    private readonly IStorageService _storage;
    private readonly string _sessionId;

    // 跟踪已查看（已解密到工作区）文件的 ID，用于离开前的变更检测
    private readonly HashSet<string> _viewedFileIds = new();

    public FileVaultService(
        ICryptoService crypto,
        IDatabaseFactory dbFactory,
        IStorageService storage,
        string sessionId)
    {
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _sessionId = sessionId ?? throw new ArgumentNullException(nameof(sessionId));
    }

    /// <inheritdoc/>
    public async Task<Result<IReadOnlyList<VaultFileDto>>> ListAsync(CancellationToken ct = default)
    {
        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT Id, Name, OriginalPath, EncryptedFilePath, Status, Size, UpdatedAt
                FROM VaultFile ORDER BY UpdatedAt DESC
                """;

            var files = new List<VaultFileDto>();
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                files.Add(ToDto(reader));
            }
            return Result<IReadOnlyList<VaultFileDto>>.Ok(files);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<VaultFileDto>>.Fail(ErrorCode.IoFailure, ex.Message);
        }
    }

    /// <inheritdoc/>
    public async Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyword))
            return await ListAsync(ct);

        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT Id, Name, OriginalPath, EncryptedFilePath, Status, Size, UpdatedAt
                FROM VaultFile
                WHERE Name LIKE @kw
                ORDER BY UpdatedAt DESC
                """;
            cmd.Parameters.AddWithValue("@kw", $"%{keyword}%");

            var files = new List<VaultFileDto>();
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                files.Add(ToDto(reader));
            }
            return Result<IReadOnlyList<VaultFileDto>>.Ok(files);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<VaultFileDto>>.Fail(ErrorCode.IoFailure, ex.Message);
        }
    }

    // ── 添加并加锁 ──

    /// <inheritdoc/>
    public async Task<Result<VaultFileDto>> AddAndLockAsync(string sourcePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "源文件路径不能为空。");

        if (!File.Exists(sourcePath))
            return Result<VaultFileDto>.Fail(ErrorCode.NotFound, $"源文件不存在：{sourcePath}");

        if (await ExistsByPathAsync(sourcePath, ct))
            return Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, $"文件已存在于保险箱中：{sourcePath}");

        try
        {
            var fileName = Path.GetFileName(sourcePath);
            var fileDir = Path.GetDirectoryName(sourcePath)!;
            var fileInfo = new FileInfo(sourcePath);
            var size = fileInfo.Length;

            if (size > LockVaultConstants.MaxFileBytes)
                return Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument,
                    $"文件过大：{size} 字节，上限 {LockVaultConstants.MaxFileBytes} 字节。");

            var plaintext = await File.ReadAllBytesAsync(sourcePath, ct);
            var encResult = _crypto.EncryptLv(plaintext, LvContentType.Text);
            if (!encResult.IsSuccess)
                return Result<VaultFileDto>.Fail(encResult.ErrorCode, encResult.Message);

            var encryptedPath = Path.Combine(fileDir, fileName + LockVaultConstants.EncryptedFileExt);
            await File.WriteAllBytesAsync(encryptedPath, encResult.EnsureSuccess(), ct);

            File.Delete(sourcePath);

            var id = Guid.NewGuid().ToString("D");
            var now = DateTime.UtcNow.ToString("o");
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO VaultFile (Id, Name, OriginalPath, EncryptedFilePath, Size, Status, UpdatedAt)
                VALUES (@id, @name, @orig, @enc, @size, @status, @updatedAt)
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", fileName);
            cmd.Parameters.AddWithValue("@orig", sourcePath);
            cmd.Parameters.AddWithValue("@enc", encryptedPath);
            cmd.Parameters.AddWithValue("@size", size);
            cmd.Parameters.AddWithValue("@status", VaultFileStatus.Locked.ToString());
            cmd.Parameters.AddWithValue("@updatedAt", now);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result<VaultFileDto>.Ok(new VaultFileDto(id, fileName, sourcePath,
                encryptedPath, VaultFileStatus.Locked, size, DateTime.UtcNow));
        }
        catch (IOException ex)
        {
            return Result<VaultFileDto>.Fail(ErrorCode.IoFailure, ex.Message);
        }
        catch (SqliteException ex)
        {
            return Result<VaultFileDto>.Fail(ErrorCode.IoFailure, $"数据库写入失败：{ex.Message}");
        }
    }

    // ── 加锁（Unlocked → Locked） ──

    /// <inheritdoc/>
    public async Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        var rowResult = await GetRowAsync(id, ct);
        if (!rowResult.IsSuccess)
            return Result<VaultFileDto>.Fail(rowResult.ErrorCode, rowResult.Message);

        var row = rowResult.Value!;
        if (row.Status != VaultFileStatus.Unlocked)
            return Result<VaultFileDto>.Fail(ErrorCode.FileAlreadyLocked,
                row.Status == VaultFileStatus.Locked ? "文件已是 Locked 状态。" : "仅 Unlocked 状态可以加锁。");

        var originalPath = row.OriginalPath;
        if (string.IsNullOrEmpty(originalPath) || !File.Exists(originalPath))
            return Result<VaultFileDto>.Fail(ErrorCode.NotFound,
                $"原文件不存在：{originalPath ?? "(OriginalPath 为空)"}");

        try
        {
            var plaintext = await File.ReadAllBytesAsync(originalPath, ct);
            var encResult = _crypto.EncryptLv(plaintext, LvContentType.Text);
            if (!encResult.IsSuccess)
                return Result<VaultFileDto>.Fail(encResult.ErrorCode, encResult.Message);

            var encryptedPath = originalPath + LockVaultConstants.EncryptedFileExt;
            await File.WriteAllBytesAsync(encryptedPath, encResult.EnsureSuccess(), ct);
            File.Delete(originalPath);

            var now = DateTime.UtcNow.ToString("o");
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE VaultFile
                SET EncryptedFilePath = @enc, Status = @status, UpdatedAt = @updatedAt
                WHERE Id = @id
                """;
            cmd.Parameters.AddWithValue("@enc", encryptedPath);
            cmd.Parameters.AddWithValue("@status", VaultFileStatus.Locked.ToString());
            cmd.Parameters.AddWithValue("@updatedAt", now);
            cmd.Parameters.AddWithValue("@id", id);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result<VaultFileDto>.Ok(new VaultFileDto(id, row.Name, originalPath,
                encryptedPath, VaultFileStatus.Locked, row.Size, DateTime.UtcNow));
        }
        catch (IOException ex)
        {
            return Result<VaultFileDto>.Fail(ErrorCode.IoFailure, $"加锁失败：{ex.Message}");
        }
    }

    // ── 解锁（Locked → Unlocked） ──

    /// <inheritdoc/>
    public async Task<Result<VaultFileDto>> UnlockAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        var rowResult = await GetRowAsync(id, ct);
        if (!rowResult.IsSuccess)
            return Result<VaultFileDto>.Fail(rowResult.ErrorCode, rowResult.Message);

        var row = rowResult.Value!;
        if (row.Status != VaultFileStatus.Locked)
            return Result<VaultFileDto>.Fail(ErrorCode.FileAlreadyLocked,
                row.Status == VaultFileStatus.Unlocked ? "文件已是 Unlocked 状态。" : "仅 Locked 状态可以解锁。");

        var lvPath = GetLvPath(row);

        try
        {
            var lvfBytes = await File.ReadAllBytesAsync(lvPath, ct);
            var decResult = _crypto.DecryptLv(lvfBytes);
            if (!decResult.IsSuccess)
                return Result<VaultFileDto>.Fail(decResult.ErrorCode, decResult.Message);

            var originalPath = row.OriginalPath ?? Path.Combine(Path.GetDirectoryName(lvPath)!, row.Name);
            await File.WriteAllBytesAsync(originalPath, decResult.EnsureSuccess().Plaintext, ct);

            File.Delete(lvPath);

            // 清理工作区副本（若有）
            _viewedFileIds.Remove(id);
            CleanupWorkspaceDir(id);

            var now = DateTime.UtcNow.ToString("o");
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            // 注意：DB 的 EncryptedFilePath 列有 NOT NULL 约束（见 Schema.cs）。
            // Unlocked 时 .lv 已删除，但此处仍保留原路径值以满足约束；DTO 层据 Status 返回 null。
            cmd.CommandText = """
                UPDATE VaultFile
                SET Status = @status, UpdatedAt = @updatedAt
                WHERE Id = @id
                """;
            cmd.Parameters.AddWithValue("@status", VaultFileStatus.Unlocked.ToString());
            cmd.Parameters.AddWithValue("@updatedAt", now);
            cmd.Parameters.AddWithValue("@id", id);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result<VaultFileDto>.Ok(new VaultFileDto(id, row.Name, originalPath,
                null, VaultFileStatus.Unlocked, row.Size, DateTime.UtcNow));
        }
        catch (IOException ex)
        {
            return Result<VaultFileDto>.Fail(ErrorCode.IoFailure, $"解锁失败：{ex.Message}");
        }
    }

    // ── 打开原目录 ──

    /// <inheritdoc/>
    public Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Task.FromResult(Result.Fail(ErrorCode.InvalidArgument, "ID 不能为空。"));

        var rowResult = GetRowAsync(id, ct).GetAwaiter().GetResult();
        if (!rowResult.IsSuccess)
            return Task.FromResult(Result.Fail(rowResult.ErrorCode, rowResult.Message));

        var row = rowResult.Value!;
        var target = row.Status == VaultFileStatus.Locked
            ? GetLvPath(row)
            : row.OriginalPath;

        if (string.IsNullOrEmpty(target))
            return Task.FromResult(Result.Fail(ErrorCode.NotFound, "无法确定文件路径。"));

        return Task.FromResult(OpenFolderFor(Path.GetDirectoryName(target)!));
    }

    // ── 打开解密目录（仅 Locked） ──

    /// <inheritdoc/>
    public async Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        var rowResult = await GetRowAsync(id, ct);
        if (!rowResult.IsSuccess)
            return Result.Fail(rowResult.ErrorCode, rowResult.Message);

        var row = rowResult.Value!;
        if (row.Status != VaultFileStatus.Locked)
            return Result.Fail(ErrorCode.FileAlreadyLocked, "仅 Locked 状态可以打开解密目录。");

        var wsDir = _storage.GetFileWorkspaceDir(_sessionId, id);
        var wsFilePath = Path.Combine(wsDir, row.Name);

        try
        {
            // 首次解密到工作区
            if (!File.Exists(wsFilePath))
            {
                var lvPath = GetLvPath(row);
                if (!File.Exists(lvPath))
                    return Result.Fail(ErrorCode.NotFound, $"加密文件不存在：{lvPath}");

                var lvfBytes = await File.ReadAllBytesAsync(lvPath, ct);
                var decResult = _crypto.DecryptLv(lvfBytes);
                if (!decResult.IsSuccess)
                    return Result.Fail(decResult.ErrorCode, decResult.Message);

                Directory.CreateDirectory(wsDir);
                await File.WriteAllBytesAsync(wsFilePath, decResult.EnsureSuccess().Plaintext, ct);

                // 仅在解密成功后记入已查看
                _viewedFileIds.Add(id);
            }

            return OpenFolderFor(wsDir);
        }
        catch (IOException ex)
        {
            return Result.Fail(ErrorCode.IoFailure, $"打开解密目录失败：{ex.Message}");
        }
    }

    // ── 移除 ──

    /// <inheritdoc/>
    public async Task<Result> RemoveAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        var rowResult = await GetRowAsync(id, ct);
        if (!rowResult.IsSuccess)
            return Result.Fail(rowResult.ErrorCode, rowResult.Message);

        var row = rowResult.Value!;
        _viewedFileIds.Remove(id);

        try
        {
            if (row.Status == VaultFileStatus.Locked)
            {
                var lvPath = GetLvPath(row);
                if (File.Exists(lvPath))
                {
                    var lvfBytes = await File.ReadAllBytesAsync(lvPath, ct);
                    var decResult = _crypto.DecryptLv(lvfBytes);
                    if (decResult.IsSuccess)
                    {
                        var originalPath = row.OriginalPath ?? Path.Combine(Path.GetDirectoryName(lvPath)!, row.Name);
                        await File.WriteAllBytesAsync(originalPath, decResult.EnsureSuccess().Plaintext, ct);
                    }
                    File.Delete(lvPath);
                }
            }

            CleanupWorkspaceDir(id);

            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM VaultFile WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result.Ok();
        }
        catch (IOException ex)
        {
            return Result.Fail(ErrorCode.IoFailure, $"移除失败：{ex.Message}");
        }
    }

    // ── 变更检测 ──

    /// <inheritdoc/>
    public async Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default)
    {
        foreach (var id in _viewedFileIds.ToArray())
        {
            var rowResult = await GetRowAsync(id, ct);
            if (!rowResult.IsSuccess) continue;

            var row = rowResult.Value!;
            if (row.Status != VaultFileStatus.Locked) continue; // Unlocked 不参与

            var wsDir = _storage.GetFileWorkspaceDir(_sessionId, id);
            var wsPath = Path.Combine(wsDir, row.Name);
            if (!File.Exists(wsPath)) continue;

            try
            {
                var lvPath = GetLvPath(row);
                if (!File.Exists(lvPath)) continue;

                var wsBytes = await File.ReadAllBytesAsync(wsPath, ct);
                var lvBytes = await File.ReadAllBytesAsync(lvPath, ct);
                var decResult = _crypto.DecryptLv(lvBytes);
                if (!decResult.IsSuccess) continue;

                if (!wsBytes.AsSpan().SequenceEqual(decResult.EnsureSuccess().Plaintext.AsSpan()))
                    return Result<bool>.Ok(true); // 发现变更，立即返回
            }
            catch
            {
                // 单个文件读取失败视为无变更，继续检查其它
            }
        }
        return Result<bool>.Ok(false);
    }

    // ── Auto-Sync ──

    /// <inheritdoc/>
    public async Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default)
    {
        foreach (var id in _viewedFileIds.ToArray())
        {
            var rowResult = await GetRowAsync(id, ct);
            if (!rowResult.IsSuccess) continue;

            var row = rowResult.Value!;
            if (row.Status != VaultFileStatus.Locked) continue;

            var wsDir = _storage.GetFileWorkspaceDir(_sessionId, id);
            var wsPath = Path.Combine(wsDir, row.Name);

            if (!File.Exists(wsPath)) continue;

            try
            {
                if (applyChanges)
                {
                    await ReEncryptAsync(row, wsPath, ct);
                }
                else
                {
                    // 丢弃修改：删除工作区副本
                    File.Delete(wsPath);
                }
            }
            catch
            {
                // 单个文件失败不阻塞整体流程
            }

            // 删除以文件 ID 命名的子目录
            CleanupWorkspaceDir(id);
        }

        // 全部同步完成后清空已查看列表
        _viewedFileIds.Clear();
    }

    // ── 辅助 ──

    private async Task<Result> ReEncryptAsync(VaultFileRow row, string wsPath, CancellationToken ct)
    {
        var plaintext = await File.ReadAllBytesAsync(wsPath, ct);
        var encResult = _crypto.EncryptLv(plaintext, LvContentType.Text);
        if (!encResult.IsSuccess)
            return Result.Fail(encResult.ErrorCode, encResult.Message);

        var lvPath = GetLvPath(row);
        await File.WriteAllBytesAsync(lvPath, encResult.EnsureSuccess(), ct);

        File.Delete(wsPath);
        return Result.Ok();
    }

    private void CleanupWorkspaceDir(string id)
    {
        try
        {
            var wsDir = _storage.GetFileWorkspaceDir(_sessionId, id);
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
        }
        catch { }
    }

    /// <summary>跨平台用资源管理器打开指定文件夹。</summary>
    private static Result OpenFolderFor(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return Result.Fail(ErrorCode.NotFound, $"目录不存在：{directory}");

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true,
            };
            System.Diagnostics.Process.Start(psi);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.IoFailure, $"打开目录失败：{ex.Message}");
        }
    }

    private async Task<bool> ExistsByPathAsync(string originalPath, CancellationToken ct)
    {
        using var conn = _dbFactory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM VaultFile WHERE OriginalPath = @path";
        cmd.Parameters.AddWithValue("@path", originalPath);
        var count = (long)(await cmd.ExecuteScalarAsync(ct))!;
        return count > 0;
    }

    private static string GetLvPath(VaultFileRow row)
    {
        return row.EncryptedFilePath ?? Path.Combine(
            Path.GetDirectoryName(row.OriginalPath!)!,
            row.Name + LockVaultConstants.EncryptedFileExt);
    }

    private static VaultFileDto ToDto(SqliteDataReader reader)
    {
        return new VaultFileDto(
            Id: reader.GetString(0),
            Name: reader.GetString(1),
            OriginalPath: reader.IsDBNull(2) ? null : reader.GetString(2),
            EncryptedPath: reader.IsDBNull(3) ? null : reader.GetString(3),
            Status: Enum.Parse<VaultFileStatus>(reader.GetString(4)),
            Size: reader.GetInt64(5),
            UpdatedAt: DateTime.Parse(reader.GetString(6)));
    }

    private async Task<Result<VaultFileRow>> GetRowAsync(string id, CancellationToken ct)
    {
        using var conn = _dbFactory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, OriginalPath, EncryptedFilePath, Size, Status, UpdatedAt
            FROM VaultFile WHERE Id = @id
            """;
        cmd.Parameters.AddWithValue("@id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return Result<VaultFileRow>.Fail(ErrorCode.NotFound, $"文件不存在：{id}");

        return Result<VaultFileRow>.Ok(new VaultFileRow(
            Id: reader.GetString(0),
            Name: reader.GetString(1),
            OriginalPath: reader.IsDBNull(2) ? null : reader.GetString(2),
            EncryptedFilePath: reader.IsDBNull(3) ? null : reader.GetString(3),
            Size: reader.GetInt64(4),
            Status: Enum.Parse<VaultFileStatus>(reader.GetString(5)),
            UpdatedAt: DateTime.Parse(reader.GetString(6))));
    }

    private sealed record VaultFileRow(
        string Id, string Name, string? OriginalPath, string? EncryptedFilePath,
        long Size, VaultFileStatus Status, DateTime UpdatedAt);
}
