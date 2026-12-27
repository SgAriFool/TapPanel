using System.Text.Encodings.Web;
using System.Text.Json;

namespace TapPanel.Core;

/// <summary>配置读写：%APPDATA%\TapPanel\config.json。</summary>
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

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TapPanel");

    public static string ConfigPath => Path.Combine(DataDir, "config.json");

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

    /// <summary>旧版目录（%APPDATA%\QuickDock、更早的 %APPDATA%\QuickerTool）里的配置：新版首次启动时自动迁移过来。</summary>
    private static void MigrateLegacy()
    {
        try
        {
            if (File.Exists(ConfigPath)) return;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (var legacyName in new[] { "QuickDock", "QuickerTool" })
            {
                var legacyDir = Path.Combine(appData, legacyName);
                var legacyConfig = Path.Combine(legacyDir, "config.json");
                if (!File.Exists(legacyConfig)) continue;
                Directory.CreateDirectory(DataDir);
                File.Copy(legacyConfig, ConfigPath, overwrite: false);
                var legacyLog = Path.Combine(legacyDir, "error.log");
                if (File.Exists(legacyLog)) File.Copy(legacyLog, Path.Combine(DataDir, "error.log"), overwrite: true);
                return;
            }
        }
        catch
        {
            // 迁移失败时按无配置处理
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
