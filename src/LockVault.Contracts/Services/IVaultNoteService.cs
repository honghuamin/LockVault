using LockVault.Contracts;
using LockVault.Contracts.Crypto;

namespace LockVault.Contracts.Services;

/// <summary>
/// 加密信息库（VaultNote）服务。对应设计文档 V2 第 6 章 §6.2。
/// 提供笔记的 CRUD + 搜索。Content 始终以 LVF 加密存储；Name 明文存储以便搜索。
/// </summary>
public interface IVaultNoteService
{
    /// <summary>
    /// 列出笔记（仅搜索 Name 列，不返回完整明文）。
    /// <paramref name="nameFilter"/> 为 null 或空白时返回全部。
    /// </summary>
    Task<Result<IReadOnlyList<VaultNoteDto>>> ListAsync(string? nameFilter, CancellationToken ct = default);

    /// <summary>
    /// 创建笔记。Content 被加密为 LVF 后存储；Name 明文存储。
    /// </summary>
    Task<Result<VaultNoteDto>> CreateAsync(string name, string content, LvContentType type, CancellationToken ct = default);

    /// <summary>
    /// 更新笔记。name/content/type 中仅非 null 的字段会被更新。
    /// </summary>
    Task<Result<VaultNoteDto>> UpdateAsync(string id, string? name, string? content, LvContentType? type, CancellationToken ct = default);

    /// <summary>
    /// 删除笔记（含加密内容）。
    /// </summary>
    Task<Result> DeleteAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 解密并返回笔记的明文内容。
    /// 与 ListAsync 分离，降低明文在列表渲染时的泄露面（决策 D20）。
    /// </summary>
    Task<Result<string>> DecryptContentAsync(string id, CancellationToken ct = default);
}
