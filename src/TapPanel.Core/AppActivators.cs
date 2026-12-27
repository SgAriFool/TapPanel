using System.Runtime.InteropServices;

namespace TapPanel.Core;

/// <summary>
/// 特殊应用的“唤出已有实例”策略。通用步骤只按进程名询问这里，
/// 具体应用的私有协议（如 Everything 的 IPC）集中在本文件，新增应用只需实现并注册一项。
/// </summary>
internal interface IAppActivator
{
    /// <summary>匹配的进程名（不带 .exe，不区分大小写）。</summary>
    string ProcessName { get; }

    /// <summary>尝试唤出已有实例；成功返回 true，避免再 Process.Start。</summary>
    bool TryActivate();
}

internal static class AppActivators
{
    private static readonly List<IAppActivator> All = new()
    {
        new EverythingActivator(),
    };

    public static bool TryActivate(string processName)
    {
        foreach (var activator in All)
        {
            if (string.Equals(activator.ProcessName, processName, StringComparison.OrdinalIgnoreCase) &&
                activator.TryActivate())
                return true;
        }
        return false;
    }
}

/// <summary>
/// Everything：托盘驻留时搜索窗口会被销毁，普通窗口枚举找不到。
/// 通过其通知窗口的 WM_COPYDATA 命令行通道
/// （EVERYTHING_IPC_COPYDATA_COMMAND_LINE_UTF8）发送 -toggle-window 唤出已有实例，
/// 不启动新进程，因此不会触发 UAC。
/// </summary>
internal sealed class EverythingActivator : IAppActivator
{
    public string ProcessName => "everything";

    public bool TryActivate()
    {
        // 搜索窗口已存在：直接恢复并置前（不走 toggle，避免把已显示的窗口关掉）
        var search = Native.FindWindowW("EVERYTHING", null);
        if (search != IntPtr.Zero)
        {
            Native.ShowWindow(search, Native.SW_RESTORE);
            Native.SetForegroundWindow(search);
            return true;
        }

        var notify = Native.FindWindowW("EVERYTHING_TASKBAR_NOTIFICATION", null);
        if (notify == IntPtr.Zero) return false;

        const string command = "-toggle-window";
        var text = System.Text.Encoding.UTF8.GetBytes(command + "\0");
        var buffer = new byte[4 + text.Length];
        BitConverter.GetBytes((uint)1).CopyTo(buffer, 0); // SHOW_COMMAND = SW_SHOWNORMAL
        text.CopyTo(buffer, 4);

        var ptr = Marshal.AllocHGlobal(buffer.Length);
        try
        {
            Marshal.Copy(buffer, 0, ptr, buffer.Length);
            var cds = new Native.COPYDATASTRUCT { dwData = IntPtr.Zero, cbData = buffer.Length, lpData = ptr };
            var ok = Native.SendMessageTimeoutW(notify, Native.WM_COPYDATA, IntPtr.Zero, ref cds,
                Native.SMTO_ABORTIFHUNG, 3000, out _);
            if (ok == IntPtr.Zero) return false;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        // 等 Everything 创建搜索窗口后再尝试置前
        Thread.Sleep(80);
        var hwnd = Native.FindWindowW("EVERYTHING", null);
        if (hwnd != IntPtr.Zero) Native.SetForegroundWindow(hwnd);
        return true;
    }
}
