namespace LockVault.Contracts.Services;

/// <summary>
/// 剪贴板服务。对应设计文档 V2 第 8 章 §8.2。
/// 加密明文为 ENC1:Base64Url(LVF) 格式写入剪贴板，或从剪贴板密文解出明文。
/// </summary>
public interface IClipboardService
{
    /// <summary>
    /// 加密明文 → 格式化为 ENC1:Base64Url(LVF) → 写入系统剪贴板。
    /// 返回写入剪贴板的完整密文字符串。
    /// </summary>
    /// <param name="plaintext">明文文本。</param>
    /// <param name="type">LVF 内容类型。</param>
    /// <param name="ct">取消令牌。</param>
    Task<Result<string>> EncryptToClipboardAsync(string plaintext, LvContentType type, CancellationToken ct = default);

    /// <summary>
    /// 解析 ENC1:Base64Url(LVF) 密文 → 解密 → 返回明文。
    /// </summary>
    /// <param name="encryptedText">以 "ENC1:" 开头的 Base64Url 编码 LVF 字符串。</param>
    /// <param name="ct">取消令牌。</param>
    Task<Result<string>> DecryptFromClipboardAsync(string encryptedText, CancellationToken ct = default);
}
