using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TapPanel.Core;

/// <summary>
/// 文本模板展开。支持：
/// {time:yyyy-MM-dd HH:mm}、{date:yyyy-MM-dd}、{clip}、{clip:upper}、{clip:lower}、{clip:trim}、{clip:trim:upper}
/// {guid}、{user}、{nl}、{tab}、{env:变量名}，以及 {{ }} 转义为字面花括号。
/// </summary>
public static class TemplateEngine
{
    private static readonly Regex TokenRegex = new(@"\{([a-zA-Z]+)(?::([^{}]*))?\}", RegexOptions.Compiled);

    public static string Expand(string template, Func<string>? clipboardProvider = null)
    {
        if (string.IsNullOrEmpty(template)) return "";

        // 先把 {{ 和 }} 换成占位符，避免被当成变量
        const string openMarker = "\u0001";
        const string closeMarker = "\u0002";
        var text = template.Replace("{{", openMarker).Replace("}}", closeMarker);

        clipboardProvider ??= ClipboardService.GetTextWithTimeout;

        text = TokenRegex.Replace(text, m =>
        {
            var name = m.Groups[1].Value.ToLowerInvariant();
            var arg = m.Groups[2].Success ? m.Groups[2].Value : "";
            switch (name)
            {
                case "time":
                case "date":
                    return DateTime.Now.ToString(string.IsNullOrEmpty(arg) ? "yyyy-MM-dd HH:mm:ss" : arg, CultureInfo.InvariantCulture);
                case "clip":
                    return ApplyClipFilters(clipboardProvider() ?? "", arg);
                case "guid":
                    return Guid.NewGuid().ToString(arg.Length > 0 ? arg : "D");
                case "user":
                    return Environment.UserName;
                case "nl":
                    return "\r\n";
                case "tab":
                    return "\t";
                case "env":
                    return Environment.GetEnvironmentVariable(arg) ?? "";
                default:
                    // 未知变量原样保留
                    return m.Value;
            }
        });

        return text.Replace(openMarker, "{").Replace(closeMarker, "}");
    }

    private static string ApplyClipFilters(string clip, string filters)
    {
        if (string.IsNullOrEmpty(filters)) return clip;
        foreach (var f in filters.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            clip = f.ToLowerInvariant() switch
            {
                "upper" => clip.ToUpperInvariant(),
                "lower" => clip.ToLowerInvariant(),
                "trim" => clip.Trim(),
                "oneline" => Regex.Replace(clip, @"\s+", " ").Trim(),
                "nospace" => Regex.Replace(clip, @"\s+", ""),
                _ => clip,
            };
        }
        return clip;
    }
}
