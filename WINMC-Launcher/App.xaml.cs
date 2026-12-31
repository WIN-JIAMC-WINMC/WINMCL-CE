using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Winmc.Core;

namespace Winmc;

public partial class App : Application
{
    public static AppConfig Config { get; private set; }
    public static MainWindow Shell { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Paths.EnsureAll();
        Config = AppConfig.Load();
        Log.Info($"WINMC 启动器启动，数据目录：{Paths.DataDir}");

        // 命令行直启（也方便做自动化检查）：--launch <版本ID>
        if (e.Args.Length >= 2 && e.Args[0] == "--launch")
        {
            RunHeadlessLaunch(e.Args[1]);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("未处理异常：" + args.ExceptionObject);

        Shell = new MainWindow();
        Shell.Show();

        // 节日祝福：只有当天确实是节日、且用户没关开关时才弹
        // 截图自检模式不弹模态窗口，避免挡住截图流程
        if (Array.IndexOf(e.Args, "--shot") < 0 && Array.IndexOf(e.Args, "--shotfestival") < 0)
            ShowFestivalGreeting();

        // 预览用：--festival-demo <日期 yyyy-MM-dd>，可配合 --shot 截图
        var demoIdx = Array.IndexOf(e.Args, "--festival-demo");
        if (demoIdx >= 0 && demoIdx + 1 < e.Args.Length && DateTime.TryParse(e.Args[demoIdx + 1], out var demoDay))
        {
            var demo = Festival.For(demoDay);
            Shell.ApplyFestival(demo);
            if (demo != null && Array.IndexOf(e.Args, "--shot") < 0)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                timer.Tick += (_, _) => { timer.Stop(); Shell.ShowFestivalWindow(); };
                timer.Start();
            }
        }

        // 自检用：--festlist <年份> 打印全年节日表
        if (e.Args.Length >= 2 && e.Args[0] == "--festlist")
        {
            foreach (var (day, name) in Festival.ListYear(int.Parse(e.Args[1])))
                Log.Info($"FEST {day:yyyy-MM-dd} {name}");
        }

        // 自检用：--shotfestival <日期> <png> 单独截取祝福弹窗
        if (e.Args.Length >= 3 && e.Args[0] == "--shotfestival")
        {
            var day = DateTime.Parse(e.Args[1]);
            var png = e.Args[2];
            var info = Festival.For(day);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            t.Tick += async (_, _) =>
            {
                t.Stop();
                if (info == null) { Shutdown(3); return; }
                var win = new FestivalWindow(info) { Owner = Shell };
                win.Show();
                await Task.Delay(1200);
                try
                {
                    var content = (System.Windows.FrameworkElement)win.Content;
                    var w = (int)Math.Ceiling(content.ActualWidth);
                    var h = (int)Math.Ceiling(content.ActualHeight);
                    if (w <= 0 || h <= 0) { win.Close(); Shutdown(4); return; }
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(rtb));
                    using (var fs = File.Create(png)) encoder.Save(fs);
                    Log.Info("弹窗截图已保存：" + png);
                }
                catch (Exception ex) { Log.Error("弹窗截图失败：" + ex); }
                finally { win.Close(); Shutdown(); }
            };
            t.Start();
        }

        // 自检用：--shotaccounts <png> 单独截取账户列表窗口（用示例数据，不动真实配置）
        if (e.Args.Length >= 2 && e.Args[0] == "--shotaccounts")
        {
            var png = e.Args[1];
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
            t.Tick += async (_, _) =>
            {
                t.Stop();
                var demo = new List<SavedAccount>
                {
                    new() { Id = "a1", Type = "offline", Name = "WINQCZJ" },
                    new() { Id = "a2", Type = "offline", Name = "tygjfu" },
                    new() { Id = "a3", Type = "yggdrasil", Name = "shutiany", Server = "https://littleskin.cn/api/yggdrasil" },
                    new() { Id = "a4", Type = "yggdrasil", Name = "25H2WINDOWS11", Server = "https://littleskin.cn/api/yggdrasil" },
                    new() { Id = "a5", Type = "microsoft", Name = "Steve_MS" },
                };
                var win = new AccountWindow(demo) { Owner = Shell };
                win.Show();
                await Task.Delay(1000);
                try
                {
                    var content = (FrameworkElement)win.Content;
                    var w = (int)Math.Ceiling(content.ActualWidth);
                    var h = (int)Math.Ceiling(content.ActualHeight);
                    if (w <= 0 || h <= 0) { Shutdown(4); return; }
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(rtb));
                    using (var fs = File.Create(png)) encoder.Save(fs);
                    Log.Info("账户列表截图已保存：" + png);
                }
                catch (Exception ex) { Log.Error("账户列表截图失败：" + ex); }
                finally { win.Close(); Shutdown(); }
            };
            t.Start();
        }

        // 开发/自检用：--shot <输出png> [page] [scrollPx]
        var shotIdx = Array.IndexOf(e.Args, "--shot");
        if (shotIdx >= 0 && shotIdx + 1 < e.Args.Length)
        {
            var path = e.Args[shotIdx + 1];
            var page = shotIdx + 2 < e.Args.Length ? e.Args[shotIdx + 2] : "home";
            double scroll = 0;
            if (shotIdx + 3 < e.Args.Length && double.TryParse(e.Args[shotIdx + 3], out var sc)) scroll = sc;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _ = CaptureAndExit(path, page, scroll);
            };
            timer.Start();
        }
    }

    void ShowFestivalGreeting()
    {
        try
        {
            if (!Config.EnableFestival) return;
            var festival = Festival.Current;
            if (festival == null) return;   // 平常日子：什么都不做

            if (Config.FestivalMutedOn == DateTime.Today.ToString("yyyy-MM-dd")) return;

            Log.Info($"今日节日：{festival.Name}，展示祝福与节日壁纸");
            Shell.ShowFestivalWindow();
        }
        catch (Exception ex)
        {
            Log.Warn("节日祝福显示失败：" + ex.Message);
        }
    }

    async Task CaptureAndExit(string path, string page, double scroll = 0)
    {
        try
        {
            Shell.NavigateTo(page);
            await Task.Delay(page == "download" || page == "resources" ? 7000 : (page == "feedback" ? 9000 : 1200));

            if (scroll > 0 && Shell.Content is DependencyObject root && FindScroll(root) is { } sv)
            {
                sv.ScrollToVerticalOffset(scroll);
                await Task.Delay(400);
            }

            var content = (FrameworkElement)Shell.Content;
            var w = (int)Math.Round(content.ActualWidth);
            var h = (int)Math.Round(content.ActualHeight);
            if (w <= 0 || h <= 0) { Shutdown(2); return; }

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(content);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) encoder.Save(fs);
            Log.Info($"已保存界面截图：{path}");
        }
        catch (Exception ex)
        {
            Log.Error("截图失败：" + ex);
        }
        finally
        {
            Shutdown();
        }
    }

    /// <summary>截图用：在页面里找第一个纵向滚动区，方便截到下半部分。</summary>
    static System.Windows.Controls.ScrollViewer FindScroll(DependencyObject node)
    {
        if (node is System.Windows.Controls.ScrollViewer s) return s;
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            var hit = FindScroll(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
            if (hit != null) return hit;
        }
        return null;
    }

    async void RunHeadlessLaunch(string versionId)
    {
        try
        {
            var progress = new Progress<ProgressInfo>(x =>
                Log.Info($"[launch] {x.Stage} {x.Message}"));
            var process = await GameLauncher.LaunchAsync(versionId, progress, CancellationToken.None);
            Log.Info($"LAUNCH_OK pid={process.Id}");

            await Task.Delay(8000);
            if (process.HasExited)
                Log.Error($"LAUNCH_EXITED 游戏提前退出，退出码 {process.ExitCode}");
            else
                Log.Info("LAUNCH_ALIVE 游戏进程运行中");

            Shutdown(0);
        }
        catch (Exception ex)
        {
            Log.Error("LAUNCH_FAIL " + ex);
            Shutdown(1);
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("界面异常：" + e.Exception);
        MessageBox.Show("启动器遇到了一个问题：\n\n" + e.Exception.Message + "\n\n详细信息已写入日志。",
            "WINMC 启动器", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}