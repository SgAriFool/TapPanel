using System.Text.Encodings.Web;
using System.Text.Json;

namespace TapPanel.Core;

/// <summary>配置读写：配置、日志等数据都保存在程序 exe 同级目录，便携且删除程序文件夹即可清理干净。</summary>
public static class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string DataDir { get; } = ResolveDataDir();

    public static string ConfigPath => Path.Combine(DataDir, "config.json");

    /// <summary>数据目录取 exe 所在目录；单文件发布时 Environment.ProcessPath 指向 TapPanel.exe 本身。</summary>
    private static string ResolveDataDir()
    {
        var exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
        {
            var dir = Path.GetDirectoryName(exe);
            if (!string.IsNullOrEmpty(dir)) return dir;
        }
        return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    /// <summary>加载配置；不存在或损坏时生成默认配置并落盘。</summary>
    public static AppConfig Load()
    {
        MigrateLegacy();
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, Options);
                if (cfg != null && cfg.Pages.Count > 0)
                    return Normalize(cfg);
            }
        }
        catch
        {
            // 配置损坏时退回默认配置，避免启动失败
        }

        var def = AppConfig.CreateDefault();
        Save(def);
        return def;
    }

    /// <summary>
    /// 旧版数据在 %APPDATA% 下（TapPanel、QuickDock、更早的 QuickerTool）：
    /// 首次启动时移动到程序同级目录，避免旧目录残留两份配置。迁移失败的残留文件保留原处，不丢数据。
    /// </summary>
    private static void MigrateLegacy()
    {
        try
        {
            if (File.Exists(ConfigPath)) return;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (var legacyName in new[] { "TapPanel", "QuickDock", "QuickerTool" })
            {
                var legacyDir = Path.Combine(appData, legacyName);
                if (string.Equals(Path.GetFullPath(legacyDir).TrimEnd('\\'),
                        Path.GetFullPath(DataDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    continue;
                var legacyConfig = Path.Combine(legacyDir, "config.json");
                if (!File.Exists(legacyConfig)) continue;
                Directory.CreateDirectory(DataDir);
                File.Move(legacyConfig, ConfigPath);
                var legacyLog = Path.Combine(legacyDir, "error.log");
                if (File.Exists(legacyLog)) File.Move(legacyLog, Path.Combine(DataDir, "error.log"), overwrite: true);
                if (!Directory.EnumerateFileSystemEntries(legacyDir).Any()) Directory.Delete(legacyDir);
                return;
            }
        }
        catch
        {
            // 迁移失败时按无配置处理，旧文件保持原样
        }
    }

    public static void Save(AppConfig config)
    {
        Directory.CreateDirectory(DataDir);
        var tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
        File.Move(tmp, ConfigPath, overwrite: true);
    }

    /// <summary>保证至少有一个兜底页，且标题/步骤不为空。</summary>
    private static AppConfig Normalize(AppConfig cfg)
    {
        if (!cfg.Pages.Any(p => p.IsDefault))
            cfg.Pages[0].IsDefault = true;
        foreach (var page in cfg.Pages)
        {
            foreach (var act in page.Actions)
            {
                if (string.IsNullOrWhiteSpace(act.Glyph)) act.Glyph = "⚡";
                if (string.IsNullOrWhiteSpace(act.Title)) act.Title = "未命名";
            }
        }
        return cfg;
    }
}
