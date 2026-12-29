using System.Runtime.InteropServices;

namespace TapPanel.Core;

/// <summary>
/// 全局触发：支持鼠标中键 / 侧键（X1、X2）低层钩子，以及键盘组合键（RegisterHotKey）。
/// 使用独立后台线程 + 消息循环，触发时在后台线程抛出事件。
/// </summary>
public sealed class GlobalTrigger : IDisposable
{
    public const string MouseMiddle = "MiddleButton";
    public const string MouseX1 = "XButton1";
    public const string MouseX2 = "XButton2";

    /// <summary>触发唤起键（已抑制按键默认行为）。</summary>
    public event Action? Triggered;

    /// <summary>任意全局鼠标按下（屏幕像素坐标），用于点击面板外自动收起。</summary>
    public event Action<int, int>? MouseDown;

    private Thread? _thread;
    private uint _threadId;
    private volatile bool _stopping;
    private Native.HookProc? _hookProc; // 保持委托引用，防止被 GC

    private string _trigger = MouseMiddle;
    private bool _hookWanted;
    private bool _hotkeyWanted;
    private bool _suppressUp;
    private int _xButtonSuppressed; // 1 或 2

    /// <summary>设置触发方式并（重新）启动监听。trigger 为 MiddleButton/XButton1/XButton2 或键盘组合键。</summary>
    public void Start(string trigger)
    {
        Stop();
        _trigger = string.IsNullOrWhiteSpace(trigger) ? MouseMiddle : trigger.Trim();

        _hookWanted = _trigger is MouseMiddle or MouseX1 or MouseX2;
        _hotkeyWanted = !_hookWanted && Keyboard.TryParseCombo(_trigger, out _, out _, out _);
        if (!_hookWanted && !_hotkeyWanted)
        {
            // 无效触发方式时退回鼠标中键，保证可用
            _trigger = MouseMiddle;
            _hookWanted = true;
        }

        _stopping = false;
        var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => ThreadProc(ready))
        {
            IsBackground = true,
            Name = "TapPanel.Trigger",
        };
        _thread.Start();
        ready.Wait(1000);
    }

    public void Stop()
    {
        if (_thread == null) return;
        _stopping = true;
        if (_threadId != 0)
            Native.PostThreadMessageW(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
        _thread = null;
        _threadId = 0;
    }

    private void ThreadProc(ManualResetEventSlim ready)
    {
        _threadId = Native.GetCurrentThreadId();
        IntPtr hook = IntPtr.Zero;
        bool hotkeyRegistered = false;

        if (_hookWanted)
        {
            _hookProc = HookCallback;
            hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _hookProc, Native.GetModuleHandleW(null), 0);
        }

        if (_hotkeyWanted && Keyboard.TryParseCombo(_trigger, out _, out var vk, out _))
        {
            uint mods = 0;
            var parts = _trigger.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var p in parts[..^1])
            {
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= Native.MOD_CONTROL; break;
                    case "alt": mods |= Native.MOD_ALT; break;
                    case "shift": mods |= Native.MOD_SHIFT; break;
                    case "win": case "lwin": case "meta": mods |= Native.MOD_WIN; break;
                }
            }
            hotkeyRegistered = Native.RegisterHotKey(IntPtr.Zero, 1, mods | Native.MOD_NOREPEAT, vk);
        }

        ready.Set();

        // 消息循环：低层钩子回调与 WM_HOTKEY 都依赖它
        while (!_stopping && Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == Native.WM_HOTKEY)
            {
                Triggered?.Invoke();
                continue;
            }
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }

        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        if (hotkeyRegistered) Native.UnregisterHotKey(IntPtr.Zero, 1);
        _hookProc = null;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);

            if (msg is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN or Native.WM_XBUTTONDOWN)
            {
                try { MouseDown?.Invoke(info.pt.X, info.pt.Y); } catch { /* 忽略订阅方异常 */ }
            }

            if (_hookWanted)
            {
                bool isDown = false, isUp = false;
                int button = 0;
                switch (msg)
                {
                    case Native.WM_MBUTTONDOWN: isDown = true; button = 1; break;
                    case Native.WM_MBUTTONUP: isUp = true; button = 1; break;
                    case Native.WM_XBUTTONDOWN:
                        isDown = true;
                        button = (int)(info.mouseData >> 16) == 1 ? 2 : 3;
                        break;
                    case Native.WM_XBUTTONUP:
                        isUp = true;
                        button = (int)(info.mouseData >> 16) == 1 ? 2 : 3;
                        break;
                }

                int wanted = _trigger switch
                {
                    MouseMiddle => 1,
                    MouseX1 => 2,
                    MouseX2 => 3,
                    _ => 0,
                };

                if (isDown && button == wanted)
                {
                    _suppressUp = true;
                    _xButtonSuppressed = button;
                    try { Triggered?.Invoke(); } catch { /* 忽略订阅方异常 */ }
                    return (IntPtr)1; // 吞掉默认行为（如中键自动滚动）
                }
                if (isUp && _suppressUp && button == _xButtonSuppressed)
                {
                    _suppressUp = false;
                    _xButtonSuppressed = 0;
                    return (IntPtr)1;
                }
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}

/// <summary>前台窗口识别与页面匹配。</summary>
public static class ForegroundApp
{
    /// <summary>获取当前前台窗口所属进程名（小写、不带 .exe）与窗口标题。</summary>
    public static (string Process, string Title) Get()
    {
        try
        {
            var hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return ("", "");
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return ("", "");
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            var sb = new System.Text.StringBuilder(256);
            Native.GetWindowTextW(hwnd, sb, sb.Capacity);
            return (p.ProcessName.ToLowerInvariant(), sb.ToString());
        }
        catch
        {
            return ("", "");
        }
    }

    /// <summary>
    /// 聚焦鼠标所在窗口并返回其进程名（小写）；落在桌面、任务栏或本程序窗口上时返回空串。
    /// 用于呼出面板时把目标切到鼠标下的窗口，而不是只看当前前台窗口。
    /// </summary>
    public static string FocusWindowUnderCursor()
    {
        try
        {
            if (!Native.GetCursorPos(out var pt)) return "";
            var hwnd = Native.WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero) return "";
            var root = Native.GetAncestor(hwnd, Native.GA_ROOT);
            if (root != IntPtr.Zero) hwnd = root;

            var sb = new System.Text.StringBuilder(128);
            Native.GetClassNameW(hwnd, sb, sb.Capacity);
            var className = sb.ToString();
            // 任务栏与桌面窗口都属于 explorer.exe，按窗口类单独识别，便于配置专属页面
            if (className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                return "taskbar";
            if (className is "Progman" or "WorkerW")
                return "desktop";

            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return "";
            string processName;
            using (var p = System.Diagnostics.Process.GetProcessById((int)pid))
                processName = p.ProcessName.ToLowerInvariant();
            if (processName == "tappanel") return "";

            FocusWindow(hwnd);
            return processName;
        }
        catch
        {
            return "";
        }
    }

    private static void FocusWindow(IntPtr hwnd)
    {
        if (Native.GetForegroundWindow() == hwnd) return;
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        if (Native.SetForegroundWindow(hwnd)) return;

        // 前台锁定场景：临时附加前台窗口与本线程的输入队列后再尝试置前
        var fg = Native.GetForegroundWindow();
        uint curThread = Native.GetCurrentThreadId();
        uint fgThread = fg != IntPtr.Zero ? Native.GetWindowThreadProcessId(fg, out _) : 0;
        uint targetThread = Native.GetWindowThreadProcessId(hwnd, out _);
        bool attachedFg = false, attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != curThread)
                attachedFg = Native.AttachThreadInput(curThread, fgThread, true);
            if (targetThread != 0 && targetThread != curThread)
                attachedTarget = Native.AttachThreadInput(curThread, targetThread, true);
            Native.BringWindowToTop(hwnd);
            if (!Native.SetForegroundWindow(hwnd))
                Native.SwitchToThisWindow(hwnd, true);
        }
        finally
        {
            if (attachedFg) Native.AttachThreadInput(curThread, fgThread, false);
            if (attachedTarget) Native.AttachThreadInput(curThread, targetThread, false);
        }
    }

    /// <summary>根据进程名选择页面；匹配不到时使用兜底页。</summary>
    public static ActionPage ResolvePage(AppConfig config, string process)
    {
        if (!string.IsNullOrEmpty(process))
        {
            var hit = config.Pages.FirstOrDefault(pg =>
                pg.Processes.Any(p => string.Equals(p, process, StringComparison.OrdinalIgnoreCase)));
            if (hit != null) return hit;
        }
        return config.Pages.FirstOrDefault(pg => pg.IsDefault) ?? config.Pages[0];
    }
}
