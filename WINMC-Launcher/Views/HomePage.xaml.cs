using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Winmc.Core;

namespace Winmc.Views;

public partial class HomePage : UserControl, IPage
{
    bool _loading;
    bool _launching;

    public HomePage()
    {
        InitializeComponent();
    }

    public void OnShow()
    {
        Reload();
    }

    void Reload()
    {
        // 服务器地址统一从 ServerInfo 取，各衍生品牌不必改 XAML
        ServerBadge.Text = ServerInfo.Address;

        _loading = true;
        var versions = VersionResolver.ListInstalled();
        VersionCombo.ItemsSource = versions;

        var sel = App.Config.SelectedVersion;
        if (!string.IsNullOrEmpty(sel) && versions.Contains(sel)) VersionCombo.SelectedItem = sel;
        else if (versions.Count > 0) VersionCombo.SelectedIndex = 0;
        else VersionCombo.SelectedIndex = -1;
        _loading = false;

        if (VersionCombo.SelectedItem is string chosen && App.Config.SelectedVersion != chosen)
        {
            App.Config.SelectedVersion = chosen;
            App.Config.Save();
        }

        UpdateUi();
        App.Shell.RefreshSideBar();
    }

    void UpdateUi()
    {
        var ver = VersionCombo.SelectedItem as string;
        BtnPlay.IsEnabled = ver != null && !_launching;

        if (string.IsNullOrEmpty(ver))
        {
            HeroVersion.Text = "还没有安装版本";
            HeroSub.Text = "去「下载游戏」装一个版本吧";
            VersionHint.Text = "没有检测到已安装的版本，点击「下载新版本」开始。";
        }
        else
        {
            HeroVersion.Text = ver;
            try
            {
                var rv = VersionResolver.Resolve(ver);
                HeroSub.Text = $"{LoaderName(ver)} · Java {rv.JavaMajor}+ · 分配内存 {App.Config.MaxMemoryMb} MB";
            }
            catch { HeroSub.Text = LoaderName(ver); }
            VersionHint.Text = $"游戏目录：{App.Config.VersionGameDir(ver)}";
        }

        AccountText.Text = Ui.AccountDisplay;

        if (EasyTierService.IsRunning)
        {
            NetState.Text = "已连接";
            NetIp.Text = $"虚拟 IP {EasyTierService.VirtualIp}";
            NetDot.Fill = new SolidColorBrush(Color.FromRgb(0x2F, 0xA0, 0x5C));
        }
        else
        {
            NetState.Text = "未连接";
            NetIp.Text = "EasyTier 虚拟局域网";
            NetDot.Fill = new SolidColorBrush(Color.FromRgb(0xC3, 0xCF, 0xC8));
        }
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

    void VersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (VersionCombo.SelectedItem is string ver)
        {
            App.Config.SelectedVersion = ver;
            App.Config.Save();
            App.Shell.RefreshSideBar();
        }
        UpdateUi();
    }

    async void BtnPlay_Click(object sender, RoutedEventArgs e)
    {
        var ver = VersionCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(ver))
        {
            if (Ui.Confirm("还没有安装任何版本，去下载页面看看？")) App.Shell.NavigateTo("download");
            return;
        }
        if (_launching) return;

        _launching = true;
        BtnPlay.IsEnabled = false;
        var original = BtnPlay.Content;
        BtnPlay.Content = "启动中…";

        try
        {
            await App.Shell.RunTaskAsync("启动游戏", async (progress, ct) =>
            {
                var process = await GameLauncher.LaunchAsync(ver, progress, ct);

                process.EnableRaisingEvents = true;
                process.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    App.Shell.WindowState = WindowState.Normal;
                    App.Shell.Activate();
                    App.Shell.SetStatus($"游戏已退出（退出码 {process.ExitCode}）");
                    _launching = false;
                    BtnPlay.Content = original;
                    BtnPlay.IsEnabled = true;
                }));

                try { await Task.Delay(1200, ct); }
                catch (OperationCanceledException)
                {
                    // 取消了就别把还在启动的游戏窗口留在后台
                    try { if (!process.HasExited) process.Kill(true); } catch { }
                    throw;
                }
                App.Shell.WindowState = WindowState.Minimized;
                App.Shell.SetStatus($"已启动 {ver}，游戏窗口正在打开…");
            });
        }
        catch
        {
            _launching = false;
            BtnPlay.Content = original;
            BtnPlay.IsEnabled = true;
        }
    }

    void BtnManage_Click(object sender, RoutedEventArgs e) => App.Shell.NavigateTo("versions");

    void BtnDownload_Click(object sender, RoutedEventArgs e) => App.Shell.NavigateTo("download");

    void BtnMultiplayer_Click(object sender, RoutedEventArgs e) => App.Shell.NavigateTo("multiplayer");

    void BtnResources_Click(object sender, RoutedEventArgs e) => App.Shell.NavigateTo("resources");

    // 首页的「一键进服」：先看有没有装版本，再去联机大厅拿房间码进服
    void BtnJoin_Click(object sender, RoutedEventArgs e)
    {
        if (VersionCombo.SelectedItem is not string ver || string.IsNullOrEmpty(ver))
        {
            if (Ui.Confirm("还没有安装任何版本，先去下载一个？")) App.Shell.NavigateTo("download");
            return;
        }
        App.Config.SelectedVersion = ver;
        App.Config.Save();
        App.Shell.NavigateTo("multiplayer");
    }

    void BtnAccount_Click(object sender, RoutedEventArgs e) => App.Shell.ShowAccountWindow();

    void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Paths.EnsureGameDir();
            System.Diagnostics.Process.Start("explorer.exe", Paths.GameDir);
        }
        catch (Exception ex) { Ui.Warn("打开目录失败：" + ex.Message); }
    }

    void BtnRefresh_Click(object sender, RoutedEventArgs e) => Reload();
}