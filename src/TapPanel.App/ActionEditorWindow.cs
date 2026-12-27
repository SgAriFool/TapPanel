using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>
/// 动作编辑窗口：设置按钮的标题、图标，并自由增删/组合步骤。
/// 步骤类型与参数界面来自 <see cref="StepTypeRegistry"/>，注册新步骤后这里会自动适配。
/// </summary>
public class ActionEditorWindow : Window
{
    private readonly TextBox _txtTitle = new() { Watermark = "按钮上显示的名称，如 刷新页面" };
    private readonly TextBox _txtGlyph = new()
    {
        Watermark = "emoji 或单字符，如 ⚡ ↻ 🕒",
        Width = 200,
        FontFamily = new FontFamily("Segoe UI Emoji, Microsoft YaHei UI, Segoe UI"),
    };
    private readonly StackPanel _stepsPanel = new() { Spacing = 10 };
    private readonly TextBlock _hint = new()
    {
        Foreground = new SolidColorBrush(Color.Parse("#FF8A8A")),
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Text = "提示：文本内容支持模板 {time:yyyy-MM-dd HH:mm:ss}、{clip}、{clip:upper}、{date:yyyy-MM-dd} 等；多个步骤会按顺序执行。",
    };
    private readonly List<StepEditor> _rows = new();

    /// <summary>点击保存时抛出编辑好的动作（新对象）。</summary>
    public event Action<ActionItem>? Saved;

    public ActionEditorWindow(ActionItem? existing)
    {
        Title = existing == null ? "添加动作" : "编辑动作";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://TapPanel/Assets/app.ico")));
        Width = 640;
        MaxHeight = 760;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#1B1D24"));
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

        var addStepBtn = new Button { Content = "添加步骤" };
        addStepBtn.Click += (_, _) => AddStepEditor(null);

        var header = new DockPanel();
        header.Children.Add(new TextBlock
        {
            Text = "步骤（按顺序执行）",
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        DockPanel.SetDock(addStepBtn, Dock.Right);
        header.Children.Add(addStepBtn);

        var fields = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,200"),
            ColumnSpacing = 10,
        };
        var lblTitle = new TextBlock { Text = "按钮名称", VerticalAlignment = VerticalAlignment.Center };
        var lblGlyph = new TextBlock { Text = "图标", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(lblTitle, 0);
        Grid.SetColumn(_txtTitle, 1);
        Grid.SetColumn(lblGlyph, 2);
        Grid.SetColumn(_txtGlyph, 3);
        fields.Children.Add(lblTitle);
        fields.Children.Add(_txtTitle);
        fields.Children.Add(lblGlyph);
        fields.Children.Add(_txtGlyph);

        var cancelBtn = new Button { Content = "取消" };
        cancelBtn.Click += (_, _) => Close();
        var saveBtn = new Button { Content = "保存动作", Classes = { "accent" } };
        saveBtn.Click += (_, _) => OnSave();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancelBtn, saveBtn },
        };

        var root = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeight.SemiBold },
                fields,
                header,
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#15171D")),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10),
                    Child = new ScrollViewer { MaxHeight = 400, Content = _stepsPanel },
                },
                _hint,
                buttons,
            },
        };
        Content = root;

        if (existing != null)
        {
            _txtTitle.Text = existing.Title;
            _txtGlyph.Text = existing.Glyph;
            foreach (var step in existing.Steps) AddStepEditor(step);
        }
        else
        {
            AddStepEditor(null);
        }
        WindowActivation.Attach(this);
    }

    private void AddStepEditor(ActionStep? step)
    {
        var editor = new StepEditor(step, RemoveStep);
        _rows.Add(editor);
        _stepsPanel.Children.Add(editor.Root);
    }

    private void RemoveStep(StepEditor editor)
    {
        if (_rows.Count <= 1)
        {
            _hint.Text = "至少保留一个步骤；不需要这个动作可以直接点「取消」返回。";
            return;
        }
        _rows.Remove(editor);
        _stepsPanel.Children.Remove(editor.Root);
        _hint.Text = "";
    }

    private void OnSave()
    {
        var title = _txtTitle.Text?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            _hint.Text = "请填写按钮名称。";
            _txtTitle.Focus();
            return;
        }
        var glyph = _txtGlyph.Text?.Trim();
        if (string.IsNullOrEmpty(glyph)) glyph = "⚡";

        var steps = new List<ActionStep>();
        foreach (var row in _rows)
        {
            var built = row.Build();
            if (built.Error != null)
            {
                _hint.Text = built.Error;
                return;
            }
            if (built.Step != null) steps.Add(built.Step);
        }

        if (steps.Count == 0)
        {
            _hint.Text = "请至少填写一个有效步骤（例如发送按键的按键组合、要输入的文本或要打开的路径）。";
            return;
        }

        var item = new ActionItem { Title = title, Glyph = glyph, Steps = steps };
        Saved?.Invoke(item);
        Close();
    }

    /// <summary>单个步骤的编辑行：类型下拉框 + 按注册表 schema 生成的参数控件 + 删除按钮。</summary>
    private sealed class StepEditor
    {
        private readonly ComboBox _typeBox = new() { Width = 230 };
        private readonly StackPanel _argPanel = new() { Spacing = 6 };
        private readonly List<StepTypeDefinition> _types;
        private readonly Dictionary<string, Control> _fieldInputs = new();

        public Border Root { get; }

        public StepEditor(ActionStep? step, Action<StepEditor> onRemove)
        {
            _types = StepTypeRegistry.All.ToList();

            _typeBox.ItemsSource = _types.Select(t => t.Label).ToList();
            int typeIdx = 0;
            if (step != null)
            {
                int found = _types.FindIndex(t => string.Equals(t.Type, step.Type, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) typeIdx = found;
            }
            _typeBox.SelectedIndex = typeIdx;

            var removeBtn = new Button { Content = "删除步骤" };
            removeBtn.Click += (_, _) => onRemove(this);

            var top = new DockPanel();
            top.Children.Add(_typeBox);
            DockPanel.SetDock(removeBtn, Dock.Right);
            top.Children.Add(removeBtn);

            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(top);
            panel.Children.Add(_argPanel);
            Root = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#262935")),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Child = panel,
            };

            _typeBox.SelectionChanged += (_, _) => RebuildArgs(step?.Type, step);
            RebuildArgs(step?.Type, step);
        }

        private StepTypeDefinition CurrentDefinition =>
            _types[Math.Clamp(_typeBox.SelectedIndex, 0, _types.Count - 1)];

        private void RebuildArgs(string? loadedType, ActionStep? step)
        {
            _argPanel.Children.Clear();
            _fieldInputs.Clear();

            var def = CurrentDefinition;
            // 只有类型没变时才带入原参数，换了类型就清空
            bool sameType = loadedType != null &&
                            string.Equals(loadedType, def.Type, StringComparison.OrdinalIgnoreCase);
            string v(string key) => sameType && step != null ? step.Get(key) : "";

            if (def.Fields.Count == 0)
            {
                var info = def.Info?.Invoke(sameType ? step : null) ?? "";
                if (info.Length > 0) _argPanel.Children.Add(Muted(info));
                return;
            }

            foreach (var field in def.Fields)
            {
                if (field.CheckLabel != null)
                {
                    var check = new CheckBox
                    {
                        Content = field.CheckLabel,
                        IsChecked = sameType &&
                                    v(field.Key).Equals(field.CheckedValue, StringComparison.OrdinalIgnoreCase),
                    };
                    _fieldInputs[field.Key] = check;
                    _argPanel.Children.Add(check);
                }
                else
                {
                    var box = new TextBox
                    {
                        Watermark = field.Watermark,
                        Text = sameType ? v(field.Key) : field.Default,
                    };
                    if (field.Width > 0) box.Width = field.Width;
                    _fieldInputs[field.Key] = box;
                    _argPanel.Children.Add(box);
                }
            }
        }

        private static TextBlock Muted(string text) => new()
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.Parse("#B3FFFFFF")),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };

        /// <summary>根据当前界面生成步骤；Error 非空表示校验失败。</summary>
        public (ActionStep? Step, string? Error) Build()
        {
            var def = CurrentDefinition;

            var built = new ActionStep { Type = def.Type };
            bool hasText = false;
            foreach (var field in def.Fields)
            {
                if (!_fieldInputs.TryGetValue(field.Key, out var input)) continue;
                if (field.CheckLabel != null)
                {
                    if (input is CheckBox { IsChecked: true }) built.Args[field.Key] = field.CheckedValue;
                }
                else if (input is TextBox box)
                {
                    var value = box.Text?.Trim() ?? "";
                    if (value.Length > 0)
                    {
                        built.Args[field.Key] = value;
                        hasText = true;
                    }
                }
            }

            // 有文本字段但全部为空时视为未填写，跳过该步骤（如 wait 这类无文本字段的步骤不受影响）
            if (def.SkipWhenEmpty && def.Fields.Any(f => f.IsText) && !hasText)
                return (null, null);

            var error = def.Validate?.Invoke(built);
            return error != null ? (null, error) : (built, null);
        }
    }
}
