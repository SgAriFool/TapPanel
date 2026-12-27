using TapPanel.Core;

namespace TapPanel.App;

/// <summary>面板与管理窗口共用的动作剪贴板：内存中保存动作副本，用于跨页面复制 / 剪切 / 粘贴。</summary>
internal static class ActionClipboard
{
    private static readonly List<ActionItem> Items = new();

    public static bool HasItems => Items.Count > 0;

    public static void Set(ActionItem item)
    {
        Items.Clear();
        Items.Add(item.Clone());
    }

    /// <summary>取出剪贴板内容的新副本（可重复粘贴，彼此独立）。</summary>
    public static List<ActionItem> PasteClones() => Items.Select(i => i.Clone()).ToList();
}
