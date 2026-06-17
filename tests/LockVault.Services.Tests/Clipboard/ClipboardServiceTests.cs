using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Services.Clipboard;

namespace LockVault.Services.Tests.Clipboard;

/// <summary>
/// ClipboardService 加密/解密逻辑测试。不依赖 Avalonia 剪贴板 API（只测编解码逻辑）。
/// </summary>
public class ClipboardServiceTests
{
    private readonly ICryptoService _crypto = new LockVault.Core.Crypto.CryptoService();
    private readonly ClipboardService _service;

    public ClipboardServiceTests()
    {
        // 初始化一个临时 vault 用于测试
        var config = new CryptoConfig();
        _crypto.CreateVault(config, "test-password");
        _service = new ClipboardService(_crypto);
    }

    [Fact]
    public void Base64UrlEncode_Decode_RoundTrip()
    {
        var data = "Hello, World!"u8.ToArray();
        var encoded = ClipboardService.Base64UrlEncode(data);
        var decoded = ClipboardService.Base64UrlDecode(encoded);

        Assert.Equal(data, decoded);
        Assert.DoesNotContain("+", encoded);
        Assert.DoesNotContain("/", encoded);
        Assert.DoesNotContain("=", encoded);
    }

    [Fact]
    public void Base64UrlEncode_KnownVector()
    {
        // "Man" → Base64 "TWFu" → Base64Url "TWFu"
        var encoded = ClipboardService.Base64UrlEncode("Man"u8.ToArray());
        Assert.Equal("TWFu", encoded);
    }

    [Fact]
    public async Task Encrypt_Decrypt_RoundTrip()
    {
        const string plaintext = "Hello, LockVault! 剪贴板测试。";

        // 加密（不写剪贴板，只测编解码）
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var encResult = _crypto.EncryptLv(plainBytes, LvContentType.Text);
        Assert.True(encResult.IsSuccess);

        var base64Url = ClipboardService.Base64UrlEncode(encResult.EnsureSuccess());
        var encryptedText = LockVaultConstants.ClipboardPrefix + base64Url + "==";

        // 解密
        var decResult = await _service.DecryptFromClipboardAsync(encryptedText);
        Assert.True(decResult.IsSuccess);
        Assert.Equal(plaintext, decResult.EnsureSuccess());
    }

    [Fact]
    public async Task Decrypt_MissingPrefix_ReturnsError()
    {
        var result = await _service.DecryptFromClipboardAsync("no-prefix-here");
        Assert.False(result.IsSuccess);
        Assert.Contains("ENC1:", result.Message);
    }

    [Fact]
    public async Task Decrypt_EmptyContent_ReturnsError()
    {
        var result = await _service.DecryptFromClipboardAsync("ENC1:");
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Decrypt_InvalidBase64Url_ReturnsError()
    {
        var result = await _service.DecryptFromClipboardAsync("ENC1:!!!invalid!!!");
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Decrypt_GarbageLvfBytes_ReturnsError()
    {
        // 有效 Base64Url 但不是有效的 LVF
        var garbage = "ENC1:" + ClipboardService.Base64UrlEncode(new byte[100]) + "==";
        var result = await _service.DecryptFromClipboardAsync(garbage);
        Assert.False(result.IsSuccess);
    }
}
