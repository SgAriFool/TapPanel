namespace TapPanel.Core;

/// <summary>批量重命名规则。</summary>
public class BatchRule
{
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool AddIndex { get; set; }
    public int StartIndex { get; set; } = 1;
    public string ExtFilter { get; set; } = "";
    public bool LowerExt { get; set; }
}

/// <summary>单个文件的重命名计划。</summary>
public class RenamePlanItem
{
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
    public string OldName { get; set; } = "";
    public string NewName { get; set; } = "";
    /// <summary>空字符串表示可以执行；否则为跳过/冲突原因。</summary>
    public string Note { get; set; } = "";

    public bool WillRename => Note.Length == 0;
}

/// <summary>批量重命名：生成预览计划、执行、撤销上一次操作。</summary>
public static class FileBatch
{
    private static List<RenamePlanItem> _lastApplied = new();
    public static bool CanUndo => _lastApplied.Count > 0;

    public static List<string> GetClipboardFiles() => ClipboardService.GetFiles();

    public static List<RenamePlanItem> BuildPlan(IEnumerable<string> files, BatchRule rule)
    {
        var list = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var plan = new List<RenamePlanItem>();
        int index = rule.StartIndex;
        var exts = rule.ExtFilter
            .Split(new[] { ' ', ';', ',', '，', '；' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e : "." + e)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in list)
        {
            var oldName = Path.GetFileName(file);
            var ext = Path.GetExtension(file);
            var baseName = Path.GetFileNameWithoutExtension(file);

            if (exts.Count > 0 && !exts.Contains(ext))
            {
                plan.Add(new RenamePlanItem { Source = file, Target = file, OldName = oldName, NewName = oldName, Note = "扩展名不匹配" });
                continue;
            }

            var stem = baseName;
            if (!string.IsNullOrEmpty(rule.Find))
                stem = stem.Replace(rule.Find, rule.Replace ?? "");

            var newExt = rule.LowerExt ? ext.ToLowerInvariant() : ext;
            var newName = rule.Prefix + stem + rule.Suffix + (rule.AddIndex ? "_" + index.ToString("00") : "") + newExt;
            if (rule.AddIndex) index++;

            var target = Path.Combine(Path.GetDirectoryName(file) ?? "", newName);
            var item = new RenamePlanItem { Source = file, Target = target, OldName = oldName, NewName = newName };

            if (newName == oldName)
                item.Note = "无变化";
            else if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                item.Note = "文件名含非法字符";
            else if (File.Exists(target) && !string.Equals(target, file, StringComparison.OrdinalIgnoreCase))
                item.Note = "目标已存在";
            else if (plan.Any(p => p.Target.Equals(target, StringComparison.OrdinalIgnoreCase) && p.Source != file))
                item.Note = "与其他项重名";

            plan.Add(item);
        }
        return plan;
    }

    /// <summary>执行计划，返回实际成功的条目数。</summary>
    public static int Apply(List<RenamePlanItem> plan)
    {
        var applied = new List<RenamePlanItem>();
        foreach (var item in plan.Where(p => p.WillRename))
        {
            try
            {
                File.Move(item.Source, item.Target);
                applied.Add(item);
            }
            catch (Exception ex)
            {
                item.Note = "失败：" + ex.Message;
            }
        }
        _lastApplied = applied;
        return applied.Count;
    }

    /// <summary>撤销上一次批量重命名，返回撤销数量。</summary>
    public static int Undo()
    {
        int count = 0;
        foreach (var item in _lastApplied.AsEnumerable().Reverse())
        {
            try
            {
                if (File.Exists(item.Target) && !File.Exists(item.Source))
                {
                    File.Move(item.Target, item.Source);
                    count++;
                }
            }
            catch
            {
                // 忽略单个失败，继续撤销其余文件
            }
        }
        _lastApplied = new List<RenamePlanItem>();
        return count;
    }

    /// <summary>重新生成计划中每项目标文件名（规则变更后的刷新）。</summary>
    public static List<RenamePlanItem> RebuildFromSources(IEnumerable<string> sources, BatchRule rule) =>
        BuildPlan(sources, rule);

    /// <summary>撤销后刷新：返回之前被重命名的当前路径列表。</summary>
    public static List<string> GetLastAppliedTargets() => _lastApplied.Select(i => i.Target).ToList();
}
