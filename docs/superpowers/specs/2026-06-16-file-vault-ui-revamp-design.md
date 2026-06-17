# 文件保险箱（FileVault）UI 改造设计

- 日期：2026-06-16
- 状态：已批准
- 范围：`LockVault.UI`（视图 / 视图模型）、`LockVault.Contracts`（服务接口、DTO）、`LockVault.Services.FileVault`（服务实现）

## 1. 背景与目标

当前 FileVault 页面存在以下问题：

1. 首次进入页面列表为空，必须手动点 Refresh。
2. 条目操作按钮（View / Update / Unlock / Remove）语义不直观，缺少「打开目录」类操作。
3. 只有 Unlock，没有对应的 Lock；Unlocked 状态下要重新加锁只能再次走「选文件 → Add & Lock」流程。
4. 修改临时副本后，离开页面 / 关闭程序时缺少明确的变更确认流程。
5. 顶部缺少按文件名搜索的能力。

本设计对上述五点做针对性改造，**不改变**底层加密格式与原地加锁的存储模型。

## 2. 状态模型

每个 VaultFile 条目持久化为两个状态之一：

| 状态 | 原目录内容 | 临时工作区 | 含义 |
|------|-----------|-----------|------|
| `Locked` | `.lv` 加密文件，**无**明文 | 可能有解密副本（查看过） | 入库默认状态 |
| `Unlocked` | 明文文件，**无** `.lv` | 空（Unlocked 不产生工作区副本） | 已还原为普通文件 |

关于 `Unlocked` 的明确语义：**该文件此时就是一个普通文件**。它保留在列表中的唯一目的是方便下次 Lock 时不必再走文件选择对话框。临时工作区机制只对 `Locked` 状态生效。

> 原设计文档中的 `VaultFileStatus.Modified` 状态本版不再写入数据库（DB 中只会出现 `Locked` / `Unlocked`）；「是否已修改」作为运行期判定，不持久化。

## 3. 操作语义

### 3.1 每条目的按钮（按状态切换）

**Locked 状态：**`[打开原目录] [打开解密目录] [Unlock] [Remove]`

**Unlocked 状态：**`[打开原目录] [Lock] [Remove]`

- **打开原目录（两种状态都有）**
  - 用系统资源管理器打开该文件在原目录的位置。
  - Locked：打开 `EncryptedFilePath` 所在目录。
  - Unlocked：打开 `OriginalPath` 所在目录。
  - 实现统一为：打开路径所在目录并在多数平台上选中该文件。

- **打开解密目录（仅 Locked）**
  - 若临时工作区尚无该文件的解密副本，先解密一份到 `workspace/<sessionId>/<fileId>/<Name>`，并记入「已查看」集合。
  - 然后用资源管理器打开该子目录。
  - 若文件不在 Locked 状态，按钮不显示。
  - 首次解密若失败，**不**记入「已查看」集合，后续离开检查不会误判该文件。

- **Unlock（Locked → Unlocked）**
  - 解密 `.lv` → 明文写回 `OriginalPath`。
  - 删除原目录 `.lv`。
  - 清理该文件的临时工作区副本（若有）。
  - DB `Status` 改为 `Unlocked`。

- **Lock（Unlocked → Locked）**
  - 读 `OriginalPath` 明文 → 加密 → 写回 `OriginalPath + ".lv"`。
  - 删除 `OriginalPath` 明文。
  - DB `Status` 改为 `Locked`。
  - 语义等同于「不用选文件的 Add & Lock」。

- **Remove**
  - Locked：解密还原明文（尽力）→ 删 `.lv` → 删 DB 记录 → 清理工作区副本。
  - Unlocked：原明文保留在原目录，仅删 DB 记录。

### 3.2 顶部按钮栏

```
[ Add & Lock File ]   [ 搜索框（占位：搜索文件名） ]   [ 搜索 ]
```

- 原 `Refresh` 按钮移除，替换为「搜索」按钮。
- 「搜索」按钮：以搜索框内容为关键字调用服务端过滤，空关键字 = 列出全部。
- 保留 `Add & Lock File`。

### 3.3 自动加载（需求 1）

首次进入 FileVault 页面自动加载列表，沿用 VaultNoteViewModel 已有的 `ActivateAsync()` + `_hasLoadedOnce` 模式：

- `MainViewModel` 在导航到 `FileVault` 时调用 `FileVaultViewModel.ActivateAsync()`。
- `ActivateAsync()` 仅在「本会话尚未加载过」时执行一次 `LoadAsync()`；之后的返回直接复用已有列表（用户可手动点搜索刷新）。

## 4. 离开页面 / 关闭程序检查（需求 4）

### 4.1 触发时机

三种触发点都走同一个检查入口 `FileVaultViewModel.CheckBeforeLeaveAsync()`：

1. **导航到其他页面**：`MainViewModel.Navigate(...)` 在真正切换 `CurrentView` 之前，若当前正在 FileVault 页面，先 await 检查。
2. **会话锁定（侧边栏「锁定」按钮）**：`MainViewModel.Lock()` 之前先 await 检查。
3. **关闭窗口**：`MainWindow` 拦截 `Closing` 事件，await 检查；若用户选「取消」则 `e.Cancel = true`。

### 4.2 检查逻辑

只对 **Locked 且已查看** 的文件生效（Unlocked 文件是普通文件，不参与此流程）：

1. 遍历「已查看」集合中状态仍为 Locked 的文件。
2. 对每个文件，比对临时工作区副本与 `.lv` 解密出的明文内容（字节比较）。
3. 若**任一文件**存在差异 → 弹窗「文件已变更，是否更新加密文件？」三选一：
   - **是**：逐个重新加密覆盖原 `.lv` → 删除各自临时副本。
   - **否**：不更新（丢弃修改）→ 删除各自临时副本。
   - **取消**：阻止本次离开（导航中止 / 窗口关闭取消），停留在 FileVault 页面。
4. 若**全部无差异** → 静默删除临时副本，正常离开。

返回值约定（`CheckBeforeLeaveAsync` → `bool`，`true` 表示可以离开）。

### 4.3 退出程序的安全清理

`SessionService.ShutdownAsync` 保持现有行为：删除整个 `workspace/<sessionId>` 目录（明文不残留到磁盘）。

注意：现有 `LockAsync` / `ShutdownAsync` 内部直接调用 `AutoSyncAsync`（自动同步）。本设计将「变更确认」上移到 UI 层（`CheckBeforeLeaveAsync`），服务端的 `AutoSyncAsync` 语义改为：**仅在已知「是 / 否」决定后**被调用以执行实际的重加密或清理，不再弹窗（服务层无法弹窗）。

## 5. 接口变更

### 5.1 `IFileVaultService`（新增 / 调整）

```csharp
// 新增：Unlocked → Locked（不选文件版的 Add & Lock）
Task<Result<VaultFileDto>> LockAsync(string id, CancellationToken ct = default);

// 新增：按文件名搜索（null/空 = 全部）
Task<Result<IReadOnlyList<VaultFileDto>>> SearchAsync(string? keyword, CancellationToken ct = default);

// 新增：打开原目录（两种状态）
Task<Result> OpenOriginalDirAsync(string id, CancellationToken ct = default);

// 新增：打开解密目录（仅 Locked；首次会解密一份到工作区并记入已查看）
Task<Result> OpenDecryptedDirAsync(string id, CancellationToken ct = default);

// 新增：检测是否存在未同步的变更（供离开前检查）
Task<Result<bool>> HasUnsyncedChangesAsync(CancellationToken ct = default);

// 调整：语义改为「执行重加密（applyChanges=true）或仅清理（applyChanges=false）」，不再自动决策
Task AutoSyncAsync(bool applyChanges, CancellationToken ct = default);
```

移除旧的 `ViewAsync`（被 `OpenDecryptedDirAsync` 取代）与 `UpdateAsync`（重加密改由 `AutoSyncAsync(applyChanges:true)` 或新的 `LockAsync` 承担）。

> 为保持兼容与最小改动，`ListAsync` 保留；`SearchAsync(null)` 在实现上可直接复用 `ListAsync` 的查询。

### 5.2 DTO / 常量

- `VaultFileDto` 新增 `EncryptedPath`（string?）字段：UI 层判断「打开原目录」时需要知道 `.lv` 的确切路径（Locked）与 `OriginalPath`（Unlocked）区分。原 `OriginalPath` 语义不变。
- `VaultFileStatus` 枚举不变（仍含 `Modified`，但本版 DB 不写入该值；运行期判断用服务内 bool 返回）。

## 6. UI / VM 变更

### 6.1 `FileVaultViewModel`

新增属性 / 命令：

- `string SearchText`（双向绑定搜索框）
- `ActivateAsync()`（首次自动加载）
- `SearchCommand` → `SearchAsync`
- `LockCommand(VaultFileDto)` → `LockAsync`
- `OpenOriginalDirCommand(VaultFileDto)` → `OpenOriginalDirAsync`
- `OpenDecryptedDirCommand(VaultFileDto)` → `OpenDecryptedDirAsync`
- `CheckBeforeLeaveAsync() -> bool`（弹三选一对话框；调 `HasUnsyncedChangesAsync` 判定是否需要弹）

移除 `ViewCommand`、`UpdateCommand`。

弹窗实现：使用 Avalonia 的 `Window.ShowDialog` + 一个简单的三选一 `MessageBox`（是 / 否 / 取消）。若项目无现成 MessageBox，新增一个极简 `ConfirmDialog` 窗口。

### 6.2 `FileVaultView.axaml`

- 顶部 `StackPanel`：`Add & Lock` 按钮 + `TextBox`（`Text="{Binding SearchText}"`）+ 「搜索」`Button`。
- 条目 `DataTemplate`：
  - 用 `Grid` 展示 Name / Status / Size。
  - 按钮区按 `Status` 切换：用 `IsVisible` 绑定到 `Status == Locked` / `Unlocked`（在 VM 上暴露 `bool` 计算属性，或在 XAML 用 `Binding` Converter；优先在 DTO 上加 `IsLocked` / `IsUnlocked` 便捷属性以避免 Converter）。

### 6.3 `MainViewModel`

- `Navigate(viewName)`：**改为 `async Task`**（`[RelayCommand]` 仍正常绑定）。切换前若当前视图是 FileVault，`await fileVm.CheckBeforeLeaveAsync()`；返回 false 则直接 return（不切换）。
- `NavigateTo`（内部初始化用）和 `HandleState`（进入 Running）导航到 VaultNote，不受影响。
- 导航到 `FileVault` 时调用 `fileVm.ActivateAsync()`（参照已有 VaultNote 的写法）。
- `Lock()`（侧边栏锁定）：`await fileVm.CheckBeforeLeaveAsync()` → false 则 return；true 则按原流程。

### 6.4 `MainWindow.axaml.cs`

- 重写 `OnClosing` / 订阅 `Closing` 事件：从 `App.Services` 取 `MainViewModel`，若 `CurrentView` 是 FileVault，`await fileVm.CheckBeforeLeaveAsync()`；false 则 `e.Cancel = true`。
  - 注意 `Closing` 是同步事件，需用 `e.Cancel = true` 先挂起，弹完对话框后再根据用户选择决定是否真正关闭（`Close()`）。Avalonia 标准做法：`e.Cancel = true` → 异步等待对话框 → 若用户确认关闭则再次调用 `window.Close()`。

## 7. 错误处理

- 所有服务方法沿用现有 `Result` / `Result<T>` 模式，失败原因写入 `StatusMessage`。
- 「打开目录」失败（目录不存在等）→ `StatusMessage` 提示，不阻塞列表。
- `CheckBeforeLeaveAsync` 中单个文件比对失败（读不到 `.lv` 等）→ 视为「无变更」跳过，不阻塞离开。
- `OpenDecryptedDirAsync` 首次解密失败 → `StatusMessage` 提示，不打开目录。

## 8. 测试要点（实现阶段细化）

- `FileVaultServiceTests`：
  - **更新现有用例**：移除 `ViewAsync` / `UpdateAsync` 相关测试，新增对新接口的覆盖。
  - `LockAsync`：Unlocked → Locked，明文删除、`.lv` 生成、DB 状态正确。
  - `UnlockAsync`：Locked → Unlocked，明文还原、`.lv` 删除、工作区清理。
  - `OpenDecryptedDirAsync`：首次产生工作区副本 + 记入已查看；重复调用不重复解密。
  - `HasUnsyncedChangesAsync`：修改 / 未修改工作区副本的判定。
  - `AutoSyncAsync(applyChanges)`：true 覆盖 `.lv` + 清理；false 仅清理。
  - `SearchAsync`：关键字过滤与空关键字返回全部。
- VM 层：主要靠手动验证（弹窗、按钮显隐）。

## 9. 不做的事（YAGNI）

- 不引入新的加密格式或 DB schema 迁移（仅给 VaultFile 表的查询加字段读取，表结构不变）。
- 不实现批量 Lock/Unlock。
- 不实现拖拽排序、多选。
- 不持久化「已修改」状态到 DB。
- 不改动剪贴板 / 笔记 / 设置模块。
