using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>
/// 面板动作管理窗口：管理页面（按应用匹配）与每个页面上的动作按钮。
/// 所有修改先作用在内存副本上，点击「保存并生效」后写回配置文件并刷新面板。
/// </summary>
public partial class ConfigWindow : Window
{
    private readonly AppConfig _config;

    private readonly ObservableCollection<ActionPage> _pages = new();
    private ActionPage? _page;
    private bool _loading;

    /// <summary>保存成功时抛出最新配置，由 App 负责让新配置立即生效。</summary>
    public event Action<AppConfig>? Saved;

    public ConfigWindow()
    {
        InitializeComponent();
        _config = ConfigStore.Load();

        foreach (var p in _config.Pages) _pages.Add(p);
        PagesList.ItemsSource = _pages;

        // 注意：模板在列表项被回收时会以 null 调用，必须判空，否则界面刷新会抛异常
        PagesList.ItemTemplate = new FuncDataTemplate<ActionPage>((p, _) =>
        {
            if (p == null) return new Border();
            return new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = p.Name, FontSize = 14 },
                    new TextBlock
                    {
                        Text = SummarizePage(p),
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.Parse("#99FFFFFF")),
                    },
                },
            };
        });

        ActionsList.ItemTemplate = new FuncDataTemplate<ActionItem>((a, _) =>
        {
            if (a == null) return new Border();
            return new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("44,180,*"),
                Margin = new Thickness(0, 2),
                Children =
                {
                    new TextBlock
                    {
                        Text = a.Glyph,
                        FontSize = 20,
                        FontFamily = new FontFamily("Segoe UI Emoji, Microsoft YaHei UI, Segoe UI"),
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    new TextBlock { [Grid.ColumnProperty] = 1, Text = a.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock
                    {
                        [Grid.ColumnProperty] = 2,
                        Text = DescribeSteps(a),
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#99FFFFFF")),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            };
        });

        RefreshPages(_config.Pages.FirstOrDefault(p => p.IsDefault)?.Id ?? _config.Pages.FirstOrDefault()?.Id);
        // 从无焦点面板/托盘打开时强制置前，避免窗口藏在其他程序后面
        WindowActivation.Attach(this);
    }

    private static string SummarizePage(ActionPage p)
    {
        var parts = new List<string>();
        if (p.IsDefault) parts.Add("通用页");
        if (p.Processes.Count > 0) parts.Add(string.Join(", ", p.Processes));
        parts.Add($"{p.Actions.Count} 个动作");
        return string.Join(" · ", parts);
    }

    private static string DescribeSteps(ActionItem a)
    {
        if (a.Steps.Count == 0) return "（没有步骤）";
        return string.Join(" → ", a.Steps.Select(StepTypeRegistry.Summarize));
    }

    // ---------------- 页面 ----------------

    /// <summary>用于新增/删除页面后重建左侧列表并选中指定页。</summary>
    private void RefreshPages(string? selectId = null)
    {
        _loading = true;
        _pages.Clear();
        foreach (var p in _config.Pages) _pages.Add(p);
        var target = _config.Pages.FirstOrDefault(p => p.Id == selectId) ?? _config.Pages.FirstOrDefault();
        PagesList.SelectedItem = target;
        _loading = false;
        LoadPage(target);
    }

    /// <summary>重建左侧列表项以刷新摘要文字，保持当前页选中且不触发额外加载。</summary>
    private void RefreshPageItems()
    {
        if (_page == null) return;
        _loading = true;
        for (int i = 0; i < _pages.Count; i++)
            _pages[i] = _pages[i]; // 触发 Replace，让列表项重新生成
        PagesList.SelectedItem = _page;
        _loading = false;
    }

    private void OnPageSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var next = PagesList.SelectedItem as ActionPage;
        if (ReferenceEquals(next, _page)) return;
        CommitPageFields(); // 提交上一页的修改
        LoadPage(next);
        // 等选中事件结束后再刷新左侧摘要，避免在事件中重建列表
        Dispatcher.UIThread.Post(RefreshPageItems);
    }

    private void LoadPage(ActionPage? page)
    {
        _page = page;
        _loading = true;
        bool has = page != null;
        TxtPageName.IsEnabled = TxtProcesses.IsEnabled = ChkDefault.IsEnabled = has;
        BtnAddAction.IsEnabled = BtnDelPage.IsEnabled = has;
        TxtPageName.Text = page?.Name ?? "";
        TxtProcesses.Text = page != null ? string.Join(", ", page.Processes) : "";
        ChkDefault.IsChecked = page?.IsDefault == true;
        ActionsList.ItemsSource = page?.Actions;
        UpdateActionButtons();
        _loading = false;
    }

    /// <summary>把输入框里的内容提交到当前页（不重建列表）。</summary>
    private void CommitPageFields()
    {
        if (_page == null || _loading) return;
        var name = TxtPageName.Text?.Trim();
        if (!string.IsNullOrEmpty(name)) _page.Name = name;
        _page.Processes = ParseProcesses(TxtProcesses.Text);
        if (ChkDefault.IsChecked == true)
        {
            foreach (var p in _config.Pages) p.IsDefault = ReferenceEquals(p, _page);
        }
    }

    private static List<string> ParseProcesses(string? text) =>
        (text ?? "")
            .Split(new[] { ',', '，', ';', '；', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant().Replace(".exe", ""))
            .Where(p => p.Length > 0)
            .Distinct()
            .ToList();

    private void OnPageFieldChanged(object? sender, TextChangedEventArgs e)
    {
        if (_loading || _page == null) return;
        if (sender == TxtPageName)
        {
            var name = TxtPageName.Text?.Trim();
            if (string.IsNullOrEmpty(name) || name == _page.Name) return;
            _page.Name = name;
            // 输入停顿后再刷新左侧列表名称，避免每次按键重建列表
            DispatcherTimer.RunOnce(RefreshPageItems, TimeSpan.FromMilliseconds(250));
        }
        else
        {
            var parts = ParseProcesses(TxtProcesses.Text);
            if (parts.SequenceEqual(_page.Processes)) return;
            _page.Processes = parts;
        }
        UpdateActionButtons();
    }

    private void OnDefaultChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading || _page == null) return;
        if (ChkDefault.IsChecked == true)
        {
            foreach (var p in _config.Pages) p.IsDefault = ReferenceEquals(p, _page);
        }
        else if (_config.Pages.Count(p => p.IsDefault) > 1)
        {
            _page.IsDefault = false;
        }
        else
        {
            // 必须保留一个兜底页；想换默认页直接勾选其他页即可
            _page.IsDefault = true;
            _loading = true;
            ChkDefault.IsChecked = true;
            _loading = false;
        }
        RefreshPageItems();
    }

    private void OnAddPage(object? sender, RoutedEventArgs e)
    {
        CommitPageFields();
        var page = new ActionPage
        {
            Id = "p" + Guid.NewGuid().ToString("N")[..6],
            Name = "新页面",
        };
        _config.Pages.Add(page);
        RefreshPages(page.Id);
        TxtPageName.Focus();
        TxtPageName.SelectAll();
        TxtHint.Text = "已新增页面，可修改页面名称、匹配进程，再在右侧添加动作。";
    }

    private void OnDeletePage(object? sender, RoutedEventArgs e)
    {
        if (_page == null) return;
        if (_config.Pages.Count <= 1)
        {
            TxtHint.Text = "至少保留一个页面。";
            return;
        }
        var page = _page;
        if (page.IsDefault)
        {
            TxtHint.Text = "默认页不能删除，请先把其他页面设为默认页。";
            return;
        }
        _config.Pages.Remove(page);
        RefreshPages(_config.Pages.FirstOrDefault()?.Id);
        TxtHint.Text = $"已删除页面「{page.Name}」，点击保存后生效。";
    }

    // ---------------- 动作 ----------------

    private void UpdateActionButtons()
    {
        bool hasPage = _page != null;
        var selected = ActionsList.SelectedItem as ActionItem;
        int idx = selected != null && _page != null ? _page.Actions.IndexOf(selected) : -1;
        BtnAddAction.IsEnabled = hasPage;
        BtnEditAction.IsEnabled = BtnDelAction.IsEnabled = BtnCopy.IsEnabled = BtnCut.IsEnabled = selected != null;
        BtnUp.IsEnabled = idx > 0;
        BtnDown.IsEnabled = idx >= 0 && _page != null && idx < _page.Actions.Count - 1;
        BtnPaste.IsEnabled = hasPage && ActionClipboard.HasItems;
    }

    private void RefreshActions(ActionItem? select = null)
    {
        if (_page == null) return;
        ActionsList.ItemsSource = null;
        ActionsList.ItemsSource = _page.Actions;
        ActionsList.SelectedItem = select;
        UpdateActionButtons();
    }

    private void OnCopyAction(object? sender, RoutedEventArgs e)
    {
        if (ActionsList.SelectedItem is not ActionItem item) return;
        ActionClipboard.Set(item);
        UpdateActionButtons();
        TxtHint.Text = $"已复制动作「{item.Title}」，切换到目标页面后点「粘贴」即可。";
    }

    private void OnCutAction(object? sender, RoutedEventArgs e)
    {
        if (_page == null || ActionsList.SelectedItem is not ActionItem item) return;
        ActionClipboard.Set(item);
        _page.Actions.Remove(item);
        RefreshActions();
        TxtHint.Text = $"已剪切动作「{item.Title}」，切换到目标页面后点「粘贴」即可。";
    }

    private void OnPasteAction(object? sender, RoutedEventArgs e)
    {
        if (_page == null || !ActionClipboard.HasItems) return;
        var clones = ActionClipboard.PasteClones();

        int insertAt = _page.Actions.Count;
        if (ActionsList.SelectedItem is ActionItem current)
        {
            int idx = _page.Actions.IndexOf(current);
            if (idx >= 0) insertAt = idx + 1;
        }

        ActionItem? last = null;
        foreach (var clone in clones)
        {
            last = clone;
            _page.Actions.Insert(insertAt++, last);
        }
        RefreshActions(last);
        TxtHint.Text = $"已粘贴 {clones.Count} 个动作到「{_page.Name}」，点击保存后生效。";
    }

    private void OnAddAction(object? sender, RoutedEventArgs e)
    {
        if (_page == null) return;
        var page = _page;
        var editor = new ActionEditorWindow(null);
        editor.Saved += item =>
        {
            page.Actions.Add(item);
            RefreshActions(item);
            TxtHint.Text = $"已添加动作「{item.Title}」，点击保存后生效。";
        };
        editor.Show();
    }

    private void OnActionSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void OnEditAction(object? sender, RoutedEventArgs e) => EditSelected();

    private void OnActionDoubleTapped(object? sender, TappedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (_page == null || ActionsList.SelectedItem is not ActionItem item) return;
        var page = _page;
        int idx = page.Actions.IndexOf(item);
        var editor = new ActionEditorWindow(item);
        editor.Saved += updated =>
        {
            if (idx >= 0 && idx < page.Actions.Count) page.Actions[idx] = updated;
            RefreshActions(updated);
            TxtHint.Text = $"已修改动作「{updated.Title}」，点击保存后生效。";
        };
        editor.Show();
    }

    private void OnDeleteAction(object? sender, RoutedEventArgs e)
    {
        if (_page == null || ActionsList.SelectedItem is not ActionItem item) return;
        _page.Actions.Remove(item);
        RefreshActions();
        TxtHint.Text = $"已删除动作「{item.Title}」，点击保存后生效。";
    }

    private void OnMoveUp(object? sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnMoveDown(object? sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (_page == null || ActionsList.SelectedItem is not ActionItem item) return;
        int idx = _page.Actions.IndexOf(item);
        int next = idx + delta;
        if (idx < 0 || next < 0 || next >= _page.Actions.Count) return;
        _page.Actions.RemoveAt(idx);
        _page.Actions.Insert(next, item);
        RefreshActions(item);
    }

    // ---------------- 保存 / 取消 ----------------

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        CommitPageFields();
        if (_config.Pages.Count == 0) return;
        if (!_config.Pages.Any(p => p.IsDefault)) _config.Pages[0].IsDefault = true;
        ConfigStore.Save(_config);
        Saved?.Invoke(_config);
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
