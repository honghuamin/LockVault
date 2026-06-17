using System.Text;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Core.Crypto;
using LockVault.Services.VaultNote;
using LockVault.Storage.Database;
using Microsoft.Data.Sqlite;
using ContractsCryptoConfig = LockVault.Contracts.Crypto.CryptoConfig;

namespace LockVault.Services.Tests.VaultNote;

/// <summary>
/// VaultNoteService 集成测试。覆盖设计文档 V2 第 6 章核心 CRUD 与安全规则。
/// </summary>
public class VaultNoteServiceTests : IDisposable
{
    private readonly VaultNoteService _service;
    private readonly CryptoService _crypto;
    private readonly string _dbPath;

    public VaultNoteServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"LockVault-Test-VaultNote-{Guid.NewGuid():N}.db");

        // 初始化加密服务
        var config = new ContractsCryptoConfig();
        _crypto = new CryptoService();
        _crypto.CreateVault(config, "test-password");

        // 初始化数据库
        var dbFactory = new DatabaseFactory(_dbPath);
        dbFactory.CreateConnection().Dispose(); // 触发表创建

        _service = new VaultNoteService(_crypto, dbFactory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _crypto.Dispose();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    // ── Create ──

    [Fact]
    public async Task CreateAsync_ValidInput_ReturnsDto()
    {
        var result = await _service.CreateAsync("Test Note", "Hello, world!", LvContentType.Text);
        Assert.True(result.IsSuccess, $"创建应成功：{result.Message}");
        var note = result.EnsureSuccess();

        Assert.NotEmpty(note.Id);
        Assert.Equal("Test Note", note.Name);
    }

    [Fact]
    public async Task CreateAsync_EmptyName_ReturnsInvalidArgument()
    {
        var result = await _service.CreateAsync("", "content", LvContentType.Text);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public async Task CreateAsync_AllContentTypes()
    {
        foreach (LvContentType type in Enum.GetValues<LvContentType>())
        {
            var result = await _service.CreateAsync($"Type-{type}", "content", type);
            Assert.True(result.IsSuccess, $"类型 {type} 创建应成功：{result.Message}");
        }
    }

    // ── List ──

    [Fact]
    public async Task ListAsync_NoFilter_ReturnsAll()
    {
        await _service.CreateAsync("Note 1", "content1", LvContentType.Text);
        await _service.CreateAsync("Note 2", "content2", LvContentType.Text);

        var result = await _service.ListAsync(null);
        Assert.True(result.IsSuccess);
        var notes = result.EnsureSuccess();

        Assert.True(notes.Count >= 2);
    }

    [Fact]
    public async Task ListAsync_WithNameFilter_ReturnsMatching()
    {
        await _service.CreateAsync("Alpha", "content", LvContentType.Text);
        await _service.CreateAsync("Beta", "content", LvContentType.Text);
        await _service.CreateAsync("AlphaBeta", "content", LvContentType.Text);

        var result = await _service.ListAsync("Alpha");
        Assert.True(result.IsSuccess);
        var notes = result.EnsureSuccess();

        Assert.True(notes.Count >= 2); // "Alpha" and "AlphaBeta"
        Assert.All(notes, n => Assert.Contains("Alpha", n.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ListAsync_NoMatchingFilter_ReturnsEmpty()
    {
        await _service.CreateAsync("Alpha", "content", LvContentType.Text);

        var result = await _service.ListAsync("NonExistent");
        Assert.True(result.IsSuccess);
        var notes = result.EnsureSuccess();

        Assert.Empty(notes);
    }

    [Fact]
    public async Task ListAsync_DoesNotReturnPlaintextContent()
    {
        var createResult = await _service.CreateAsync("Secret", "TOP SECRET", LvContentType.Secret);
        Assert.True(createResult.IsSuccess);

        var listResult = await _service.ListAsync(null);
        Assert.True(listResult.IsSuccess);
        var notes = listResult.EnsureSuccess();

        var secretNote = notes.First(n => n.Name == "Secret");
        Assert.Null(secretNote.ContentPreview); // 列表不返回明文
    }

    // ── Update ──

    [Fact]
    public async Task UpdateAsync_UpdateName_PreservesContent()
    {
        var createResult = await _service.CreateAsync("Original", "secret content", LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var updateResult = await _service.UpdateAsync(id, "Renamed", null, null);
        Assert.True(updateResult.IsSuccess);
        Assert.Equal("Renamed", updateResult.EnsureSuccess().Name);

        // 验证内容未变
        var decResult = await _service.DecryptContentAsync(id);
        Assert.True(decResult.IsSuccess);
        Assert.Equal("secret content", decResult.EnsureSuccess());
    }

    [Fact]
    public async Task UpdateAsync_UpdateContent_ChangesContent()
    {
        var createResult = await _service.CreateAsync("Note", "old", LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var updateResult = await _service.UpdateAsync(id, null, "new content", LvContentType.Text);
        Assert.True(updateResult.IsSuccess);

        var decResult = await _service.DecryptContentAsync(id);
        Assert.True(decResult.IsSuccess);
        Assert.Equal("new content", decResult.EnsureSuccess());
    }

    [Fact]
    public async Task UpdateAsync_UpdateType_ChangesType()
    {
        var createResult = await _service.CreateAsync("Note", "content", LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var updateResult = await _service.UpdateAsync(id, null, null, LvContentType.Secret);
        Assert.True(updateResult.IsSuccess);
        Assert.Equal(LvContentType.Secret, updateResult.EnsureSuccess().Type);
    }

    [Fact]
    public async Task UpdateAsync_NonExistentId_ReturnsNotFound()
    {
        var result = await _service.UpdateAsync("non-existent-id", "NewName", null, null);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    // ── Delete ──

    [Fact]
    public async Task DeleteAsync_ExistingNote_ReturnsOk()
    {
        var createResult = await _service.CreateAsync("ToDelete", "content", LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var deleteResult = await _service.DeleteAsync(id);
        Assert.True(deleteResult.IsSuccess);

        // 验证已删除
        var listResult = await _service.ListAsync(null);
        Assert.DoesNotContain(listResult.EnsureSuccess(), n => n.Id == id);
    }

    [Fact]
    public async Task DeleteAsync_NonExistentId_ReturnsNotFound()
    {
        var result = await _service.DeleteAsync("non-existent-id");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task DeleteAsync_EmptyId_ReturnsInvalidArgument()
    {
        var result = await _service.DeleteAsync("");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    // ── Decrypt ──

    [Fact]
    public async Task DecryptContentAsync_ReturnsOriginalContent()
    {
        var original = "This is the secret message!";
        var createResult = await _service.CreateAsync("Secret", original, LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var decResult = await _service.DecryptContentAsync(id);
        Assert.True(decResult.IsSuccess);
        Assert.Equal(original, decResult.EnsureSuccess());
    }

    [Fact]
    public async Task DecryptContentAsync_NonExistentId_ReturnsNotFound()
    {
        var result = await _service.DecryptContentAsync("non-existent-id");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task DecryptContentAsync_UnicodeContent_Works()
    {
        var original = "你好，世界！🔐 Secret 💎";
        var createResult = await _service.CreateAsync("Unicode", original, LvContentType.Text);
        Assert.True(createResult.IsSuccess);
        var id = createResult.EnsureSuccess().Id;

        var decResult = await _service.DecryptContentAsync(id);
        Assert.True(decResult.IsSuccess);
        Assert.Equal(original, decResult.EnsureSuccess());
    }

    // ── 安全规则：内容不参与搜索 ──

    [Fact]
    public async Task ListAsync_SearchByName_DoesNotSearchByContent()
    {
        // 创建一条 name 普通、content 唯一的笔记
        await _service.CreateAsync("Common", "UniqueSecretKeyword", LvContentType.Text);
        await _service.CreateAsync("Another", "OtherContent", LvContentType.Text);

        // 按 content 中的关键词搜索 — 不应匹配（因为只搜索 Name）
        var result = await _service.ListAsync("UniqueSecretKeyword");
        Assert.True(result.IsSuccess);
        Assert.Empty(result.EnsureSuccess());
    }

    // ── SQL注入防护：参数化查询 ──

    [Fact]
    public async Task CreateAsync_NameWithSpecialChars_Works()
    {
        var result = await _service.CreateAsync("It's a test; DROP TABLE--", "content", LvContentType.Text);
        Assert.True(result.IsSuccess);

        // 验证表仍存在（未被删除）
        var listResult = await _service.ListAsync(null);
        Assert.True(listResult.IsSuccess);
    }
}
