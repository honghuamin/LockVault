using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using ContractsCryptoConfig = LockVault.Contracts.Crypto.CryptoConfig;

namespace LockVault.Core.Crypto;

/// <summary>
/// 加密核心服务实现。对应设计文档 V2 第 4 章。
/// 纯逻辑，不包含任何 IO 或平台依赖，可被纯单元测试覆盖。
/// </summary>
public sealed class CryptoService : ICryptoService, IDisposable
{
    private byte[]? _masterKey;
    private byte[]? _salt;
    private Argon2Params? _argon2Params;
    private bool _isInitialized;
    private AuthMode _currentAuthMode;

    // ── 密钥层级常量 ──
    private const int MasterKeySize = LockVaultConstants.KeySize;  // 32
    private const int SaltSize = LockVaultConstants.SaltSize;      // 16
    private const int NonceSize = LockVaultConstants.NonceSize;    // 12
    private const int TagSize = LockVaultConstants.TagSize;        // 16

    // ── LVF 头部常量 ──
    private static readonly ReadOnlyMemory<byte> MagicBytes = new byte[] { 0x4C, 0x56, 0x4C, 0x54 }; // "LVLT"
    private const int HeaderSize = LockVaultConstants.HeaderSize;  // 34
    private const int AadSize = 6;                                 // Magic(4) + Version(1) + Type(1)

    // ── ICryptoService ──

    /// <inheritdoc/>
    public Result Init(ContractsCryptoConfig config, string password)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (string.IsNullOrEmpty(password)) return Result.Fail(ErrorCode.InvalidArgument, "密码不能为空。");
        if (string.IsNullOrEmpty(config.Salt)) return Result.Fail(ErrorCode.InvalidArgument, "缺少 salt。");
        if (string.IsNullOrEmpty(config.EncryptedMasterKey)) return Result.Fail(ErrorCode.InvalidArgument, "缺少 encryptedMasterKey。");

        var mode = ParseAuthMode(config.AuthMode);
        if (mode != AuthMode.Password)
            return Result.Fail(ErrorCode.InvalidArgument, $"配置认证模式为 {config.AuthMode}，请使用无密码 Init 重载。");

        try
        {
            // 1. 解码 salt
            var salt = Convert.FromBase64String(config.Salt);
            if (salt.Length != SaltSize)
                return Result.Fail(ErrorCode.CorruptedData, $"Salt 长度异常：期望 {SaltSize}，实际 {salt.Length}。");

            // 2. 派生 KEK
            var arg2Params = config.Argon2 ?? new Argon2Params();
            var kek = DeriveKey(password, salt, arg2Params);
            try
            {
                // 3. 解码并解密 MasterKey
                var encryptedMasterKey = Convert.FromBase64String(config.EncryptedMasterKey);
                var masterKey = DecryptMasterKey(encryptedMasterKey, kek);
                if (masterKey == null)
                {
                    CryptographicOperations.ZeroMemory(kek);
                    return Result.Fail(ErrorCode.InvalidPassword, "密码错误或密钥数据损坏。");
                }

                // 4. 存入内存
                SetKeyState(masterKey, salt, arg2Params, AuthMode.Password);
                return Result.Ok();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
        catch (FormatException ex)
        {
            return Result.Fail(ErrorCode.CorruptedData, $"Base64 解码失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public Result CreateVault(ContractsCryptoConfig config, string password)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (string.IsNullOrEmpty(password)) return Result.Fail(ErrorCode.InvalidArgument, "密码不能为空。");

        try
        {
            // 1. 生成随机 salt（每 vault 唯一）
            var salt = RandomNumberGenerator.GetBytes(SaltSize);

            // 2. 生成随机 MasterKey（32 字节，不经 KDF）
            var masterKey = RandomNumberGenerator.GetBytes(MasterKeySize);

            // 3. 派生 KEK
            var argon2Params = config.Argon2 ?? new Argon2Params();
            var kek = DeriveKey(password, salt, argon2Params);
            try
            {
                // 4. 用 KEK 加密 MasterKey
                var encryptedMasterKey = EncryptMasterKey(masterKey, kek);

                // 5. 回写到 config
                config.AuthMode = "password";
                config.Salt = Convert.ToBase64String(salt);
                config.EncryptedMasterKey = Convert.ToBase64String(encryptedMasterKey);

                // 6. 存入内存
                SetKeyState(masterKey, salt, argon2Params, AuthMode.Password);
                return Result.Ok();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result.Fail(ErrorCode.IoFailure, $"创建 vault 失败：{ex.Message}");
        }
    }

    // ── 无密码模式（DPAPI / None） ──

    /// <inheritdoc/>
    public Result Init(ContractsCryptoConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (string.IsNullOrEmpty(config.EncryptedMasterKey))
            return Result.Fail(ErrorCode.InvalidArgument, "缺少 encryptedMasterKey。");

        var mode = ParseAuthMode(config.AuthMode);

        switch (mode)
        {
            case AuthMode.Password:
                return Result.Fail(ErrorCode.InvalidArgument, "密码模式需要提供密码，请使用 Init(config, password) 重载。");

            case AuthMode.WindowsDpapi:
                return InitWithDpapi(config);

            case AuthMode.PasswordSaved:
                return InitWithSavedPassword(config);

            default:
                return Result.Fail(ErrorCode.InvalidArgument, $"不支持的认证模式：{config.AuthMode}");
        }
    }

    /// <inheritdoc/>
    public Result CreateVault(ContractsCryptoConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));

        var mode = ParseAuthMode(config.AuthMode);

        switch (mode)
        {
            case AuthMode.Password:
                return Result.Fail(ErrorCode.InvalidArgument, "密码模式需要提供密码，请使用 CreateVault(config, password) 重载。");

            case AuthMode.WindowsDpapi:
                return CreateVaultWithDpapi(config);

            case AuthMode.PasswordSaved:
                return CreateVaultWithSavedPassword(config);

            default:
                return Result.Fail(ErrorCode.InvalidArgument, $"不支持的认证模式：{config.AuthMode}");
        }
    }

    // ── 通用 ──

    /// <inheritdoc/>
    public Result<byte[]> EncryptLv(byte[] plaintext, LvContentType type)
    {
        if (!_isInitialized) return Result<byte[]>.Fail(ErrorCode.Unauthorized, "尚未解锁，无法加密。");
        if (plaintext == null) throw new ArgumentNullException(nameof(plaintext));

        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var tag = new byte[TagSize];
            var ciphertext = new byte[plaintext.Length];

            // AAD = [Magic(4)][Version(1)][Type(1)]
            var aad = BuildAad(type);

            using var aesGcm = new AesGcm(_masterKey!, TagSize);
            aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, aad);

            // 组装 LVF 字节流
            return Result<byte[]>.Ok(BuildLvf(type, nonce, tag, ciphertext));
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result<byte[]>.Fail(ErrorCode.IoFailure, $"加密失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public Result<LvPayload> DecryptLv(byte[] lvfBytes)
    {
        if (!_isInitialized) return Result<LvPayload>.Fail(ErrorCode.Unauthorized, "尚未解锁，无法解密。");
        if (lvfBytes == null) throw new ArgumentNullException(nameof(lvfBytes));
        if (lvfBytes.Length < HeaderSize)
            return Result<LvPayload>.Fail(ErrorCode.CorruptedData, $"LVF 数据太短：{lvfBytes.Length} 字节，最小 {HeaderSize} 字节。");

        // 校验魔数
        for (int i = 0; i < 4; i++)
        {
            if (lvfBytes[i] != MagicBytes.Span[i])
                return Result<LvPayload>.Fail(ErrorCode.CorruptedData, "LVF 魔数不匹配。");
        }

        // 校验版本
        if (lvfBytes[4] != LockVaultConstants.CurrentVersion)
            return Result<LvPayload>.Fail(ErrorCode.UnsupportedVersion, $"不支持的 LVF 版本：{lvfBytes[4]}，期望 {LockVaultConstants.CurrentVersion}。");

        var type = (LvContentType)lvfBytes[5];
        if (!Enum.IsDefined(type))
            return Result<LvPayload>.Fail(ErrorCode.CorruptedData, $"未知的内容类型：0x{lvfBytes[5]:X2}。");

        // 解析字段
        var nonce = lvfBytes.AsSpan(6, NonceSize);
        var tag = lvfBytes.AsSpan(6 + NonceSize, TagSize);
        var ciphertext = lvfBytes.AsSpan(HeaderSize);

        var plaintext = new byte[ciphertext.Length];
        try
        {
            var aad = BuildAad(type);
            using var aesGcm = new AesGcm(_masterKey!, TagSize);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);

            return Result<LvPayload>.Ok(new LvPayload(type, plaintext));
        }
        catch (CryptographicException)
        {
            // Tag 校验失败 → 数据被篡改或密钥不匹配
            CryptographicOperations.ZeroMemory(plaintext);
            return Result<LvPayload>.Fail(ErrorCode.IntegrityCheckFailed, "GCM tag 校验失败：数据可能被篡改。");
        }
    }

    /// <inheritdoc/>
    public Result<string> ChangePassword(string newPassword)
    {
        if (!_isInitialized) return Result<string>.Fail(ErrorCode.Unauthorized, "尚未解锁，无法修改密码。");
        if (_currentAuthMode != AuthMode.Password)
            return Result<string>.Fail(ErrorCode.Unauthorized, "仅密码模式支持修改密码。");
        if (string.IsNullOrEmpty(newPassword)) return Result<string>.Fail(ErrorCode.InvalidArgument, "新密码不能为空。");

        try
        {
            // 1. 用新密码派生新 KEK（salt 不变）
            var newKek = DeriveKey(newPassword, _salt!, _argon2Params!);
            try
            {
                // 2. 用新 KEK 重新加密 MasterKey
                var encryptedMasterKey = EncryptMasterKey(_masterKey!, newKek);
                return Result<string>.Ok(Convert.ToBase64String(encryptedMasterKey));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(newKek);
            }
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result<string>.Fail(ErrorCode.IoFailure, $"修改密码失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public Result<ChangeAuthModeResult> ChangeAuthMode(string newAuthMode, string? newPassword = null)
    {
        if (!_isInitialized) return Result<ChangeAuthModeResult>.Fail(ErrorCode.Unauthorized, "尚未解锁，无法切换认证模式。");
        if (_masterKey == null) return Result<ChangeAuthModeResult>.Fail(ErrorCode.Unauthorized, "MasterKey 不可用。");

        var targetMode = ParseAuthMode(newAuthMode);

        if (targetMode == _currentAuthMode)
            return Result<ChangeAuthModeResult>.Fail(ErrorCode.InvalidArgument, "已经是目标认证模式。");

        // 切换到密码模式需要提供密码
        if (targetMode == AuthMode.Password && string.IsNullOrEmpty(newPassword))
            return Result<ChangeAuthModeResult>.Fail(ErrorCode.InvalidArgument, "切换到密码模式需要提供新密码。");

        try
        {
            byte[] protectedKey;
            string newSalt = "";
            string newSavedPassword = "";

            switch (targetMode)
            {
                case AuthMode.Password:
                {
                    // 生成新 salt，派生 KEK，加密 MasterKey
                    var passwordSalt = RandomNumberGenerator.GetBytes(SaltSize);
                    var newArgon2Params = _argon2Params ?? new Argon2Params();
                    var kek = DeriveKey(newPassword!, passwordSalt, newArgon2Params);
                    try
                    {
                        protectedKey = EncryptMasterKey(_masterKey, kek);
                        // 更新内存状态
                        _salt = passwordSalt;
                        _argon2Params = newArgon2Params;
                        newSalt = Convert.ToBase64String(passwordSalt);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(kek);
                    }
                    _currentAuthMode = AuthMode.Password;
                    break;
                }

                case AuthMode.WindowsDpapi:
                {
                    if (!OperatingSystem.IsWindows())
                        return Result<ChangeAuthModeResult>.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");
                    protectedKey = ProtectWithDpapi(_masterKey);
                    _salt = null;
                    _argon2Params = null;
                    _currentAuthMode = AuthMode.WindowsDpapi;
                    break;
                }

                case AuthMode.PasswordSaved:
                {
                    // 生成随机密码，用 Argon2id + AES-GCM 加密 MasterKey
                    var savedSalt = RandomNumberGenerator.GetBytes(SaltSize);
                    var savedArgon2Params = _argon2Params ?? new Argon2Params();
                    var generatedPassword = GenerateRandomPassword();
                    var kek = DeriveKey(generatedPassword, savedSalt, savedArgon2Params);
                    try
                    {
                        protectedKey = EncryptMasterKey(_masterKey, kek);
                        _salt = savedSalt;
                        _argon2Params = savedArgon2Params;
                        newSalt = Convert.ToBase64String(savedSalt);
                        newSavedPassword = generatedPassword;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(kek);
                    }
                    _currentAuthMode = AuthMode.PasswordSaved;
                    break;
                }

                default:
                    return Result<ChangeAuthModeResult>.Fail(ErrorCode.InvalidArgument, $"不支持的目标认证模式：{newAuthMode}");
            }

            return Result<ChangeAuthModeResult>.Ok(new ChangeAuthModeResult
            {
                EncryptedMasterKey = Convert.ToBase64String(protectedKey),
                Salt = newSalt,
                SavedPassword = newSavedPassword,
            });
        }
        catch (PlatformNotSupportedException)
        {
            return Result<ChangeAuthModeResult>.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result<ChangeAuthModeResult>.Fail(ErrorCode.IoFailure, $"切换认证模式失败：{ex.Message}");
        }
    }

    /// <inheritdoc/>
    public void Lock()
    {
        if (_masterKey != null)
        {
            CryptographicOperations.ZeroMemory(_masterKey);
            _masterKey = null;
        }

        _salt = null;
        _argon2Params = null;
        _currentAuthMode = AuthMode.Password;
        _isInitialized = false;
    }

    // ── IDisposable ──

    public void Dispose()
    {
        Lock();
    }

    // ── 私有方法 ──

    /// <summary>将密钥存入内存并标记已初始化。</summary>
    private void SetKeyState(byte[] masterKey, byte[] salt, Argon2Params argon2Params, AuthMode authMode)
    {
        _masterKey = masterKey;
        _salt = salt;
        _argon2Params = new Argon2Params
        {
            MemoryKB = argon2Params.MemoryKB,
            Iterations = argon2Params.Iterations,
            Parallelism = argon2Params.Parallelism,
        };
        _currentAuthMode = authMode;
        _isInitialized = true;
    }

    /// <summary>解析认证模式字符串为枚举。</summary>
    private static AuthMode ParseAuthMode(string authMode)
    {
        return authMode?.ToLowerInvariant() switch
        {
            "password" => AuthMode.Password,
            "dpapi" or "windowsdpapi" => AuthMode.WindowsDpapi,
            "saved" or "passwordsaved" or "none" => AuthMode.PasswordSaved,
            _ => AuthMode.Password, // 默认回退到密码模式（向后兼容）
        };
    }

    /// <summary>从密码 + salt 派生 KEK（32 字节）。</summary>
    private static byte[] DeriveKey(string password, byte[] salt, Argon2Params p)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password));
        argon2.Salt = salt;
        argon2.MemorySize = p.MemoryKB;       // 单位：KB
        argon2.Iterations = p.Iterations;
        argon2.DegreeOfParallelism = p.Parallelism;

        return argon2.GetBytes(MasterKeySize);
    }

    /// <summary>
    /// 用 KEK 加密 MasterKey。
    /// 返回格式：[nonce(12)][tag(16)][ciphertext(32)] = 60 字节。
    /// </summary>
    private static byte[] EncryptMasterKey(byte[] masterKey, byte[] kek)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var ciphertext = new byte[masterKey.Length];

        using var aesGcm = new AesGcm(kek, TagSize);
        aesGcm.Encrypt(nonce, masterKey, ciphertext, tag);

        // 拼接：nonce + tag + ciphertext
        var result = new byte[NonceSize + TagSize + masterKey.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, result, NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, result, NonceSize + TagSize, masterKey.Length);
        return result;
    }

    /// <summary>
    /// 用 KEK 解密 MasterKey。
    /// 期望格式：[nonce(12)][tag(16)][ciphertext(32)]。
    /// 解密失败（tag 不匹配）→ null。
    /// </summary>
    private static byte[]? DecryptMasterKey(byte[] encryptedData, byte[] kek)
    {
        const int expectedLen = NonceSize + TagSize + MasterKeySize; // 60
        if (encryptedData.Length < expectedLen) return null;

        var nonce = encryptedData.AsSpan(0, NonceSize);
        var tag = encryptedData.AsSpan(NonceSize, TagSize);
        var ciphertext = encryptedData.AsSpan(NonceSize + TagSize, MasterKeySize);

        var masterKey = new byte[MasterKeySize];
        try
        {
            using var aesGcm = new AesGcm(kek, TagSize);
            aesGcm.Decrypt(nonce, ciphertext, tag, masterKey);
            return masterKey;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(masterKey);
            return null;
        }
    }

    // ── DPAPI 方法 ──

    /// <summary>使用 DPAPI 创建 vault：生成 MasterKey 并用 DPAPI 保护。</summary>
    private Result CreateVaultWithDpapi(ContractsCryptoConfig config)
    {
        if (!OperatingSystem.IsWindows())
            return Result.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");

        try
        {
            var masterKey = RandomNumberGenerator.GetBytes(MasterKeySize);
            var protectedKey = ProtectWithDpapi(masterKey);

            config.AuthMode = "dpapi";
            config.Salt = "";
            config.EncryptedMasterKey = Convert.ToBase64String(protectedKey);

            SetKeyState(masterKey, Array.Empty<byte>(), new Argon2Params(), AuthMode.WindowsDpapi);
            return Result.Ok();
        }
        catch (PlatformNotSupportedException)
        {
            return Result.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result.Fail(ErrorCode.IoFailure, $"DPAPI 创建 vault 失败：{ex.Message}");
        }
    }

    /// <summary>使用 DPAPI 解锁 vault。</summary>
    private Result InitWithDpapi(ContractsCryptoConfig config)
    {
        if (!OperatingSystem.IsWindows())
            return Result.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");

        try
        {
            var protectedData = Convert.FromBase64String(config.EncryptedMasterKey);
            var masterKey = UnprotectWithDpapi(protectedData);

            if (masterKey.Length != MasterKeySize)
                return Result.Fail(ErrorCode.CorruptedData, $"DPAPI 解密后 MasterKey 长度异常：期望 {MasterKeySize}，实际 {masterKey.Length}。");

            SetKeyState(masterKey, Array.Empty<byte>(), new Argon2Params(), AuthMode.WindowsDpapi);
            return Result.Ok();
        }
        catch (FormatException ex)
        {
            return Result.Fail(ErrorCode.CorruptedData, $"Base64 解码失败：{ex.Message}");
        }
        catch (PlatformNotSupportedException)
        {
            return Result.Fail(ErrorCode.PlatformNotSupported, "DPAPI 仅支持 Windows 平台。");
        }
        catch (CryptographicException ex)
        {
            return Result.Fail(ErrorCode.CorruptedData, $"DPAPI 解密失败：{ex.Message}");
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result.Fail(ErrorCode.IoFailure, $"DPAPI 解锁失败：{ex.Message}");
        }
    }

    /// <summary>使用 Windows DPAPI 保护数据。</summary>
    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWithDpapi(byte[] data)
    {
        return ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    }

    /// <summary>使用 Windows DPAPI 解除保护。</summary>
    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWithDpapi(byte[] protectedData)
    {
        return ProtectedData.Unprotect(protectedData, null, DataProtectionScope.CurrentUser);
    }

    // ── PasswordSaved 模式方法 ──

    /// <summary>密码保存模式创建 vault：生成随机密码，Argon2id + AES-GCM 加密 MasterKey，密码明文保存。</summary>
    private Result CreateVaultWithSavedPassword(ContractsCryptoConfig config)
    {
        try
        {
            // 1. 生成随机 salt
            var salt = RandomNumberGenerator.GetBytes(SaltSize);

            // 2. 生成随机 MasterKey
            var masterKey = RandomNumberGenerator.GetBytes(MasterKeySize);

            // 3. 生成随机高熵密码（32 字符）
            var generatedPassword = GenerateRandomPassword();

            // 4. 派生 KEK
            var argon2Params = config.Argon2 ?? new Argon2Params();
            var kek = DeriveKey(generatedPassword, salt, argon2Params);
            try
            {
                // 5. 用 KEK 加密 MasterKey
                var encryptedMasterKey = EncryptMasterKey(masterKey, kek);

                // 6. 回写到 config
                config.AuthMode = "saved";
                config.Salt = Convert.ToBase64String(salt);
                config.EncryptedMasterKey = Convert.ToBase64String(encryptedMasterKey);
                config.SavedPassword = generatedPassword; // 保存密码

                // 7. 存入内存
                SetKeyState(masterKey, salt, argon2Params, AuthMode.PasswordSaved);
                return Result.Ok();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result.Fail(ErrorCode.IoFailure, $"创建 vault 失败：{ex.Message}");
        }
    }

    /// <summary>密码保存模式解锁：读取保存的密码，Argon2id 派生 KEK，解密 MasterKey。</summary>
    private Result InitWithSavedPassword(ContractsCryptoConfig config)
    {
        if (string.IsNullOrEmpty(config.SavedPassword))
            return Result.Fail(ErrorCode.InvalidArgument, "缺少保存的密码（SavedPassword）。");
        if (string.IsNullOrEmpty(config.Salt))
            return Result.Fail(ErrorCode.InvalidArgument, "缺少 salt。");
        if (string.IsNullOrEmpty(config.EncryptedMasterKey))
            return Result.Fail(ErrorCode.InvalidArgument, "缺少 encryptedMasterKey。");

        try
        {
            // 1. 解码 salt
            var salt = Convert.FromBase64String(config.Salt);
            if (salt.Length != SaltSize)
                return Result.Fail(ErrorCode.CorruptedData, $"Salt 长度异常：期望 {SaltSize}，实际 {salt.Length}。");

            // 2. 读取保存的密码，派生 KEK
            var arg2Params = config.Argon2 ?? new Argon2Params();
            var kek = DeriveKey(config.SavedPassword, salt, arg2Params);
            try
            {
                // 3. 解码并解密 MasterKey
                var encryptedMasterKey = Convert.FromBase64String(config.EncryptedMasterKey);
                var masterKey = DecryptMasterKey(encryptedMasterKey, kek);
                if (masterKey == null)
                {
                    CryptographicOperations.ZeroMemory(kek);
                    return Result.Fail(ErrorCode.CorruptedData, "保存的密码无法解密 MasterKey，数据可能损坏。");
                }

                // 4. 存入内存
                SetKeyState(masterKey, salt, arg2Params, AuthMode.PasswordSaved);
                return Result.Ok();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
        catch (FormatException ex)
        {
            return Result.Fail(ErrorCode.CorruptedData, $"Base64 解码失败：{ex.Message}");
        }
        catch (Exception ex) when (ex is not LockVaultException)
        {
            return Result.Fail(ErrorCode.IoFailure, $"解锁失败：{ex.Message}");
        }
    }

    /// <summary>生成高熵随机密码（Base64 编码的随机字节，去除填充符）。</summary>
    private static string GenerateRandomPassword()
    {
        var bytes = RandomNumberGenerator.GetBytes(24); // 24 bytes → 32 chars Base64
        return Convert.ToBase64String(bytes);
    }

    /// <summary>构造 AAD = [Magic(4)][Version(1)][Type(1)]。</summary>
    private static byte[] BuildAad(LvContentType type)
    {
        var aad = new byte[AadSize];
        MagicBytes.CopyTo(aad.AsMemory(0, 4));
        aad[4] = LockVaultConstants.CurrentVersion;
        aad[5] = (byte)type;
        return aad;
    }

    /// <summary>组装完整 LVF 字节流。</summary>
    private static byte[] BuildLvf(LvContentType type, byte[] nonce, byte[] tag, byte[] ciphertext)
    {
        var lvf = new byte[HeaderSize + ciphertext.Length];
        MagicBytes.CopyTo(lvf.AsMemory(0, 4));
        lvf[4] = LockVaultConstants.CurrentVersion;
        lvf[5] = (byte)type;
        Buffer.BlockCopy(nonce, 0, lvf, 6, NonceSize);
        Buffer.BlockCopy(tag, 0, lvf, 6 + NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, lvf, HeaderSize, ciphertext.Length);
        return lvf;
    }
}
