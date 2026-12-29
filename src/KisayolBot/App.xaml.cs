using System.IO;
using System.Windows;
using KisayolBot.Models;
using KisayolBot.Services;

namespace KisayolBot;

public partial class App : System.Windows.Application
{
    private SingleInstanceManager? _singleInstance;
    private BotLogger? _logger;
    private ConfigStore? _configStore;
    private IStartupManager? _startupManager;
    private TriggerMatcher? _matcher;
    private MacroExecutor? _macroExecutor;
    private GlobalInputHookService? _hookService;
    private TrayIconService? _trayService;
    private MainWindow? _mainWindow;
    private AppConfig _config = new();
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var smokeTest = e.Args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));

        if (smokeTest)
        {
            RunSmokeTest();
            return;
        }

        _singleInstance = new SingleInstanceManager();
        if (!_singleInstance.IsPrimaryInstance)
        {
            _singleInstance.SignalPrimaryInstance();
            Shutdown(0);
            return;
        }

        _logger = new BotLogger();
        _configStore = new ConfigStore(logger: _logger);
        _startupManager = new RegistryStartupManager();
        _config = _configStore.Load();

        string? startupWarning = null;
        try
        {
            _startupManager.SetEnabled(_config.StartWithWindows);
        }
        catch (Exception ex)
        {
            _logger.Error("Başlangıç ayarı senkronize edilemedi", ex);
            startupWarning = "Windows başlangıç ayarı yazılamadı.";
        }

        InitializeBotServices();

        _mainWindow = new MainWindow(
            _config,
            _configStore,
            _startupManager,
            _matcher!,
            _macroExecutor!,
            _hookService!,
            _trayService!,
            ShutdownApp,
            startupWarning);

        _singleInstance.StartListening(() => Dispatcher.BeginInvoke(ShowMainWindow));

        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    private void InitializeBotServices()
    {
        _matcher = new TriggerMatcher
        {
            IsPaused = _config.Paused
        };
        _matcher.UpdateShortcuts(_config.Shortcuts);

        _macroExecutor = new MacroExecutor(new Win32ClipboardService(), new Win32InputSender(), _logger!);
        _macroExecutor.UpdateSettings(_config);

        _hookService = new GlobalInputHookService(_matcher, Dispatcher, _logger!);
        _hookService.ShortcutTriggered += shortcut => _macroExecutor.Enqueue(shortcut);
        _hookService.ActiveTypingCancelRequested += () =>
        {
            if (_macroExecutor.IsHumanTypingActive)
            {
                _macroExecutor.CancelCurrentTyping();
            }
        };

        try
        {
            _hookService.Install();
        }
        catch (Exception ex)
        {
            _logger!.Error("Global hook kurulamadı", ex);
            System.Windows.MessageBox.Show(
                $"Klavye/mouse dinleyicisi başlatılamadı:\n{ex.Message}",
                "Kısayol Bot Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        _trayService = new TrayIconService(_config.Paused, _config.StartWithWindows);
        _trayService.OpenPanelRequested += () => Dispatcher.BeginInvoke(ShowMainWindow);
        _trayService.TogglePauseRequested += () => Dispatcher.BeginInvoke(() => _mainWindow?.TogglePauseFromTray());
        _trayService.ToggleStartupRequested += () => Dispatcher.BeginInvoke(() => _mainWindow?.ToggleStartupFromTray());
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(ShutdownApp);
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void RunSmokeTest()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "KisayolBot_Smoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = new BotLogger(Path.Combine(tempDir, "bot.log"));
            var store = new ConfigStore(Path.Combine(tempDir, "config.json"), logger);
            var config = store.Load();
            var matcher = new TriggerMatcher();
            using var executor = new MacroExecutor(new Win32ClipboardService(), new Win32InputSender(), logger);
            using var hook = new GlobalInputHookService(matcher, Dispatcher, logger);
            hook.Install();
            if (!hook.IsInstalled)
            {
                throw new InvalidOperationException("Hook kurulumu doğrulanamadı.");
            }

            using var tray = new TrayIconService(config.Paused, config.StartWithWindows);
            var startup = new NoOpStartupManager();
            var window = new MainWindow(config, store, startup, matcher, executor, hook, tray, () => { });
            window.AllowRealClose();
            window.Close();

            Console.WriteLine("SMOKE_TEST_OK");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SMOKE_TEST_FAILED: {ex.Message}");
            Shutdown(1);
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Geçici temizlik
            }
        }
    }

    private void ShutdownApp()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;

        _mainWindow?.AllowRealClose();
        _hookService?.Dispose();
        _macroExecutor?.Dispose();
        _trayService?.Dispose();
        _singleInstance?.Dispose();
        _mainWindow?.Close();

        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hookService?.Dispose();
        _macroExecutor?.Dispose();
        _trayService?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private sealed class NoOpStartupManager : IStartupManager
    {
        public bool IsEnabled() => true;
        public void SetEnabled(bool enabled) { }
        public string BuildStartupCommand(string exePath) => $"\"{exePath}\" --minimized";
    }
}
