using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using TapPanel.Core;

namespace TapPanel.App;

public partial class App : Application
{
    private AppConfig _config = null!;
    private GlobalTrigger? _trigger;
    private PanelWindow? _panel;
    private SettingsWindow? _settings;
    private BatchRenameWindow? _batch;
    private ConfigWindow? _configWin;
    private TrayIcon? _tray;
    private string _lastProcess = "";
    private IClassicDesktopStyleApplicationLifetime? _desktop;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            // 托盘常驻：只有显式退出才结束进程，隐藏最后一个窗口不退出
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) => { if (!_exitingByUser) LogError("lifetime 意外自行结束（非用户退出）"); };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError("Unhandled: " + e.ExceptionObject);
            _config = ConfigStore.Load();
            StartupManager.Set(_config.RunAtStartup);

            _panel = new PanelWindow();
            _panel.SetConfig(_config);
            _panel.BatchRequested += OpenBatchWindow;
            _panel.ManageRequested += OpenConfigWindow;
            _panel.SettingsRequested += OpenSettings;
            _panel.NotifyRequested += (title, message) =>
                Dispatcher.UIThread.Post(() => ShowToast(title, message));

            _trigger = new GlobalTrigger();
            _trigger.Triggered += OnTriggered;
            _trigger.MouseDown += OnGlobalMouseDown;
            _trigger.Start(_config.Trigger);

            CreateTray();
            StartActivateListener();

            // 启动成功提示：右下角轻提示，不抢焦点，几秒后自动消失
            DispatcherTimer.RunOnce(
                () => ShowToast("TapPanel 已启动",
                    $"按 {TriggerDisplay(_config.Trigger)} 唤出面板，面板右上角「设置」可自定义唤出方式、「管理」可编辑动作；托盘图标右键可设置或退出。"),
                TimeSpan.FromMilliseconds(600));
        }
        base.OnFrameworkInitializationCompleted();
    }

    // ---------------- 单实例通知 ----------------

    /// <summary>监听第二个实例的激活通知：已有实例运行时不再启动新进程，而是唤出面板并提示。</summary>
    private void StartActivateListener()
    {
        var evt = Program.ActivateEvent;
        if (evt == null) return;
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    evt.WaitOne();
                }
                catch
                {
                    break;
                }
                if (_exitingByUser) break;
                try
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_exitingByUser) return;
                        ShowPanel(toggle: false);
                        ShowToast("TapPanel 已在运行", "无需重复启动，已为你唤出面板。");
                    });
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "TapPanel.Activate",
        };
        thread.Start();
    }

    // ---------------- 轻提示 ----------------

    private ToastWindow? _toast;

    private void ShowToast(string title, string message)
    {
        try
        {
            _toast?.Close();
            var toast = new ToastWindow(title, message, TimeSpan.FromSeconds(4));
            _toast = toast;
            toast.Closed += (_, _) => { if (ReferenceEquals(_toast, toast)) _toast = null; };
            toast.Show();
        }
        catch
        {
            // 提示失败不影响主流程
        }
    }

    // ---------------- 托盘 ----------------

    private void CreateTray()
    {
        var menu = new NativeMenu();

        var miShow = new NativeMenuItem("显示面板");
        miShow.Click += (_, _) => Dispatcher.UIThread.Post(ShowPanelFromTray);
        menu.Items.Add(miShow);

        var miManage = new NativeMenuItem("管理面板动作");
        miManage.Click += (_, _) => Dispatcher.UIThread.Post(OpenConfigWindow);
        menu.Items.Add(miManage);

        var miSettings = new NativeMenuItem("设置");
        miSettings.Click += (_, _) => Dispatcher.UIThread.Post(OpenSettings);
        menu.Items.Add(miSettings);

        menu.Items.Add(new NativeMenuItemSeparator());

        var miConfig = new NativeMenuItem("打开配置文件");
        miConfig.Click += (_, _) => Dispatcher.UIThread.Post(OpenConfigFile);
        menu.Items.Add(miConfig);

        var miReload = new NativeMenuItem("重新加载配置");
        miReload.Click += (_, _) => Dispatcher.UIThread.Post(ReloadConfig);
        menu.Items.Add(miReload);

        menu.Items.Add(new NativeMenuItemSeparator());

        var miExit = new NativeMenuItem("退出");
        miExit.Click += (_, _) => Dispatcher.UIThread.Post(ExitApp);
        menu.Items.Add(miExit);

        _tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://TapPanel/Assets/app.ico"))),
            ToolTipText = $"TapPanel（{TriggerDisplay(_config.Trigger)} 唤出）",
            Menu = menu,
            IsVisible = true,
        };
        _tray.Clicked += (_, _) => Dispatcher.UIThread.Post(ShowPanelFromTray);
        TrayIcon.SetIcons(this, new TrayIcons { _tray });
    }

    private void UpdateTrayTip()
    {
        if (_tray != null)
            _tray.ToolTipText = $"TapPanel（{TriggerDisplay(_config.Trigger)} 唤出）";
    }

    private static string TriggerDisplay(string trigger) => trigger switch
    {
        GlobalTrigger.MouseMiddle => "鼠标中键",
        GlobalTrigger.MouseX1 => "鼠标侧键 X1",
        GlobalTrigger.MouseX2 => "鼠标侧键 X2",
        _ => trigger,
    };

    // ---------------- 触发与面板 ----------------

    private void OnTriggered()
    {
        // 来自钩子线程，切回 UI 线程
        Dispatcher.UIThread.Post(TogglePanel);
    }

    private void OnGlobalMouseDown(int px, int py)
    {
        if (_panel == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_panel.IsVisible && !_panel.IsDragging && !_panel.ContainsScreenPoint(px, py))
                _panel.Hide();
        });
    }

    private void TogglePanel() => ShowPanel(toggle: true);

    private void ShowPanelFromTray() => ShowPanel(toggle: true);

    /// <summary>显示或切换面板。toggle=true 时已显示则收起；false 时已显示则保持不动。</summary>
    private void ShowPanel(bool toggle)
    {
        if (_panel == null) return;
        if (_panel.IsVisible)
        {
            if (toggle) _panel.Hide();
            return;
        }
        // 管理/设置窗口打开时不弹面板，避免遮挡
        if (_settings is { IsVisible: true } || _configWin is { IsVisible: true }) return;

        var (process, _) = ForegroundApp.Get();
        // 优先以鼠标所在窗口为目标：自动聚焦该窗口，并按它的进程切换专属页
        var hovered = ForegroundApp.FocusWindowUnderCursor();
        if (!string.IsNullOrEmpty(hovered)) process = hovered;
        // 前台是本程序自己的窗口时（如第二个实例唤出），沿用上次记录的目标应用
        if (!string.Equals(process, "tappanel", StringComparison.OrdinalIgnoreCase))
            _lastProcess = process;
        var common = _config.Pages.FirstOrDefault(p => p.IsDefault) ?? _config.Pages.FirstOrDefault();
        if (common == null) return;
        ActionPage? processPage = null;
        if (!string.IsNullOrEmpty(_lastProcess))
        {
            processPage = _config.Pages.FirstOrDefault(pg =>
                !ReferenceEquals(pg, common) &&
                pg.Processes.Any(p => string.Equals(NormalizeProcessName(p), _lastProcess, StringComparison.OrdinalIgnoreCase)));
        }
        _panel.ShowFor(common, processPage, FriendlyName(_lastProcess));
    }

    /// <summary>把页面里填写的进程别名归一化（任务栏 / 桌面等特殊窗口）。</summary>
    private static string NormalizeProcessName(string name)
    {
        var t = name.Trim();
        if (string.Equals(t, "任务栏", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "taskbar", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "shell_traywnd", StringComparison.OrdinalIgnoreCase))
            return "taskbar";
        if (string.Equals(t, "桌面", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "desktop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "progman", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "workerw", StringComparison.OrdinalIgnoreCase))
            return "desktop";
        return t.ToLowerInvariant();
    }

    private static string FriendlyName(string process) => process switch
    {
        "chrome" => "Chrome",
        "msedge" => "Edge",
        "firefox" => "Firefox",
        "brave" => "Brave",
        "explorer" => "资源管理器",
        "taskbar" => "任务栏",
        "desktop" => "桌面",
        "notepad" => "记事本",
        "code" => "VS Code",
        "devenv" => "Visual Studio",
        "wechat" => "微信",
        "weixin" => "微信",
        "qq" => "QQ",
        "winword" => "Word",
        "excel" => "Excel",
        "powerpnt" => "PowerPoint",
        "wps" => "WPS",
        "windowsterminal" => "终端",
        "cmd" => "命令提示符",
        "powershell" => "PowerShell",
        "pwsh" => "PowerShell",
        "" => "桌面",
        _ => process.Length > 0 ? char.ToUpperInvariant(process[0]) + process[1..] : "桌面",
    };

    // ---------------- 窗口与配置 ----------------

    private void OpenSettings()
    {
        if (_panel != null && _panel.IsVisible) _panel.Hide();
        if (_settings is { IsVisible: true })
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_config);
        _settings.Saved += OnSettingsSaved;
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void OnSettingsSaved()
    {
        ApplyConfig(ConfigStore.Load());
    }

    private void ReloadConfig()
    {
        ApplyConfig(ConfigStore.Load());
    }

    private void ApplyConfig(AppConfig config)
    {
        _config = config;
        _panel?.SetConfig(_config);
        _trigger?.Start(_config.Trigger);
        UpdateTrayTip();
    }

    private void OpenConfigWindow()
    {
        if (_panel != null && _panel.IsVisible) _panel.Hide();
        if (_configWin is { IsVisible: true })
        {
            _configWin.Activate();
            return;
        }
        _configWin = new ConfigWindow();
        // ConfigWindow 内部已写入配置文件，这里只需让新配置立即生效
        _configWin.Saved += ApplyConfig;
        _configWin.Closed += (_, _) => _configWin = null;
        _configWin.Show();
    }

    private void OpenBatchWindow()
    {
        if (_batch is { IsVisible: true })
        {
            _batch.Activate();
            return;
        }
        _batch = new BatchRenameWindow();
        _batch.Closed += (_, _) => _batch = null;
        _batch.Show();
    }

    private void OpenConfigFile()
    {
        try
        {
            if (!File.Exists(ConfigStore.ConfigPath)) ConfigStore.Save(_config);
            Process.Start(new ProcessStartInfo(ConfigStore.ConfigPath) { UseShellExecute = true });
        }
        catch
        {
            // 忽略打开失败
        }
    }

    /// <summary>把未处理异常写入 exe 同级目录的 error.log，便于排查。</summary>
    private static void LogError(string message)
    {
        try
        {
            Directory.CreateDirectory(ConfigStore.DataDir);
            File.AppendAllText(Path.Combine(ConfigStore.DataDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
        }
        catch
        {
            // 忽略日志写入失败
        }
    }

    private bool _exitingByUser;

    private void ExitApp()
    {
        _exitingByUser = true;
        _trigger?.Dispose();
        if (_tray != null) _tray.IsVisible = false;
        if (_batch != null) _batch.Close();
        if (_configWin != null) _configWin.Close();
        if (_settings != null) _settings.Close();
        _desktop?.Shutdown();
    }
}
