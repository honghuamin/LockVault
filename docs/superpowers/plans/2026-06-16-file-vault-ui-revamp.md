# 文件保险箱（FileVault）UI 改造 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 superpowers:subagent-driven-development（推荐）或 superpowers:executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 改造 FileVault 页面：进入即显示列表、条目按钮改为「打开原目录/打开解密目录/Unlock-Lock/Remove」、新增离开检查与三选一确认、顶部搜索框。

**架构：** 服务层（`FileVaultService`）新增 `LockAsync`/`OpenOriginalDirAsync`/`OpenDecryptedDirAsync`/`SearchAsync`/`HasUnsyncedChangesAsync`，并把 `AutoSyncAsync` 改为带 `applyChanges` 参数。移除 `ViewAsync`/`UpdateAsync`。VM 层加搜索与三选一离开检查；MainViewModel 导航/锁定前拦截；MainWindow 拦截关闭事件。

**技术栈：** .NET 8、Avalonia 11、CommunityToolkit.Mvvm（Source Generator 的 `[ObservableProperty]`/`[RelayCommand]`）、xUnit、SQLite。

**参考设计文档：** `docs/superpowers/specs/2026-06-16-file-vault-ui-revamp-design.md`

**测试命令（项目无 .sln，直接跑各 csproj）：**
- 服务测试：`dotnet test src\LockVault.Services.Tests\LockVault.Services.Tests.csproj`（路径为 `tests\LockVault.Services.Tests\...`，见下方精确路径）
- UI 测试：`dotnet test tests\LockVault.UI.Tests\LockVault.UI.Tests.csproj`
- 整体编译验证：`dotnet build src\LockVault.UI\LockVault.UI.csproj`

> **路径说明：** 所有源码相对路径基于仓库根 `LockVault/`。例如 `src/LockVault.Services/FileVault/FileVaultService.cs` 即 `D:\Code\ai-test\LockVault\src\LockVault.Services\FileVault\FileVaultService.cs`。服务测试文件路径为 `tests/LockVault.Services.Tests/FileVault/FileVaultServiceTests.cs`。

---

## 文件结构

**Contracts 层（接口/DTO）：**
- 修改 `src/LockVault.Contracts/Dtos/VaultFileDto.cs` — 新增 `EncryptedPath` 字段与 `IsLocked`/`IsUnlocked` 便捷属性
- 修改 `src/LockVault.Contracts/Services/IFileVaultService.cs` — 新增 6 个方法、移除 2 个方法

**Services 层（实现）：**
- 修改 `src/LockVault.Services/FileVault/FileVaultService.cs` — 实现新接口、移除旧实现、改造 `AutoSyncAsync`

**UI 层（VM/View）：**
- 修改 `src/LockVault.UI/ViewModels/FileVaultViewModel.cs` — 搜索属性、新命令、`CheckBeforeLeaveAsync`、`ActivateAsync`
- 修改 `src/LockVault.UI/Views/FileVaultView.axaml` — 顶部搜索栏、条目按钮按状态切换
- 修改 `src/LockVault.UI/ViewModels/MainViewModel.cs` — 导航/锁定拦截、FileVault 激活
- 修改 `src/LockVault.UI/MainWindow.axaml.cs` — 拦截 Closing 事件
- 创建 `src/LockVault.UI/Views/ConfirmDialog.axaml` + `.cs` — 三选一确认对话框
- 修改 `src/LockVault.UI/Services/DialogService.cs`（新建）— 弹窗抽象，便于 VM 调用与测试

**测试：**
- 修改 `tests/LockVault.Services.Tests/FileVault/FileVaultServiceTests.cs` — 删除 View/Update 测试、新增 Lock/搜索/变更检测等测试
- 创建 `tests/LockVault.UI.Tests/FileVault/CheckBeforeLeaveTests.cs` — VM 离开检查的纯逻辑测试

---

## 任务 1：扩展 VaultFileDto

**文件：**
- 修改：`src/LockVault.Contracts/Dtos/VaultFileDto.cs`

VaultFileDto 当前是 record，仅含 `OriginalPath`。UI 层的「打开原目录」在 Locked 时需要 `.lv` 路径、在 Unlocked 时需要 `OriginalPath`，因此需要把 `EncryptedFilePath` 也带到 DTO。同时为 XAML 按钮显隐提供便捷布尔属性（避免 Converter）。

- [ ] **步骤 1：修改 VaultFileDto**

将 `src/LockVault.Contracts/Dtos/VaultFileDto.cs` 全文替换为：

```csharp
namespace LockVault.Contracts;

/// <summary>
/// VaultFile 的数据传输对象。对应设计文档 V2 §3.6 与 §7.3。
/// </summary>
/// <param name="Id">Guid 字符串。</param>
/// <param name="Name">文件名（明文）。</param>
/// <param name="OriginalPath">入库前原路径（可选）。</param>
/// <param name="EncryptedPath">.lv 加密文件路径（Locked 时存在，Unlocked 时为 null）。</param>
/// <param name="Status">文件状态。</param>
/// <param name="Size">文件大小（字节）。</param>
/// <param name="UpdatedAt">更新时间（ISO8601 UTC）。</param>
public sealed record VaultFileDto(
    string Id,
    string Name,
    string? OriginalPath,
    string? EncryptedPath,
    VaultFileStatus Status,
    long Size,
    DateTime UpdatedAt)
{
    /// <summary>是否处于 Locked 状态（供 XAML 按钮显隐绑定，避免 Converter）。</summary>
    public bool IsLocked => Status == VaultFileStatus.Locked;

    /// <summary>是否处于 Unlocked 状态（供 XAML 按钮显隐绑定）。</summary>
    public bool IsUnlocked => Status == VaultFileStatus.Unlocked;
}
```

- [ ] **步骤 2：编译 Contracts 项目验证**

运行：`dotnet build src\LockVault.Contracts\LockVault.Contracts.csproj`
预期：编译成功。但此改动会让所有 `new VaultFileDto(...)` 的旧调用编译失败（`AddAndLockAsync`、`UnlockAsync`、`ListAsync`、测试），这是预期的——后续任务会修复。本步只验证 Contracts 自身编译。

> 注意：本步骤后整个解决方案暂时无法编译，这是 TDD 红阶段。任务 2、3、4 会逐步修复。如果想保持每步可编译，可先做任务 2、3（接口与实现同步改），再回头加 DTO 字段；但本计划按「先契约后实现」顺序，接受短暂红态。若偏好每步绿，可把任务 1 与任务 3 合并执行。

- [ ] **步骤 3：Commit**

```bash
git add src/LockVault.Contracts/Dtos/VaultFileDto.cs
git commit -m "feat(contracts): VaultFileDto 增加 EncryptedPath 字段与 IsLocked/IsUnlocked 属性"
```

---

## 任务 2：更新 IFileVaultService 接口

**文件：**
- 修改：`src/LockVault.Contracts/Services/IFileVaultService.cs`

- [ ] **步骤 1：替换接口全文**

将 `src/LockVault.Contracts/Services/IFileVaultService.cs` 全文替换为：

```csharp
using LockVault.Contracts;

namespace LockVault.Contracts.Services;

/// <summary>
/// 文件保险箱服务 —— 原地加锁/解锁模式。
///
/// 两种持久状态：
/// - Locked：原文件被删除，相同路径下存在加密文件（原文件名.lv）。可「查看」（解密到临时工作区）。
/// - Unlocked：原文件以明文存在，未加密（仅 DB 记录）。保留在列表仅为方便下次 Lock。
///
/// 临时工作区（解密副本）机制只对 Locked 状态生效。
/// </summary>
public interface IFileVaultService
{
    /// <summary>列出所有保险箱文件。</summary>
    Task<Result<IReadOnlyList<VaultFileDto>>> ListAsync(CancellationToken ct = default);

    /// <summary>按文件名关键字搜索（null/空 = 全部）。大小写不敏感、子串匹配。</summary>
    Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default);

    /// <summary>
    /// 添加并加锁：读取源文件 → 在原路径生成 .lv 加密文件 → 删除原文件 → 写 DB。
    /// </summary>
    Task<Result<VaultFileDto>> AddAndLockAsync(string sourcePath, CancellationToken ct = default);

    /// <summary>
    /// 加锁（Unlocked → Locked）：读 OriginalPath 明文 → 加密写回 .lv → 删除明文 → 状态变 Locked。
    /// 语义等同「不选文件的 Add & Lock」。
    /// </summary>
    Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 解锁（Locked → Unlocked）：解密 .lv → 明文写回 OriginalPath → 删除 .lv → 清理工作区副本 → 状态变 Unlocked。
    /// </summary>
    Task<Result<VaultFileDto>> UnlockAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 打开原目录：用系统资源管理器打开文件所在目录。
    /// Locked 时打开 .lv 所在目录；Unlocked 时打开 OriginalPath 所在目录。
    /// </summary>
    Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 打开解密目录（仅 Locked）：若临时工作区无副本则先解密一份并记入「已查看」，再用资源管理器打开该子目录。
    /// 首次解密失败则不记入「已查看」。
    /// </summary>
    Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 移除：Locked 则先解密还原明文 → 删 .lv → 删 DB → 清理工作区；Unlocked 则仅删 DB（原文件保留）。
    /// </summary>
    Task<Result> RemoveAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// 检测是否存在未同步的变更：遍历「已查看」且仍为 Locked 的文件，比较工作区副本与 .lv 解密内容。
    /// 任一不同则返回 true。
    /// </summary>
    Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// 同步所有已查看文件：
    /// applyChanges=true → 逐个重新加密覆盖 .lv，删除工作区副本；
    /// applyChanges=false → 仅删除工作区副本（丢弃修改）。
    /// 单个文件失败不阻塞整体流程。在离开页面/关闭程序且用户已决策后调用。
    /// </summary>
    Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default);
}
```

- [ ] **步骤 2：Commit**

```bash
git add src/LockVault.Contracts/Services/IFileVaultService.cs
git commit -m "feat(contracts): IFileVaultService 新增 Lock/OpenDir/Search/HasUnsyncedChanges，移除 View/Update"
```

> 说明：移除 `ViewAsync`/`UpdateAsync` 后，`SessionService`（调用 `AutoSyncAsync()` 无参旧版）与 `RecoveryService`、VM、测试都会暂时编译失败，任务 3 修复服务实现，任务 4-7 修复各调用方。

---

## 任务 3：实现 FileVaultService 新接口

**文件：**
- 修改：`src/LockVault.Services/FileVault/FileVaultService.cs`

这是最核心的任务。实现 6 个新方法、改造 `AutoSyncAsync`、移除 `ViewAsync`/`UpdateAsync`、让 `ListAsync` 填充新的 `EncryptedPath` 字段。

- [ ] **步骤 1：替换 FileVaultService 全文**

将 `src/LockVault.Services/FileVault/FileVaultService.cs` 全文替换为：

```csharp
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
            cmd.CommandText = """
                UPDATE VaultFile
                SET EncryptedFilePath = NULL, Status = @status, UpdatedAt = @updatedAt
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
                    // 丢弃修改：仅删除工作区副本
                    File.Delete(wsPath);
                }
            }
            catch
            {
                // 单个文件失败不阻塞整体流程
            }
        }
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
```

- [ ] **步骤 2：修复 SessionService 的 AutoSyncAsync 调用**

`SessionService` 第 200、211 行调用了无参旧版 `AutoSyncAsync()`。会话锁定时应走「是/否/取消」确认流程（已上移到 UI 层），但 `SessionService.LockAsync` 是被 VM 的 `LockCommand` 间接调用的——VM 会先做离开检查（任务 6）。为避免服务层重复弹窗逻辑，`SessionService.LockAsync` 改为调用 `AutoSyncAsync(applyChanges: true)`（锁定即视为确认保存所有修改，因为 UI 层已拦截过取消的情况）。

在 `src/LockVault.Services/Session/SessionService.cs` 中：

将 `LockAsync` 方法内的：
```csharp
        // Auto-sync: 自动同步所有已查看且已修改的文件
        await _fileVault.AutoSyncAsync();
```
改为：
```csharp
        // Auto-sync: UI 层已做离开检查（是/否/取消）；到这步视为确认保存所有修改
        await _fileVault.AutoSyncAsync(applyChanges: true);
```

将 `ShutdownAsync` 方法内的：
```csharp
            // Auto-sync: 自动同步所有已查看且已修改的文件
            await _fileVault.AutoSyncAsync(ct);
```
改为：
```csharp
            // 关闭程序：UI 层 MainWindow 已做离开检查；到这步视为确认保存所有修改
            await _fileVault.AutoSyncAsync(applyChanges: true, ct);
```

- [ ] **步骤 3：编译 Services 项目**

运行：`dotnet build src\LockVault.Services\LockVault.Services.csproj`
预期：编译成功（Services 层内部自洽）。注意 UI 项目仍因 VM 引用旧 `ViewCommand`/`UpdateCommand` 而编译失败，留给任务 5。

- [ ] **步骤 4：Commit**

```bash
git add src/LockVault.Services/FileVault/FileVaultService.cs src/LockVault.Services/Session/SessionService.cs
git commit -m "feat(services): FileVaultService 实现 Lock/OpenDir/Search/HasUnsyncedChanges，改造 AutoSyncAsync"
```

---

## 任务 4：更新 FileVaultService 单元测试

**文件：**
- 修改：`tests/LockVault.Services.Tests/FileVault/FileVaultServiceTests.cs`

移除 View/Update 相关测试（接口已删），新增 Lock/Search/HasUnsyncedChanges/AutoSyncAsync(applyChanges)/OpenDecryptedDir 的测试。`OpenOriginalDirAsync`/`OpenDecryptedDirAsync` 会启动系统进程，测试只验证工作区副本是否产生，不验证进程启动（用 `HasUnsyncedChanges` 间接验证解密已发生）。

- [ ] **步骤 1：替换测试文件全文**

将 `tests/LockVault.Services.Tests/FileVault/FileVaultServiceTests.cs` 全文替换为：

```csharp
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

        // .lv 仍是原始内容
        var lvPath = sourcePath + ".lv";
        var lvBytes = await File.ReadAllBytesAsync(lvPath);
        var dec = _crypto.DecryptLv(lvBytes);
        Assert.Equal("keep me", Encoding.UTF8.GetString(dec.EnsureSuccess().Plaintext));
    }
}
```

- [ ] **步骤 2：运行服务测试**

运行：`dotnet test tests\LockVault.Services.Tests\LockVault.Services.Tests.csproj`
预期：全部通过（注意：`OpenDecryptedDirAsync` 测试用 try/catch 包裹了 `Process.Start` 可能的异常，仅验证工作区副本）。

- [ ] **步骤 3：Commit**

```bash
git add tests/LockVault.Services.Tests/FileVault/FileVaultServiceTests.cs
git commit -m "test(services): 更新 FileVaultService 测试覆盖 Lock/Search/变更检测/OpenDecryptedDir"
```

---

## 任务 5：FileVaultViewModel 改造

**文件：**
- 修改：`src/LockVault.UI/ViewModels/FileVaultViewModel.cs`

新增搜索属性、6 个新命令（Lock/OpenOriginalDir/OpenDecryptedDir/Remove 保留）、`ActivateAsync`、`CheckBeforeLeaveAsync`。移除 `ViewCommand`/`UpdateCommand`。需要一个弹窗抽象来调用三选一对话框——通过构造函数注入一个回调接口。

- [ ] **步骤 1：创建弹窗抽象 DialogService**

创建 `src/LockVault.UI/Services/IConfirmDialogService.cs`：

```csharp
namespace LockVault.UI.Services;

/// <summary>
/// 三选一确认对话框抽象（是/否/取消）。
/// 便于 VM 调用与单元测试替换。
/// </summary>
public interface IConfirmDialogService
{
    /// <summary>
    /// 弹出三选一确认框。返回值：
    /// true = 是；false = 否；null = 取消。
    /// </summary>
    Task<bool?> ConfirmYesNoCancelAsync(string title, string message);
}
```

- [ ] **步骤 2：创建 ConfirmDialog 窗口**

创建 `src/LockVault.UI/Views/ConfirmDialog.axaml`：

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        x:Class="LockVault.UI.Views.ConfirmDialog"
        Title="确认"
        Width="380" Height="180"
        CanResize="False"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False">

    <Grid RowDefinitions="*,Auto" Margin="16">
        <StackPanel Grid.Row="0" VerticalAlignment="Center" Spacing="6">
            <TextBlock x:Name="TitleText" FontWeight="SemiBold" FontSize="15" />
            <TextBlock x:Name="MessageText" TextWrapping="Wrap" Foreground="Gray" />
        </StackPanel>

        <StackPanel Grid.Row="1" Orientation="Horizontal" HorizontalAlignment="Right" Spacing="8">
            <Button Content="是" Click="OnYes" Width="72" />
            <Button Content="否" Click="OnNo" Width="72" />
            <Button Content="取消" Click="OnCancel" Width="72" />
        </StackPanel>
    </Grid>
</Window>
```

创建 `src/LockVault.UI/Views/ConfirmDialog.axaml.cs`：

```csharp
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace LockVault.UI.Views;

/// <summary>
/// 三选一确认对话框。关闭后通过 Result 属性取结果。
/// </summary>
public class ConfirmDialog : Window
{
    /// <summary>true=是；false=否；null=取消（默认）。</summary>
    public bool? Result { get; private set; } = null;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public void Setup(string title, string message)
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnYes(object? sender, RoutedEventArgs e) => Close(true);
    private void OnNo(object? sender, RoutedEventArgs e) => Close(false);
    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
```

- [ ] **步骤 3：创建 DialogService 实现**

创建 `src/LockVault.UI/Services/ConfirmDialogService.cs`：

```csharp
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using LockVault.UI.Views;

namespace LockVault.UI.Services;

/// <summary>
/// 基于 Avalonia Window.ShowDialog 的三选一确认对话框实现。
/// </summary>
public class ConfirmDialogService : IConfirmDialogService
{
    public async Task<bool?> ConfirmYesNoCancelAsync(string title, string message)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime
            is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var owner = desktop.MainWindow;
        if (owner == null) return null;

        var dialog = new ConfirmDialog();
        dialog.Setup(title, message);
        return await dialog.ShowDialog<bool?>(owner);
    }
}
```

- [ ] **步骤 4：替换 FileVaultViewModel 全文**

将 `src/LockVault.UI/ViewModels/FileVaultViewModel.cs` 全文替换为：

```csharp
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Services;
using LockVault.UI.Services;

namespace LockVault.UI.ViewModels;

public partial class FileVaultViewModel : ObservableObject
{
    private readonly IFileVaultService _fileService;
    private readonly ISessionService _session;
    private readonly IConfirmDialogService _dialog;

    [ObservableProperty] private ObservableCollection<VaultFileDto> _files = new();
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string _searchText = string.Empty;

    private bool _hasLoadedOnce;

    public bool CanOperate => _session.State == AppState.Running;

    public FileVaultViewModel(
        IFileVaultService fileService,
        ISessionService session,
        IConfirmDialogService dialog)
    {
        _fileService = fileService;
        _session = session;
        _dialog = dialog;
    }

    /// <summary>页面激活时调用：首次自动加载列表（不重复加载）。</summary>
    public async Task ActivateAsync()
    {
        if (!_hasLoadedOnce)
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (!CanOperate) return;
        var result = await _fileService.ListAsync();
        if (result.IsSuccess)
        {
            Files = new ObservableCollection<VaultFileDto>(result.EnsureSuccess());
            _hasLoadedOnce = true;
        }
    }

    /// <summary>搜索按钮：按文件名过滤，空关键字 = 全部。</summary>
    [RelayCommand]
    private async Task SearchAsync()
    {
        if (!CanOperate) return;
        var result = await _fileService.SearchAsync(
            string.IsNullOrWhiteSpace(SearchText) ? null : SearchText);
        if (result.IsSuccess)
            Files = new ObservableCollection<VaultFileDto>(result.EnsureSuccess());
    }

    /// <summary>Add &amp; Lock：选择文件 → 加密 → 删原文件 → 写 .lv → 入库</summary>
    [RelayCommand]
    private async Task AddAndLockAsync()
    {
        if (!CanOperate) return;
        var window = Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow : null;
        if (window == null) return;

        var files = await window.StorageProvider.OpenFilePickerAsync(
            new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Select files to add and lock",
                AllowMultiple = true
            });

        if (files == null || files.Count == 0) return;

        foreach (var file in files)
        {
            var result = await _fileService.AddAndLockAsync(file.Path.LocalPath);
            StatusMessage = result.IsSuccess
                ? $"Locked: {Path.GetFileName(file.Path.LocalPath)}"
                : $"Failed: {result.Message}";
        }
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>Lock（Unlocked → Locked）：不选文件，直接对当前明文加锁。</summary>
    [RelayCommand]
    private async Task LockAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.LockAsync(file.Id);
        StatusMessage = result.IsSuccess ? $"Locked: {file.Name}" : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>Unlock（Locked → Unlocked）：还原明文到原目录并删 .lv。</summary>
    [RelayCommand]
    private async Task UnlockAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.UnlockAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Unlocked: original file restored." : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>打开原目录。</summary>
    [RelayCommand]
    private async Task OpenOriginalDirAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.OpenOriginalDirAsync(file.Id);
        if (!result.IsSuccess) StatusMessage = result.Message;
    }

    /// <summary>打开解密目录（仅 Locked，首次会解密一份到工作区）。</summary>
    [RelayCommand]
    private async Task OpenDecryptedDirAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.OpenDecryptedDirAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Opened decrypted directory." : result.Message;
    }

    /// <summary>Remove。</summary>
    [RelayCommand]
    private async Task RemoveAsync(VaultFileDto? file)
    {
        if (!CanOperate || file == null) return;
        var result = await _fileService.RemoveAsync(file.Id);
        StatusMessage = result.IsSuccess ? "Removed." : result.Message;
        await SearchCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// 离开页面前的检查。返回 true 表示可以离开。
    /// 若有未同步变更则弹三选一：是=保存并清理；否=丢弃并清理；取消=阻止离开。
    /// </summary>
    public async Task<bool> CheckBeforeLeaveAsync()
    {
        var changesResult = await _fileService.HasUnsyncedChangesAsync();
        if (!changesResult.IsSuccess || !changesResult.EnsureSuccess())
        {
            // 无变更：静默清理工作区副本后允许离开
            await _fileService.AutoSyncAsync(applyChanges: false);
            return true;
        }

        // 有变更：弹三选一
        var choice = await _dialog.ConfirmYesNoCancelAsync(
            "文件已变更",
            "解密文件夹中有文件被修改，是否更新加密文件？");

        if (choice == null)
        {
            // 取消：阻止离开
            return false;
        }

        // 是 → 保存；否 → 丢弃。两种都清理工作区。
        await _fileService.AutoSyncAsync(applyChanges: choice.Value);
        return true;
    }
}
```

- [ ] **步骤 5：在 App.axaml.cs 注册 DialogService**

在 `src/LockVault.UI/App.axaml.cs` 中，ViewModels 注册之前加入：

```csharp
        // ── UI 服务 ──
        collection.AddSingleton<LockVault.UI.Services.IConfirmDialogService>(
            new LockVault.UI.Services.ConfirmDialogService());
```

放在 `// ── ViewModels ──` 注释行之前。

- [ ] **步骤 6：编译 UI 项目**

运行：`dotnet build src\LockVault.UI\LockVault.UI.csproj`
预期：编译成功。XAML 仍引用旧的 View/Update 按钮会在运行时报错而非编译报错（axaml 编译较宽松），但为安全起见，任务 6 会同步更新 XAML。若编译因 XAML 引用旧命令失败，先做任务 6 再回来编译。

- [ ] **步骤 7：Commit**

```bash
git add src/LockVault.UI/ViewModels/FileVaultViewModel.cs src/LockVault.UI/Services/ src/LockVault.UI/Views/ConfirmDialog.axaml src/LockVault.UI/Views/ConfirmDialog.axaml.cs src/LockVault.UI/App.axaml.cs
git commit -m "feat(ui): FileVaultViewModel 增加搜索/Lock/OpenDir/离开检查，新增 ConfirmDialog"
```

---

## 任务 6：更新 FileVaultView.axaml

**文件：**
- 修改：`src/LockVault.UI/Views/FileVaultView.axaml`

顶部改为「Add & Lock + 搜索框 + 搜索按钮」；条目按钮按 Status 显隐（Locked 显示打开解密目录+Unlock，Unlocked 显示 Lock）。

- [ ] **步骤 1：替换 XAML 全文**

将 `src/LockVault.UI/Views/FileVaultView.axaml` 全文替换为：

```xml
<UserControl x:Name="Root" xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:vm="using:LockVault.UI.ViewModels"
             xmlns:local="using:LockVault.Contracts"
             x:Class="LockVault.UI.Views.FileVaultView"
             x:DataType="vm:FileVaultViewModel">

    <Grid RowDefinitions="Auto,*,Auto" Margin="16">
        <!-- 顶部工具栏：Add & Lock + 搜索框 + 搜索 -->
        <StackPanel Grid.Row="0" Orientation="Horizontal" Spacing="8" Margin="0,0,0,12">
            <Button Content="Add &amp; Lock File" Command="{Binding AddAndLockCommand}" />
            <TextBox Text="{Binding SearchText}" Watermark="搜索文件名"
                     Width="240" VerticalAlignment="Center" />
            <Button Content="🔍 搜索" Command="{Binding SearchCommand}" />
        </StackPanel>

        <ListBox Grid.Row="1" ItemsSource="{Binding Files}">
            <ListBox.ItemTemplate>
                <DataTemplate x:DataType="local:VaultFileDto">
                    <Border Padding="8" Margin="0,2"
                            Background="{DynamicResource SystemControlBackgroundChromeMediumLowBrush}"
                            CornerRadius="4">
                        <Grid ColumnDefinitions="*,Auto" RowDefinitions="Auto,Auto">
                            <!-- 文件名 + 状态 -->
                            <TextBlock Grid.Row="0" Grid.Column="0"
                                       Text="{Binding Name}" FontWeight="SemiBold" FontSize="14" />
                            <StackPanel Grid.Row="1" Grid.Column="0" Orientation="Horizontal"
                                        Spacing="4" Margin="0,4,0,0">
                                <TextBlock Text="{Binding Status}" FontSize="12" Foreground="Gray" />
                                <TextBlock Text="-" FontSize="12" Foreground="Gray" />
                                <TextBlock Text="{Binding Size, StringFormat='{}{0:N0} B'}"
                                           FontSize="12" Foreground="Gray" />
                            </StackPanel>

                            <!-- 操作按钮（按状态显隐） -->
                            <StackPanel Grid.Row="0" Grid.RowSpan="2" Grid.Column="1"
                                        Orientation="Horizontal" Spacing="6" VerticalAlignment="Center">
                                <!-- 打开原目录（两种状态都有） -->
                                <Button Content="📂 原目录" FontSize="12" Height="28"
                                        Command="{Binding ElementName=Root, Path=DataContext.OpenOriginalDirCommand}"
                                        CommandParameter="{Binding}" />

                                <!-- 打开解密目录（仅 Locked） -->
                                <Button Content="📄 解密目录" FontSize="12" Height="28"
                                        IsVisible="{Binding IsLocked}"
                                        Command="{Binding ElementName=Root, Path=DataContext.OpenDecryptedDirCommand}"
                                        CommandParameter="{Binding}" />

                                <!-- Unlock（仅 Locked） -->
                                <Button Content="🔓 Unlock" FontSize="12" Height="28"
                                        IsVisible="{Binding IsLocked}"
                                        Command="{Binding ElementName=Root, Path=DataContext.UnlockCommand}"
                                        CommandParameter="{Binding}" />

                                <!-- Lock（仅 Unlocked） -->
                                <Button Content="🔒 Lock" FontSize="12" Height="28"
                                        IsVisible="{Binding IsUnlocked}"
                                        Command="{Binding ElementName=Root, Path=DataContext.LockCommand}"
                                        CommandParameter="{Binding}" />

                                <!-- Remove（两种状态都有） -->
                                <Button Content="🗑 Remove" FontSize="12" Height="28"
                                        Command="{Binding ElementName=Root, Path=DataContext.RemoveCommand}"
                                        CommandParameter="{Binding}" />
                            </StackPanel>
                        </Grid>
                    </Border>
                </DataTemplate>
            </ListBox.ItemTemplate>
        </ListBox>

        <TextBlock Grid.Row="2" Text="{Binding StatusMessage}" Margin="0,8,0,0" />
    </Grid>
</UserControl>
```

- [ ] **步骤 2：编译 UI 项目**

运行：`dotnet build src\LockVault.UI\LockVault.UI.csproj`
预期：编译成功。

- [ ] **步骤 3：Commit**

```bash
git add src/LockVault.UI/Views/FileVaultView.axaml
git commit -m "feat(ui): FileVaultView 顶部搜索栏 + 条目按钮按状态切换"
```

---

## 任务 7：MainViewModel 导航/锁定拦截与激活

**文件：**
- 修改：`src/LockVault.UI/ViewModels/MainViewModel.cs`

`Navigate` 改为 `async Task`，切换前若当前在 FileVault 则做离开检查。导航到 FileVault 时调用 `ActivateAsync`。`Lock` 命令也加离开检查。

- [ ] **步骤 1：修改 MainViewModel**

在 `src/LockVault.UI/ViewModels/MainViewModel.cs` 中做以下修改：

(a) `Navigate` 方法改为异步并加离开检查。将：

```csharp
    [RelayCommand]
    private void Navigate(string viewName)
    {
        if (_session.State != AppState.Running) return;
        if (_views.TryGetValue(viewName, out var view))
        {
            if (viewName == "Settings")
                _settingsVm.RefreshCurrentAuthMode();
            if (viewName == "VaultNote")
                _ = _noteVm.ActivateAsync();
            CurrentView = view;
        }
    }
```

替换为：

```csharp
    [RelayCommand]
    private async Task NavigateAsync(string viewName)
    {
        if (_session.State != AppState.Running) return;

        // 离开 FileVault 前做变更检查
        if (CurrentView is FileVaultView && viewName != "FileVault")
        {
            var fileVm = _views.TryGetValue("FileVault", out var fv) && fv.DataContext is FileVaultViewModel vm
                ? vm : null;
            if (fileVm != null && !await fileVm.CheckBeforeLeaveAsync())
                return; // 用户取消，留在 FileVault
        }

        if (_views.TryGetValue(viewName, out var view))
        {
            if (viewName == "Settings")
                _settingsVm.RefreshCurrentAuthMode();
            if (viewName == "VaultNote")
                _ = _noteVm.ActivateAsync();
            if (viewName == "FileVault" && view.DataContext is FileVaultViewModel fvm)
                _ = fvm.ActivateAsync();
            CurrentView = view;
        }
    }
```

> 注意：`[RelayCommand]` 配合 `Task` 返回类型会生成 `NavigateCommand`（名字取自方法名去掉 `Async` 后缀），所以 XAML 中侧边栏按钮的 `Command="{Binding NavigateCommand}"` 绑定不变。`CommandParameter="FileVault"` 也不变。

(b) `Lock` 命令加离开检查。将：

```csharp
    [RelayCommand]
    private async Task LockAsync()
    {
        await _session.LockAsync();
        _unlockVm.RefreshAuthMode();
        CurrentView = _views["Unlock"];
        IsPaneOpen = false;
    }
```

替换为：

```csharp
    [RelayCommand]
    private async Task LockAsync()
    {
        // 锁定会话前，若在 FileVault 则做变更检查
        if (CurrentView is FileVaultView fileVaultView
            && fileVaultView.DataContext is FileVaultViewModel fileVm
            && !await fileVm.CheckBeforeLeaveAsync())
            return; // 用户取消，不锁定

        await _session.LockAsync();
        _unlockVm.RefreshAuthMode();
        CurrentView = _views["Unlock"];
        IsPaneOpen = false;
    }
```

- [ ] **步骤 2：编译 UI 项目**

运行：`dotnet build src\LockVault.UI\LockVault.UI.csproj`
预期：编译成功。

- [ ] **步骤 3：Commit**

```bash
git add src/LockVault.UI/ViewModels/MainViewModel.cs
git commit -m "feat(ui): MainViewModel 导航/锁定前做 FileVault 离开检查，导航到 FileVault 自动激活"
```

---

## 任务 8：MainWindow 拦截关闭事件

**文件：**
- 修改：`src/LockVault.UI/MainWindow.axaml.cs`

Avalonia 的 `Closing` 是同步事件，无法直接 await。标准做法：先 `e.Cancel = true`，异步弹窗，若用户确认关闭则用一个标志位防止再次拦截，然后调用 `Close()`。

- [ ] **步骤 1：替换 MainWindow.axaml.cs 全文**

将 `src/LockVault.UI/MainWindow.axaml.cs` 全文替换为：

```csharp
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using LockVault.UI.ViewModels;
using LockVault.UI.Views;

namespace LockVault.UI;

public partial class MainWindow : Window
{
    // 标志位：用户已确认关闭，避免 Closing 再次拦截
    private bool _isClosingConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isClosingConfirmed) return;

        // 仅当当前视图是 FileVault 且有变更时才拦截
        if (DataContext is not MainViewModel mainVm) return;
        if (mainVm.CurrentView is not FileVaultView fileVaultView) return;
        if (fileVaultView.DataContext is not FileVaultViewModel fileVm) return;

        // 先取消关闭，做异步检查
        e.Cancel = true;

        var canLeave = await fileVm.CheckBeforeLeaveAsync();
        if (canLeave)
        {
            _isClosingConfirmed = true;
            Close();
        }
        // 否则保持打开（用户选了取消）
    }
}
```

- [ ] **步骤 2：编译 UI 项目**

运行：`dotnet build src\LockVault.UI\LockVault.UI.csproj`
预期：编译成功。

- [ ] **步骤 3：Commit**

```bash
git add src/LockVault.UI/MainWindow.axaml.cs
git commit -m "feat(ui): MainWindow 拦截关闭事件，FileVault 有未保存变更时弹三选一确认"
```

---

## 任务 9：VM 离开检查的单元测试

**文件：**
- 创建：`tests/LockVault.UI.Tests/FileVault/CheckBeforeLeaveTests.cs`

测试 `FileVaultViewModel.CheckBeforeLeaveAsync` 的纯逻辑分支：无变更→true、有变更选是→true、有变更选否→true、有变更选取消→false。用一个假的 `IFileVaultService` 和假的 `IConfirmDialogService` 注入。

- [ ] **步骤 1：编写测试文件**

创建 `tests/LockVault.UI.Tests/FileVault/CheckBeforeLeaveTests.cs`：

```csharp
using LockVault.Contracts;
using LockVault.Contracts.Services;
using LockVault.UI.Services;
using LockVault.UI.ViewModels;

namespace LockVault.UI.Tests.FileVault;

/// <summary>
/// FileVaultViewModel.CheckBeforeLeaveAsync 的逻辑分支测试。
/// 用假 service 注入，避免依赖真实加密/DB/文件系统。
/// </summary>
public class CheckBeforeLeaveTests
{
    private static FileVaultViewModel CreateVm(
        FakeFileVaultService file,
        FakeDialogService dialog)
    {
        var session = new FakeSessionService { State = AppState.Running };
        return new FileVaultViewModel(file, session, dialog);
    }

    [Fact]
    public async Task NoChanges_ReturnsTrueAndCallsAutoSyncDiscard()
    {
        var file = new FakeFileVaultService { HasChanges = false };
        var dialog = new FakeDialogService();
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.Null(dialog.LastChoice);          // 没弹窗
        Assert.False(file.LastApplyChanges!.Value); // 用 discard 清理工作区
    }

    [Fact]
    public async Task Changes_ChooseYes_ReturnsTrueAndApplies()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = true };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.True(file.LastApplyChanges!.Value); // 保存并清理
    }

    [Fact]
    public async Task Changes_ChooseNo_ReturnsTrueAndDiscards()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = false };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.True(canLeave);
        Assert.False(file.LastApplyChanges!.Value); // 丢弃并清理
    }

    [Fact]
    public async Task Changes_ChooseCancel_ReturnsFalseAndNoAutoSync()
    {
        var file = new FakeFileVaultService { HasChanges = true };
        var dialog = new FakeDialogService { Choice = null };
        var vm = CreateVm(file, dialog);

        var canLeave = await vm.CheckBeforeLeaveAsync();

        Assert.False(canLeave);
        Assert.Null(file.LastApplyChanges); // 没调 AutoSync
    }

    // ── 假实现 ──

    private sealed class FakeSessionService : ISessionService
    {
        public AppState State { get; set; }
        public event EventHandler<AppState>? StateChanged;
        public string SessionId => "test";
        public AuthMode? CurrentAuthMode => AuthMode.Password;
        public Task<Result> BootAsync(CancellationToken ct = default) => Task.FromResult(Result.Ok());
        public Task<Result> CreateVaultAsync(string? password, AuthMode mode, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());
        public Task<Result> UnlockAsync(string? password = null, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());
        public Task LockAsync() => Task.CompletedTask;
        public Task<Result> ShutdownAsync(CancellationToken ct = default) => Task.FromResult(Result.Ok());
    }

    private sealed class FakeFileVaultService : IFileVaultService
    {
        public bool HasChanges { get; set; }
        public bool? LastApplyChanges { get; private set; }

        public Task<Result<IReadOnlyList<VaultFileDto>>> ListAsync(CancellationToken ct = default)
            => Task.FromResult(Result<IReadOnlyList<VaultFileDto>>.Ok(Array.Empty<VaultFileDto>()));

        public Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default)
            => Task.FromResult(Result<IReadOnlyList<VaultFileDto>>.Ok(Array.Empty<VaultFileDto>()));

        public Task<Result<VaultFileDto>> AddAndLockAsync(string sourcePath, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result<VaultFileDto>> UnlockAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result<VaultFileDto>.Fail(ErrorCode.InvalidArgument, "fake"));

        public Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result> RemoveAsync(string id, CancellationToken ct = default)
            => Task.FromResult(Result.Ok());

        public Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default)
            => Task.FromResult(Result<bool>.Ok(HasChanges));

        public Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default)
        {
            LastApplyChanges = applyChanges;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDialogService : IConfirmDialogService
    {
        public bool? Choice { get; set; }       // 注入要返回的选择
        public bool? LastChoice { get; private set; }

        public Task<bool?> ConfirmYesNoCancelAsync(string title, string message)
        {
            LastChoice = Choice;
            return Task.FromResult(Choice);
        }
    }
}
```

- [ ] **步骤 2：运行 UI 测试**

运行：`dotnet test tests\LockVault.UI.Tests\LockVault.UI.Tests.csproj`
预期：4 个测试全部通过。

- [ ] **步骤 3：Commit**

```bash
git add tests/LockVault.UI.Tests/FileVault/CheckBeforeLeaveTests.cs
git commit -m "test(ui): FileVaultViewModel.CheckBeforeLeaveAsync 四分支逻辑测试"
```

---

## 任务 10：整体验证与手动测试清单

**文件：** 无（验证步骤）

- [ ] **步骤 1：全量编译**

运行：
```bash
dotnet build src\LockVault.UI\LockVault.UI.csproj
```
预期：整个解决方案依赖链编译成功。

- [ ] **步骤 2：全量测试**

运行：
```bash
dotnet test tests\LockVault.Services.Tests\LockVault.Services.Tests.csproj
dotnet test tests\LockVault.UI.Tests\LockVault.UI.Tests.csproj
```
预期：全部通过。

- [ ] **步骤 3：手动测试清单**

运行应用（`dotnet run --project src\LockVault.UI\LockVault.UI.csproj`，或现有启动方式），解锁进入主界面后逐项验证：

1. **自动加载**：首次点侧边栏「文件保险箱」，列表自动出现（无需点搜索）。
2. **搜索**：在搜索框输入关键字点「搜索」，列表按文件名过滤；清空再搜回到全部。
3. **Add & Lock**：点 Add & Lock 选文件，文件加密入列，原目录生成 `.lv`、原文件消失。
4. **打开原目录（Locked）**：点「📂 原目录」打开 `.lv` 所在目录。
5. **打开解密目录（Locked）**：点「📄 解密目录」首次解密到工作区并打开该子目录；用记事本编辑工作区副本保存。
6. **Unlock**：点「🔓 Unlock」，原目录出现明文、`.lv` 消失，按钮切换为「🔒 Lock」。
7. **Lock**：点「🔒 Lock」，明文消失、`.lv` 重新生成，按钮切回 Unlock。
8. **打开原目录（Unlocked）**：点「📂 原目录」打开明文所在目录。
9. **Remove**：Locked/Unlocked 两种状态分别测试，验证明文/记录处理符合预期。
10. **离开检查-有变更**：打开解密目录后编辑副本，导航到「信息库」，应弹「文件已变更…」，选「是」→加密更新；选「否」→丢弃；选「取消」→留在 FileVault。
11. **离开检查-无变更**：打开解密目录但不编辑，导航离开不弹窗。
12. **关闭窗口检查**：有变更时点关闭，弹三选一；选取消窗口保持打开。
13. **会话锁定检查**：有变更时点侧边栏「锁定」，弹三选一。
14. **安全清理**：关闭程序后检查 vault 目录下 `workspace/<sessionId>` 已被删除（明文不残留）。

- [ ] **步骤 4：最终 Commit（如有手动测试中发现的小修复）**

```bash
git add -A
git commit -m "fix: 手动测试发现的细节问题（如有）"
```

若无修复，跳过此步。

---

## 自检结果

**1. 规格覆盖度：**
- §2 状态模型 → 任务 1（DTO IsLocked/IsUnlocked）、任务 3（Unlock/Lock 改 Status）
- §3.1 按钮分配 → 任务 6（XAML 按状态显隐）
- §3.2 顶部搜索栏 → 任务 5（SearchText/SearchCommand）、任务 6（XAML）
- §3.3 自动加载 → 任务 5（ActivateAsync）、任务 7（Navigate 调用）
- §4.1 离开检查三触发点 → 任务 7（导航/锁定）、任务 8（关窗）
- §4.2 检查逻辑 → 任务 5（CheckBeforeLeaveAsync）、任务 9（测试）
- §4.3 安全清理 → 任务 3（ShutdownAsync 改造保留原有删 workspace 逻辑）
- §5.1 接口 → 任务 2
- §6 VM/XAML → 任务 5、6、7、8
全部章节有对应任务。✓

**2. 占位符扫描：** 无 TODO/待定；每步含完整代码。✓

**3. 类型一致性：**
- `VaultFileDto` 7 参数（Id, Name, OriginalPath, EncryptedPath, Status, Size, UpdatedAt）—— 任务 1 定义，任务 3 的 `AddAndLockAsync`/`UnlockAsync`/`LockAsync`/`ToDto` 全部匹配。✓
- `IFileVaultService.AutoSyncAsync(bool, CancellationToken)` —— 任务 2 定义，任务 3 实现、任务 4 测试、任务 5 调用、任务 9 假实现全部一致。✓
- `IConfirmDialogService.ConfirmYesNoCancelAsync` 返回 `Task<bool?>` —— 任务 5 定义，任务 9 假实现一致。✓
- `Navigate` 改 `NavigateAsync` 但 `[RelayCommand]` 生成 `NavigateCommand`，XAML 绑定不变 —— 已在任务 7 说明。✓
