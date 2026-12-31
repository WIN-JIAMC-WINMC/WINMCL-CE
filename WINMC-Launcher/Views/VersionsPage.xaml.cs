using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Winmc.Core;

namespace Winmc.Views;

public class InstalledVersionItem
{
    public string Id { get; set; }
    public string Sub { get; set; }
}

public partial class VersionsPage : UserControl, IPage
{
    readonly ObservableCollection<ModItem> _mods = new();
    bool _loading;

    public VersionsPage()
    {
        InitializeComponent();
        ModList.ItemsSource = _mods;
    }

    public void OnShow() => ReloadVersions();

    void ReloadVersions()
    {
        _loading = true;
        var items = new List<InstalledVersionItem>();
        foreach (var id in VersionResolver.ListInstalled())
        {
            var sub = "原版";
            try
            {
                var rv = VersionResolver.Resolve(id);
                sub = $"{LoaderName(id)} · Java {rv.JavaMajor}+";
            }
            catch { }
            items.Add(new InstalledVersionItem { Id = id, Sub = sub });
        }

        VersionList.ItemsSource = items;
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var selectedId = App.Config.SelectedVersion;
        var selected = items.FirstOrDefault(i => i.Id == selectedId) ?? items.FirstOrDefault();
        VersionList.SelectedItem = selected;
        _loading = false;

        if (selected != null) LoadDetail(selected.Id);
        else ClearDetail();
    }

    void ClearDetail()
    {
        DetailTitle.Text = "未选择版本";
        DetailSub.Text = "先去「下载游戏」安装一个版本";
        DetailLoader.Text = "—";
        DetailJava.Text = "—";
        DetailDir.Text = "—";
        _mods.Clear();
        ModCount.Text = "0";
        ModEmpty.Visibility = Visibility.Visible;
    }

    void LoadDetail(string id)
    {
        DetailTitle.Text = id;
        DetailLoader.Text = LoaderName(id);
        DetailDir.Text = App.Config.VersionGameDir(id);

        try
        {
            var rv = VersionResolver.Resolve(id);
            DetailJava.Text = $"Java {rv.JavaMajor} 及以上";
            DetailSub.Text = $"主类 {rv.MainClass}";
        }
        catch
        {
            DetailJava.Text = "未知";
            DetailSub.Text = "版本文件不完整，建议点「补全/修复文件」";
        }

        LoadMods(id);
    }

    void LoadMods(string versionId)
    {
        var dir = App.Config.VersionModsDir(versionId);
        _mods.Clear();
        if (Directory.Exists(dir))
        {
            foreach (var m in ModService.Scan(dir)) _mods.Add(m);
        }
        ModCount.Text = _mods.Count.ToString();
        ModEmpty.Visibility = _mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static string LoaderName(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("neoforge")) return "NeoForge";
        if (lower.Contains("fabric")) return "Fabric";
        if (lower.Contains("quilt")) return "Quilt";
        if (lower.Contains("forge")) return "Forge";
        if (lower.Contains("optifine")) return "OptiFine";
        return "原版";
    }

    void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (VersionList.SelectedItem is InstalledVersionItem item)
        {
            App.Config.SelectedVersion = item.Id;
            App.Config.Save();
            App.Shell.RefreshSideBar();
            LoadDetail(item.Id);
        }
    }

    async void BtnLaunch_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item) { Ui.Warn("请先选择一个版本。"); return; }
        if (App.Shell.IsBusy) return;

        await App.Shell.RunTaskAsync("启动游戏", async (progress, ct) =>
        {
            var process = await GameLauncher.LaunchAsync(item.Id, progress, ct);
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                App.Shell.WindowState = WindowState.Normal;
                App.Shell.Activate();
                App.Shell.SetStatus($"游戏已退出（退出码 {process.ExitCode}）");
            }));
            await Task.Delay(1200, ct);
            App.Shell.WindowState = WindowState.Minimized;
        });
    }

    void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item) return;
        OpenFolder(App.Config.VersionGameDir(item.Id));
    }

    void BtnModsDir_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item) return;
        var dir = App.Config.VersionModsDir(item.Id);
        Directory.CreateDirectory(dir);
        OpenFolder(dir);
    }

    void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start("explorer.exe", path);
        }
        catch (Exception ex) { Ui.Warn("打开目录失败：" + ex.Message); }
    }

    async void BtnRepair_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item) return;
        await App.Shell.RunTaskAsync($"补全 {item.Id}", async (progress, ct) =>
        {
            await VersionService.InstallAsync(item.Id, progress, ct);
        });
        ReloadVersions();
    }

    void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item) return;
        if (!Ui.Confirm($"确定删除版本「{item.Id}」吗？\n\n版本目录里的模组、存档（如果开启了版本隔离）也会一起删除，且无法恢复。")) return;

        try
        {
            VersionService.DeleteVersion(item.Id);
            if (App.Config.SelectedVersion == item.Id)
            {
                App.Config.SelectedVersion = "";
                App.Config.Save();
            }
            App.Shell.SetStatus($"已删除版本 {item.Id}");
            ReloadVersions();
        }
        catch (Exception ex)
        {
            Ui.Warn("删除失败（游戏可能正在运行）：" + ex.Message);
        }
    }

    void BtnRefresh_Click(object sender, RoutedEventArgs e) => ReloadVersions();

    void BtnDownload_Click(object sender, RoutedEventArgs e) => App.Shell.NavigateTo("download");

    void BtnReloadMods_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is InstalledVersionItem item) LoadMods(item.Id);
    }

    void BtnAddMod_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not InstalledVersionItem item)
        {
            Ui.Warn("请先选择一个版本。");
            return;
        }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "模组文件 (*.jar)|*.jar",
            Multiselect = true,
            Title = "选择要添加的模组"
        };
        if (dlg.ShowDialog() != true) return;

        var dir = App.Config.VersionModsDir(item.Id);
        var added = ModService.Import(dlg.FileNames, dir);
        App.Shell.SetStatus($"已添加 {added.Count} 个模组到 {item.Id}");
        LoadMods(item.Id);
    }

    void ModToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ModItem mod) return;
        if (VersionList.SelectedItem is not InstalledVersionItem item) return;

        try
        {
            ModService.Toggle(mod);
            LoadMods(item.Id);
        }
        catch (Exception ex) { Ui.Warn("切换失败：" + ex.Message); }
    }

    void ModDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ModItem mod) return;
        if (!Ui.Confirm($"确定删除模组「{mod.Name}」？")) return;

        if (VersionList.SelectedItem is not InstalledVersionItem item) return;
        try
        {
            ModService.Delete(mod);
            LoadMods(item.Id);
        }
        catch (Exception ex) { Ui.Warn("删除失败：" + ex.Message); }
    }
}