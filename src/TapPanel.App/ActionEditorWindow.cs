using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>
/// 动作编辑窗口：设置按钮的标题、图标，并自由增删/组合步骤。
/// 步骤类型不写死具体功能，用户可自行添加任意多个步骤按顺序执行。
/// </summary>
public class ActionEditorWindow : Window
{
    private static readonly (string Type, string Label)[] StepTypes =
    {
        ("keys", "发送按键"),
        ("text", "输入文本"),
        ("copy", "复制到剪贴板"),
        ("open", "打开程序 / 网址 / 路径"),
        ("run", "运行命令（隐藏窗口）"),
        ("batch", "批量重命名窗口"),
        ("wait", "等待"),
    };

    private readonly TextBox _txtTitle = new() { Watermark = "按钮上显示的名称，如 刷新页面" };
    private readonly TextBox _txtGlyph = new() { Watermark = "emoji 或单字符，如 ⚡ ↻ 🕒", Width = 200 };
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

    /// <summary>单个步骤的编辑行：类型下拉框 + 对应参数 + 删除按钮。</summary>
    private sealed class StepEditor
    {
        private readonly ComboBox _typeBox = new() { Width = 230 };
        private readonly StackPanel _argPanel = new() { Spacing = 6 };
        private TextBox? _argBox;
        private CheckBox? _typeModeBox;

        public Border Root { get; }

        public StepEditor(ActionStep? step, Action<StepEditor> onRemove)
        {
            _typeBox.ItemsSource = StepTypes.Select(t => t.Label).ToList();
            int typeIdx = 0;
            if (step != null)
            {
                int found = Array.FindIndex(StepTypes, t => string.Equals(t.Type, step.Type, StringComparison.OrdinalIgnoreCase));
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

        private string CurrentType =>
            StepTypes[Math.Clamp(_typeBox.SelectedIndex, 0, StepTypes.Length - 1)].Type;

        private void RebuildArgs(string? loadedType, ActionStep? step)
        {
            _argPanel.Children.Clear();
            _argBox = null;
            _typeModeBox = null;

            // 只有类型没变时才带入原参数，换了类型就清空
            bool sameType = loadedType != null &&
                            string.Equals(loadedType, CurrentType, StringComparison.OrdinalIgnoreCase);
            string v(string key) => sameType && step != null ? step.Get(key) : "";

            string type = CurrentType;
            switch (type)
            {
                case "batch":
                    _argPanel.Children.Add(Muted("点击后打开「批量重命名」窗口（处理剪贴板里复制的文件）。"));
                    break;
                case "wait":
                    _argBox = new TextBox { Width = 160, Watermark = "毫秒，如 200", Text = sameType ? v("ms") : "200" };
                    _argPanel.Children.Add(_argBox);
                    break;
                default:
                    _argBox = new TextBox
                    {
                        Watermark = type switch
                        {
                            "keys" => "组合键，例如 Ctrl+Shift+T、Ctrl+R、Alt+Left、F11",
                            "text" => "要输入的文字，支持模板 {time:yyyy-MM-dd HH:mm:ss}",
                            "copy" => "写入剪贴板的文字，支持模板 {clip:upper}、{time:yyyy-MM-dd} 等",
                            "open" => "网址 https://…、程序 notepad.exe 或文件/文件夹路径",
                            "run" => "命令行，例如 powershell -NoProfile -Command \"...\"（隐藏窗口执行）",
                            _ => "",
                        },
                        Text = type switch
                        {
                            "keys" => v("keys"),
                            "copy" => v("text"),
                            "open" => v("target"),
                            "run" => v("command"),
                            _ => v("text"),
                        },
                    };
                    _argPanel.Children.Add(_argBox);
                    if (type == "text")
                    {
                        _typeModeBox = new CheckBox
                        {
                            Content = "逐字键入（默认用剪贴板粘贴，兼容性更好）",
                            IsChecked = sameType && v("mode").Equals("type", StringComparison.OrdinalIgnoreCase),
                        };
                        _argPanel.Children.Add(_typeModeBox);
                    }
                    break;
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
            string type = CurrentType;
            string value = _argBox?.Text?.Trim() ?? "";

            switch (type)
            {
                case "batch":
                    return (new ActionStep { Type = "batch" }, null);
                case "wait":
                    if (!int.TryParse(value, out var ms) || ms < 0)
                        return (null, "「等待」步骤需要填写非负整数毫秒数，如 200。");
                    return (new ActionStep { Type = "wait", Args = { ["ms"] = ms.ToString() } }, null);
                case "keys":
                    if (value.Length == 0) return (null, null);
                    if (!Keyboard.TryParseCombo(value, out _, out _, out _))
                        return (null, $"无法识别的按键组合：「{value}」。示例：Ctrl+R、Ctrl+Shift+T、Alt+Left、F11、Ctrl+Win+O。");
                    return (new ActionStep { Type = "keys", Args = { ["keys"] = value } }, null);
                case "text":
                    if (value.Length == 0) return (null, null);
                    var textStep = new ActionStep { Type = "text", Args = { ["text"] = value } };
                    if (_typeModeBox?.IsChecked == true) textStep.Args["mode"] = "type";
                    return (textStep, null);
                case "copy":
                    if (value.Length == 0) return (null, null);
                    return (new ActionStep { Type = "copy", Args = { ["text"] = value } }, null);
                case "open":
                    if (value.Length == 0) return (null, null);
                    return (new ActionStep { Type = "open", Args = { ["target"] = value } }, null);
                case "run":
                    if (value.Length == 0) return (null, null);
                    return (new ActionStep { Type = "run", Args = { ["command"] = value } }, null);
                default:
                    return (null, null);
            }
        }
    }
}
