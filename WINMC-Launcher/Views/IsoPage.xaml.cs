using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Winmc.Core;

namespace Winmc.Views;

public partial class IsoPage : UserControl, IPage
{
    const string IsoUrl = "https://winmc.pages.dev/dl/iso";
    const string IsoShaUrl = "https://winmc.pages.dev/iso.sha256";
    const string IsoName = "WINMCL_CE.iso";

    string _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    string IsoPath => Path.Combine(_dir, IsoName);

    public IsoPage()
    {
        InitializeComponent();

        TxtSha.Text = "下载完成后自动从官网校验";

        LinkList.ItemsSource = new List<MirrorLink>
        {
            new("Windows 11", "微软官方下载页，可直接取 ISO，也能用媒体创建工具做 U 盘 · 约 5.5 GB",
                "https://www.microsoft.com/zh-cn/software-download/windows11"),
            new("Windows 10", "2025 年 10 月已结束常规支持，老机器仍可用 · 约 5.8 GB",
                "https://www.microsoft.com/zh-cn/software-download/windows10"),
            new("Windows Server 评估版", "180 天试用，功能和正式版一致，适合拿旧电脑开服 · 约 7 GB",
                "https://www.microsoft.com/zh-cn/evalcenter/download-windows-server-2025"),
            new("Ubuntu Desktop", "最省心的 Linux 桌面，驱动和中文输入法基本可用 · 约 5 GB",
                "https://cn.ubuntu.com/download/desktop"),
            new("Debian", "稳定优先，装完几乎不占资源，做 24 小时 MC 服务端很合适 · 约 4 GB",
                "https://www.debian.org/download"),
            new("Linux Mint", "界面最接近 Windows，给老电脑或老人机换系统少折腾 · 约 3 GB",
                "https://linuxmint.com/download.php"),
            new("Fedora Workstation", "内核与驱动较新，新显卡、新笔记本兼容性更好 · 约 2.5 GB",
                "https://fedoraproject.org/workstation/download/"),
            new("Arch Linux", "自己装自己配，适合想彻底搞懂 Linux 的人 · 约 1.2 GB",
                "https://archlinux.org/download/"),
            new("Ventoy", "启动盘工具，装一次之后把 ISO 拷进 U 盘就能从菜单选着启动 · 约 70 MB",
                "https://www.ventoy.net/cn/download.html"),
        };

        UpdatePathRows();
    }

    public void OnShow() => UpdatePathRows();

    void UpdatePathRows()
    {
        TxtSavePath.Text = "保存到：" + _dir;
    }

    // ---------- WINMCL CE ----------
    async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shell.IsBusy) return;

        var target = IsoPath;
        if (File.Exists(target))
        {
            if (!Ui.Confirm($"{IsoName} 已经在下载目录里了，要重新下载覆盖吗？")) return;
        }

        Bar.Visibility = Visibility.Visible;
        Bar.Value = 0;
        TxtState.Text = "正在连接…";

        bool ok = await App.Shell.RunTaskAsync($"下载 {IsoName}", async (progress, ct) =>
        {
            await Net.DownloadFileAsync(IsoUrl, target,
                new Progress<long>(p =>
                {
                    progress.Report(new ProgressInfo { Stage = "下载", Done = (int)p, Total = 100, Message = $"{p}%" });
                    Bar.Value = p;
                }), ct);
        });

        if (!ok)
        {
            TxtState.Text = "下载失败，可以点「打开在线下载页」用浏览器下，或者稍后重试。";
            return;
        }

        TxtState.Text = "校验 SHA256…";
        try
        {
            var hash = await Task.Run(() =>
            {
                using var fs = File.OpenRead(target);
                return Convert.ToHexString(SHA256.HashData(fs));
            });

            string expected = null;
            try
            {
                expected = (await Net.GetStringAsync(IsoShaUrl)).Trim().Split('\n')[0].Trim().ToUpperInvariant();
                if (expected.Length != 64) expected = null;
            }
            catch { expected = null; }

            if (expected != null) TxtSha.Text = expected;

            if (expected == null)
            {
                Bar.Value = 100;
                TxtState.Text = $"下载完成（{new FileInfo(target).Length / 1048576.0:F1} MB），官网校验值暂时取不到，未做比对。";
                Ui.Info($"{IsoName} 已保存到：\n{target}\n\n官网校验值这次没取到，文件已下载但未比对 SHA256。\n右键这个 ISO →「装载」，就能当光驱打开。");
            }
            else if (hash.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                Bar.Value = 100;
                TxtState.Text = $"下载完成，SHA256 校验通过（{new FileInfo(target).Length / 1048576.0:F1} MB）。";
                Ui.Info($"{IsoName} 已保存到：\n{target}\n\nSHA256 校验通过。\n右键这个 ISO →「装载」，就能当光驱打开。");
            }
            else
            {
                TxtState.Text = "校验值不一致，文件可能在传输中损坏，建议删掉重下。";
                Ui.Warn($"SHA256 对不上：\n\n实际 {hash}\n期望 {expected}\n\n建议删除后重新下载。");
            }
        }
        catch (Exception ex)
        {
            TxtState.Text = "下载完成，但校验时出错：" + ex.Message;
            Log.Warn("ISO 校验失败：" + ex.Message);
        }
    }

    void BtnPick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "选择 ISO 保存位置",
            FileName = IsoName,
            DefaultExt = ".iso",
            Filter = "光盘映像 (*.iso)|*.iso|所有文件 (*.*)|*.*",
            InitialDirectory = Directory.Exists(_dir) ? _dir : null
        };
        if (dlg.ShowDialog() != true) return;

        _dir = Path.GetDirectoryName(dlg.FileName) ?? _dir;
        UpdatePathRows();
        TxtState.Text = "保存位置已改，点「下载 WINMCL_CE.iso」开始。";
    }

    void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_dir);
            System.Diagnostics.Process.Start("explorer.exe", _dir);
        }
        catch (Exception ex) { Ui.Warn("打不开目录：" + ex.Message); }
    }

    void BtnWeb_Click(object sender, RoutedEventArgs e) => OpenUrl("https://winmc.pages.dev/iso.html");

    // ---------- 官方镜像 ----------
    void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url) OpenUrl(url);
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string url) return;
        try
        {
            Clipboard.SetText(url);
            App.Shell.SetStatus("链接已复制：" + url);
        }
        catch (Exception ex) { Ui.Warn("复制失败：" + ex.Message); }
    }

    static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { Ui.Warn("打不开链接：" + ex.Message); }
    }
}

public record MirrorLink(string Name, string Note, string Url);