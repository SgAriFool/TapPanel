using System.Diagnostics;

namespace TapPanel.Core;

/// <summary>
/// 步骤类型注册表：新增/调整一种步骤只需要在 <see cref="RegisterBuiltIns"/>（或运行时调用 <see cref="Register"/>）
/// 注册一个 <see cref="StepTypeDefinition"/>，执行器按注册表分派，编辑器按字段 schema 自动生成参数界面。
/// </summary>
public static class StepTypeRegistry
{
    private static readonly List<StepTypeDefinition> Definitions = new();

    static StepTypeRegistry()
    {
        RegisterBuiltIns();
    }

    /// <summary>所有已注册的步骤类型（按注册顺序，即编辑器下拉框顺序）。</summary>
    public static IReadOnlyList<StepTypeDefinition> All => Definitions;

    /// <summary>按类型名查找定义（忽略大小写和首尾空白）；找不到返回 null。</summary>
    public static StepTypeDefinition? Find(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return null;
        var key = type.Trim();
        return Definitions.FirstOrDefault(d => string.Equals(d.Type, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>注册步骤类型；同类型重复注册时替换旧定义。</summary>
    public static void Register(StepTypeDefinition definition)
    {
        int idx = Definitions.FindIndex(d => string.Equals(d.Type, definition.Type, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) Definitions[idx] = definition;
        else Definitions.Add(definition);
    }

    /// <summary>配置列表中展示的一行步骤摘要。</summary>
    public static string Summarize(ActionStep step)
    {
        var def = Find(step.Type);
        return def?.Describe?.Invoke(step) ?? step.Type;
    }

    private static string Shorten(string s) => s.Length > 24 ? s[..24] + "…" : s;

    /// <summary>内置步骤类型。新增能力时在这里注册即可。</summary>
    private static void RegisterBuiltIns()
    {
        Register(new StepTypeDefinition
        {
            Type = "keys",
            Label = "发送按键",
            Fields =
            {
                new StepField
                {
                    Key = "keys",
                    Watermark = "组合键，例如 Ctrl+Shift+T、Ctrl+R、Alt+Left、F11",
                },
            },
            Validate = step =>
                Keyboard.TryParseCombo(step.Get("keys"), out _, out _, out _)
                    ? null
                    : $"无法识别的按键组合：「{step.Get("keys")}」。示例：Ctrl+R、Ctrl+Shift+T、Alt+Left、F11、Ctrl+Win+O。",
            Describe = step => $"按键 {step.Get("keys")}",
            Execute = async (step, _) =>
            {
                var keys = step.Get("keys");
                if (string.IsNullOrWhiteSpace(keys)) return null;
                if (!InputSender.SendCombo(keys)) return $"无法解析按键：{keys}";
                await Task.Delay(60);
                return null;
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "text",
            Label = "输入文本",
            Fields =
            {
                new StepField
                {
                    Key = "text",
                    Watermark = "要输入的文字，支持模板 {time:yyyy-MM-dd HH:mm:ss}",
                },
                new StepField
                {
                    Key = "mode",
                    CheckLabel = "逐字键入（默认用剪贴板粘贴，兼容性更好）",
                    CheckedValue = "type",
                },
            },
            Describe = step => $"输入 {Shorten(step.Get("text"))}",
            Execute = async (step, _) =>
            {
                var text = TemplateEngine.Expand(step.Get("text"));
                if (text.Length == 0) return null;
                // 默认通过剪贴板粘贴输入，兼容浏览器、终端、Office 等绝大多数窗口；
                // 如需逐字符模拟键入，可给步骤加参数 "mode": "type"
                if (string.Equals(step.Get("mode", "paste"), "type", StringComparison.OrdinalIgnoreCase))
                {
                    InputSender.SendText(text);
                    await Task.Delay(60);
                }
                else
                {
                    await PasteTextAsync(text);
                }
                return null;
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "copy",
            Label = "复制到剪贴板",
            Fields =
            {
                new StepField
                {
                    Key = "text",
                    Watermark = "写入剪贴板的文字，支持模板 {clip:upper}、{time:yyyy-MM-dd} 等",
                },
            },
            Describe = step => $"复制到剪贴板 {Shorten(step.Get("text"))}",
            Execute = (step, _) =>
            {
                var text = TemplateEngine.Expand(step.Get("text"));
                return Task.FromResult<string?>(ClipboardService.SetText(text) ? null : "写入剪贴板失败");
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "open",
            Label = "打开程序 / 网址 / 路径",
            Fields =
            {
                new StepField
                {
                    Key = "target",
                    Watermark = "网址 https://…、程序 notepad.exe 或文件/文件夹路径",
                },
            },
            Describe = step => $"打开 {Shorten(step.Get("target"))}",
            Execute = (step, _) =>
            {
                var target = TemplateEngine.Expand(step.Get("target")).Trim().Trim('"');
                if (target.Length == 0) return Task.FromResult<string?>(null);
                try
                {
                    // 目标程序已经在运行时直接激活已有窗口，避免重复启动（也能避开重复的权限提示）
                    if (TryActivateExistingWindow(target))
                        return Task.FromResult<string?>(null);
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    return Task.FromResult<string?>(null);
                }
                catch (Exception ex)
                {
                    return Task.FromResult<string?>("打开失败：" + ex.Message);
                }
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "run",
            Label = "运行命令（隐藏窗口）",
            Fields =
            {
                new StepField
                {
                    Key = "command",
                    Watermark = "命令行，例如 powershell -NoProfile -Command \"...\"（隐藏窗口执行）",
                },
            },
            Describe = step => $"运行 {Shorten(step.Get("command"))}",
            Execute = (step, _) =>
            {
                // 用 cmd 隐藏窗口执行命令行，例如调用其他脚本/程序；支持模板变量
                var command = TemplateEngine.Expand(step.Get("command")).Trim();
                if (command.Length == 0) return Task.FromResult<string?>(null);
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c " + command)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WindowStyle = ProcessWindowStyle.Hidden,
                    });
                    return Task.FromResult<string?>(null);
                }
                catch (Exception ex)
                {
                    return Task.FromResult<string?>("运行命令失败：" + ex.Message);
                }
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "minimize",
            Label = "最小化当前窗口",
            Info = _ => "隐藏面板后，最小化执行动作前的前台窗口。",
            Describe = _ => "最小化当前窗口",
            Execute = (_, _) =>
            {
                var hwnd = Native.GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return Task.FromResult<string?>("未找到当前窗口");
                Native.ShowWindow(hwnd, Native.SW_MINIMIZE);
                return Task.FromResult<string?>(null);
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "maximize",
            Label = "最大化 / 还原当前窗口",
            Info = _ => "隐藏面板后，当前窗口未最大化时最大化，已最大化时还原。",
            Describe = _ => "最大化 / 还原当前窗口",
            Execute = (_, _) =>
            {
                var hwnd = Native.GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return Task.FromResult<string?>("未找到当前窗口");
                Native.ShowWindow(hwnd, Native.IsZoomed(hwnd) ? Native.SW_RESTORE : Native.SW_MAXIMIZE);
                return Task.FromResult<string?>(null);
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "batch",
            Label = "批量重命名窗口",
            Info = _ => "点击后打开「批量重命名」窗口（处理剪贴板里复制的文件）。",
            Describe = _ => "批量重命名",
            Execute = (_, host) =>
            {
                host.RequestBatch?.Invoke();
                return Task.FromResult<string?>(null);
            },
        });

        Register(new StepTypeDefinition
        {
            Type = "wait",
            Label = "等待",
            SkipWhenEmpty = false,
            Fields =
            {
                new StepField
                {
                    Key = "ms",
                    Watermark = "毫秒，如 200",
                    Default = "200",
                    Width = 160,
                },
            },
            Validate = step =>
                int.TryParse(step.Get("ms"), out var ms) && ms >= 0
                    ? null
                    : "「等待」步骤需要填写非负整数毫秒数，如 200。",
            Describe = step => $"等待 {step.Get("ms")}ms",
            Execute = async (step, _) =>
            {
                if (int.TryParse(step.Get("ms", "100"), out var ms) && ms > 0)
                    await Task.Delay(ms);
                return null;
            },
        });

    }

    /// <summary>
    /// 打开类步骤的前置检查：目标是程序名 / 程序路径且已有同名进程带主窗口时，直接恢复并置前该窗口，
    /// 不再启动新进程（避免重复实例，也能避开某些需要管理员权限的程序再次弹出 UAC）。
    /// </summary>
    private static bool TryActivateExistingWindow(string target)
    {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            target.Contains("://"))
            return false;

        string? processName = null;
        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            processName = Path.GetFileNameWithoutExtension(target);
        else if (!target.Contains('\\') && !target.Contains('/') && !target.Contains('.'))
            processName = target;
        if (string.IsNullOrWhiteSpace(processName)) return false;

        // 应用私有唤出策略（如托盘驻留、需提权的程序）集中在 AppActivators 注册表中
        if (AppActivators.TryActivate(processName))
            return true;

        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                var handle = FindProcessWindow(process.Id);
                if (handle == IntPtr.Zero) continue;
                Native.ShowWindow(handle, Native.SW_RESTORE);
                Native.SetForegroundWindow(handle);
                return true;
            }
            finally
            {
                process.Dispose();
            }
        }
        return false;
    }

    /// <summary>优先查找可见窗口；没有时也检查托盘驻留应用隐藏起来的主窗口（要求有标题，跳过消息/IME 辅助窗口）。</summary>
    private static IntPtr FindProcessWindow(int processId)
    {
        IntPtr best = IntPtr.Zero;
        int bestScore = 0;
        Native.EnumWindows((hWnd, _) =>
        {
            Native.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != (uint)processId) return true;
            if (Native.GetWindowTextLengthW(hWnd) <= 0) return true;
            int score = Native.IsWindowVisible(hWnd) ? 100 : 50;
            if (score > bestScore)
            {
                bestScore = score;
                best = hWnd;
            }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    /// <summary>把文本写入剪贴板并发送 Ctrl+V，随后还原原剪贴板文本。</summary>
    private static async Task PasteTextAsync(string text)
    {
        var old = ClipboardService.GetText();
        if (!ClipboardService.SetText(text))
        {
            // 剪贴板不可用时退回逐字符键入
            InputSender.SendText(text);
            return;
        }
        await Task.Delay(40);
        InputSender.SendCombo("Ctrl+V");
        await Task.Delay(250);
        if (string.IsNullOrEmpty(old))
            ClipboardService.Clear();
        else
            ClipboardService.SetText(old);
    }
}

/// <summary>执行步骤时可用的宿主回调（由 ActionExecutor 注入）。</summary>
public sealed class StepHost
{
    /// <summary>请求打开批量重命名窗口。</summary>
    public Action? RequestBatch { get; init; }
}

/// <summary>步骤参数的一个输入字段，编辑器按此自动生成控件。</summary>
public sealed class StepField
{
    /// <summary>写入 ActionStep.Args 的键名。</summary>
    public required string Key { get; init; }

    /// <summary>文本框占位提示。</summary>
    public string Watermark { get; init; } = "";

    /// <summary>新增步骤时的默认值。</summary>
    public string Default { get; init; } = "";

    /// <summary>文本框固定宽度；0 表示自适应。</summary>
    public double Width { get; init; }

    /// <summary>非空时该字段渲染为复选框，勾选后写入 <see cref="CheckedValue"/>。</summary>
    public string? CheckLabel { get; init; }

    /// <summary>复选框勾选时写入的值。</summary>
    public string CheckedValue { get; init; } = "true";

    /// <summary>是否为文本输入框（区别于复选框）。</summary>
    public bool IsText => CheckLabel == null;
}

/// <summary>一种步骤类型的完整定义：界面信息 + 校验 + 执行。</summary>
public sealed class StepTypeDefinition
{
    /// <summary>保存到配置里的类型标识，如 keys / text。</summary>
    public required string Type { get; init; }

    /// <summary>编辑器下拉框中的显示名。</summary>
    public required string Label { get; init; }

    /// <summary>参数字段；为空时用 <see cref="Info"/> 展示一句说明。</summary>
    public List<StepField> Fields { get; init; } = new();

    /// <summary>所有文本字段都为空时是否视为未填写并跳过该步骤。</summary>
    public bool SkipWhenEmpty { get; init; } = true;

    /// <summary>说明文字（无字段步骤时展示）；入参为原步骤。</summary>
    public Func<ActionStep?, string>? Info { get; init; }

    /// <summary>校验参数；返回 null 表示通过，否则返回错误提示。</summary>
    public Func<ActionStep, string?>? Validate { get; init; }

    /// <summary>配置列表里展示的步骤摘要。</summary>
    public Func<ActionStep, string>? Describe { get; init; }

    /// <summary>执行该步骤；返回一条可展示的结果文本，没有则为 null。</summary>
    public Func<ActionStep, StepHost, Task<string?>>? Execute { get; init; }
}
