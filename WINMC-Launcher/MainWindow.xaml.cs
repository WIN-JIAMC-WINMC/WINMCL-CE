using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Winmc.Core;
using Winmc.Views;

namespace Winmc;

public partial class MainWindow : Window
{
    HomePage _home;
    VersionsPage _versions;
    DownloadPage _download;
    ResourcePage _resources;
    MultiplayerPage _multiplayer;
    FeedbackPage _feedback;
    SettingsPage _settings;
    LogWindow _logWindow;
    bool _busy;
    CancellationTokenSource _cts;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        StateChanged += (_, _) => BtnMax.Content = WindowState == WindowState.Maximized ? "❐" : "□";
        try
        {
            var v = typeof(MainWindow).Assembly.GetName().Version;
            VersionBadge.Text = v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }
        catch { }
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowPage(_home ??= new HomePage(), NavHome);
        RefreshSideBar();
        ApplyFestival(Festival.Current);
    }

    // ---------- 节日 ----------
    FestivalInfo _festival;

    /// <summary>
    /// 有节日就换壁纸并挂出横幅；festival 为 null 时把一切恢复原样。
    /// </summary>
    public void ApplyFestival(FestivalInfo festival)
    {
        _festival = festival;

        if (festival == null)
        {
            FestivalBg.Visibility = Visibility.Collapsed;
            FestivalBg.Opacity = 0;
            FestivalBanner.Visibility = Visibility.Collapsed;
            RootBorder.Background = (Brush)FindResource("BgBrush");
            return;
        }

        try
        {
            var uri = new Uri($"pack://application:,,,{Festival.WallpaperPath(festival)}", UriKind.Absolute);
            FestivalBg.Source = new System.Windows.Media.Imaging.BitmapImage(uri);
            FestivalBg.Opacity = 0.30;
            FestivalBg.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Log.Warn("节日壁纸加载失败：" + ex.Message);
            FestivalBg.Visibility = Visibility.Collapsed;
        }

        var accent = (Color)ColorConverter.ConvertFromString(festival.Accent);
        FestivalBanner.Background = new SolidColorBrush(accent);

        // 横幅用节日壁纸打底，再压一层主色，既有节日氛围又保证文字可读
        try
        {
            var uri = new Uri($"pack://application:,,,{Festival.WallpaperPath(festival)}", UriKind.Absolute);
            var bmp = new System.Windows.Media.Imaging.BitmapImage(uri);
            var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, Opacity = 0.55 };
            FestivalBannerBg.Background = brush;
        }
        catch { }
        FestivalBannerTint.Background = new SolidColorBrush(accent) { Opacity = 0.62 };

        FestivalEmoji.Text = festival.Name.Substring(0, 1);
        FestivalTitle.Text = festival.Title;
        FestivalText.Text = festival.Banner;
        FestivalBanner.Visibility = Visibility.Visible;

        SetStatus($"{festival.Title} · {festival.Banner}");
    }

    void BtnFestivalWish_Click(object sender, RoutedEventArgs e) => ShowFestivalWindow();

    void BtnFestivalClose_Click(object sender, RoutedEventArgs e) => FestivalBanner.Visibility = Visibility.Collapsed;

    public void ShowFestivalWindow()
    {
        if (_festival == null) return;
        var win = new FestivalWindow(_festival) { Owner = this };
        win.ShowDialog();
        if (win.MutedToday)
        {
            App.Config.FestivalMutedOn = DateTime.Today.ToString("yyyy-MM-dd");
            App.Config.Save();
        }
    }

    // ---------- 窗口按钮 ----------
    void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    void BtnMin_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void BtnMax_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    void BtnLog_Click(object sender, RoutedEventArgs e) => ShowLogWindow();

    /// <summary>打开（或激活）运行日志窗口，反馈窗口也会用到。</summary>
    public void ShowLogWindow()
    {
        if (_logWindow == null || !_logWindow.IsLoaded)
        {
            _logWindow = new LogWindow { Owner = this };
            _logWindow.Closed += (_, _) => _logWindow = null;
            _logWindow.Show();
        }
        else _logWindow.Activate();
    }

    FeedbackWindow _feedbackWindow;

    void BtnFeedback_Click(object sender, RoutedEventArgs e)
    {
        if (_feedbackWindow == null || !_feedbackWindow.IsLoaded)
        {
            _feedbackWindow = new FeedbackWindow { Owner = this };
            _feedbackWindow.Closed += (_, _) => _feedbackWindow = null;
            _feedbackWindow.Show();
        }
        else _feedbackWindow.Activate();
    }

    // ---------- 导航 ----------
    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        try
        {
            if (sender == NavHome) ShowPage(_home ??= new HomePage(), NavHome);
            else if (sender == NavVersions) ShowPage(_versions ??= new VersionsPage(), NavVersions);
            else if (sender == NavDownload) ShowPage(_download ??= new DownloadPage(), NavDownload);
            else if (sender == NavResources) ShowPage(_resources ??= new ResourcePage(), NavResources);
            else if (sender == NavMultiplayer) ShowPage(_multiplayer ??= new MultiplayerPage(), NavMultiplayer);
            else if (sender == NavFeedback) ShowPage(_feedback ??= new FeedbackPage(), NavFeedback);
            else if (sender == NavSettings) ShowPage(_settings ??= new SettingsPage(), NavSettings);
        }
        catch (Exception ex)
        {
            Log.Error("界面异常：" + ex);
            Ui.Warn("这个页面没能加载出来：\n" + ex.GetBaseException().Message +
                    "\n\n详细日志：%APPDATA%\\WINMCLauncher\\logs");
            NavHome.IsChecked = true;
        }
    }

    void ShowPage(object page, RadioButton nav)
    {
        PageHost.Content = page;
        (page as IPage)?.OnShow();
        RefreshSideBar();
    }

    public void NavigateTo(string page)
    {
        switch (page)
        {
            case "versions": NavVersions.IsChecked = true; break;
            case "download": NavDownload.IsChecked = true; break;
            case "resources": NavResources.IsChecked = true; break;
            case "multiplayer": NavMultiplayer.IsChecked = true; break;
            case "feedback": NavFeedback.IsChecked = true; break;
            case "settings": NavSettings.IsChecked = true; break;
            default: NavHome.IsChecked = true; break;
        }
    }

    public void RefreshSideBar()
    {
        var ver = App.Config.SelectedVersion;
        SideVersion.Text = string.IsNullOrEmpty(ver) ? "未选择版本" : $"版本：{ver}";
        SideAccount.Text = Ui.AccountDisplay;
    }

    // ---------- 账户 ----------
    AccountWindow _accountWindow;

    /// <summary>打开账户列表（首页「切换账户」和左侧账户卡都走这里）。</summary>
    public void ShowAccountWindow()
    {
        if (_accountWindow == null || !_accountWindow.IsLoaded)
        {
            _accountWindow = new AccountWindow { Owner = this };
            _accountWindow.Closed += (_, _) => _accountWindow = null;
            _accountWindow.Show();
        }
        else _accountWindow.Activate();
    }

    /// <summary>切完账户后刷新左侧信息和当前页面上的账户显示。</summary>
    public void RefreshAccount()
    {
        RefreshSideBar();
        (PageHost.Content as IPage)?.OnShow();
    }

    void SideAccount_Click(object sender, MouseButtonEventArgs e) => ShowAccountWindow();

    // ---------- 任务与状态 ----------
    public void SetStatus(string text)
    {
        StatusText.Text = text;
    }

    public async Task<bool> RunTaskAsync(string title, Func<IProgress<ProgressInfo>, CancellationToken, Task> work)
    {
        if (_busy)
        {
            Ui.Warn("还有一个任务正在进行，请稍等一下。");
            return false;
        }

        _busy = true;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        BtnCancel.Content = (title.Contains("启动") || title.Contains("进入")) ? "取消启动" : "取消";
        BtnCancel.IsEnabled = true;
        BtnCancel.Visibility = Visibility.Visible;
        StatusProgress.Visibility = Visibility.Visible;
        StatusProgress.Value = 0;
        StatusDot.Fill = (Brush)FindResource("WarnBrush");

        var progress = new Progress<ProgressInfo>(p =>
        {
            StatusText.Text = string.IsNullOrEmpty(p.Message) ? $"{title}…" : $"{title} · {p.Message}";
            if (p.Total > 0)
                StatusProgress.Value = Math.Min(100, p.Done * 100.0 / p.Total);
        });

        bool ok = false;
        try
        {
            await work(progress, _cts.Token);
            StatusText.Text = $"{title} 完成";
            StatusDot.Fill = (Brush)FindResource("AccentBrush");
            ok = true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = $"{title} 已取消";
            StatusDot.Fill = (Brush)FindResource("SubTextBrush");
        }
        catch (Exception ex)
        {
            Log.Error($"{title} 失败：{ex}");
            StatusText.Text = $"{title} 失败：{ex.Message}";
            StatusDot.Fill = (Brush)FindResource("DangerBrush");
            Ui.Warn($"{title}失败：\n\n{ex.Message}");
        }
        finally
        {
            _busy = false;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnCancel.IsEnabled = true;
            _cts?.Dispose();
            _cts = null;
            StatusProgress.Visibility = Visibility.Collapsed;
            RefreshSideBar();
        }
        return ok;
    }

    void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        var cts = _cts;
        if (cts == null || cts.IsCancellationRequested) return;

        try { cts.Cancel(); }
        catch { }

        BtnCancel.IsEnabled = false;
        StatusText.Text = "正在取消…";
        Log.Info("用户取消了当前任务。");
    }

    public bool IsBusy => _busy;
}