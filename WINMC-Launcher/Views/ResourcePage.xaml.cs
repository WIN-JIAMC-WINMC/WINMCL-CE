using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Winmc.Core;

namespace Winmc.Views;

/// <summary>
/// 资源下载页：联网搜 Modrinth，选版本后直接装进目标版本的 mods / resourcepacks / shaderpacks 等目录。
/// </summary>
public partial class ResourcePage : UserControl, IPage
{
    const int PageSize = 20;

    string _type = "mod";
    string _keyword = "";
    string _mc = "";
    string _loader = "";
    string _sort = "relevance";
    int _offset;
    bool _loading;
    bool _ready;
    bool _suppress;

    readonly List<ResHit> _hits = new();
    List<ResVersion> _versions = new();
    ResHit _current;

    public ResourcePage()
    {
        InitializeComponent();
    }

    public void OnShow()
    {
        FillTargetVersions();
        if (_ready) return;
        _ready = true;
        BuildTypeChips();
        _ = InitAsync();
    }

    // ---------------- 初始化 ----------------

    void BuildTypeChips()
    {
        _suppress = true;
        TypePanel.Children.Clear();
        foreach (var (key, name) in ResourceService.Types)
        {
            var rb = new RadioButton
            {
                Content = name,
                GroupName = "ResType",
                Style = (Style)FindResource("Chip"),
                Tag = key,
                IsChecked = key == _type
            };
            rb.Checked += Type_Checked;
            TypePanel.Children.Add(rb);
        }

        SortCombo.ItemsSource = ResourceService.Sorts.Select(s => s.name).ToList();
        SortCombo.SelectedIndex = 0;
        BuildLoaders();
        _suppress = false;
    }

    void BuildLoaders()
    {
        _suppress = true;
        var list = ResourceService.LoadersFor(_type);
        LoaderCombo.ItemsSource = list.Select(x => x.name).ToList();
        LoaderCombo.SelectedIndex = 0;
        _loader = "";
        _suppress = false;
    }

    async Task InitAsync()
    {
        try
        {
            var versions = await ResourceService.GetGameVersionsAsync();
            _suppress = true;
            var items = new List<string> { "全部版本" };
            items.AddRange(versions.Take(120));
            McCombo.ItemsSource = items;
            McCombo.SelectedIndex = 0;
            ApplyTargetDefaults();
            _suppress = false;
        }
        catch (Exception ex)
        {
            Log.Warn("获取游戏版本列表失败：" + ex.Message);
            McCombo.ItemsSource = new List<string> { "全部版本" };
            McCombo.SelectedIndex = 0;
        }

        await SearchAsync(true);
    }

    void FillTargetVersions()
    {
        _suppress = true;
        var versions = VersionResolver.ListInstalled();
        var keep = TargetVersionCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(keep)) keep = App.Config.SelectedVersion;

        TargetVersionCombo.ItemsSource = versions;
        if (!string.IsNullOrEmpty(keep) && versions.Contains(keep)) TargetVersionCombo.SelectedItem = keep;
        else if (versions.Count > 0) TargetVersionCombo.SelectedIndex = 0;
        _suppress = false;

        if (versions.Count == 0)
            InstallHint.Text = "还没装任何游戏版本，先到「下载游戏」装一个再来装资源。";

        ApplyTargetDefaults();
    }

    string TargetVersion => TargetVersionCombo.SelectedItem as string ?? "";

    /// <summary>选中的游戏版本是什么 MC 版本、什么加载器，用来自动对齐筛选条件。</summary>
    void ApplyTargetDefaults()
    {
        var id = TargetVersion;
        if (string.IsNullOrEmpty(id) || McCombo == null) return;

        var mc = McOf(id);
        var loader = ResourceService.LoaderOf(id);

        _suppress = true;
        if (!string.IsNullOrEmpty(mc))
        {
            var items = McCombo.ItemsSource as List<string>;
            if (items != null && items.Contains(mc)) { McCombo.SelectedItem = mc; _mc = mc; }
        }
        if (!string.IsNullOrEmpty(loader))
        {
            var opts = ResourceService.LoadersFor(_type);
            var idx = opts.FindIndex(x => x.key == loader);
            if (idx >= 0) { LoaderCombo.SelectedIndex = idx; _loader = loader; }
        }
        _suppress = false;
    }

    static string McOf(string versionId)
    {
        var meta = VersionResolver.Load(versionId);
        var baseId = meta?.inheritsFrom;
        if (string.IsNullOrEmpty(baseId)) baseId = versionId;
        var m = Regex.Match(baseId, @"^\d+(\.\d+){1,2}");
        return m.Success ? m.Value : "";
    }

    // ---------------- 搜索 ----------------

    async Task SearchAsync(bool reset)
    {
        if (_loading) return;
        _loading = true;
        BtnSearch.IsEnabled = false;
        BtnMore.IsEnabled = false;

        if (reset)
        {
            _offset = 0;
            _hits.Clear();
            ResultList.ItemsSource = null;
            ListHint.Text = "正在搜索…";
        }
        else
        {
            ListHint.Text = "正在加载更多…";
        }

        try
        {
            var r = await ResourceService.SearchAsync(_keyword, _type, _mc, _loader, _sort, _offset, PageSize);
            foreach (var h in r.hits) _hits.Add(h);
            ResultList.ItemsSource = null;
            ResultList.ItemsSource = _hits;
            _offset = _hits.Count;

            if (reset && _hits.Count > 0) ResultList.SelectedIndex = 0;

            if (r.total_hits == 0)
            {
                ListHint.Text = "没搜到。换个关键词，或者把版本 / 加载器筛选放宽一点。";
                BtnMore.Visibility = Visibility.Collapsed;
            }
            else
            {
                ListHint.Text = $"共 {r.total_hits:N0} 个结果，已显示 {_hits.Count} 个";
                BtnMore.Visibility = _hits.Count < r.total_hits ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            ListHint.Text = "搜索失败：" + ex.Message;
            Log.Warn("资源搜索失败：" + ex.Message);
        }
        finally
        {
            _loading = false;
            BtnSearch.IsEnabled = true;
            BtnMore.IsEnabled = true;
        }
    }

    void Type_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppress || sender is not RadioButton rb) return;
        var type = rb.Tag as string;
        if (string.IsNullOrEmpty(type) || type == _type) return;
        _type = type;
        BuildLoaders();
        ApplyTargetDefaults();
        _ = SearchAsync(true);
    }

    void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || !_ready) return;

        _mc = McCombo.SelectedIndex > 0 ? McCombo.SelectedItem as string ?? "" : "";
        var loaders = ResourceService.LoadersFor(_type);
        _loader = LoaderCombo.SelectedIndex > 0 && LoaderCombo.SelectedIndex < loaders.Count
            ? loaders[LoaderCombo.SelectedIndex].key : "";
        _sort = SortCombo.SelectedIndex >= 0 && SortCombo.SelectedIndex < ResourceService.Sorts.Length
            ? ResourceService.Sorts[SortCombo.SelectedIndex].key : "relevance";

        _ = SearchAsync(true);
    }

    void TargetVersion_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        ApplyTargetDefaults();
        UpdateFileInfo();
    }

    void BtnSearch_Click(object sender, RoutedEventArgs e)
    {
        _keyword = TxtSearch.Text?.Trim() ?? "";
        _ = SearchAsync(true);
    }

    void TxtSearch_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        _keyword = TxtSearch.Text?.Trim() ?? "";
        _ = SearchAsync(true);
    }

    void BtnMore_Click(object sender, RoutedEventArgs e) => _ = SearchAsync(false);

    // ---------------- 详情 ----------------

    async void ResultList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResHit hit) return;
        _current = hit;

        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailScroll.Visibility = Visibility.Visible;
        DetailFooter.Visibility = Visibility.Visible;
        DetailTitle.Text = hit.title;
        DetailSub.Text = hit.SubText;
        DetailTags.Text = string.Join(" · ", (hit.display_categories ?? new List<string>())
            .Take(4).Select(ResourceService.CatName));
        DetailDesc.Text = "正在读取简介…";
        FileInfo.Text = "";
        InstallHint.Text = "";
        VerCombo.ItemsSource = null;
        BtnInstall.IsEnabled = false;

        try
        {
            DetailIcon.Source = string.IsNullOrWhiteSpace(hit.icon_url)
                ? null
                : new BitmapImage(new Uri(hit.icon_url));
        }
        catch { DetailIcon.Source = null; }

        _versions = new List<ResVersion>();
        try
        {
            _versions = await ResourceService.GetVersionsAsync(hit.slug, _mc, _loader);
        }
        catch (Exception ex)
        {
            InstallHint.Text = "读取版本失败：" + ex.Message;
        }

        if (_versions.Count == 0)
        {
            VerCombo.ItemsSource = null;
            InstallHint.Text = string.IsNullOrEmpty(_mc) && string.IsNullOrEmpty(_loader)
                ? "这个项目暂时没有可下载的文件。"
                : "当前版本 / 加载器筛选下没有文件，把筛选放宽再试试。";
            UpdateFileInfo();
        }
        else
        {
            VerCombo.ItemsSource = _versions.Select(v => v.LineText).ToList();
            VerCombo.SelectedIndex = 0;
        }

        var body = await ResourceService.GetBodyAsync(hit.slug);
        DetailDesc.Text = string.IsNullOrWhiteSpace(body) ? (hit.description ?? "") : body;
    }

    void VerCombo_Changed(object sender, SelectionChangedEventArgs e) => UpdateFileInfo();

    ResVersion CurrentVersion =>
        VerCombo.SelectedIndex >= 0 && VerCombo.SelectedIndex < _versions.Count ? _versions[VerCombo.SelectedIndex] : null;

    void UpdateFileInfo()
    {
        var v = CurrentVersion;
        if (v?.MainFile == null)
        {
            FileInfo.Text = "";
            BtnInstall.IsEnabled = false;
            return;
        }

        var f = v.MainFile;
        var target = TargetVersion;
        var installed = !string.IsNullOrEmpty(target) && ResourceService.IsInstalled(_type, target, f.filename);

        FileInfo.Text = $"文件：{f.filename}\n大小：{f.SizeText}" + (installed ? "　✔ 已安装到目标目录" : "");
        BtnInstall.Content = installed ? "重新下载（覆盖）" : "下载并安装";
        BtnInstall.IsEnabled = !string.IsNullOrEmpty(target) && !App.Shell.IsBusy;

        if (string.IsNullOrEmpty(target))
            InstallHint.Text = "先在右上角选一个游戏版本，或者去「下载游戏」装一个版本。";
        else if (_type == "datapack")
            InstallHint.Text = $"会下载到：{ResourceService.TargetDir(_type, target)}\n数据包要生效，需要把它移进存档的 datapacks 文件夹（versions\\{target}\\saves\\<存档名>\\datapacks）。";
        else if (_type == "modpack")
            InstallHint.Text = $"整合包会下载到：{ResourceService.TargetDir(_type, target)}\n拿到 .mrpack 后可以用启动器现有的实例继续加模组，或等一键安装。";
        else
            InstallHint.Text = "安装到：" + ResourceService.TargetDir(_type, target);
    }

    async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var v = CurrentVersion;
        var file = v?.MainFile;
        if (file == null) return;

        var target = TargetVersion;
        if (string.IsNullOrEmpty(target))
        {
            Ui.Warn("先在右上角选一个游戏版本。");
            return;
        }
        if (App.Shell.IsBusy) return;

        if (ResourceService.IsInstalled(_type, target, file.filename) &&
            !Ui.Confirm($"「{file.filename}」已经在目标目录里了，要覆盖吗？"))
            return;

        var title = $"下载 {_current.title}";

        bool ok = await App.Shell.RunTaskAsync(title, async (progress, ct) =>
        {
            var p = new Progress<long>(x => progress.Report(new ProgressInfo
            {
                Stage = "下载",
                Done = (int)Math.Clamp(x, 0, 100),
                Total = 100,
                Message = file.filename
            }));
            var path = await ResourceService.InstallAsync(_type, target, file, p, ct);
            Log.Info($"资源安装完成：{path}");
            CloudAccount.RecordDownload(_current.title);
        });

        if (!ok) return;

        UpdateFileInfo();
        var dir = ResourceService.TargetDir(_type, target);
        if (_type == "mod")
            Ui.Info($"已装到 {target} 的 mods：\n{file.filename}\n\n启动游戏即可生效；如果游戏里看不到，检查一下加载器和版本对不对。");
        else if (_type == "resourcepack" || _type == "shader")
            Ui.Info($"已装好：\n{dir}\\{file.filename}\n\n进游戏到「选项 → 资源包 / 光影」里选它。");
        else if (_type == "datapack")
            Ui.Info($"已下载到：\n{dir}\\{file.filename}\n\n把它复制到存档的 datapacks 文件夹才会生效。");
        else
            Ui.Info($"已下载到：\n{dir}\\{file.filename}");
    }

    void BtnOpenPage_Click(object sender, RoutedEventArgs e)
    {        if (_current == null) return;
        try
        {
            Process.Start(new ProcessStartInfo(ResourceService.ProjectUrl(_type, _current.slug))
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Ui.Warn("打不开浏览器：" + ex.Message);
        }
    }

    /// <summary>打开当前分类在当前版本下的安装目录（mods / shaderpacks …）。</summary>
    void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        var target = TargetVersion;
        if (string.IsNullOrEmpty(target))
        {
            Ui.Warn("先在右上角选一个游戏版本。");
            return;
        }

        try
        {
            var dir = ResourceService.TargetDir(_type, target);
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            Process.Start("explorer.exe", dir);
        }
        catch (Exception ex)
        {
            Ui.Warn("打开目录失败：" + ex.Message);
        }
    }
}
