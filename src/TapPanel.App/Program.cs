using Avalonia;

namespace TapPanel.App;

internal static class Program
{
    private const string MutexName = @"Local\TapPanel.SingleInstance";
    private const string ActivateEventName = @"Local\TapPanel.Activate";

    /// <summary>已有实例监听此事件：第二个实例启动时置位，让第一个实例显示面板并提示。</summary>
    internal static EventWaitHandle? ActivateEvent;

    [STAThread]
    public static void Main(string[] args)
    {
        // 单实例：已有进程在运行时只通知它，然后自己退出
        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ActivateEventName);
                evt.Set();
            }
            catch
            {
                // 旧实例尚未创建事件对象时忽略
            }
            return;
        }

        ActivateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            ActivateEvent.Dispose();
            ActivateEvent = null;
            mutex.ReleaseMutex();
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
