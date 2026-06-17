using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;
using LockVault.Storage;

namespace LockVault.Services.Session;

/// <summary>
/// 会话服务实现。管理应用全局状态机。
/// </summary>
public sealed class SessionService : ISessionService
{
    private readonly IStorageService _storage;
    private readonly ICryptoService _crypto;
    private readonly IFileVaultService _fileVault;
    private readonly IRecoveryService _recovery;

    private VaultConfig? _config;
    private AppState _state = AppState.Boot;

    public SessionService(
        IStorageService storage,
        ICryptoService crypto,
        IFileVaultService fileVault,
        IRecoveryService recovery)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _fileVault = fileVault ?? throw new ArgumentNullException(nameof(fileVault));
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
    }

    public AppState State => _state;
    public event EventHandler<AppState>? StateChanged;
    public string SessionId { get; } = Guid.NewGuid().ToString("D");

    public AuthMode? CurrentAuthMode
    {
        get
        {
            if (_config == null) return null;
            return ParseAuthMode(_config.Security.AuthMode);
        }
    }

    public async Task<Result> BootAsync(CancellationToken ct = default)
    {
        try
        {
            var configResult = await _storage.LoadConfigAsync(ct);

            if (!configResult.IsSuccess)
            {
                if (configResult.ErrorCode == ErrorCode.ConfigMissing)
                {
                    _config = null;
                    SetState(AppState.FirstRun);
                    return Result.Ok();
                }
                SetState(AppState.Error);
                return Result.Fail(configResult.ErrorCode, configResult.Message);
            }

            _config = configResult.EnsureSuccess();

            if (_config.SchemaVersion > LockVaultConstants.CurrentSchemaVersion)
            {
                SetState(AppState.Error);
                return Result.Fail(ErrorCode.UnsupportedVersion,
                    $"配置 schema 版本 {_config.SchemaVersion} 不被当前版本支持。");
            }

            if (_recovery.RequiresRecovery())
            {
                SetState(AppState.Recovery);
                return Result.Ok();
            }

            // 自动解锁：DPAPI / PasswordSaved 模式 + AutoUnlock 开启 → 直接进入 Running
            var authMode = ParseAuthMode(_config.Security.AuthMode);
            if (_config.Security.AutoUnlock && authMode is AuthMode.WindowsDpapi or AuthMode.PasswordSaved)
            {
                var initResult = _crypto.Init(_config.Crypto);
                if (initResult.IsSuccess)
                {
                    SetState(AppState.Running);
                    return Result.Ok();
                }
                // 自动解锁失败则回退到手动解锁
            }

            SetState(AppState.Locked);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            SetState(AppState.Error);
            return Result.Fail(ErrorCode.IoFailure, $"启动失败：{ex.Message}");
        }
    }

    public async Task<Result> CreateVaultAsync(string? password, AuthMode mode, CancellationToken ct = default)
    {
        if (_state != AppState.FirstRun)
            return Result.Fail(ErrorCode.Unauthorized, $"当前状态 {_state} 不允许创建 vault。");

        if (mode == AuthMode.Password && string.IsNullOrWhiteSpace(password))
            return Result.Fail(ErrorCode.InvalidArgument, "密码模式需要提供密码。");

        try
        {
            var cryptoConfig = new CryptoConfig
            {
                AuthMode = mode.ToString().ToLowerInvariant(),
            };

            Result createResult;

            if (mode == AuthMode.Password)
            {
                createResult = _crypto.CreateVault(cryptoConfig, password!);
            }
            else
            {
                createResult = _crypto.CreateVault(cryptoConfig);
            }

            if (!createResult.IsSuccess)
                return Result.Fail(createResult.ErrorCode, createResult.Message);

            _config = new VaultConfig
            {
                SchemaVersion = LockVaultConstants.CurrentSchemaVersion,
                VaultVersion = LockVaultConstants.CurrentVaultVersion,
                VaultId = Guid.NewGuid().ToString("D"),
                DeviceId = Guid.NewGuid().ToString("D"),
                Crypto = cryptoConfig,
                Security = new SecurityConfig
                {
                    AuthMode = cryptoConfig.AuthMode,
                    AutoUnlock = mode != AuthMode.Password, // DPAPI/PasswordSaved 默认开启自动解锁
                },
            };

            var saveResult = await _storage.SaveConfigAsync(_config, ct);
            if (!saveResult.IsSuccess)
            {
                _crypto.Lock();
                _config = null;
                return saveResult;
            }

            SetState(AppState.Running);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            _crypto.Lock();
            SetState(AppState.Error);
            return Result.Fail(ErrorCode.IoFailure, $"创建 vault 失败：{ex.Message}");
        }
    }

    public async Task<Result> UnlockAsync(string? password = null, CancellationToken ct = default)
    {
        if (_state != AppState.Locked)
            return Result.Fail(ErrorCode.Unauthorized, $"当前状态 {_state} 不允许解锁。");

        if (_config == null)
            return Result.Fail(ErrorCode.ConfigMissing, "配置未加载。");

        var authMode = ParseAuthMode(_config.Security.AuthMode);

        Result initResult;

        if (authMode == AuthMode.Password)
        {
            if (string.IsNullOrWhiteSpace(password))
                return Result.Fail(ErrorCode.InvalidArgument, "密码模式需要提供密码。");
            initResult = _crypto.Init(_config.Crypto, password!);
        }
        else
        {
            initResult = _crypto.Init(_config.Crypto);
        }

        if (!initResult.IsSuccess)
            return initResult;

        SetState(AppState.Running);
        return Result.Ok();
    }

    public async Task LockAsync()
    {
        if (_state != AppState.Running) return;

        // Auto-sync: UI 层已做离开检查（是/否/取消）；到这步视为确认保存所有修改
        await _fileVault.AutoSyncAsync(applyChanges: true);

        _crypto.Lock();
        SetState(AppState.Locked);
    }

    public async Task<Result> ShutdownAsync(CancellationToken ct = default)
    {
        try
        {
            // 关闭程序：UI 层 MainWindow 已做离开检查；到这步视为确认保存所有修改
            await _fileVault.AutoSyncAsync(applyChanges: true, ct);

            _crypto.Lock();

            var workspaceDir = _storage.GetWorkspaceDir(SessionId);
            try
            {
                if (Directory.Exists(workspaceDir))
                    Directory.Delete(workspaceDir, recursive: true);
            }
            catch { }

            SetState(AppState.Locked);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            SetState(AppState.Error);
            return Result.Fail(ErrorCode.IoFailure, $"关闭失败：{ex.Message}");
        }
    }

    /// <summary>解析认证模式字符串。</summary>
    private static AuthMode ParseAuthMode(string authMode)
    {
        return authMode?.ToLowerInvariant() switch
        {
            "password" or "" or null => AuthMode.Password,
            "dpapi" or "windowsdpapi" => AuthMode.WindowsDpapi,
            "saved" or "passwordsaved" or "none" => AuthMode.PasswordSaved,
            _ => AuthMode.Password,
        };
    }

    private void SetState(AppState newState)
    {
        if (_state == newState) return;
        _state = newState;
        StateChanged?.Invoke(this, newState);
    }
}
