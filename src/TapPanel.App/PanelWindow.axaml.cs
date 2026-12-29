using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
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
    private Point _pressPointerOffset;
    private Point _pressLayoutOrigin;
    private TranslateTransform? _dragTransform;
    private bool _pressPending;
    private bool _reordering;

    // 拖动中的原始槽位快照（布局坐标）与当前预览目标下标
    private List<DragSlot>? _dragSlots;
    private int _previewTarget = -1;

    // 排序完成后的滑动动画
    private DispatcherTimer? _slideTimer;
    private List<Border>? _slideBorders;

    // 刚呼出时内容高度可能变化：等新布局完成后再按真实尺寸重新居中一次
    private bool _positionOnNextLayout;

    private sealed class DragSlot
    {
        public ActionItem Item { get; init; } = null!;
        public Point Center { get; init; }
        public Rect Bounds { get; init; }
        public int Row { get; set; }
    }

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
        LayoutUpdated += (_, _) =>
        {
            if (_positionOnNextLayout && IsVisible && !_dragging)
                PositionPanelAtCursor();
        };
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

        // 每次用新的列表实例重新绑定，确保增删 / 排序后界面立即刷新（List 本身不通知变更）
        CommonActionsHost.ItemsSource = _commonPage?.Actions.ToList();
        ProcessActionsHost.ItemsSource = _processPage?.Actions.ToList();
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

        StopSlideAnimation();
        e.Handled = true;
        _pressItem = item;
        _pressPage = page;
        _pressHost = host;
        _pressButton = control;
        _pressStartPoint = e.GetPosition(this);
        _pressPointerOffset = e.GetPosition(control);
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

        var pos = e.GetPosition(this);
        if (!_reordering)
        {
            if (Math.Abs(pos.X - _pressStartPoint.X) < 6 && Math.Abs(pos.Y - _pressStartPoint.Y) < 6) return;
            _reordering = true;
            if (_pressButton != null)
            {
                _pressLayoutOrigin = _pressButton.TranslatePoint(new Point(0, 0), this) ?? default;
                _dragTransform = new TranslateTransform();
                _pressButton.RenderTransform = _dragTransform;
                _pressButton.ZIndex = 100;
                _pressButton.Opacity = 0.92;
                _dragSlots = _pressHost != null ? CaptureDragSlots(_pressHost) : null;
                _previewTarget = _pressPage != null && _pressItem != null ? _pressPage.Actions.IndexOf(_pressItem) : -1;
            }
            StatusText.Text = $"拖动「{_pressItem?.Title}」到目标位置松开，即可调整顺序";
        }

        // 拖动中的动作卡片跟随鼠标移动（按起始布局位置计算，避免 RenderTransform 反过来影响坐标）
        if (_dragTransform != null)
        {
            _dragTransform.X = pos.X - _pressPointerOffset.X - _pressLayoutOrigin.X;
            _dragTransform.Y = pos.Y - _pressPointerOffset.Y - _pressLayoutOrigin.Y;

            // 用拖动卡片的视觉中心判断目标位置，并实时让其它卡片让位（所见即所得）
            if (_pressItem != null && _pressPage != null && _dragSlots != null)
            {
                var dragCenter = GetDragCenter();
                int target = ComputeInsertPos(_pressItem, _pressPage, _dragSlots, dragCenter);
                if (target >= 0 && target != _previewTarget)
                {
                    _previewTarget = target;
                    ApplyPreviewShifts(_pressPage, _pressItem, target);
                }
                if (target >= 0)
                {
                    int from = _pressPage.Actions.IndexOf(_pressItem);
                    StatusText.Text = target == from
                        ? $"拖动「{_pressItem.Title}」到目标位置松开，即可调整顺序"
                        : $"松开后「{_pressItem.Title}」将移到第 {target + 1} 位";
                }
            }
        }
    }

    private void OnActionPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var item = _pressItem;
        var page = _pressPage;
        var host = _pressHost;
        bool pending = _pressPending;
        bool reorder = _reordering;
        var dropCenter = reorder ? GetDragCenter() : e.GetPosition(this);
        int dropTarget = -1;
        Dictionary<ActionItem, Point>? oldCenters = null;

        // 以松手瞬间的最终目标再对齐一次让位预览，并记录各卡片当前视觉位置用于松手后的滑入动画
        if (pending && reorder && item != null && page != null && host != null)
        {
            dropTarget = ComputeInsertPos(item, page, _dragSlots, dropCenter);
            if (dropTarget >= 0) ApplyPreviewShifts(page, item, dropTarget);
            oldCenters = CaptureActionCenters(host);
        }
        EndActionPress(e.Pointer);

        if (!pending || item == null) return;
        if (reorder)
            MoveActionToPointer(item, page, host, dropTarget, oldCenters ?? new Dictionary<ActionItem, Point>());
        else
            ExecuteAction(item);
    }

    /// <summary>拖动中卡片在窗口坐标下的中心点。</summary>
    private Point GetDragCenter()
    {
        if (_pressButton == null || _dragTransform == null) return default;
        return new Point(
            _pressLayoutOrigin.X + _pressButton.Bounds.Width / 2 + _dragTransform.X,
            _pressLayoutOrigin.Y + _pressButton.Bounds.Height / 2 + _dragTransform.Y);
    }

    private void EndActionPress(IPointer? pointer)
    {
        if (_pressHost != null)
        {
            foreach (var b in GetActionBorders(_pressHost))
            {
                b.RenderTransform = null;
                b.ZIndex = 0;
            }
        }
        if (_pressButton != null)
        {
            _pressButton.Opacity = 1;
            _pressButton.ZIndex = 0;
            _pressButton.RenderTransform = null;
        }
        _dragTransform = null;
        _dragSlots = null;
        _previewTarget = -1;
        _pressPending = false;
        _reordering = false;
        _pressItem = null;
        _pressPage = null;
        _pressHost = null;
        _pressButton = null;
        pointer?.Capture(null);
    }

    private static List<Border> GetActionBorders(ItemsControl host) =>
        host.GetVisualDescendants()
            .OfType<Border>()
            .Where(b => b.Classes.Contains("action") && b.DataContext is ActionItem)
            .ToList();

    /// <summary>记录当前各动作卡片的屏幕中心，用于排序后播放滑动动画。</summary>
    private Dictionary<ActionItem, Point> CaptureActionCenters(ItemsControl host)
    {
        var map = new Dictionary<ActionItem, Point>();
        foreach (var b in GetActionBorders(host))
        {
            if (b.DataContext is not ActionItem it) continue;
            var center = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), this);
            if (center != null) map[it] = center.Value;
        }
        return map;
    }

    /// <summary>从新布局位置反向位移到旧位置，再缓动滑回，形成拖动排序后的滑动动画。</summary>
    private void PlayReorderAnimation(ItemsControl host, Dictionary<ActionItem, Point> oldCenters)
    {
        if (oldCenters.Count == 0) return;

        void OnLayout(object? sender, EventArgs e)
        {
            host.LayoutUpdated -= OnLayout;
            StartSlideAnimation(host, oldCenters);
        }
        host.LayoutUpdated += OnLayout;
    }

    private void StartSlideAnimation(ItemsControl host, Dictionary<ActionItem, Point> oldCenters)
    {
        StopSlideAnimation();
        var moves = new List<(Border Border, TranslateTransform Transform, double Dx, double Dy)>();
        foreach (var b in GetActionBorders(host))
        {
            if (b.DataContext is not ActionItem item) continue;
            if (!oldCenters.TryGetValue(item, out var oldCenter)) continue;
            var newCenter = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), this);
            if (newCenter == null) continue;
            double dx = oldCenter.X - newCenter.Value.X;
            double dy = oldCenter.Y - newCenter.Value.Y;
            if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) continue;
            var transform = new TranslateTransform(dx, dy);
            b.RenderTransform = transform;
            moves.Add((b, transform, dx, dy));
        }
        if (moves.Count == 0) return;

        var sw = Stopwatch.StartNew();
        const double durationMs = 190;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / durationMs, 0, 1);
            double eased = 1 - Math.Pow(1 - t, 3);
            foreach (var (_, transform, dx, dy) in moves)
            {
                transform.X = dx * (1 - eased);
                transform.Y = dy * (1 - eased);
            }
            if (t >= 1)
            {
                timer.Stop();
                _slideTimer = null;
                _slideBorders = null;
                foreach (var (border, _, _, _) in moves)
                    border.RenderTransform = null;
            }
        };
        _slideTimer = timer;
        _slideBorders = moves.Select(m => m.Border).ToList();
        timer.Start();
    }

    private void StopSlideAnimation()
    {
        _slideTimer?.Stop();
        _slideTimer = null;
        if (_slideBorders != null)
        {
            foreach (var b in _slideBorders) b.RenderTransform = null;
            _slideBorders = null;
        }
    }

    /// <summary>按当前布局记录每个卡片的槽位，并按行分组（支持 WrapPanel 多行）。</summary>
    private List<DragSlot> CaptureDragSlots(ItemsControl host)
    {
        var slots = new List<DragSlot>();
        foreach (var b in GetActionBorders(host))
        {
            if (b.DataContext is not ActionItem item) continue;
            var origin = b.TranslatePoint(new Point(0, 0), this);
            if (origin == null) continue;
            var bounds = new Rect(origin.Value.X, origin.Value.Y, b.Bounds.Width, b.Bounds.Height);
            slots.Add(new DragSlot
            {
                Item = item,
                Bounds = bounds,
                Center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
            });
        }

        int row = -1;
        double rowY = 0;
        foreach (var slot in slots)
        {
            if (row < 0 || Math.Abs(slot.Center.Y - rowY) > slot.Bounds.Height * 0.5)
            {
                row++;
                rowY = slot.Center.Y;
            }
            slot.Row = row;
        }
        return slots;
    }

    /// <summary>
    /// 按行优先顺序计算插入下标：先按纵向定位目标行（超出上下边界则直接到首/尾），
    /// 再按横向中点比较，落在某卡片中心左侧就插在它前面，右侧则插在它后面。
    /// 相比“最近卡片中心”，拖到末尾/换行处更容易命中，不会出现拖不过去的情况。
    /// </summary>
    private int ComputeInsertPos(ActionItem? item, ActionPage? page, List<DragSlot>? slots, Point dragCenter)
    {
        if (item == null || page == null || slots == null || slots.Count <= 1) return -1;
        int from = page.Actions.IndexOf(item);
        if (from < 0) return -1;

        var rows = slots.GroupBy(s => s.Row).OrderBy(g => g.Key).ToList();
        if (rows.Count == 0) return -1;
        double avgHeight = slots.Average(s => s.Bounds.Height);
        double firstRowY = rows[0].Average(s => s.Center.Y);
        double lastRowY = rows[^1].Average(s => s.Center.Y);

        // 拖到列表上方之外 → 放到最前；拖到下方之外 → 放到最后
        if (dragCenter.Y < firstRowY - avgHeight * 0.55) return 0;
        if (dragCenter.Y > lastRowY + avgHeight * 0.55) return page.Actions.Count - 1;

        var targetRow = rows.OrderBy(r => Math.Abs(r.Average(s => s.Center.Y) - dragCenter.Y)).First();
        int targetRowIndex = targetRow.Key;

        int before = 0;
        foreach (var s in slots)
        {
            if (ReferenceEquals(s.Item, item)) continue;
            if (s.Row < targetRowIndex) before++;
            else if (s.Row == targetRowIndex && s.Center.X <= dragCenter.X) before++;
        }
        return Math.Clamp(before, 0, page.Actions.Count - 1);
    }

    /// <summary>
    /// 拖动过程中根据目标下标实时让其它卡片位移，给被拖卡片腾出目标槽位（实时插入预览）。
    /// </summary>
    private void ApplyPreviewShifts(ActionPage page, ActionItem dragged, int target)
    {
        if (_dragSlots == null || _pressHost == null) return;
        int from = page.Actions.IndexOf(dragged);
        if (from < 0) return;

        var slotByItem = _dragSlots.ToDictionary(s => s.Item);
        foreach (var b in GetActionBorders(_pressHost))
        {
            if (b.DataContext is not ActionItem item || ReferenceEquals(item, dragged)) continue;
            int oldIdx = page.Actions.IndexOf(item);
            int newIdx = oldIdx;
            if (target > from && oldIdx > from && oldIdx <= target) newIdx = oldIdx - 1;
            else if (target < from && oldIdx >= target && oldIdx < from) newIdx = oldIdx + 1;

            if (newIdx != oldIdx && newIdx >= 0 && newIdx < page.Actions.Count &&
                slotByItem.TryGetValue(item, out var oldSlot) &&
                slotByItem.TryGetValue(page.Actions[newIdx], out var destSlot))
            {
                b.RenderTransform = new TranslateTransform(
                    destSlot.Center.X - oldSlot.Center.X,
                    destSlot.Center.Y - oldSlot.Center.Y);
            }
            else
            {
                b.RenderTransform = null;
            }
        }
    }

    private void MoveActionToPointer(ActionItem item, ActionPage? page, ItemsControl? host, int insertPos,
        Dictionary<ActionItem, Point> oldCenters)
    {
        if (page == null || host == null) return;
        int from = page.Actions.IndexOf(item);
        if (from < 0 || insertPos < 0 || insertPos == from)
        {
            LoadSections();
            return;
        }

        page.Actions.RemoveAt(from);
        page.Actions.Insert(insertPos, item);
        ConfigStore.Save(_config);
        LoadSections();
        PlayReorderAnimation(host, oldCenters);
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

        // 内容刚切换时 SizeToContent 的新高度还没完成布局，先按旧尺寸放一次，
        // 然后在布局更新后以及调度器空闲后各重算一次，避免沿用上一页的尺寸/位置。
        _positionOnNextLayout = true;
        PositionPanelAtCursor();
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && !_dragging) PositionPanelAtCursor();
        }, DispatcherPriority.Loaded);
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && !_dragging) PositionPanelAtCursor();
            _positionOnNextLayout = false;
        }, DispatcherPriority.Background);
    }

    /// <summary>以鼠标光标为中心定位面板；使用当前内容布局后的真实尺寸，贴近屏幕边缘时夹回工作区。</summary>
    private void PositionPanelAtCursor()
    {
        Native.GetCursorPos(out var pt);
        var screen = Screens.ScreenFromPoint(new PixelPoint(pt.X, pt.Y)) ?? Screens.Primary;
        if (screen == null) return;

        double scale = screen.Scaling;
        // SizeToContent 窗口以内容根控件的布局尺寸为准，ClientSize 可能滞后一帧
        double logicalW = (Content as Control)?.Bounds.Width ?? 0;
        if (logicalW <= 0) logicalW = ClientSize.Width > 0 ? ClientSize.Width : Width;
        double logicalH = (Content as Control)?.Bounds.Height ?? 0;
        if (logicalH <= 0) logicalH = ClientSize.Height;
        if (logicalW <= 0 || logicalH <= 0) return;

        int w = (int)Math.Round(logicalW * scale);
        int h = (int)Math.Round(logicalH * scale);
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
