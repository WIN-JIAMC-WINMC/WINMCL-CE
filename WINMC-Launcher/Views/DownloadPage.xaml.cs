using System.Windows;
using System.Windows.Controls;
using Winmc.Core;

namespace Winmc.Views;

public partial class DownloadPage : UserControl, IPage
{
    List<McVersionEntry> _all = new();
    bool _loaded;
    bool _loadingLoader;

    public DownloadPage()
    {
        InitializeComponent();
    }

    public void OnShow()
    {
        MirrorCheck.IsChecked = App.Config.UseMirror;
        if (!_loaded) _ = ReloadAsync();
        else if (LoaderMcCombo.Items.Count == 0) FillLoaderMc();
    }

    async Task ReloadAsync()
    {
        try
        {
            ListHint.Text = "正在获取版本列表…";
            BtnInstallVanilla.IsEnabled = false;
            await VersionService.RefreshManifestAsync();
            _all = VersionService.Manifest;
            _loaded = true;
            ApplyFilter();
            FillLoaderMc();
        }
        catch (Exception ex)
        {
            ListHint.Text = "获取版本列表失败：" + ex.Message;
            Log.Error("获取版本列表失败：" + ex);
        }
        finally
        {
            BtnInstallVanilla.IsEnabled = true;
        }
    }

    void ApplyFilter()
    {
        if (_all.Count == 0) return;

        var filter = (FilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "正式版";
        var keyword = TxtSearch.Text?.Trim() ?? "";

        IEnumerable<McVersionEntry> src = _all;
        if (filter == "正式版") src = src.Where(v => v.type == "release");
        else if (filter == "快照") src = src.Where(v => v.type == "snapshot");
        if (keyword.Length > 0) src = src.Where(v => v.id.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        var list = src.ToList();
        VanillaList.ItemsSource = list;
        if (list.Count > 0) VanillaList.SelectedIndex = 0;
        ListHint.Text = $"共 {list.Count} 个版本，选中后点右侧按钮安装";
    }

    void FillLoaderMc()
    {
        if (_all.Count == 0) return;
        var releases = _all.Where(v => v.type == "release").Select(v => v.id).Distinct().Take(40).ToList();
        var current = LoaderMcCombo.SelectedItem as string;

        _loadingLoader = true;
        LoaderMcCombo.ItemsSource = releases;
        if (current != null && releases.Contains(current)) LoaderMcCombo.SelectedItem = current;
        else if (releases.Count > 0) LoaderMcCombo.SelectedIndex = 0;
        _loadingLoader = false;

        _ = LoadLoaderVersionsAsync();
    }

    async Task LoadLoaderVersionsAsync()
    {
        var mc = LoaderMcCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(mc)) return;
        if (_loadingLoader) return;

        _loadingLoader = true;
        var type = LoaderTypeName;
        LoaderVerCombo.IsEnabled = false;
        LoaderVerCombo.ItemsSource = null;
        LoaderHint.Text = $"正在获取 {type} 版本列表…";

        try
        {
            List<LoaderOption> list = type switch
            {
                "Fabric" => await LoaderInstallers.GetFabricVersionsAsync(mc),
                "Quilt" => await LoaderInstallers.GetQuiltVersionsAsync(mc),
                "Forge" => await LoaderInstallers.GetForgeVersionsAsync(mc),
                "NeoForge" => await LoaderInstallers.GetNeoForgeVersionsAsync(mc),
                _ => new List<LoaderOption>()
            };

            var versions = list.Select(x => x.LoaderVersion).Where(x => !string.IsNullOrEmpty(x)).ToList();
            LoaderVerCombo.ItemsSource = versions;
            if (versions.Count > 0) LoaderVerCombo.SelectedIndex = 0;

            LoaderHint.Text = versions.Count > 0
                ? $"{type} 在 {mc} 上有 {versions.Count} 个可用版本，默认最新。"
                : $"{mc} 没有找到 {type} 版本，换一个游戏版本试试。";
        }
        catch (Exception ex)
        {
            LoaderHint.Text = "获取加载器版本失败：" + ex.Message;
            Log.Warn($"获取 {type} 版本失败：{ex.Message}");
        }
        finally
        {
            _loadingLoader = false;
            LoaderVerCombo.IsEnabled = true;
        }
    }

    string LoaderTypeName => (LoaderTypeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fabric";

    // ---------- 事件 ----------
    void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    void MirrorCheck_Click(object sender, RoutedEventArgs e)
    {
        if (App.Config == null) return;
        App.Config.UseMirror = MirrorCheck.IsChecked == true;
        App.Config.Save();
        App.Shell.SetStatus(App.Config.UseMirror ? "已启用 BMCLAPI 镜像" : "已切换为官方下载源");
    }

    void BtnRefresh_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    async void BtnInstallVanilla_Click(object sender, RoutedEventArgs e)
    {
        if (VanillaList.SelectedItem is not McVersionEntry v)
        {
            Ui.Warn("请先在列表里选择一个版本。");
            return;
        }
        if (App.Shell.IsBusy) return;

        bool ok = await App.Shell.RunTaskAsync($"安装 {v.id}", async (progress, ct) =>
        {
            await VersionService.InstallAsync(v.id, progress, ct);
        });

        if (ok)
        {
            App.Config.SelectedVersion = v.id;
            App.Config.Save();
            App.Shell.RefreshSideBar();
            Ui.Info($"{v.id} 已安装完成，回到主页即可启动。");
        }
    }

    async void LoaderType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await LoadLoaderVersionsAsync();
    }

    async void LoaderMc_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _loadingLoader) return;
        await LoadLoaderVersionsAsync();
    }

    async void BtnInstallLoader_Click(object sender, RoutedEventArgs e)
    {
        var mc = LoaderMcCombo.SelectedItem as string;
        var loaderVer = LoaderVerCombo.SelectedItem as string;
        var type = LoaderTypeName;

        if (string.IsNullOrEmpty(mc) || string.IsNullOrEmpty(loaderVer))
        {
            Ui.Warn("请先选择游戏版本和加载器版本。");
            return;
        }
        if (App.Shell.IsBusy) return;

        string installedId = null;

        bool ok = await App.Shell.RunTaskAsync($"安装 {type} {loaderVer}", async (progress, ct) =>
        {
            // 先补齐原版
            await VersionService.InstallAsync(mc, progress, ct);

            installedId = type switch
            {
                "Fabric" => await LoaderInstallers.InstallFabricAsync(mc, loaderVer, progress, ct),
                "Quilt" => await LoaderInstallers.InstallQuiltAsync(mc, loaderVer, progress, ct),
                "Forge" => await LoaderInstallers.InstallForgeAsync(mc, loaderVer, progress, ct),
                "NeoForge" => await LoaderInstallers.InstallNeoForgeAsync(mc, loaderVer, progress, ct),
                _ => null
            };
        });

        if (ok && installedId != null)
        {
            App.Config.SelectedVersion = installedId;
            App.Config.Save();
            App.Shell.RefreshSideBar();
            Ui.Info($"{installedId} 安装完成，回到主页即可启动。");
        }
    }
}