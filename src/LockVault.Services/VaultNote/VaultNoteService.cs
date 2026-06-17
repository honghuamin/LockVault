using Microsoft.Data.Sqlite;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Storage.Database;

namespace LockVault.Services.VaultNote;

/// <summary>
/// VaultNote 服务实现。对应设计文档 V2 第 6 章。
/// 提供加密信息库的 CRUD + 搜索。内容始终以 LVF 加密存储。
/// </summary>
public sealed class VaultNoteService : IVaultNoteService
{
    private readonly ICryptoService _crypto;
    private readonly IDatabaseFactory _dbFactory;

    public VaultNoteService(ICryptoService crypto, IDatabaseFactory dbFactory)
    {
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
    }

    /// <inheritdoc/>
    public async Task<Result<IReadOnlyList<VaultNoteDto>>> ListAsync(string? nameFilter, CancellationToken ct = default)
    {
        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();

            if (string.IsNullOrWhiteSpace(nameFilter))
            {
                cmd.CommandText = "SELECT Id, Name, Type, CreatedAt, UpdatedAt FROM VaultNote ORDER BY UpdatedAt DESC";
            }
            else
            {
                cmd.CommandText = "SELECT Id, Name, Type, CreatedAt, UpdatedAt FROM VaultNote WHERE Name LIKE @filter ORDER BY UpdatedAt DESC";
                cmd.Parameters.AddWithValue("@filter", $"%{nameFilter}%");
            }

            var notes = new List<VaultNoteDto>();
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                notes.Add(new VaultNoteDto(
                    Id: reader.GetString(0),
                    Name: reader.GetString(1),
                    Type: (LvContentType)reader.GetInt32(2),
                    ContentPreview: null, // 列表不返回明文
                    CreatedAt: DateTime.Parse(reader.GetString(3)),
                    UpdatedAt: DateTime.Parse(reader.GetString(4))));
            }

            return Result<IReadOnlyList<VaultNoteDto>>.Ok(notes);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<VaultNoteDto>>.Fail(ErrorCode.IoFailure, $"数据库查询失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public async Task<Result<VaultNoteDto>> CreateAsync(
        string name, string content, LvContentType type, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result<VaultNoteDto>.Fail(ErrorCode.InvalidArgument, "名称不能为空。");

        var encResult = _crypto.EncryptLv(System.Text.Encoding.UTF8.GetBytes(content), type);
        if (!encResult.IsSuccess)
            return Result<VaultNoteDto>.Fail(encResult.ErrorCode, encResult.Message);

        var encryptedContent = encResult.EnsureSuccess();
        var id = Guid.NewGuid().ToString("D");
        var now = DateTime.UtcNow.ToString("o");

        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO VaultNote (Id, Name, Type, EncryptedContent, CreatedAt, UpdatedAt)
                VALUES (@id, @name, @type, @content, @createdAt, @updatedAt)
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@type", (int)type);
            cmd.Parameters.AddWithValue("@content", encryptedContent);
            cmd.Parameters.AddWithValue("@createdAt", now);
            cmd.Parameters.AddWithValue("@updatedAt", now);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result<VaultNoteDto>.Ok(new VaultNoteDto(id, name, type, null, DateTime.UtcNow, DateTime.UtcNow));
        }
        catch (SqliteException ex)
        {
            return Result<VaultNoteDto>.Fail(ErrorCode.IoFailure, $"创建笔记失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public async Task<Result<VaultNoteDto>> UpdateAsync(
        string id, string? name, string? content, LvContentType? type, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result<VaultNoteDto>.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        try
        {
            // 先获取现有记录
            var existing = await GetByIdAsync(id, ct);
            if (!existing.IsSuccess)
                return Result<VaultNoteDto>.Fail(existing.ErrorCode, existing.Message);

            var note = existing.Value!;
            var now = DateTime.UtcNow.ToString("o");
            var newName = name ?? note.Name;
            var newType = type ?? note.Type;

            byte[]? newEncryptedContent = null;
            if (content != null)
            {
                var encResult = _crypto.EncryptLv(System.Text.Encoding.UTF8.GetBytes(content), newType);
                if (!encResult.IsSuccess)
                    return Result<VaultNoteDto>.Fail(encResult.ErrorCode, encResult.Message);
                newEncryptedContent = encResult.EnsureSuccess();
            }

            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();

            if (newEncryptedContent != null)
            {
                cmd.CommandText = """
                    UPDATE VaultNote SET Name = @name, Type = @type, EncryptedContent = @content, UpdatedAt = @updatedAt
                    WHERE Id = @id
                    """;
                cmd.Parameters.AddWithValue("@content", newEncryptedContent);
            }
            else
            {
                cmd.CommandText = """
                    UPDATE VaultNote SET Name = @name, Type = @type, UpdatedAt = @updatedAt
                    WHERE Id = @id
                    """;
            }

            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", newName);
            cmd.Parameters.AddWithValue("@type", (int)newType);
            cmd.Parameters.AddWithValue("@updatedAt", now);
            await cmd.ExecuteNonQueryAsync(ct);

            return Result<VaultNoteDto>.Ok(new VaultNoteDto(id, newName, newType, null, DateTime.UtcNow, DateTime.UtcNow));
        }
        catch (SqliteException ex)
        {
            return Result<VaultNoteDto>.Fail(ErrorCode.IoFailure, $"更新笔记失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public async Task<Result> DeleteAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM VaultNote WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);

            var rows = await cmd.ExecuteNonQueryAsync(ct);
            return rows > 0
                ? Result.Ok()
                : Result.Fail(ErrorCode.NotFound, $"笔记不存在：{id}");
        }
        catch (SqliteException ex)
        {
            return Result.Fail(ErrorCode.IoFailure, $"删除笔记失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public async Task<Result<string>> DecryptContentAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Result<string>.Fail(ErrorCode.InvalidArgument, "ID 不能为空。");

        try
        {
            using var conn = _dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT EncryptedContent FROM VaultNote WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);

            var result = await cmd.ExecuteScalarAsync(ct);
            if (result == null || result == DBNull.Value)
                return Result<string>.Fail(ErrorCode.NotFound, $"笔记不存在：{id}");

            var encryptedContent = (byte[])result;
            var decResult = _crypto.DecryptLv(encryptedContent);
            if (!decResult.IsSuccess)
                return Result<string>.Fail(decResult.ErrorCode, decResult.Message);

            var plaintext = System.Text.Encoding.UTF8.GetString(decResult.EnsureSuccess().Plaintext);
            return Result<string>.Ok(plaintext);
        }
        catch (SqliteException ex)
        {
            return Result<string>.Fail(ErrorCode.IoFailure, $"解密笔记失败：{ex.Message}");
        }
    }

    // ── 辅助 ──

    private async Task<Result<VaultNoteDto>> GetByIdAsync(string id, CancellationToken ct)
    {
        using var conn = _dbFactory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, Type, CreatedAt, UpdatedAt FROM VaultNote WHERE Id = @id";
        cmd.Parameters.AddWithValue("@id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return Result<VaultNoteDto>.Fail(ErrorCode.NotFound, $"笔记不存在：{id}");

        return Result<VaultNoteDto>.Ok(new VaultNoteDto(
            Id: reader.GetString(0),
            Name: reader.GetString(1),
            Type: (LvContentType)reader.GetInt32(2),
            ContentPreview: null,
            CreatedAt: DateTime.Parse(reader.GetString(3)),
            UpdatedAt: DateTime.Parse(reader.GetString(4))));
    }
}
