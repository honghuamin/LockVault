using System.Security.Cryptography;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Core.Crypto;
using ContractsCryptoConfig = LockVault.Contracts.Crypto.CryptoConfig;

namespace LockVault.Core.Tests.Crypto;

/// <summary>
/// CryptoService 单元测试。覆盖设计文档 V2 §4.7 的最低用例集。
/// </summary>
public class CryptoServiceTests
{
    private const string TestPassword = "test-password-123!";

    // ── 辅助方法：创建并初始化一个已解锁的 CryptoService ──

    private static (CryptoService Service, ContractsCryptoConfig Config) CreateUnlockedService(string? password = null)
    {
        var pwd = password ?? TestPassword;
        var config = new ContractsCryptoConfig();
        var service = new CryptoService();
        var result = service.CreateVault(config, pwd);
        Assert.True(result.IsSuccess, $"CreateVault 应成功：{result.Message}");
        Assert.NotEmpty(config.Salt);
        Assert.NotEmpty(config.EncryptedMasterKey);
        return (service, config);
    }

    // ── 1. 往返测试：encrypt → decrypt 还原原文 ──

    [Fact]
    public void EncryptDecrypt_RoundTrip_RestoresOriginalPlaintext()
    {
        var (service, _) = CreateUnlockedService();
        var original = new byte[] { 0x01, 0x02, 0x03, 0x04, 0xFF, 0xFE };

        var encryptResult = service.EncryptLv(original, LvContentType.Text);
        Assert.True(encryptResult.IsSuccess, $"加密应成功：{encryptResult.Message}");
        var lvfBytes = encryptResult.EnsureSuccess();

        var decryptResult = service.DecryptLv(lvfBytes);
        Assert.True(decryptResult.IsSuccess, $"解密应成功：{decryptResult.Message}");
        var payload = decryptResult.EnsureSuccess();

        Assert.Equal(LvContentType.Text, payload.Type);
        Assert.Equal(original, payload.Plaintext);
    }

    [Fact]
    public void EncryptDecrypt_RoundTrip_AllContentTypes()
    {
        var (service, _) = CreateUnlockedService();
        var original = "Hello, LockVault!"u8.ToArray();

        foreach (LvContentType type in Enum.GetValues<LvContentType>())
        {
            var encryptResult = service.EncryptLv(original, type);
            Assert.True(encryptResult.IsSuccess);

            var decryptResult = service.DecryptLv(encryptResult.EnsureSuccess());
            Assert.True(decryptResult.IsSuccess);
            Assert.Equal(type, decryptResult.EnsureSuccess().Type);
            Assert.Equal(original, decryptResult.EnsureSuccess().Plaintext);
        }
    }

    [Fact]
    public void EncryptDecrypt_RoundTrip_EmptyPlaintext()
    {
        var (service, _) = CreateUnlockedService();
        var original = Array.Empty<byte>();

        var encryptResult = service.EncryptLv(original, LvContentType.Json);
        Assert.True(encryptResult.IsSuccess);

        var decryptResult = service.DecryptLv(encryptResult.EnsureSuccess());
        Assert.True(decryptResult.IsSuccess);
        Assert.Empty(decryptResult.EnsureSuccess().Plaintext);
    }

    // ── 2. AAD 完整性：篡改 Type 字节 → 解密失败 ──

    [Fact]
    public void DecryptLv_TamperedTypeByte_ReturnsIntegrityCheckFailed()
    {
        var (service, _) = CreateUnlockedService();
        var plaintext = "sensitive data"u8.ToArray();

        var encryptResult = service.EncryptLv(plaintext, LvContentType.Text);
        Assert.True(encryptResult.IsSuccess);
        var lvfBytes = encryptResult.EnsureSuccess();

        // 篡改 Type 字节（偏移 5）
        lvfBytes[5] = (byte)LvContentType.Secret; // 改为不同的类型

        var decryptResult = service.DecryptLv(lvfBytes);
        Assert.False(decryptResult.IsSuccess);
        Assert.Equal(ErrorCode.IntegrityCheckFailed, decryptResult.ErrorCode);
    }

    [Fact]
    public void DecryptLv_TamperedVersionByte_ReturnsUnsupportedVersion()
    {
        var (service, _) = CreateUnlockedService();
        var plaintext = "data"u8.ToArray();

        var encryptResult = service.EncryptLv(plaintext, LvContentType.Text);
        Assert.True(encryptResult.IsSuccess);
        var lvfBytes = encryptResult.EnsureSuccess();

        // 篡改 Version 字节（偏移 4）
        lvfBytes[4] = 99;

        var decryptResult = service.DecryptLv(lvfBytes);
        Assert.False(decryptResult.IsSuccess);
        Assert.Equal(ErrorCode.UnsupportedVersion, decryptResult.ErrorCode);
    }

    [Fact]
    public void DecryptLv_TamperedCiphertext_ReturnsIntegrityCheckFailed()
    {
        var (service, _) = CreateUnlockedService();
        var plaintext = "sensitive data that is long enough for tampering test"u8.ToArray();

        var encryptResult = service.EncryptLv(plaintext, LvContentType.Text);
        Assert.True(encryptResult.IsSuccess);
        var lvfBytes = encryptResult.EnsureSuccess();

        // 翻转密文区域的一个字节（偏移 HeaderSize，即 34 之后）
        var tamperOffset = LockVaultConstants.HeaderSize; // first byte of ciphertext
        lvfBytes[tamperOffset] ^= 0xFF;

        var decryptResult = service.DecryptLv(lvfBytes);
        Assert.False(decryptResult.IsSuccess);
        Assert.Equal(ErrorCode.IntegrityCheckFailed, decryptResult.ErrorCode);
    }

    // ── 3. nonce 随机性：连续两次加密同明文 → nonce 不同、密文不同 ──

    [Fact]
    public void EncryptLv_SamePlaintext_DifferentNonceAndDifferentCiphertext()
    {
        var (service, _) = CreateUnlockedService();
        var plaintext = "repeated data"u8.ToArray();

        var result1 = service.EncryptLv(plaintext, LvContentType.Text);
        var result2 = service.EncryptLv(plaintext, LvContentType.Text);
        Assert.True(result1.IsSuccess);
        Assert.True(result2.IsSuccess);

        var lvf1 = result1.EnsureSuccess();
        var lvf2 = result2.EnsureSuccess();

        // nonce 区域：偏移 6~17（12 字节）
        var nonce1 = lvf1.AsSpan(6, 12);
        var nonce2 = lvf2.AsSpan(6, 12);

        Assert.False(nonce1.SequenceEqual(nonce2), "两次加密的 nonce 应不同");

        // 完整密文（含 nonce + tag）也应不同
        Assert.False(lvf1.AsSpan(6).SequenceEqual(lvf2.AsSpan(6)),
            "两次加密的密文部分（nonce+tag+cipher）应整体不同");
    }

    // ── 4. 错误密码 → Init 失败且不残留 MasterKey ──

    [Fact]
    public void Init_WrongPassword_ReturnsInvalidPassword()
    {
        var (service, config) = CreateUnlockedService(TestPassword);

        // 先锁定
        service.Lock();

        // 用错误密码尝试 Init
        var initResult = service.Init(config, "wrong-password");
        Assert.False(initResult.IsSuccess);
        Assert.Equal(ErrorCode.InvalidPassword, initResult.ErrorCode);

        // Init 失败后，后续操作应为 Unauthorized（MasterKey 未被设置）
        var encryptResult = service.EncryptLv("test"u8.ToArray(), LvContentType.Text);
        Assert.False(encryptResult.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, encryptResult.ErrorCode);
    }

    [Fact]
    public void Init_CorrectPassword_ThenDecrypt_Works()
    {
        var (service, config) = CreateUnlockedService(TestPassword);

        // 加密一条数据用于后续验证
        var original = "secret"u8.ToArray();
        var encResult = service.EncryptLv(original, LvContentType.Text);
        Assert.True(encResult.IsSuccess);
        var lvfBytes = encResult.EnsureSuccess();

        // 锁定
        service.Lock();

        // 验证锁定后操作失败
        var encAfterLock = service.EncryptLv("test"u8.ToArray(), LvContentType.Text);
        Assert.False(encAfterLock.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, encAfterLock.ErrorCode);

        // 用正确密码重新 Init
        var initResult = service.Init(config, TestPassword);
        Assert.True(initResult.IsSuccess, $"Init 应成功：{initResult.Message}");

        // 解密之前加密的数据
        var decResult = service.DecryptLv(lvfBytes);
        Assert.True(decResult.IsSuccess);
        Assert.Equal(original, decResult.EnsureSuccess().Plaintext);
    }

    // ── 5. Lock 后再调 Encrypt → 明确错误（Unauthorized） ──

    [Fact]
    public void EncryptLv_AfterLock_ReturnsUnauthorized()
    {
        var (service, _) = CreateUnlockedService();
        service.Lock();

        var result = service.EncryptLv("test"u8.ToArray(), LvContentType.Text);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, result.ErrorCode);
    }

    [Fact]
    public void DecryptLv_AfterLock_ReturnsUnauthorized()
    {
        var (service, _) = CreateUnlockedService();
        var encResult = service.EncryptLv("test"u8.ToArray(), LvContentType.Text);
        Assert.True(encResult.IsSuccess);
        var lvfBytes = encResult.EnsureSuccess();

        service.Lock();

        var decResult = service.DecryptLv(lvfBytes);
        Assert.False(decResult.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, decResult.ErrorCode);
    }

    [Fact]
    public void ChangePassword_AfterLock_ReturnsUnauthorized()
    {
        var (service, _) = CreateUnlockedService();
        service.Lock();

        var result = service.ChangePassword("new-password");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, result.ErrorCode);
    }

    // ── 6. CreateVault + Init 正常流程 ──

    [Fact]
    public void CreateVault_ProducesValidConfig_ThenInitWorks()
    {
        var config = new ContractsCryptoConfig();
        var service1 = new CryptoService();
        var createResult = service1.CreateVault(config, "my-password");
        Assert.True(createResult.IsSuccess);
        Assert.NotEmpty(config.Salt);
        Assert.NotEmpty(config.EncryptedMasterKey);
        service1.Lock();
        service1.Dispose();

        // 用同一 config 和密码重新创建另一个 service 并 Init
        var service2 = new CryptoService();
        var initResult = service2.Init(config, "my-password");
        Assert.True(initResult.IsSuccess, $"Init 应成功：{initResult.Message}");

        // 验证加解密可用
        var encResult = service2.EncryptLv("data"u8.ToArray(), LvContentType.Text);
        Assert.True(encResult.IsSuccess);

        service2.Lock();
        service2.Dispose();
    }

    [Fact]
    public void CreateVault_WithCustomArgon2Params_UsesThem()
    {
        var config = new ContractsCryptoConfig
        {
            Argon2 = new Argon2Params { MemoryKB = 32768, Iterations = 2, Parallelism = 1 }
        };
        var service = new CryptoService();
        var result = service.CreateVault(config, "custom-params-pwd");
        Assert.True(result.IsSuccess);
        service.Lock();
        service.Dispose();

        // Init with the same custom params
        var service2 = new CryptoService();
        var initResult = service2.Init(config, "custom-params-pwd");
        Assert.True(initResult.IsSuccess);
        service2.Dispose();
    }

    // ── 7. ChangePassword ──

    [Fact]
    public void ChangePassword_NewPasswordWorks_OldPasswordFails()
    {
        var (service, config) = CreateUnlockedService("old-password");

        var changeResult = service.ChangePassword("new-password");
        Assert.True(changeResult.IsSuccess, $"修改密码应成功：{changeResult.Message}");
        var newEncryptedMasterKey = changeResult.EnsureSuccess();

        // 更新 config
        config.EncryptedMasterKey = newEncryptedMasterKey;

        // 锁定并尝试用新密码 Init
        service.Lock();
        service.Dispose();

        var service2 = new CryptoService();
        var initNew = service2.Init(config, "new-password");
        Assert.True(initNew.IsSuccess, $"新密码 Init 应成功：{initNew.Message}");
        service2.Lock();
        service2.Dispose();

        // 旧密码应失败
        var service3 = new CryptoService();
        var initOld = service3.Init(config, "old-password");
        Assert.False(initOld.IsSuccess);
        Assert.Equal(ErrorCode.InvalidPassword, initOld.ErrorCode);
        service3.Dispose();
    }

    // ── 8. 边界 & 错误输入 ──

    [Fact]
    public void DecryptLv_BadMagic_ReturnsCorruptedData()
    {
        var (service, _) = CreateUnlockedService();
        var encResult = service.EncryptLv("data"u8.ToArray(), LvContentType.Text);
        Assert.True(encResult.IsSuccess);
        var lvfBytes = encResult.EnsureSuccess();

        lvfBytes[0] = 0x00; // 破坏魔数

        var decResult = service.DecryptLv(lvfBytes);
        Assert.False(decResult.IsSuccess);
        Assert.Equal(ErrorCode.CorruptedData, decResult.ErrorCode);
    }

    [Fact]
    public void DecryptLv_BadVersion_ReturnsUnsupportedVersion()
    {
        var (service, _) = CreateUnlockedService();
        var encResult = service.EncryptLv("data"u8.ToArray(), LvContentType.Text);
        Assert.True(encResult.IsSuccess);
        var lvfBytes = encResult.EnsureSuccess();

        lvfBytes[4] = 99; // 不支持的版本

        var decResult = service.DecryptLv(lvfBytes);
        Assert.False(decResult.IsSuccess);
        Assert.Equal(ErrorCode.UnsupportedVersion, decResult.ErrorCode);
    }

    [Fact]
    public void DecryptLv_TooShort_ReturnsCorruptedData()
    {
        var (service, _) = CreateUnlockedService();
        var tooShort = new byte[] { 0x4C, 0x56, 0x4C, 0x54, 0x01, 0x01 }; // 仅 6 字节，不足 34
        var result = service.DecryptLv(tooShort);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CorruptedData, result.ErrorCode);
    }

    [Fact]
    public void Init_EmptyPassword_ReturnsInvalidArgument()
    {
        var service = new CryptoService();
        var config = new ContractsCryptoConfig();
        var result = service.Init(config, "");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public void CreateVault_EmptyPassword_ReturnsInvalidArgument()
    {
        var service = new CryptoService();
        var config = new ContractsCryptoConfig();
        var result = service.CreateVault(config, "");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public void Init_MissingSalt_ReturnsInvalidArgument()
    {
        var service = new CryptoService();
        var config = new ContractsCryptoConfig { Salt = "", EncryptedMasterKey = "dGVzdA==" };
        var result = service.Init(config, "password");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public void Init_CorruptSalt_ReturnsCorruptedData()
    {
        var service = new CryptoService();
        var config = new ContractsCryptoConfig
        {
            Salt = "not-valid-base64!!!",
            EncryptedMasterKey = "dGVzdA=="
        };
        var result = service.Init(config, "password");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CorruptedData, result.ErrorCode);
    }

    [Fact]
    public void Init_SaltWrongSize_ReturnsCorruptedData()
    {
        var service = new CryptoService();
        var config = new ContractsCryptoConfig
        {
            Salt = Convert.ToBase64String(new byte[8]),  // 8 bytes, should be 16
            EncryptedMasterKey = Convert.ToBase64String(new byte[60])
        };
        var result = service.Init(config, "password");
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CorruptedData, result.ErrorCode);
    }

    // ── 9. Dispose 行为 ──

    [Fact]
    public void Dispose_LocksAndPreventsSubsequentUse()
    {
        var (service, _) = CreateUnlockedService();
        service.Dispose();

        var result = service.EncryptLv("test"u8.ToArray(), LvContentType.Text);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Unauthorized, result.ErrorCode);
    }

    // ── 10. 大 payload ──

    [Fact]
    public void EncryptDecrypt_LargeData_RoundTrip()
    {
        var (service, _) = CreateUnlockedService();
        var original = RandomNumberGenerator.GetBytes(64 * 1024); // 64KB

        var encResult = service.EncryptLv(original, LvContentType.Text);
        Assert.True(encResult.IsSuccess);
        Assert.Equal(LockVaultConstants.HeaderSize + original.Length, encResult.EnsureSuccess().Length);

        var decResult = service.DecryptLv(encResult.EnsureSuccess());
        Assert.True(decResult.IsSuccess);
        Assert.Equal(original, decResult.EnsureSuccess().Plaintext);
    }
}
