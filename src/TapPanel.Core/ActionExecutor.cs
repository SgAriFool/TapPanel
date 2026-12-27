namespace TapPanel.Core;

/// <summary>
/// 动作执行器：按顺序执行步骤。keys/text 等发送类步骤需要在面板隐藏、目标窗口获得焦点后调用。
/// 具体步骤类型由 <see cref="StepTypeRegistry"/> 注册与分派，这里只负责顺序调度和宿主事件转发。
/// </summary>
public sealed class ActionExecutor
{
    /// <summary>遇到 batch 步骤时触发，由 UI 层打开批量重命名窗口。</summary>
    public event Action? BatchRequested;

    /// <summary>执行动作，返回一条可展示的结果文本（没有则为 null）。</summary>
    public async Task<string?> ExecuteAsync(ActionItem item)
    {
        var host = new StepHost
        {
            RequestBatch = () => BatchRequested?.Invoke(),
        };

        string? message = null;
        foreach (var step in item.Steps)
        {
            message = await ExecuteStepAsync(step, host) ?? message;
        }
        return message;
    }

    private static async Task<string?> ExecuteStepAsync(ActionStep step, StepHost host)
    {
        var def = StepTypeRegistry.Find(step.Type);
        if (def?.Execute == null) return $"未知步骤类型：{step.Type}";
        return await def.Execute(step, host);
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
