using System.IO;
using System.Windows;
using System.Windows.Controls;
using Winmc.Core;

namespace Winmc.Views;

public partial class SchematicsPage : UserControl, IPage
{
    const string AllScope = "全部版本";

    List<SchematicRow> _rows = new();
    bool _fillingScopes;

    public SchematicsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (_rows.Count == 0) Scan(); };
    }

    public void OnShow() => Scan();

    async void Scan()
    {
        TxtCount.Text = "正在扫描…";
        TxtEmpty.Visibility = Visibility.Collapsed;

        var keep = (ScopeCombo.SelectedItem as string);

        var rows = await Task.Run(() =>
        {
            var files = Schematic.FindFiles();
            return files.Select(f =>
            {
                var fi = new FileInfo(f);
                var ext = fi.Extension.TrimStart('.').ToLowerInvariant();
                var scope = ScopeOf(fi.FullName);
                return new SchematicRow(
                    fi.Name,
                    $"{ext} · {Mb(fi.Length)} · {fi.LastWriteTime:yyyy-MM-dd HH:mm}",
                    fi.FullName,
                    scope);
            }).ToList();
        });

        _rows = rows;
        BuildScopes(keep);

        if (_rows.Count > 0) FileList.SelectedIndex = 0;
        else { FileList.ItemsSource = null; Reset(); }
    }

    // 版本隔离下每个版本有自己的 schematics，这里按目录归组，下拉里一版一版看
    void BuildScopes(string keep)
    {
        _fillingScopes = true;
        var items = new List<string> { AllScope };

        var groups = _rows.GroupBy(r => r.Scope)
                          .OrderBy(g => g.Key == "全局 .minecraft" ? 0 : g.Key == "其它" ? 2 : 1)
                          .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var g in groups) items.Add(g.Key);

        ScopeCombo.ItemsSource = items;
        ScopeCombo.SelectedItem = items.Contains(keep) ? keep : AllScope;
        _fillingScopes = false;

        ApplyScope();
    }

    void ApplyScope()
    {
        var scope = ScopeCombo.SelectedItem as string ?? AllScope;
        var shown = scope == AllScope ? _rows : _rows.Where(r => r.Scope == scope).ToList();

        FileList.ItemsSource = shown;
        TxtCount.Text = shown.Count == 0
            ? (scope == AllScope ? "没有找到文件" : "这个版本没有投影")
            : $"{(scope == AllScope ? "共" : scope + "：")} {shown.Count} 个投影文件";
        TxtEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFolderHints();

        if (shown.Count > 0) FileList.SelectedIndex = 0;
        else Reset();
    }

    void ScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingScopes || _rows.Count == 0) return;
        ApplyScope();
    }

    void Reset()
    {
        TxtName.Text = "选一个文件";
        TxtAuthor.Text = "左边列表里点一下，就能看到尺寸和方块统计。";
        TxtFormat.Text = "-";
        TxtSize.Text = "-";
        TxtBlocks.Text = "-";
        TxtFile.Text = "-";
        TxtTime.Text = "-";
        TxtWarn.Text = "";
        TxtWarn.Visibility = Visibility.Collapsed;
        TopPanel.Visibility = Visibility.Collapsed;
        TopList.ItemsSource = null;
    }

    async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FileList.SelectedItem is not SchematicRow row) { Reset(); return; }

        TxtName.Text = Path.GetFileNameWithoutExtension(row.Name);
        TxtAuthor.Text = "读取中…";
        TxtWarn.Visibility = Visibility.Collapsed;
        TopPanel.Visibility = Visibility.Collapsed;

        var path = row.Path;
        Schematic.Info info;
        try { info = await Task.Run(() => Schematic.Load(path)); }
        catch (Exception ex)
        {
            TxtAuthor.Text = "读取失败：" + ex.Message;
            return;
        }

        TxtName.Text = string.IsNullOrWhiteSpace(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
        TxtAuthor.Text = "作者：" + info.Author;
        TxtFormat.Text = info.Format.ToUpperInvariant()
            + (info.Format == "litematic" ? "（Litematica 投影）"
             : info.Format == "schematic" ? "（MCEdit 原理图）"
             : info.Format == "schem" ? "（Sponge 原理图）" : "");
        TxtSize.Text = (info.SizeX > 0 && info.SizeY > 0 && info.SizeZ > 0)
            ? $"{info.SizeX} × {info.SizeY} × {info.SizeZ} 格（{info.SizeX * (long)info.SizeY * info.SizeZ:N0} 个体素）"
            : "未标注尺寸";
        TxtBlocks.Text = info.Total > 0 ? $"{info.Total:N0} 个非空气方块" : "暂未统计";
        TxtFile.Text = $"{Path.GetFileName(path)} · {Mb(info.FileBytes)}";
        TxtTime.Text = info.Modified.ToString("yyyy-MM-dd HH:mm");
        TxtFile.ToolTip = path;

        TxtWarn.Text = info.Error ?? "";
        TxtWarn.Visibility = string.IsNullOrEmpty(info.Error) ? Visibility.Collapsed : Visibility.Visible;

        if (info.Top.Count > 0)
        {
            var total = Math.Max(1, info.Total);
            TopList.ItemsSource = info.Top
                .Select(t => new TopRow(t.Name, t.Count.ToString("N0"), (t.Count * 100.0 / total).ToString("0.0") + "%"))
                .ToList();
            TopPanel.Visibility = Visibility.Visible;
        }
        else TopPanel.Visibility = Visibility.Collapsed;

        App.Shell.SetStatus($"投影：{TxtName.Text} · {TxtSize.Text}");
    }

    void BtnRefresh_Click(object sender, RoutedEventArgs e) => Scan();

    // 下拉框选的是哪个版本，这两个按钮就跳那个版本自己的目录
    string CurrentScope() =>
        ScopeCombo.SelectedItem is string s && s != AllScope ? s : "";

    string ScopeBase(string scope) =>
        string.IsNullOrEmpty(scope) ? Paths.GameDir : Path.Combine(Paths.VersionsDir, scope);

    void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        var scope = CurrentScope();
        OpenFolder(Path.Combine(ScopeBase(scope), "schematics"));
    }

    // Litematica 默认把自己的投影放在 config\litematica\schematics，和原版 schematics 不是同一个地方；
    // 开了版本隔离时它在 versions\<版本>\config\litematica\schematics，选了「全部版本」就优先跳已有的那个
    void BtnOpenLitematica_Click(object sender, RoutedEventArgs e)
    {
        var scope = CurrentScope();
        if (!string.IsNullOrEmpty(scope))
        {
            OpenFolder(Path.Combine(Paths.VersionsDir, scope, "config", "litematica", "schematics"));
            return;
        }

        var candidates = new List<string> { Path.Combine(Paths.GameDir, "config", "litematica", "schematics") };
        if (Directory.Exists(Paths.VersionsDir))
        {
            try
            {
                candidates.AddRange(Directory.EnumerateDirectories(Paths.VersionsDir)
                    .Select(v => Path.Combine(v, "config", "litematica", "schematics")));
            }
            catch { }
        }

        var target = candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
        OpenFolder(target);
    }

    // 鼠标停在按钮上就能看到到底会打开哪儿
    void UpdateFolderHints()
    {
        var scope = CurrentScope();
        var baseDir = ScopeBase(scope);
        var who = string.IsNullOrEmpty(scope) ? "游戏根目录" : scope;
        BtnOpenSchematics.ToolTip = $"{who}\\schematics\n{Path.Combine(baseDir, "schematics")}";
        BtnOpenLitematica.ToolTip = $"{who}\\config\\litematica\\schematics\n{Path.Combine(baseDir, "config", "litematica", "schematics")}";
    }

    void OpenFolder(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start("explorer.exe", dir);
        }
        catch (Exception ex) { Ui.Warn("打不开目录：" + ex.Message); }
    }

    static string Mb(long bytes) => bytes >= 1048576
        ? (bytes / 1048576.0).ToString("0.0") + " MB"
        : Math.Max(1, bytes / 1024) + " KB";

    // 归属：版本隔离目录记版本名，游戏根目录记「全局 .minecraft」，其它单列
    static string ScopeOf(string path)
    {
        var p = Path.GetFullPath(path);
        var versions = Path.GetFullPath(Paths.VersionsDir);
        if (p.StartsWith(versions + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            var rest = p[(versions.Length + 1)..];
            var cut = rest.IndexOf(Path.DirectorySeparatorChar);
            if (cut > 0) return rest[..cut];
        }

        var game = Path.GetFullPath(Paths.GameDir);
        if (p.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return "全局 .minecraft";

        return "其它";
    }
}

public record SchematicRow(string Name, string Sub, string Path, string Scope);

public record TopRow(string Name, string Count, string Percent);