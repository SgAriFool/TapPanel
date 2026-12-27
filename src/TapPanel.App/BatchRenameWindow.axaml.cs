using Avalonia.Controls;
using Avalonia.Interactivity;
using TapPanel.Core;

namespace TapPanel.App;

/// <summary>批量重命名工具窗口：从剪贴板读取文件，按规则预览、执行、撤销。</summary>
public partial class BatchRenameWindow : Window
{
    private List<string> _files = new();
    private List<string> _lastSources = new();
    private List<RenamePlanItem> _plan = new();
    private bool _loading;

    public BatchRenameWindow()
    {
        InitializeComponent();
        _loading = true;
        LoadFromClipboard();
        _loading = false;
        RefreshPreview();
        WindowActivation.Attach(this);
    }

    private void LoadFromClipboard()
    {
        _files = FileBatch.GetClipboardFiles();
        if (_files.Count == 0)
        {
            TxtSource.Text = "未在剪贴板中找到文件：请先在资源管理器里选中文件并按 Ctrl+C，然后点「重新读取剪贴板」。";
        }
        else
        {
            var dirs = _files.Select(f => Path.GetDirectoryName(f) ?? "").Distinct().ToList();
            var where = dirs.Count == 1 ? $"（来自 {dirs[0]}）" : $"（来自 {dirs.Count} 个文件夹）";
            TxtSource.Text = $"来源：剪贴板中的 {_files.Count} 个文件{where}";
        }
    }

    private BatchRule ReadRule()
    {
        int.TryParse(TxtStart.Text?.Trim(), out var start);
        if (start < 0) start = 0;
        return new BatchRule
        {
            Prefix = TxtPrefix.Text ?? "",
            Suffix = TxtSuffix.Text ?? "",
            Find = TxtFind.Text ?? "",
            Replace = TxtReplace.Text ?? "",
            AddIndex = ChkIndex.IsChecked == true,
            StartIndex = start,
            ExtFilter = TxtExt.Text ?? "",
            LowerExt = ChkLowerExt.IsChecked == true,
        };
    }

    private void RefreshPreview()
    {
        _plan = FileBatch.BuildPlan(_files, ReadRule());
        PreviewList.ItemsSource = _plan;

        int renameCount = _plan.Count(p => p.WillRename);
        int skipCount = _plan.Count - renameCount;
        BtnApply.IsEnabled = renameCount > 0;
        BtnUndo.IsEnabled = FileBatch.CanUndo;
        if (_files.Count > 0)
            TxtStatus.Text = $"可重命名 {renameCount} 个，跳过 {skipCount} 个";
        else
            TxtStatus.Text = "";
    }

    private void OnRuleChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RefreshPreview();
    }

    private void OnReload(object? sender, RoutedEventArgs e)
    {
        LoadFromClipboard();
        RefreshPreview();
        TxtStatus.Text = _files.Count > 0 ? $"已读取 {_files.Count} 个文件" : "剪贴板里没有文件";
    }

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        if (_plan.Count == 0)
        {
            RefreshPreview();
            if (_plan.Count == 0) return;
        }
        var sources = _plan.Where(p => p.WillRename).Select(p => p.Source).ToList();
        int applied = FileBatch.Apply(_plan);
        if (applied > 0)
        {
            _lastSources = sources;
            // 重命名后文件路径变化，后续预览基于新文件名
            _files = _plan.Where(p => p.WillRename).Select(p => p.Target)
                .Concat(_plan.Where(p => !p.WillRename).Select(p => p.Source)).ToList();
            TxtStatus.Text = $"已重命名 {applied} 个文件，可点「撤销上次」还原";
        }
        else
        {
            TxtStatus.Text = "没有执行任何重命名";
        }
        _loading = true;
        RefreshPreview();
        _loading = false;
    }

    private void OnUndo(object? sender, RoutedEventArgs e)
    {
        int undone = FileBatch.Undo();
        if (undone > 0)
        {
            if (_lastSources.Count > 0)
            {
                _files = _lastSources.ToList();
                _lastSources = new List<string>();
            }
            TxtStatus.Text = $"已撤销 {undone} 个文件的重命名";
        }
        else
        {
            TxtStatus.Text = "没有可撤销的操作";
        }
        RefreshPreview();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
