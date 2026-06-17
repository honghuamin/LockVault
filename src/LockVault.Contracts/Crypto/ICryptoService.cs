using LockVault.Contracts;

namespace LockVault.Contracts.Crypto;

/// <summary>
/// 加密核心服务。对应设计文档 V2 第 4 章 §4.2。
/// 只包含密码派生、主密钥加解密、LVF 编解码、明文加解密——不包含任何 IO 或业务逻辑。
/// </summary>
public interface ICryptoService
{
    // ── 密码模式 ──

    /// <summary>
    /// 初始化（加载已有 vault）：派生 KEK，解出 MasterKey 并常驻内存。
    /// 对应 session UnlockAsync 中从 LOCKED → RUNNING 的核心步骤。
    /// </summary>
    Result Init(CryptoConfig config, string password);

    /// <summary>
    /// 创建新 vault：生成 salt + MasterKey，用密码加密 MasterKey。
    /// 调用方应在调用后从 <paramref name="config"/> 读取已更新的 <see cref="CryptoConfig.Salt"/> 与
    /// <see cref="CryptoConfig.EncryptedMasterKey"/>，并持久化到配置文件。
    /// </summary>
    Result CreateVault(CryptoConfig config, string password);

    // ── 无密码模式（DPAPI / None） ──

    /// <summary>
    /// 初始化（无需密码）：根据 <see cref="CryptoConfig.AuthMode"/> 自动选择保护方式。
    /// DPAPI 模式使用 Windows 数据保护 API 解密；None 模式直接读取明文。
    /// </summary>
    Result Init(CryptoConfig config);

    /// <summary>
    /// 创建新 vault（无需密码）：生成随机 MasterKey，根据 <see cref="CryptoConfig.AuthMode"/> 保护。
    /// DPAPI 模式使用 Windows 数据保护 API 加密；None 模式直接 Base64 存储。
    /// </summary>
    Result CreateVault(CryptoConfig config);

    // ── 通用 ──

    /// <summary>
    /// 用 MasterKey 加密明文，输出完整 LVF 字节流。
    /// 每次调用生成全新随机 nonce（GCM 安全红线）。
    /// </summary>
    Result<byte[]> EncryptLv(byte[] plaintext, LvContentType type);

    /// <summary>
    /// 解析并解密 LVF，返回明文与类型。
    /// 校验 Magic、Version；Tag 校验失败 → <see cref="ErrorCode.IntegrityCheckFailed"/>。
    /// </summary>
    Result<LvPayload> DecryptLv(byte[] lvfBytes);

    /// <summary>
    /// 修改密码：用新密码重新加密现有 MasterKey（MasterKey 本身不变，无需重新加密所有数据）。
    /// 返回新的 encryptedMasterKey（Base64），调用方需自行持久化到 <see cref="CryptoConfig.EncryptedMasterKey"/>。
    /// 仅在密码模式下有效。
    /// </summary>
    Result<string> ChangePassword(string newPassword);

    /// <summary>
    /// 切换认证模式：用新的保护方式重新保护现有 MasterKey。
    /// <paramref name="newAuthMode"/> 为目标模式，"password" 模式需提供 <paramref name="newPassword"/>。
    /// 返回 <see cref="ChangeAuthModeResult"/>，包含调用方持久化配置所需的 EncryptedMasterKey、Salt、SavedPassword。
    /// </summary>
    Result<ChangeAuthModeResult> ChangeAuthMode(string newAuthMode, string? newPassword = null);

    /// <summary>
    /// 锁定：清零并释放内存中的所有密钥（KEK、MasterKey）。
    /// 调用后需重新 Init 才能进行加解密操作。
    /// </summary>
    void Lock();
}
