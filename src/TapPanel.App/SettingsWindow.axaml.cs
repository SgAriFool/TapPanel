using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>设置窗口：选择/录制唤起方式、开机自启、页面标签开关。</summary>
public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private string _shortcut = "";
    private bool _capturing;

    public event Action? Saved;

    public SettingsWindow() : this(new AppConfig()) { }

    public SettingsWindow(AppConfig config)
    {
        InitializeComponent();
        _config = config;

        switch (config.Trigger)
        {
            case GlobalTrigger.MouseX1: RbX1.IsChecked = true; break;
            case GlobalTrigger.MouseX2: RbX2.IsChecked = true; break;
            case GlobalTrigger.MouseMiddle: RbMiddle.IsChecked = true; break;
            default:
                RbKey.IsChecked = true;
                _shortcut = config.Trigger;
                TxtShortcut.Text = config.Trigger;
                break;
        }
        ChkStartup.IsChecked = config.RunAtStartup;
        ChkTabs.IsChecked = config.ShowPageTabs;

        ShortcutBox.PointerPressed += (_, _) => StartCapture();
        ShortcutBox.KeyDown += OnShortcutKeyDown;
        RbKey.IsCheckedChanged += (_, _) => { if (RbKey.IsChecked == true) StartCapture(); };
        WindowActivation.Attach(this);
    }

    private void StartCapture()
    {
        RbKey.IsChecked = true;
        _capturing = true;
        ShortcutBox.Focus();
        TxtShortcut.Text = "请按下组合键…（Esc 取消）";
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_capturing && RbKey.IsChecked != true) return;
        _capturing = true;

        var key = e.Key;
        // 单独按下修饰键时不结束录制
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            TxtShortcut.Text = BuildDisplay(e.KeyModifiers, null);
            e.Handled = true;
            return;
        }

        if (key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            _capturing = false;
            TxtShortcut.Text = string.IsNullOrEmpty(_shortcut) ? "点击此处后按下组合键（如 Ctrl+Alt+Space）" : _shortcut;
            e.Handled = true;
            return;
        }

        var name = KeyToName(key);
        if (name == null)
        {
            e.Handled = true;
            return;
        }

        // 普通字母/数字要求至少带一个修饰键，避免抢占日常输入；F1~F24 可单独使用
        bool isFunctionKey = name.StartsWith("F") && int.TryParse(name[1..], out var fn) && fn >= 1 && fn <= 24;
        if (e.KeyModifiers == KeyModifiers.None && !isFunctionKey)
        {
            TxtShortcut.Text = "请加上 Ctrl / Alt / Shift / Win 后再按一次";
            e.Handled = true;
            return;
        }

        var combo = BuildDisplay(e.KeyModifiers, name);
        if (!Keyboard.TryParseCombo(combo, out _, out _, out _))
        {
            TxtShortcut.Text = $"不支持的按键：{combo}";
            e.Handled = true;
            return;
        }

        _shortcut = combo;
        _capturing = false;
        TxtShortcut.Text = combo;
        e.Handled = true;
    }

    private static string BuildDisplay(KeyModifiers mods, string? key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (mods.HasFlag(KeyModifiers.Meta)) parts.Add("Win");
        if (key != null) parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>把 Avalonia 的 Key 映射为按键名（与 Keyboard.TryParseCombo 对应）。</summary>
    private static string? KeyToName(Key key)
    {
        // 字母
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        // 主键盘数字
        if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString();
        // 小键盘数字
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return ((int)(key - Key.NumPad0)).ToString();
        // 功能键
        if (key >= Key.F1 && key <= Key.F24) return key.ToString();

        return key switch
        {
            Key.Space => "Space",
            Key.Tab => "Tab",
            Key.Enter => "Enter",
            Key.Escape => "Esc",
            Key.Back => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemTilde => "`",
            _ => null,
        };
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        string trigger;
        if (RbMiddle.IsChecked == true) trigger = GlobalTrigger.MouseMiddle;
        else if (RbX1.IsChecked == true) trigger = GlobalTrigger.MouseX1;
        else if (RbX2.IsChecked == true) trigger = GlobalTrigger.MouseX2;
        else
        {
            if (string.IsNullOrWhiteSpace(_shortcut) || !Keyboard.TryParseCombo(_shortcut, out _, out _, out _))
            {
                TxtHint.Text = "请先在输入框里录制一个有效的键盘快捷键，例如 Ctrl+Alt+Space。";
                return;
            }
            trigger = _shortcut;
        }

        _config.Trigger = trigger;
        _config.RunAtStartup = ChkStartup.IsChecked == true;
        _config.ShowPageTabs = ChkTabs.IsChecked == true;
        ConfigStore.Save(_config);
        StartupManager.Set(_config.RunAtStartup);
        Saved?.Invoke();
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnOpenConfig(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(ConfigStore.ConfigPath)) ConfigStore.Save(_config);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ConfigStore.ConfigPath) { UseShellExecute = true });
        }
        catch
        {
            // 忽略
        }
    }
}
