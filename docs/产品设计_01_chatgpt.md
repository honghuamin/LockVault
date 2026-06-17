下面把我们前面所有设计整理成一份**可作为PRD / 技术设计说明 / AI代码生成输入的完整文档（V1）**。

---

# LockVault 产品设计文档（V1）

---

# 一、产品定位

LockVault 是一个跨平台轻量级加密工具，核心能力包括：

- 文本加密 / 解密

- 加密信息库（Vault Notes）

- 剪贴板自动识别解密

- 文件保险箱（手动文件加密列表）

- 本地安全存储（SQLite + 加密文件）

---

# 二、总体架构

## 核心组件

```text
LockVault
│
├── CryptoService（加密核心）
├── VaultNoteService（加密信息库）
├── ClipboardService（剪贴板监听）
├── FileVaultService（文件保险箱）
├── StorageService（路径管理）
├── RecoveryService（崩溃恢复）
└── UI Layer
```

---

## 数据存储

- SQLite：业务数据

- .lv 文件：加密文件

- config.json：系统配置

- journal.json：运行状态日志

---

# 三、加密体系设计

---

## 1. 加密算法

- 对称加密：AES-256-GCM

- KDF：Argon2id

## 2. 加密流程和密钥管理

```
Password
    ↓
Argon2id
    ↓
KEK
    ↓
MasterKey
    ↓
AES-256-GCM
   ↓
Vault Data / File / Clipboard / Notes
```
文件结构
```
[Header][Nonce][Tag][CipherText]
```

                MasterKey（唯一）
                     │
    
     ┌───────────────┴───────────────┐
     │                               │

Password                          RecoveryKey
   ↓                                 ↓
 KDF                              KDF
   ↓                                 ↓
 KEK1                             KEK2
   ↓                                 ↓
Encrypt                           Encrypt
   ↓                                 ↓
encryptedMasterKey   recoveryEncryptedMasterKey

对文件加密，后续不需要支持共享文件（多个人查看）

后续可以做"安全文件/文本"发送功能，才有RSA这种公钥私钥方式。提供便捷的传输和加密解密操作即可。

---

## 3. LVF（LockVault Format）

统一二进制结构：

```text
[Magic: LVLT]
[Version: 1 byte]
[Type: 1 byte]
[Nonce: 12 bytes]
[Tag: 16 bytes]
[CipherText: variable]
```

---

## 4. 剪贴板协议

```text
ENC1:<Base64(LVF)>
```

---

## 5. Type字段定义

| 类型   | 含义     |
| ---- | ------ |
| 0x01 | Text   |
| 0x02 | JSON   |
| 0x03 | Secret |

---

# 四、配置文件设计（vault.config.json）

---

## 1. 文件结构

```json
{
  "vaultVersion": 1,
  "vaultId": "uuid",
  "deviceId": "uuid",

  "storage": {
    "mode": "portable",
    "dbPath": "vault.db",
    "directory": ""
  },

  "crypto": {
    "algorithm": "AES-256-GCM",
    "kdf": "Argon2id",
    "argon2": {
      "memoryKB": 65536,
      "iterations": 3,
      "parallelism": 2
    },
    "salt": "...",
    "encryptedMasterKey": "..."
  },

  "security": {
    "autoUnlock": false,
    "unlockMethod": "password",
    "encryptedWithRecovery": "..."
  },

  "clipboard": {
    "enabled": true,
    "autoDecrypt": true,
    "mode": "silent",
    "preventLoop": true
  },

  "workspace": {
    "path": "",
    "autoLockOnExit": true
  }
}
```

---

## 2. storage模式

| 模式       | 含义         |
| -------- | ---------- |
| portable | 相对路径（推荐默认） |
| system   | 系统目录       |
| custom   | 用户自定义路径    |

---

# 五、SQLite设计

---

## 1. VaultNote（加密信息库）

```sql
CREATE TABLE VaultNote (
    Id TEXT PRIMARY KEY,
    Name TEXT NOT NULL,
    EncryptedContent BLOB NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
```

---

## 2. VaultFile（文件保险箱）

```sql
CREATE TABLE VaultFile (
    Id TEXT PRIMARY KEY,
    Name TEXT NOT NULL,
    OriginalPath TEXT,
    EncryptedFilePath TEXT NOT NULL,
    WorkspacePath TEXT,
    Hash TEXT,
    Status TEXT,
    UpdatedAt TEXT
);
```

---

# 六、加密信息库功能

---

## 功能

- 新增记录

- 编辑记录

- 删除记录

- 查看记录

- 搜索（仅Name）

- 复制解密内容

---

## 内容支持

- 多行文本（推荐）

- JSON结构

- 普通字符串

---

## 安全规则

- Content始终加密

- Name明文存储

- 不搜索内容字段

---

# 七、剪贴板系统设计

---

## 1. 工作机制

```text
Clipboard Changed
→ 检测 ENC1
→ 解密 LVF
→ 写入明文
```

---

## 2. 行为规则

- 自动识别 ENC1

- 自动解密替换

- 防止循环解密（fromLockVault标记）

---

## 3. 安全策略

- 不记录日志

- 不持久化剪贴板内容

- 不做自动清空功能（已移除）

---

## 4. clipboard配置

```json
{
  "enabled": true,
  "autoDecrypt": true,
  "mode": "silent",
  "preventLoop": true
}
```

---

# 八、文件保险箱设计（File Vault）

---

## 1. 核心模型

不是目录加密，而是：

> 文件集合加密系统（File Pool）

---

## 2. 状态模型

```text
LOCKED
UNLOCKED
MODIFIED
```

---

## 3. 解锁流程

```text
.lv文件
→ 解密
→ 写入Workspace
→ 标记UNLOCKED
```

---

## 4. 加锁流程

```text
Workspace文件
→ hash对比
→ 变化检测
→ 重新加密覆盖.lv
→ 清理Workspace
```

---

## 5. 文件入库

- 手动选择文件

- 加密存储为 .lv

- 写入 SQLite

- 可选择是否删除原文件

---

## 6. Workspace规则

- 所有明文文件存于临时目录

- 编辑直接修改文件

- 不实时加密

---

# 九、关闭与异常处理（Recovery系统）

---

## 1. journal机制

```json
{
  "state": "UNLOCKED",
  "sessionId": "uuid",
  "modifiedFiles": []
}
```

---

## 2. 启动检查

如果存在 journal：

→ 进入 RECOVERY MODE

---

## 3. Recovery模式选项

- 自动完成加锁（推荐）

- 继续编辑

- 放弃更改

---

## 4. 崩溃保护目标

- 不丢数据

- 不长期暴露明文

- 状态可恢复

---

## 5. 安全策略

- sessionId防冲突

- workspace自动清理

- shutdown自动加锁

---

# 十、启动状态机

---

## 生命周期

```text
BOOT
→ LOAD_CONFIG
→ LOCATE_STORAGE
→ CHECK_VAULT_STATE
→ UNLOCK
→ INIT_RUNTIME
→ RUNNING
```

---

## LOCK状态

```text
RUNNING
→ LOCK
→ 清理MasterKey
→ 停止服务
```

---

## 自动解锁

- system DPAPI / Keychain

- fallback password

---

# 十一、核心设计原则

---

## 1. 安全原则

- MasterKey仅存在内存

- LVF统一格式

- AES-GCM + Argon2id

---

## 2. 简化原则

- 不做实时加密

- 不做目录加密

- 不做复杂权限系统

---

## 3. 跨平台原则

- 所有逻辑基于 config + db

- 无平台依赖逻辑分裂

---

## 4. 可恢复原则

- journal机制

- session机制

- crash-safe设计

---

# 十二、产品形态总结

LockVault V1 是：

> 一个“本地优先 + 轻量加密 + 工作区模型”的跨平台安全工具

它具备：

- KeePass级安全

- 1Password级体验雏形

- 文件级加密能力

- 剪贴板加密通道能力

---

# 十三、下一阶段建议（未展开）

后续可扩展方向：

- 云同步（冲突解决）

- 文件版本管理

- 多设备密钥体系

- 生物识别解锁

- 浏览器插件

- 移动端适配

---

如果你下一步继续，我们可以进入：

> **C#工程级架构设计（类设计 + 接口 + 模块划分 + 线程模型）**
