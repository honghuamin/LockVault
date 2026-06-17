using System.Text;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;

namespace LockVault.Services.Clipboard;

/// <summary>
/// 剪贴板服务实现。对应设计文档 V2 第 8 章。
/// 加密明文为 ENC1:Base64Url(LVF) 格式，或从密文解出明文。
/// 注意：剪贴板写入由 UI 层负责（避免 Services 依赖 Avalonia）。
/// </summary>
public sealed class ClipboardService : IClipboardService
{
    private readonly ICryptoService _crypto;

    public ClipboardService(ICryptoService crypto)
    {
        _crypto = crypto;
    }

    /// <inheritdoc/>
    public Task<Result<string>> EncryptToClipboardAsync(string plaintext, LvContentType type, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(plaintext))
            return Task.FromResult(Result<string>.Fail(ErrorCode.InvalidArgument, "明文不能为空。"));

        try
        {
            // 1. 加密明文为 LVF 字节流
            var plainBytes = Encoding.UTF8.GetBytes(plaintext);
            var encResult = _crypto.EncryptLv(plainBytes, type);
            if (!encResult.IsSuccess)
                return Task.FromResult(Result<string>.Fail(encResult.ErrorCode, encResult.Message));

            // 2. Base64Url 编码
            var base64Url = Base64UrlEncode(encResult.EnsureSuccess());

            // 3. 拼接 ENC1: 前缀 + == 后缀
            var encryptedText = LockVaultConstants.ClipboardPrefix + base64Url + "==";

            return Task.FromResult(Result<string>.Ok(encryptedText));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Result<string>.Fail(ErrorCode.IoFailure, $"加密失败：{ex.Message}"));
        }
    }

    /// <inheritdoc/>
    public Task<Result<string>> DecryptFromClipboardAsync(string encryptedText, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(encryptedText))
            return Task.FromResult(Result<string>.Fail(ErrorCode.InvalidArgument, "密文不能为空。"));

        // 1. 检查并去除 ENC1: 前缀
        var prefix = LockVaultConstants.ClipboardPrefix;
        if (!encryptedText.StartsWith(prefix, StringComparison.Ordinal))
            return Task.FromResult(Result<string>.Fail(ErrorCode.InvalidArgument,
                $"密文格式无效：缺少 \"{prefix}\" 前缀。"));

        var base64Url = encryptedText[prefix.Length..];

        // 去除尾部 ==（加密时附加的标记）
        if (base64Url.EndsWith("=="))
            base64Url = base64Url[..^2];

        if (string.IsNullOrEmpty(base64Url))
            return Task.FromResult(Result<string>.Fail(ErrorCode.InvalidArgument, "密文内容为空。"));

        try
        {
            // 2. Base64Url 解码
            var lvfBytes = Base64UrlDecode(base64Url);

            // 3. 解密 LVF
            var decResult = _crypto.DecryptLv(lvfBytes);
            if (!decResult.IsSuccess)
                return Task.FromResult(Result<string>.Fail(decResult.ErrorCode, decResult.Message));

            // 4. UTF8 解码为字符串
            var plaintext = Encoding.UTF8.GetString(decResult.EnsureSuccess().Plaintext);
            return Task.FromResult(Result<string>.Ok(plaintext));
        }
        catch (FormatException)
        {
            return Task.FromResult(Result<string>.Fail(ErrorCode.InvalidArgument, "Base64Url 解码失败。"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Result<string>.Fail(ErrorCode.IoFailure, $"解密失败：{ex.Message}"));
        }
    }

    // ── Base64Url 编解码 ──

    /// <summary>
    /// 标准 Base64 → Base64Url：+ → -，/ → _，去尾部 =。
    /// </summary>
    internal static string Base64UrlEncode(byte[] data)
    {
        return Convert.ToBase64String(data)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    /// <summary>
    /// Base64Url → 标准 Base64 → 字节数组。
    /// 补回尾部 = 使长度能被 4 整除。
    /// </summary>
    internal static byte[] Base64UrlDecode(string base64Url)
    {
        var base64 = base64Url
            .Replace('-', '+')
            .Replace('_', '/');

        // 补回尾部填充
        switch (base64.Length % 4)
        {
            case 2: base64 += "=="; break;
            case 3: base64 += "="; break;
        }

        return Convert.FromBase64String(base64);
    }
}
