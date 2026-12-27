using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>
/// 无边框、不抢占焦点的浮动面板。点击动作后先隐藏面板，再把按键/文本发送给原前台窗口。
/// </summary>
public partial class PanelWindow : Window
{
    private AppConfig _config = new();
    private ActionPage? _currentPage;
    private readonly ActionExecutor _executor;
    private string _process = "";

    public event Action? BatchRequested;

    /// <summary>动作执行结果 / 失败提示，由 App 显示 Toast。</summary>
    public event Action<string, string>? NotifyRequested;

    /// <summary>点击面板右上角「管理」时触发，由 App 打开动作管理窗口。</summary>
    public event Action? ManageRequested;

    public PanelWindow()
    {
        InitializeComponent();
        _executor = new ActionExecutor();
        _executor.BatchRequested += () => BatchRequested?.Invoke();
        Deactivated += (_, _) => Hide();
    }

    /// <summary>设置配置引用（配置重载后由 App 调用）。</summary>
    public void SetConfig(AppConfig config)
    {
        _config = config;
        if (_currentPage != null)
        {
            var refreshed = config.Pages.FirstOrDefault(p => p.Id == _currentPage.Id) ?? _currentPage;
            LoadPage(refreshed);
        }
    }

    /// <summary>显示面板并定位到鼠标附近。</summary>
    public void ShowFor(ActionPage page, string process, string appTitle)
    {
        _process = process;
        AppTitle.Text = string.IsNullOrEmpty(appTitle) ? page.Name : $"{appTitle}  ·  {page.Name}";
        LoadPage(page);
        ShowAndPosition();
    }

    /// <summary>若面板可见则隐藏并返回 true。</summary>
    public bool HideIfVisible()
    {
        if (!IsVisible) return false;
        Hide();
        return true;
    }

    private void LoadPage(ActionPage page)
    {
        _currentPage = page;
        ActionsHost.ItemsSource = page.Actions;
        StatusText.Text = page.Actions.Count == 0
            ? "此页还没有动作，点右上角「管理」添加"
            : "再次按唤起键或点击面板外收起 · 右上角「管理」可增删页面和动作";
        RebuildTabs(page);
    }

    private void OnManageClick(object? sender, RoutedEventArgs e)
    {
        Hide();
        ManageRequested?.Invoke();
    }

    private void RebuildTabs(ActionPage active)
    {
        PageTabs.Children.Clear();
        if (!_config.ShowPageTabs || _config.Pages.Count <= 1) return;

        foreach (var page in _config.Pages)
        {
            var btn = new Button
            {
                Content = page.Name,
                Tag = page,
            };
            btn.Classes.Add("tab");
            if (ReferenceEquals(page, active)) btn.Classes.Add("active");
            btn.Click += (_, _) => LoadPage(page);
            PageTabs.Children.Add(btn);
        }
    }

    private void ShowAndPosition()
    {
        if (!IsVisible)
        {
            // 记录是否处于激活状态（正常应为未激活）
            Show();
            ApplyNoActivateStyle();
        }

        // 按当前鼠标位置重新定位
        Native.GetCursorPos(out var pt);
        var screen = Screens.ScreenFromPoint(new PixelPoint(pt.X, pt.Y)) ?? Screens.Primary;
        if (screen == null) return;

        double scale = screen.Scaling;
        int w = (int)(ClientSize.Width * scale);
        int h = (int)(ClientSize.Height * scale);
        var wa = screen.WorkingArea;

        int x = pt.X - w / 2;
        int y = pt.Y + 20;
        if (y + h > wa.Bottom - 8) y = pt.Y - h - 20;
        x = Math.Clamp(x, wa.X + 8, Math.Max(wa.X + 8, wa.Right - w - 8));
        y = Math.Clamp(y, wa.Y + 8, Math.Max(wa.Y + 8, wa.Bottom - h - 8));
        Position = new PixelPoint(x, y);
    }

    /// <summary>给窗口加上 WS_EX_NOACTIVATE 与 WS_EX_TOOLWINDOW，确保点击面板不抢走前台焦点。</summary>
    private void ApplyNoActivateStyle()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;
        long ex = Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE).ToInt64();
        ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(handle, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>屏幕像素点是否落在面板范围内（用于点击面板外自动收起）。</summary>
    public bool ContainsScreenPoint(int px, int py)
    {
        if (!IsVisible) return false;
        var screen = Screens.ScreenFromPoint(new PixelPoint(px, py)) ?? Screens.Primary;
        double scale = screen?.Scaling ?? 1.0;
        int left = Position.X, top = Position.Y;
        int right = left + (int)(ClientSize.Width * scale);
        int bottom = top + (int)(ClientSize.Height * scale);
        return px >= left && px <= right && py >= top && py <= bottom;
    }

    private async void OnActionClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ActionItem item) return;

        // 先隐藏面板，把焦点还给原来的应用窗口
        Hide();
        await Task.Delay(90);

        try
        {
            var result = await _executor.ExecuteAsync(item);
            if (!string.IsNullOrWhiteSpace(result))
                NotifyRequested?.Invoke($"动作「{item.Title}」", result);
        }
        catch (Exception ex)
        {
            NotifyRequested?.Invoke($"动作「{item.Title}」", "执行失败：" + ex.Message);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // 面板只隐藏不关闭，避免销毁后无法再次唤出
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
