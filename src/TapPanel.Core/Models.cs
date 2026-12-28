namespace TapPanel.Core;

/// <summary>整个工具的配置（保存在 exe 同级目录的 config.json）。</summary>
public class AppConfig
{
    /// <summary>唤出面板的触发方式：MiddleButton / XButton1 / XButton2 / 键盘组合键（如 Ctrl+Alt+Space）。</summary>
    public string Trigger { get; set; } = "MiddleButton";

    /// <summary>是否开机自启。</summary>
    public bool RunAtStartup { get; set; }

    /// <summary>所有页面（按应用分页）。</summary>
    public List<ActionPage> Pages { get; set; } = new();

    /// <summary>首次运行时生成的默认配置。</summary>
    public static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            Trigger = "MiddleButton",
            Pages = new List<ActionPage>
            {
                new()
                {
                    Id = "default",
                    Name = "常用",
                    IsDefault = true,
                    Actions = new List<ActionItem>
                    {
                        new()
                        {
                            Title = "当前时间",
                            Glyph = "🕒",
                            Steps = { ActionItem.TextStep("{time:yyyy-MM-dd HH:mm:ss}") },
                        },
                        new()
                        {
                            Title = "当前日期",
                            Glyph = "📅",
                            Steps = { ActionItem.TextStep("{time:yyyy-MM-dd}") },
                        },
                        new()
                        {
                            Title = "复制时间",
                            Glyph = "📋",
                            Steps = { ActionItem.CopyStep("{time:yyyy-MM-dd HH:mm:ss}") },
                        },
                        new()
                        {
                            Title = "剪贴板转大写",
                            Glyph = "🔠",
                            Steps = { ActionItem.CopyStep("{clip:upper}") },
                        },
                        new()
                        {
                            Title = "剪贴板转小写",
                            Glyph = "🔡",
                            Steps = { ActionItem.CopyStep("{clip:lower}") },
                        },
                        new()
                        {
                            Title = "剪贴板去首尾空白",
                            Glyph = "✂️",
                            Steps = { ActionItem.CopyStep("{clip:trim}") },
                        },
                        new()
                        {
                            Title = "批量重命名",
                            Glyph = "🗂️",
                            Steps = { ActionItem.BatchStep() },
                        },
                        new()
                        {
                            Title = "打开记事本",
                            Glyph = "📝",
                            Steps = { ActionItem.OpenStep("notepad.exe") },
                        },
                    },
                },
                new()
                {
                    Id = "browser",
                    Name = "浏览器",
                    Processes = new List<string>
                    {
                        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc",
                        "chromium", "360se", "360chrome", "qqbrowser", "sogouexplorer", "iexplore",
                    },
                    Actions = new List<ActionItem>
                    {
                        new()
                        {
                            Title = "刷新页面",
                            Glyph = "⟳",
                            Steps = { ActionItem.KeysStep("Ctrl+R") },
                        },
                        new()
                        {
                            Title = "关闭当前标签",
                            Glyph = "✕",
                            Steps = { ActionItem.KeysStep("Ctrl+W") },
                        },
                        new()
                        {
                            Title = "恢复关闭的标签",
                            Glyph = "↩",
                            Steps = { ActionItem.KeysStep("Ctrl+Shift+T") },
                        },
                        new()
                        {
                            Title = "新建标签页",
                            Glyph = "＋",
                            Steps = { ActionItem.KeysStep("Ctrl+T") },
                        },
                        new()
                        {
                            Title = "聚焦地址栏",
                            Glyph = "⌨",
                            Steps = { ActionItem.KeysStep("Ctrl+L") },
                        },
                        new()
                        {
                            Title = "后退",
                            Glyph = "←",
                            Steps = { ActionItem.KeysStep("Alt+Left") },
                        },
                        new()
                        {
                            Title = "前进",
                            Glyph = "→",
                            Steps = { ActionItem.KeysStep("Alt+Right") },
                        },
                        new()
                        {
                            Title = "页内查找",
                            Glyph = "🔍",
                            Steps = { ActionItem.KeysStep("Ctrl+F") },
                        },
                        new()
                        {
                            Title = "全屏切换",
                            Glyph = "⛶",
                            Steps = { ActionItem.KeysStep("F11") },
                        },
                    },
                },
                new()
                {
                    Id = "explorer",
                    Name = "资源管理器",
                    Processes = new List<string> { "explorer" },
                    Actions = new List<ActionItem>
                    {
                        new()
                        {
                            Title = "新建文件夹",
                            Glyph = "📁",
                            Steps = { ActionItem.KeysStep("Ctrl+Shift+N") },
                        },
                        new()
                        {
                            Title = "全选",
                            Glyph = "☑️",
                            Steps = { ActionItem.KeysStep("Ctrl+A") },
                        },
                        new()
                        {
                            Title = "复制路径",
                            Glyph = "📋",
                            Steps = { ActionItem.KeysStep("Ctrl+Shift+C") },
                        },
                        new()
                        {
                            Title = "批量重命名",
                            Glyph = "🗂️",
                            Steps = { ActionItem.BatchStep() },
                        },
                        new()
                        {
                            Title = "向上返回",
                            Glyph = "↑",
                            Steps = { ActionItem.KeysStep("Alt+Up") },
                        },
                    },
                },
            },
        };
    }
}

/// <summary>按应用划分的动作页。</summary>
public class ActionPage
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>匹配的进程名（不带 .exe，不区分大小写）。</summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>是否为通用页（任何场景都显示在面板上半部分；没有匹配到应用专属页时也作为兜底）。</summary>
    public bool IsDefault { get; set; }

    public List<ActionItem> Actions { get; set; } = new();
}

/// <summary>面板上的一个按钮，点击后按顺序执行 Steps。</summary>
public class ActionItem
{
    public string Title { get; set; } = "";

    /// <summary>按钮图标（emoji 或单字符）。</summary>
    public string Glyph { get; set; } = "⚡";

    public List<ActionStep> Steps { get; set; } = new();

    /// <summary>深拷贝动作（用于复制/剪切/粘贴），步骤与参数字典互不影响。</summary>
    public ActionItem Clone()
    {
        var copy = new ActionItem { Title = Title, Glyph = Glyph };
        foreach (var s in Steps)
        {
            var step = new ActionStep { Type = s.Type };
            foreach (var kv in s.Args) step.Args[kv.Key] = kv.Value;
            copy.Steps.Add(step);
        }
        return copy;
    }

    public static ActionStep KeysStep(string keys) => new() { Type = "keys", Args = { ["keys"] = keys } };

    public static ActionStep TextStep(string text) => new() { Type = "text", Args = { ["text"] = text } };

    public static ActionStep CopyStep(string text) => new() { Type = "copy", Args = { ["text"] = text } };

    public static ActionStep OpenStep(string target) => new() { Type = "open", Args = { ["target"] = target } };

    public static ActionStep BatchStep() => new() { Type = "batch" };

    public static ActionStep WaitStep(int ms) => new() { Type = "wait", Args = { ["ms"] = ms.ToString() } };
}

/// <summary>动作中的一个步骤。</summary>
public class ActionStep
{
    /// <summary>步骤类型标识（如 keys / text / copy / open / run / wait / batch），完整列表见 StepTypeRegistry。</summary>
    public string Type { get; set; } = "";

    public Dictionary<string, string> Args { get; set; } = new();

    public string Get(string key, string fallback = "") =>
        Args.TryGetValue(key, out var v) ? v : fallback;
}
