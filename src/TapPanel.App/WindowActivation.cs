using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace TapPanel.App;

/// <summary>
/// 强制把窗口带到前台。本程序由「不抢焦点的面板」或托盘菜单触发打开窗口，
/// 系统前台锁会阻止新窗口置前（表现为点了没反应、窗口藏在其他程序后面）。
/// </summary>
public static class WindowActivation
{
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    /// <summary>在窗口 Opened 时自动置前，并在布局完成后再补一次。</summary>
    public static void Attach(Window window)
    {
        window.Opened += (_, _) =>
        {
            BringToFront(window);
            Dispatcher.UIThread.Post(() => BringToFront(window), DispatcherPriority.Background);
        };
    }

    public static void BringToFront(Window window)
    {
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;
            ShowWindow(handle, 9); // SW_RESTORE
            // 模拟一次 Alt 按键，解除系统前台锁，再设置前台窗口
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            SetForegroundWindow(handle);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            window.Topmost = true;
            window.Topmost = false;
            window.Activate();
        }
        catch
        {
            // 置前失败不影响窗口本身可用
        }
    }
}
