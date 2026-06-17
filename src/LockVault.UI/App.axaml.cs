using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;
using LockVault.Contracts.Storage;
using LockVault.Core.Crypto;
using LockVault.Storage;
using LockVault.Storage.Database;
using LockVault.Services.VaultNote;
using LockVault.Services.FileVault;
using LockVault.Services.Clipboard;
using LockVault.Services.Recovery;
using LockVault.Services.Session;
using LockVault.UI.ViewModels;

namespace LockVault.UI;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var collection = new ServiceCollection();

        // ── 路径解析 ──
        var vaultRoot = StorageService.ResolveVaultRoot(new StorageConfig { Mode = "portable" });
        var storage = new StorageService(vaultRoot);
        collection.AddSingleton<IStorageService>(storage);

        // ── 数据库 ──
        var dbFactory = new DatabaseFactory(storage.DatabasePath);
        dbFactory.CreateConnection().Dispose(); // 初始化 schema
        collection.AddSingleton<IDatabaseFactory>(dbFactory);

        // ── 加密 ──
        var crypto = new CryptoService();
        collection.AddSingleton<ICryptoService>(crypto);

        // ── 业务服务 ──
        collection.AddSingleton<IFileVaultService>(sp =>
            new FileVaultService(
                sp.GetRequiredService<ICryptoService>(),
                sp.GetRequiredService<IDatabaseFactory>(),
                sp.GetRequiredService<IStorageService>(),
                "ui-session"));

        collection.AddSingleton<IRecoveryService>(sp =>
            new RecoveryService(
                sp.GetRequiredService<IStorageService>(),
                sp.GetRequiredService<IFileVaultService>(),
                "ui-session"));

        collection.AddSingleton<IVaultNoteService>(sp =>
            new VaultNoteService(
                sp.GetRequiredService<ICryptoService>(),
                sp.GetRequiredService<IDatabaseFactory>()));

        collection.AddSingleton<ISessionService>(sp =>
            new SessionService(
                sp.GetRequiredService<IStorageService>(),
                sp.GetRequiredService<ICryptoService>(),
                sp.GetRequiredService<IFileVaultService>(),
                sp.GetRequiredService<IRecoveryService>()));

        collection.AddSingleton<IClipboardService>(sp =>
            new LockVault.Services.Clipboard.ClipboardService(
                sp.GetRequiredService<ICryptoService>()));

        // ── UI 服务 ──
        collection.AddSingleton<LockVault.UI.Services.IConfirmDialogService>(
            new LockVault.UI.Services.ConfirmDialogService());

        // ── ViewModels ──
        collection.AddSingleton<MainViewModel>();
        collection.AddTransient<UnlockViewModel>();
        collection.AddTransient<VaultNoteViewModel>();
        collection.AddTransient<FileVaultViewModel>();
        collection.AddTransient<RecoveryViewModel>();
        collection.AddTransient<SettingsViewModel>();
        collection.AddSingleton<ClipboardViewModel>();
        collection.AddTransient<FirstRunViewModel>();

        Services = collection.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainViewModel = Services.GetRequiredService<MainViewModel>();
            desktop.MainWindow = new MainWindow { DataContext = mainViewModel };
            _ = mainViewModel.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
