using System.Runtime.InteropServices;
using System.Text;

namespace TapPanel.Core;

/// <summary>直接通过 Win32 读写系统剪贴板（不依赖 UI 线程）。</summary>
public static class ClipboardService
{
    private const int RetryCount = 8;
    private const int RetryDelayMs = 25;

    /// <summary>读取剪贴板文本，失败返回空字符串。</summary>
    public static string GetText()
    {
        for (int i = 0; i < RetryCount; i++)
        {
            if (Native.OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    if (!Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT)) return "";
                    var h = Native.GetClipboardData(Native.CF_UNICODETEXT);
                    if (h == IntPtr.Zero) return "";
                    var ptr = Native.GlobalLock(h);
                    if (ptr == IntPtr.Zero) return "";
                    try
                    {
                        var text = Marshal.PtrToStringUni(ptr);
                        return text ?? "";
                    }
                    finally
                    {
                        Native.GlobalUnlock(h);
                    }
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            Thread.Sleep(RetryDelayMs);
        }
        return "";
    }

    /// <summary>读取剪贴板文本，带超时；供模板 {clip} 使用。</summary>
    public static string GetTextWithTimeout()
    {
        string result = "";
        var t = new Thread(() => result = GetText()) { IsBackground = true };
        t.Start();
        t.Join(300);
        return result;
    }

    /// <summary>写入文本到剪贴板。</summary>
    public static bool SetText(string text)
    {
        text ??= "";
        for (int i = 0; i < RetryCount; i++)
        {
            if (Native.OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    Native.EmptyClipboard();
                    var bytes = (text.Length + 1) * 2;
                    var h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)bytes);
                    if (h == IntPtr.Zero) return false;
                    var ptr = Native.GlobalLock(h);
                    if (ptr == IntPtr.Zero)
                    {
                        Native.GlobalFree(h);
                        return false;
                    }
                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                        Marshal.WriteInt16(ptr, text.Length * 2, 0);
                    }
                    finally
                    {
                        Native.GlobalUnlock(h);
                    }
                    if (Native.SetClipboardData(Native.CF_UNICODETEXT, h) == IntPtr.Zero)
                    {
                        Native.GlobalFree(h);
                        return false;
                    }
                    return true;
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            Thread.Sleep(RetryDelayMs);
        }
        return false;
    }

    /// <summary>清空剪贴板。</summary>
    public static bool Clear()
    {
        for (int i = 0; i < RetryCount; i++)
        {
            if (Native.OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    return Native.EmptyClipboard();
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            Thread.Sleep(RetryDelayMs);
        }
        return false;
    }

    /// <summary>获取剪贴板中复制的文件列表（CF_HDROP）。</summary>
    public static List<string> GetFiles()
    {
        var files = new List<string>();
        for (int i = 0; i < RetryCount; i++)
        {
            if (Native.OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    if (!Native.IsClipboardFormatAvailable(Native.CF_HDROP)) return files;
                    var h = Native.GetClipboardData(Native.CF_HDROP);
                    if (h == IntPtr.Zero) return files;
                    var count = Native.DragQueryFileW(h, 0xFFFFFFFF, null, 0);
                    var sb = new StringBuilder(1024);
                    for (uint idx = 0; idx < count; idx++)
                    {
                        sb.Clear();
                        Native.DragQueryFileW(h, idx, sb, (uint)sb.Capacity);
                        var path = sb.ToString();
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) files.Add(path);
                    }
                    return files;
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }
            Thread.Sleep(RetryDelayMs);
        }
        return files;
    }
}
