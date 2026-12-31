using System.Windows;
using System.Windows.Controls;
using Winmc.Core;

namespace Winmc.Views;

public partial class SettingsPage : UserControl, IPage
{
    bool _loading;

    /// <summary>账户列表里点了「微软 / 外置登录」后跳过来时，要默认展开的那个登录表单。</summary>
    public static string PendingAddType = "";

    public SettingsPage()
    {
        InitializeComponent();
    }

    public void OnShow()
    {
        LoadConfig();
        _ = LoadJavaAsync();
    }

    void LoadConfig()
    {
        _loading = true;
        var cfg = App.Config;

        TxtGameDir.Text = cfg.GameDir;
        ChkIsolation.IsChecked = cfg.VersionIsolation;
        TxtWidth.Text = cfg.WindowWidth.ToString();
        TxtHeight.Text = cfg.WindowHeight.ToString();
        TxtMaxMem.Text = cfg.MaxMemoryMb.ToString();
        TxtMinMem.Text = cfg.MinMemoryMb.ToString();
        TxtJvmArgs.Text = cfg.ExtraJvmArgs;
        TxtGameArgs.Text = cfg.ExtraGameArgs;
        TxtPlayerName.Text = cfg.PlayerName;
        TxtYggServer.Text = cfg.YggdrasilServer;
        TxtYggEmail.Text = cfg.YggdrasilEmail;
        ChkMirror.IsChecked = cfg.UseMirror;
        ChkAutoJava.IsChecked = cfg.AutoDownloadJava;
        ChkFestival.IsChecked = cfg.EnableFestival;

        // 节日预览列表：今天有节日就默认选中今天这个
        FestivalCombo.ItemsSource = Festival.All;
        FestivalCombo.DisplayMemberPath = "Name";
        var today = Festival.Current;
        FestivalCombo.SelectedItem = today ?? (FestivalCombo.Items.Count > 0 ? FestivalCombo.Items[0] : null);

        ThreadCombo.SelectedIndex = cfg.DownloadThreads switch
        {
            <= 8 => 0,
            >= 32 => 2,
            _ => 1
        };

        AccountTypeCombo.SelectedIndex = !string.IsNullOrEmpty(PendingAddType)
            ? PendingAddType switch { "microsoft" => 1, "yggdrasil" => 2, _ => 0 }
            : cfg.AccountType switch
            {
                "microsoft" => 1,
                "yggdrasil" => 2,
                _ => 0
            };
        PendingAddType = "";

        RefrehAccountSummary();
        _loading = false;
        UpdateAccountPanels();
        UpdateCloudUi();
    }

    /// <summary>上方「当前账户」卡片：名字、登录方式、账户总数。</summary>
    void RefrehAccountSummary()
    {
        var list = Accounts.All();
        var acc = Accounts.Active;
        ActiveAccName.Text = string.IsNullOrWhiteSpace(acc?.Name) ? "Steve" : acc.Name;
        ActiveAccSub.Text = Accounts.Subtitle(acc);
        ActiveAccCount.Text = $"共 {list.Count} 个账户";

        var msCount = list.Count(a => a.Type == "microsoft");
        var yggCount = list.Count(a => a.Type == "yggdrasil");
        MsStatus.Text = msCount == 0 ? "尚未登录微软账户" : $"已登录 {msCount} 个微软账户";
        YggStatus.Text = yggCount == 0 ? "" : $"已登录 {yggCount} 个外置账户";
    }

    async Task LoadJavaAsync()
    {
        JavaCombo.ItemsSource = null;
        JavaCombo.IsEnabled = false;
        var list = await JavaService.ScanAsync(true);
        JavaCombo.ItemsSource = list;
        JavaCombo.IsEnabled = true;

        var cfgPath = App.Config.JavaPath;
        var match = list.FirstOrDefault(j => string.Equals(j.Path, cfgPath, StringComparison.OrdinalIgnoreCase));
        if (match != null) JavaCombo.SelectedItem = match;
        else if (list.Count > 0) JavaCombo.SelectedIndex = 0;

        if (list.Count == 0)
            SaveHint.Text = "没有检测到 Java，启动游戏时会尝试自动下载。";
    }

    void UpdateAccountPanels()
    {
        if (OfflinePanel == null) return;
        OfflinePanel.Visibility = AccountTypeCombo.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        MsPanel.Visibility = AccountTypeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        YggPanel.Visibility = AccountTypeCombo.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    void AccountType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        UpdateAccountPanels();
    }

    void BtnBrowseGameDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择 .minecraft 游戏目录",
            Multiselect = false
        };
        if (dlg.ShowDialog() == true) TxtGameDir.Text = dlg.FolderName;
    }

    async void BtnScanJava_Click(object sender, RoutedEventArgs e)
    {
        await LoadJavaAsync();
        SaveHint.Text = $"检测到 {JavaCombo.Items.Count} 个 Java 运行时。";
    }

    async void BtnBrowseJava_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 java.exe",
            Filter = "Java 可执行文件 (java.exe)|java.exe|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        var list = await JavaService.ScanAsync();
        var info = list.FirstOrDefault(j => string.Equals(j.Path, dlg.FileName, StringComparison.OrdinalIgnoreCase));
        App.Config.JavaPath = dlg.FileName;
        App.Config.Save();
        SaveHint.Text = info == null
            ? "已记录路径，但没能读取到版本号，请确认这是有效的 java.exe。"
            : $"已指定 Java {info.Major}：{dlg.FileName}";
        await LoadJavaAsync();
    }

    async void BtnMsLogin_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shell.IsBusy) return;

        MsStatus.Text = "正在申请设备码…";
        bool ok = await App.Shell.RunTaskAsync("微软登录", async (progress, ct) =>
        {
            var session = await Accounts.MicrosoftLoginAsync((uri, code) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { Clipboard.SetText(code); } catch { }
                    MsStatus.Text = $"已打开浏览器 {uri}\n请输入设备码 {code}（已复制到剪贴板）";
                    App.Shell.SetStatus($"微软登录：请输入设备码 {code}");
                }));
            }, ct);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                MsStatus.Text = $"已登录：{session.Name}";
                RefrehAccountSummary();
                App.Shell.RefreshSideBar();
            }));
        });

        if (!ok) MsStatus.Text = "登录失败，可重新尝试。";
    }

    async void BtnYggLogin_Click(object sender, RoutedEventArgs e)
    {
        var server = TxtYggServer.Text.Trim();
        var email = TxtYggEmail.Text.Trim();
        var pwd = TxtYggPassword.Password;

        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
        {
            Ui.Warn("请填写验证服务器地址、邮箱和密码。");
            return;
        }
        if (!server.StartsWith("http")) server = "https://" + server;
        if (App.Shell.IsBusy) return;

        YggStatus.Text = "正在登录…";
        bool ok = await App.Shell.RunTaskAsync("外置登录", async (progress, ct) =>
        {
            var session = await Accounts.YggdrasilLoginAsync(server, email, pwd, ct);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                YggStatus.Text = $"已登录：{session.Name}";
                TxtYggServer.Text = server;
                RefrehAccountSummary();
                App.Shell.RefreshSideBar();
            }));
        });

        if (!ok) YggStatus.Text = "登录失败，请检查服务器地址和账号密码。";
    }

    // ---------------- 账户列表 ----------------

    void BtnManageAccounts_Click(object sender, RoutedEventArgs e) => App.Shell.ShowAccountWindow();

    void ActiveCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => App.Shell.ShowAccountWindow();

    void BtnAddOfflineAccount_Click(object sender, RoutedEventArgs e)
    {
        var name = (TxtPlayerName.Text ?? "").Trim();
        if (name.Length == 0)
        {
            Ui.Warn("先填一个游戏昵称。");
            return;
        }
        var acc = Accounts.AddOffline(name);
        TxtPlayerName.Text = acc.Name;
        RefrehAccountSummary();
        App.Shell.RefreshSideBar();
        SaveHint.Text = $"已添加离线账户「{acc.Name}」并设为当前账户";
    }

    void BtnOpenData_Click(object sender, RoutedEventArgs e)    {
        try { System.Diagnostics.Process.Start("explorer.exe", Paths.DataDir); } catch { }
    }

    void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var cfg = App.Config;

        if (!string.IsNullOrWhiteSpace(TxtGameDir.Text)) cfg.GameDir = TxtGameDir.Text.Trim();
        cfg.VersionIsolation = ChkIsolation.IsChecked == true;
        cfg.WindowWidth = ParseInt(TxtWidth.Text, 1280, 640, 7680);
        cfg.WindowHeight = ParseInt(TxtHeight.Text, 720, 480, 4320);
        cfg.MaxMemoryMb = ParseInt(TxtMaxMem.Text, 4096, 512, 65536);
        cfg.MinMemoryMb = ParseInt(TxtMinMem.Text, 1024, 256, cfg.MaxMemoryMb);
        if (cfg.MinMemoryMb > cfg.MaxMemoryMb) cfg.MinMemoryMb = cfg.MaxMemoryMb;

        cfg.ExtraJvmArgs = TxtJvmArgs.Text.Trim();
        cfg.ExtraGameArgs = TxtGameArgs.Text.Trim();
        cfg.PlayerName = string.IsNullOrWhiteSpace(TxtPlayerName.Text) ? "Steve" : TxtPlayerName.Text.Trim();
        cfg.YggdrasilServer = TxtYggServer.Text.Trim();
        cfg.YggdrasilEmail = TxtYggEmail.Text.Trim();
        cfg.UseMirror = ChkMirror.IsChecked == true;
        cfg.AutoDownloadJava = ChkAutoJava.IsChecked == true;
        cfg.EnableFestival = ChkFestival.IsChecked == true;

        // 关闭开关就立刻把界面恢复原样；打开则按今天是否是节日重新装扮
        App.Shell.ApplyFestival(cfg.EnableFestival ? Festival.Current : null);
        cfg.DownloadThreads = ThreadCombo.SelectedIndex switch { 0 => 8, 2 => 32, _ => 16 };

        // 当前账户是离线账户时，昵称改动直接写回账户列表，别让两边对不上
        var active = Accounts.Active;
        if (active != null && active.Type == "offline")
        {
            active.Name = cfg.PlayerName;
            active.Uuid = Accounts.OfflineUuid(cfg.PlayerName);
            cfg.PlayerUuid = active.Uuid;
        }

        if (JavaCombo.SelectedItem is JavaInfo java) cfg.JavaPath = java.Path;

        cfg.Save();
        Paths.EnsureGameDir();
        RefrehAccountSummary();
        App.Shell.RefreshSideBar();
        SaveHint.Text = "设置已保存 " + DateTime.Now.ToString("HH:mm:ss");
        App.Shell.SetStatus("设置已保存");
    }

    // 预览：既看弹窗，也把主界面换成对应节日装扮，方便截图与确认效果
    void BtnPreviewFestival_Click(object sender, RoutedEventArgs e)
    {
        if (FestivalCombo.SelectedItem is not FestivalInfo info)
        {
            Ui.Info("先在左边选一个要预览的节日。");
            return;
        }

        App.Shell.ApplyFestival(info);
        var win = new FestivalWindow(info) { Owner = App.Shell };
        win.ShowDialog();

        // 预览完恢复成今天真实的状态
        App.Shell.ApplyFestival(App.Config.EnableFestival ? Festival.Current : null);
    }

    static int ParseInt(string text, int fallback, int min, int max)
    {
        if (!int.TryParse(text?.Trim(), out var v)) return fallback;
        return Math.Clamp(v, min, max);
    }

    // ---------------- 官网账号 / 云同步 ----------------

    static System.Windows.Media.SolidColorBrush BadgeBrush(string hex) =>
        new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));

    void UpdateCloudUi()
    {
        bool on = CloudAccount.IsLoggedIn;
        CloudSignedOut.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        CloudSignedIn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CloudStateText.Text = on ? "已连接云端" : "未登录";
        CloudStateBadge.Background = on ? BadgeBrush("#1E4D3A") : BadgeBrush("#1E3A5F");
        TxtDefaultServer.Text = App.Config.DefaultServer;
        if (on)
        {
            CloudWhoText.Text = $"已登录：{App.Config.CloudUser}";
            CloudSyncInfo.Text = CloudAccount.LastSyncText() + " · 下载记录会自动同步到官网账号中心";
            _ = RefreshGameBindingAsync();
        }
        else
        {
            GameBindText.Text = "还没有绑定游戏角色。登录后可把启动器当前的游戏账户绑到官网账号上。";
            BtnUnbindGame.Visibility = Visibility.Collapsed;
            BtnBindGame.Content = "绑定当前游戏角色";
        }
    }

    // ---------------- 游戏角色绑定 ----------------

    async Task RefreshGameBindingAsync()
    {
        if (!CloudAccount.IsLoggedIn) return;
        try
        {
            var b = await CloudAccount.GetGameBindingAsync();
            ApplyBindingUi(b);
        }
        catch (Exception ex)
        {
            GameBindText.Text = "读取绑定状态失败：" + ex.Message;
        }
    }

    void ApplyBindingUi(CloudAccount.GameBinding b)
    {
        if (b == null)
        {
            var (kind, name, _, _) = CloudAccount.CurrentGameAccount();
            GameBindText.Text = $"当前游戏角色：{name}（{KindText(kind)}）· 还没绑定到官网账号";
            BtnBindGame.Content = "绑定当前游戏角色";
            BtnUnbindGame.Visibility = Visibility.Collapsed;
            return;
        }

        var verify = b.Verified ? "已核验" : "未核验";
        GameBindText.Text = $"已绑定：{b.PlayerName}（{b.KindText} · {verify}）";
        BtnBindGame.Content = "换成当前角色";
        BtnUnbindGame.Visibility = Visibility.Visible;
    }

    static string KindText(string kind) => kind switch
    {
        "microsoft" => "微软正版",
        "yggdrasil" => "外置登录",
        _ => "离线账户",
    };

    async void BtnBindGame_Click(object sender, RoutedEventArgs e)
    {
        if (!CloudAccount.IsLoggedIn) return;
        var (kind, name, _, _) = CloudAccount.CurrentGameAccount();
        BtnBindGame.IsEnabled = false;
        CloudActionMsg.Text = $"正在绑定 {name}…";
        try
        {
            var b = await CloudAccount.BindCurrentGameAsync();
            ApplyBindingUi(b);
            CloudActionMsg.Text = b == null
                ? "绑定完成"
                : $"已绑定 {b.PlayerName}（{b.KindText}）" + (b.Verified ? "，已核验角色存在" : "，服务器未提供核验，已按提交内容保存");
        }
        catch (Exception ex)
        {
            CloudActionMsg.Text = "绑定失败：" + ex.Message;
        }
        finally
        {
            BtnBindGame.IsEnabled = true;
        }
    }

    async void BtnUnbindGame_Click(object sender, RoutedEventArgs e)
    {
        if (!CloudAccount.IsLoggedIn) return;
        if (!Ui.Confirm("解除绑定后，官网账号中心就不再显示这个游戏角色。确定吗？")) return;
        try
        {
            await CloudAccount.UnbindGameAsync();
            ApplyBindingUi(null);
            CloudActionMsg.Text = "已解除游戏角色绑定";
        }
        catch (Exception ex)
        {
            CloudActionMsg.Text = "解除失败：" + ex.Message;
        }
    }

    async void BtnCloudLogin_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtCloudUser.Text.Trim();
        var pw = TxtCloudPassword.Password;
        if (name.Length == 0 || pw.Length == 0)
        {
            CloudLoginMsg.Text = "请输入用户名和密码";
            return;
        }

        BtnCloudLogin.IsEnabled = false;
        CloudLoginMsg.Text = "正在登录…";
        try
        {
            var user = await CloudAccount.LoginAsync(name, pw);
            TxtCloudPassword.Password = "";
            CloudLoginMsg.Text = "";
            UpdateCloudUi();
            CloudActionMsg.Text = $"欢迎，{user.Username}！";

            var r = MessageBox.Show(App.Shell,
                "登录成功！现在怎么处理设置？\n\n" +
                "「是」＝ 拉取云端设置，覆盖这台电脑的配置\n" +
                "「否」＝ 把这台电脑的配置上传到云端\n" +
                "「取消」＝ 先不同步，以后用下面的按钮手动同步",
                "WINMC 账号", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            if (r == MessageBoxResult.Yes) await PullCloudAsync();
            else if (r == MessageBoxResult.No) await UploadCloudAsync();
        }
        catch (Exception ex)
        {
            CloudLoginMsg.Text = ex.Message;
            UpdateCloudUi();
        }
        finally
        {
            BtnCloudLogin.IsEnabled = true;
        }
    }

    void BtnCloudRegister_Click(object sender, RoutedEventArgs e) => OpenUrl(CloudAccount.RegisterUrl);
    void BtnCloudCenter_Click(object sender, RoutedEventArgs e) => OpenUrl(CloudAccount.RegisterUrl);

    void BtnFeedback_Click(object sender, RoutedEventArgs e)
    {
        var w = new FeedbackWindow { Owner = Window.GetWindow(this) };
        w.Show();
    }

    void BtnFeedbackWeb_Click(object sender, RoutedEventArgs e) => OpenUrl(CloudAccount.ApiBase + "/feedback.html");

    static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Ui.Info("打开浏览器失败：" + ex.Message); }
    }

    async Task UploadCloudAsync()
    {
        CloudActionMsg.Text = "正在上传…";
        try
        {
            var at = await CloudAccount.UploadSettingsAsync();
            CloudActionMsg.Text = "已上传本机设置（" + at.ToLocalTime().ToString("HH:mm:ss") + "）";
            CloudSyncInfo.Text = CloudAccount.LastSyncText();
        }
        catch (Exception ex)
        {
            CloudActionMsg.Text = "上传失败：" + ex.Message;
        }
    }

    async Task PullCloudAsync()
    {
        CloudActionMsg.Text = "正在拉取…";
        try
        {
            var (at, applied) = await CloudAccount.PullSettingsAsync();
            if (applied == 0)
            {
                CloudActionMsg.Text = "云端还没有保存过设置，可以先点「上传本地设置」。";
            }
            else
            {
                CloudActionMsg.Text = $"已应用云端 {applied} 项设置（{at.ToLocalTime():HH:mm:ss}）";
                LoadConfig();   // 刷新设置页显示
                App.Shell.ApplyFestival(App.Config.EnableFestival ? Festival.Current : null);
                App.Shell.SetStatus("云端设置已应用");
            }
            CloudSyncInfo.Text = CloudAccount.LastSyncText();
        }
        catch (Exception ex)
        {
            CloudActionMsg.Text = "拉取失败：" + ex.Message;
        }
    }

    async void BtnCloudUpload_Click(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(App.Shell, "用这台电脑的配置覆盖云端已保存的设置？",
            "上传设置", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes) await UploadCloudAsync();
    }

    async void BtnCloudPull_Click(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(App.Shell, "用云端设置覆盖这台电脑当前的配置？\n（Java 路径和游戏目录不会被改动）",
            "拉取设置", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes) await PullCloudAsync();
    }

    async void BtnCloudLogout_Click(object sender, RoutedEventArgs e)
    {
        await CloudAccount.LogoutAsync();
        CloudActionMsg.Text = "";
        UpdateCloudUi();
        CloudLoginMsg.Text = "已退出登录";
    }

    void TxtDefaultServer_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Config.DefaultServer = TxtDefaultServer.Text.Trim();
        App.Config.Save();
    }
}