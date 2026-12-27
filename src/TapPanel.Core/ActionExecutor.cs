using System.Diagnostics;

namespace TapPanel.Core;

/// <summary>动作执行器：按顺序执行步骤。keys/text/send 等发送类步骤需要在面板隐藏、目标窗口获得焦点后调用。</summary>
public sealed class ActionExecutor
{
    /// <summary>遇到 batch 步骤时触发，由 UI 层打开批量重命名窗口。</summary>
    public event Action? BatchRequested;

    /// <summary>执行动作，返回一条可展示的结果文本（没有则为 null）。</summary>
    public async Task<string?> ExecuteAsync(ActionItem item)
    {
        string? message = null;
        foreach (var step in item.Steps)
        {
            message = await ExecuteStepAsync(step) ?? message;
        }
        return message;
    }

    private async Task<string?> ExecuteStepAsync(ActionStep step)
    {
        switch (step.Type.Trim().ToLowerInvariant())
        {
            case "keys":
            {
                var keys = step.Get("keys");
                if (string.IsNullOrWhiteSpace(keys)) return null;
                if (!InputSender.SendCombo(keys)) return $"无法解析按键：{keys}";
                await Task.Delay(60);
                return null;
            }
            case "text":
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
            }
            case "copy":
            {
                var text = TemplateEngine.Expand(step.Get("text"));
                return ClipboardService.SetText(text) ? null : "写入剪贴板失败";
            }
            case "open":
            {
                var target = TemplateEngine.Expand(step.Get("target")).Trim();
                if (target.Length == 0) return null;
                try
                {
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    return null;
                }
                catch (Exception ex)
                {
                    return "打开失败：" + ex.Message;
                }
            }
            case "run":
            {
                // 用 cmd 隐藏窗口执行命令行，例如调用其他脚本/程序；支持模板变量
                var command = TemplateEngine.Expand(step.Get("command")).Trim();
                if (command.Length == 0) return null;
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c " + command)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WindowStyle = ProcessWindowStyle.Hidden,
                    });
                    return null;
                }
                catch (Exception ex)
                {
                    return "运行命令失败：" + ex.Message;
                }
            }
            case "wait":
            {
                if (int.TryParse(step.Get("ms", "100"), out var ms) && ms > 0)
                    await Task.Delay(ms);
                return null;
            }
            case "batch":
            {
                BatchRequested?.Invoke();
                return null;
            }
            default:
                return $"未知步骤类型：{step.Type}";
        }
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

/// <summary>开机自启（写入 HKCU Run 键）。</summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TapPanel";

    public static void Set(bool enabled, string? exePath = null)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            // 清理旧名字留下的自启项
            key.DeleteValue("QuickDock", throwOnMissingValue: false);
            key.DeleteValue("QuickerTool", throwOnMissingValue: false);
            if (enabled)
            {
                exePath ??= Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(ValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // 自启设置失败不影响主流程
        }
    }
}
