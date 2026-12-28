using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>
/// 无边框、不抢占焦点的浮动面板。点击动作后先隐藏面板，再把按键/文本发送给原前台窗口。
/// 面板分上下两块：上半部分是任何场景都可用的通用动作，下半部分随当前前台应用切换专属动作。
/// </summary>
public partial class PanelWindow : Window
{
    private AppConfig _config = new();
    private ActionPage? _commonPage;
    private ActionPage? _processPage;
    private string _appTitle = "";
    private readonly ActionExecutor _executor;
    private bool _dragging;
    private PixelPoint _dragStartPosition;
    private int _dragStartCursorX;
    private int _dragStartCursorY;
    private ActionItem? _menuTarget;
    private ActionPage? _menuPage;

    // 动作按钮的左键按下 / 拖动排序状态
    private ActionItem? _pressItem;
    private ActionPage? _pressPage;
    private ItemsControl? _pressHost;
    private Control? _pressButton;
    private Point _pressStartPoint;
    private bool _pressPending;
    private bool _reordering;

    public event Action? BatchRequested;

    /// <summary>动作执行结果 / 失败提示，由 App 显示 Toast。</summary>
    public event Action<string, string>? NotifyRequested;

    /// <summary>点击顶部「管理」时触发，由 App 打开动作管理窗口。</summary>
    public event Action? ManageRequested;

    /// <summary>点击顶部「设置」时触发，由 App 打开设置窗口（自定义呼出方式等）。</summary>
    public event Action? SettingsRequested;

    /// <summary>是否正在拖动面板（拖动时点击面板外不自动收起）。</summary>
    public bool IsDragging => _dragging;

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
        if (_commonPage == null) return;
        var commonId = _commonPage.Id;
        var processId = _processPage?.Id;
        _commonPage = config.Pages.FirstOrDefault(p => p.Id == commonId)
                      ?? config.Pages.FirstOrDefault(p => p.IsDefault)
                      ?? config.Pages.FirstOrDefault();
        _processPage = processId == null ? null : config.Pages.FirstOrDefault(p => p.Id == processId);
        if (ReferenceEquals(_processPage, _commonPage)) _processPage = null;
        LoadSections();
    }

    /// <summary>显示面板并定位到鼠标中心。commonPage 恒显示在上半部分，processPage 为当前应用专属页（可为空）。</summary>
    public void ShowFor(ActionPage commonPage, ActionPage? processPage, string appTitle)
    {
        EndActionPress(null);
        CloseActionMenu();
        _commonPage = commonPage;
        _processPage = ReferenceEquals(processPage, commonPage) ? null : processPage;
        _appTitle = appTitle;
        LoadSections();
        ShowAndPosition();
    }

    /// <summary>若面板可见则隐藏并返回 true。</summary>
    public bool HideIfVisible()
    {
        if (!IsVisible) return false;
        Hide();
        return true;
    }

    private void LoadSections()
    {
        var title = string.IsNullOrWhiteSpace(_appTitle) ? "当前应用" : _appTitle;
        AppTitle.Text = title;
        ProcessHeader.Text = _processPage == null ? $"{title} · 暂无专属动作" : $"{title} · {_processPage.Name}";

        CommonActionsHost.ItemsSource = _commonPage?.Actions;
        ProcessActionsHost.ItemsSource = _processPage?.Actions;
        ProcessActionsHost.IsVisible = _processPage != null;
        ProcessEmptyHint.IsVisible = _processPage == null;

        BtnAddCommon.IsEnabled = _commonPage != null;
        BtnAddProcess.IsVisible = _processPage != null;
        bool hasClip = ActionClipboard.HasItems;
        BtnPasteCommon.IsVisible = hasClip && _commonPage != null;
        BtnPasteProcess.IsVisible = hasClip && _processPage != null;

        int count = (_commonPage?.Actions.Count ?? 0) + (_processPage?.Actions.Count ?? 0);
        StatusText.Text = count == 0
            ? "还没有动作，点区块右上角「＋ 添加」直接创建"
            : "拖动面板空白处可移动 · 拖动动作可排序 · 右键动作可编辑 / 删除 / 复制 / 剪切";
    }

    private void OnManageClick(object? sender, RoutedEventArgs e)
    {
        Hide();
        ManageRequested?.Invoke();
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        Hide();
        SettingsRequested?.Invoke();
    }

    // ---------------- 拖动面板 ----------------

    private void OnPanelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (IsInsideAction(e.Source as Visual)) return;

        _dragging = true;
        _dragStartPosition = Position;
        Native.GetCursorPos(out var pt);
        _dragStartCursorX = pt.X;
        _dragStartCursorY = pt.Y;
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void OnPanelPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndDrag(e.Pointer);
            return;
        }
        Native.GetCursorPos(out var pt);
        Position = new PixelPoint(
            _dragStartPosition.X + (pt.X - _dragStartCursorX),
            _dragStartPosition.Y + (pt.Y - _dragStartCursorY));
    }

    private void OnPanelPointerReleased(object? sender, PointerReleasedEventArgs e) => EndDrag(e.Pointer);

    private void EndDrag(IPointer pointer)
    {
        if (!_dragging) return;
        _dragging = false;
        pointer.Capture(null);
    }

    private static bool IsInsideAction(Visual? visual)
    {
        for (var v = visual; v != null; v = v.GetVisualParent())
        {
            if (v is Button) return true;
            if (v is Border border && border.Classes.Contains("action")) return true;
        }
        return false;
    }

    /// <summary>根据动作按钮所在的列表判断它属于通用页还是当前应用专属页。</summary>
    private ActionPage? ResolvePage(Visual? visual, out ItemsControl? host)
    {
        host = null;
        for (var v = visual; v != null; v = v.GetVisualParent())
        {
            if (ReferenceEquals(v, CommonActionsHost))
            {
                host = CommonActionsHost;
                return _commonPage;
            }
            if (ReferenceEquals(v, ProcessActionsHost))
            {
                host = ProcessActionsHost;
                return _processPage;
            }
        }
        return null;
    }

    // ---------------- 动作按钮：左键执行 / 按住拖动排序 / 右键菜单 ----------------

    private void OnActionPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not ActionItem item) return;
        var page = ResolvePage(control, out var host);
        if (page == null) return;
        var point = e.GetCurrentPoint(this);

        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            _menuTarget = item;
            _menuPage = page;
            ActionMenuTitle.Text = $"动作「{item.Title}」";
            MenuOverlay.IsVisible = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;

        e.Handled = true;
        _pressItem = item;
        _pressPage = page;
        _pressHost = host;
        _pressButton = control;
        _pressStartPoint = e.GetPosition(this);
        _pressPending = true;
        _reordering = false;
        control.Opacity = 0.8;
        e.Pointer.Capture(control);
    }

    private void OnActionPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_pressPending || _pressItem == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndActionPress(e.Pointer);
            return;
        }
        if (_reordering) return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _pressStartPoint.X) < 10 && Math.Abs(pos.Y - _pressStartPoint.Y) < 10) return;

        _reordering = true;
        if (_pressButton != null) _pressButton.Opacity = 0.45;
        StatusText.Text = $"拖动「{_pressItem.Title}」到目标位置松开，即可调整顺序";
    }

    private void OnActionPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var item = _pressItem;
        var page = _pressPage;
        var host = _pressHost;
        bool pending = _pressPending;
        bool reorder = _reordering;
        var pos = e.GetPosition(this);
        EndActionPress(e.Pointer);

        if (!pending || item == null) return;
        if (reorder)
            MoveActionToPointer(item, page, host, pos);
        else
            ExecuteAction(item);
    }

    private void EndActionPress(IPointer? pointer)
    {
        if (_pressButton != null) _pressButton.Opacity = 1;
        _pressPending = false;
        _reordering = false;
        _pressItem = null;
        _pressPage = null;
        _pressHost = null;
        _pressButton = null;
        pointer?.Capture(null);
    }

    private void MoveActionToPointer(ActionItem item, ActionPage? page, ItemsControl? host, Point pos)
    {
        if (page == null || host == null) return;
        int from = page.Actions.IndexOf(item);
        if (from < 0) return;

        var buttons = host.GetVisualDescendants()
            .OfType<Border>()
            .Where(b => b.Classes.Contains("action") && b.DataContext is ActionItem)
            .ToList();
        if (buttons.Count == 0)
        {
            LoadSections();
            return;
        }

        int hovered = -1;
        double best = double.MaxValue;
        Point hoveredCenter = default;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            var center = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), this);
            if (center == null) continue;
            double dx = center.Value.X - pos.X;
            double dy = center.Value.Y - pos.Y;
            double d = dx * dx + dy * dy;
            if (d < best)
            {
                best = d;
                hovered = i;
                hoveredCenter = center.Value;
            }
        }
        if (hovered < 0)
        {
            LoadSections();
            return;
        }

        // 落在目标项左半边插到它前面，右半边插到它后面；再按移除源项后的下标修正
        int insertPos = pos.X < hoveredCenter.X ? hovered : hovered + 1;
        if (insertPos > from) insertPos--;
        insertPos = Math.Clamp(insertPos, 0, page.Actions.Count - 1);
        if (insertPos == from)
        {
            LoadSections();
            return;
        }

        page.Actions.RemoveAt(from);
        page.Actions.Insert(insertPos, item);
        ConfigStore.Save(_config);
        LoadSections();
        NotifyRequested?.Invoke("已调整顺序", $"「{item.Title}」已移到「{page.Name}」第 {insertPos + 1} 位");
    }

    private async void ExecuteAction(ActionItem item)
    {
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

    // ---------------- 右键动作菜单 ----------------

    private void OnMenuOverlayPressed(object? sender, PointerPressedEventArgs e)
    {
        // 点击遮罩空白处关闭菜单；点击菜单内部按钮交给按钮自己处理
        if (ReferenceEquals(e.Source, MenuOverlay)) CloseActionMenu();
    }

    private void OnMenuCancelClick(object? sender, RoutedEventArgs e) => CloseActionMenu();

    private void OnMenuEditClick(object? sender, RoutedEventArgs e)
    {
        var item = _menuTarget;
        var page = _menuPage;
        CloseActionMenu();
        if (item != null) OpenEditAction(page, item);
    }

    private void OnMenuCopyClick(object? sender, RoutedEventArgs e)
    {
        var item = _menuTarget;
        CloseActionMenu();
        if (item == null) return;
        ActionClipboard.Set(item);
        LoadSections();
        NotifyRequested?.Invoke("已复制动作", $"「{item.Title}」已复制，切到目标页面后点对应区块右上角的「粘贴」。");
    }

    private void OnMenuCutClick(object? sender, RoutedEventArgs e)
    {
        var item = _menuTarget;
        var page = _menuPage;
        CloseActionMenu();
        if (item == null || page == null) return;
        ActionClipboard.Set(item);
        if (!page.Actions.Remove(item)) return;
        ConfigStore.Save(_config);
        LoadSections();
        NotifyRequested?.Invoke("已剪切动作", $"「{item.Title}」已剪切，切到目标页面后点对应区块右上角的「粘贴」。");
    }

    private void OnMenuDeleteClick(object? sender, RoutedEventArgs e)
    {
        var item = _menuTarget;
        var page = _menuPage;
        CloseActionMenu();
        if (item == null || page == null) return;

        if (!page.Actions.Remove(item)) return;
        ConfigStore.Save(_config);
        LoadSections();
        NotifyRequested?.Invoke("已删除动作", $"「{item.Title}」已从「{page.Name}」移除");
    }

    private void CloseActionMenu()
    {
        _menuTarget = null;
        _menuPage = null;
        MenuOverlay.IsVisible = false;
    }

    // ---------------- 直接添加 / 编辑 / 粘贴动作 ----------------

    private void OnAddCommonClick(object? sender, RoutedEventArgs e) => OpenAddAction(_commonPage);

    private void OnAddProcessClick(object? sender, RoutedEventArgs e) => OpenAddAction(_processPage);

    private void OnPasteCommonClick(object? sender, RoutedEventArgs e) => PasteInto(_commonPage);

    private void OnPasteProcessClick(object? sender, RoutedEventArgs e) => PasteInto(_processPage);

    private void PasteInto(ActionPage? page)
    {
        if (page == null || !ActionClipboard.HasItems) return;
        var clones = ActionClipboard.PasteClones();
        foreach (var clone in clones) page.Actions.Add(clone);
        ConfigStore.Save(_config);
        LoadSections();
        var title = clones.Count == 1 ? $"「{clones[0].Title}」" : $"{clones.Count} 个动作";
        NotifyRequested?.Invoke("已粘贴动作", $"{title}已添加到「{page.Name}」末尾");
    }

    private void OpenAddAction(ActionPage? page)
    {
        if (page == null) return;
        Hide();
        var editor = new ActionEditorWindow(null);
        editor.Saved += item =>
        {
            page.Actions.Add(item);
            ConfigStore.Save(_config);
            LoadSections();
            NotifyRequested?.Invoke("已添加动作", $"「{item.Title}」已保存到「{page.Name}」");
        };
        editor.Show();
    }

    private void OpenEditAction(ActionPage? page, ActionItem item)
    {
        if (page == null) return;
        int idx = page.Actions.IndexOf(item);
        if (idx < 0) return;

        Hide();
        var editor = new ActionEditorWindow(item);
        editor.Saved += updated =>
        {
            if (idx < page.Actions.Count) page.Actions[idx] = updated;
            ConfigStore.Save(_config);
            LoadSections();
            NotifyRequested?.Invoke("已修改动作", $"「{updated.Title}」已保存");
        };
        editor.Show();
    }

    // ---------------- 面板显示与定位 ----------------

    private void ShowAndPosition()
    {
        if (!IsVisible)
        {
            Show();
            ApplyNoActivateStyle();
        }

        // 以鼠标光标为中心显示面板；贴近屏幕边缘时夹回工作区
        Native.GetCursorPos(out var pt);
        var screen = Screens.ScreenFromPoint(new PixelPoint(pt.X, pt.Y)) ?? Screens.Primary;
        if (screen == null) return;

        double scale = screen.Scaling;
        int w = (int)(ClientSize.Width * scale);
        int h = (int)(ClientSize.Height * scale);
        var wa = screen.WorkingArea;

        int x = pt.X - w / 2;
        int y = pt.Y - h / 2;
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
            if (MenuOverlay.IsVisible) CloseActionMenu();
            else Hide();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
