using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>右下角轻提示：不抢焦点、几秒后自动消失，用于启动成功/重复启动提醒。</summary>
public class ToastWindow : Window
{
    public ToastWindow(string title, string message, TimeSpan duration)
    {
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#F21B1D24")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4C8DFF")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12),
            MaxWidth = 360,
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                    },
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#CCFFFFFF")),
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
            },
        };

        Opened += (_, _) =>
        {
            // 不激活 + 工具窗口样式，避免抢走当前输入焦点
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero)
            {
                long ex = Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE).ToInt64();
                ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                Native.SetWindowLongPtr(handle, Native.GWL_EXSTYLE, new IntPtr(ex));
            }
            PositionBottomRight();
            DispatcherTimer.RunOnce(Close, duration);
        };
    }

    private void PositionBottomRight()
    {
        var screen = Screens.Primary;
        if (screen == null) return;
        double scale = screen.Scaling;
        var wa = screen.WorkingArea;
        int w = (int)(ClientSize.Width * scale);
        int h = (int)(ClientSize.Height * scale);
        int margin = (int)(16 * scale);
        Position = new PixelPoint(wa.Right - w - margin, wa.Bottom - h - margin);
    }
}
