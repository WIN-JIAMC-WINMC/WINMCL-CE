using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Winmc.Core;

namespace Winmc.Views;

public partial class MultiplayerPage : UserControl, IPage
{
    readonly DispatcherTimer _timer;
    bool _connected;
    string _hostAddress = "";

    public MultiplayerPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) => await RefreshPeersAsync();
    }

    public void OnShow()
    {
        TxtServer.Text = App.Config.EasyTierServer;
        TxtRoom.Text = string.IsNullOrWhiteSpace(App.Config.LastRoomName) ? EasyTierService.GenerateRoomName() : App.Config.LastRoomName;
        TxtPassword.Text = string.IsNullOrWhiteSpace(App.Config.LastRoomPassword) ? EasyTierService.GeneratePassword() : App.Config.LastRoomPassword;

        _connected = EasyTierService.IsRunning;
        UpdateState();
        if (_connected)
        {
            _timer.Start();
            _ = RefreshPeersAsync();
        }
    }

    void UpdateState()
    {
        if (_connected)
        {
            StateText.Text = "已连接";
            StateText.Foreground = (Brush)FindResource("AccentDarkBrush");
            StateDot.Fill = (Brush)FindResource("AccentBrush");
            BtnDisconnect.IsEnabled = true;
            MyIpText.Text = $"本机虚拟 IP：{EasyTierService.VirtualIp}";
        }
        else
        {
            StateText.Text = "未连接";
            StateText.Foreground = (Brush)FindResource("SubTextBrush");
            StateDot.Fill = new SolidColorBrush(Color.FromRgb(0xC3, 0xCF, 0xC8));
            BtnDisconnect.IsEnabled = false;
            MyIpText.Text = "";
            PeerBox.Text = "连接后这里会显示同一网络中的玩家。";
        }
    }

    async void BtnCreate_Click(object sender, RoutedEventArgs e)
    {
        var room = TxtRoom.Text.Trim();
        var pwd = TxtPassword.Text.Trim();
        if (room.Length < 3 || pwd.Length < 3)
        {
            Ui.Warn("房间名和密码至少 3 个字符，太短容易和别人撞车。");
            return;
        }
        if (App.Shell.IsBusy) return;

        var server = string.IsNullOrWhiteSpace(TxtServer.Text) ? "tcp://public.easytier.cn:11010" : TxtServer.Text.Trim();
        var ip = EasyTierService.IsRunning && !string.IsNullOrEmpty(EasyTierService.VirtualIp)
            ? EasyTierService.VirtualIp
            : EasyTierService.GenerateIp();

        bool ok = await App.Shell.RunTaskAsync("连接 EasyTier", async (progress, ct) =>
        {
            await EasyTierService.StartAsync(room, pwd, ip, server, progress, ct);
        });

        if (ok)
        {
            _connected = true;
            App.Config.EasyTierServer = server;
            App.Config.LastRoomName = room;
            App.Config.LastRoomPassword = pwd;
            App.Config.Save();
            UpdateState();
            _timer.Start();
            await RefreshPeersAsync();
        }
    }

    void BtnRandom_Click(object sender, RoutedEventArgs e)
    {
        TxtRoom.Text = EasyTierService.GenerateRoomName();
        TxtPassword.Text = EasyTierService.GeneratePassword();
    }

    void BtnMakeCode_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected)
        {
            Ui.Warn("请先创建房间并连接，再生成房间码。");
            return;
        }
        if (!int.TryParse(TxtPort.Text.Trim(), out var port) || port <= 0 || port > 65535)
        {
            Ui.Warn("请填写游戏里显示的端口号（5 位数字，例如 51234）。");
            return;
        }

        var info = new EasyTierService.RoomInfo
        {
            Room = App.Config.LastRoomName,
            Password = App.Config.LastRoomPassword,
            HostIp = EasyTierService.VirtualIp,
            Port = port
        };
        RoomCodeText.Text = EasyTierService.EncodeRoom(info);
        try { Clipboard.SetText(RoomCodeText.Text); } catch { }
        App.Shell.SetStatus("房间码已生成并复制到剪贴板");
    }

    void BtnCopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (RoomCodeText.Text.StartsWith("WINMC1."))
        {
            try { Clipboard.SetText(RoomCodeText.Text); } catch { }
            App.Shell.SetStatus("房间码已复制");
        }
        else Ui.Warn("还没有生成房间码。");
    }

    async void BtnJoin_Click(object sender, RoutedEventArgs e)
    {
        var info = EasyTierService.TryDecodeRoom(TxtJoinCode.Text);
        if (info == null)
        {
            Ui.Warn("房间码格式不正确，请确认完整复制了房主发来的内容。");
            return;
        }
        if (App.Shell.IsBusy) return;

        var server = string.IsNullOrWhiteSpace(TxtServer.Text) ? "tcp://public.easytier.cn:11010" : TxtServer.Text.Trim();
        var ip = EasyTierService.GenerateIp();

        bool ok = await App.Shell.RunTaskAsync("加入房间", async (progress, ct) =>
        {
            await EasyTierService.StartAsync(info.Room, info.Password, ip, server, progress, ct);
        });

        if (!ok) return;

        _connected = true;
        App.Config.EasyTierServer = server;
        App.Config.LastRoomName = info.Room;
        App.Config.LastRoomPassword = info.Password;
        App.Config.Save();

        _hostAddress = $"{info.HostIp}:{info.Port}";
        HostAddress.Text = _hostAddress;
        JoinResult.Visibility = Visibility.Visible;

        UpdateState();
        _timer.Start();
        await RefreshPeersAsync();
        App.Shell.SetStatus($"已加入房间，房主地址 {_hostAddress}");
    }

    void BtnCopyAddress_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_hostAddress)) return;
        try { Clipboard.SetText(_hostAddress); } catch { }
        App.Shell.SetStatus("服务器地址已复制");
    }

    void BtnDisconnect_Click(object sender, RoutedEventArgs e)
    {
        EasyTierService.Stop();
        _connected = false;
        _timer.Stop();
        _hostAddress = "";
        JoinResult.Visibility = Visibility.Collapsed;
        UpdateState();
        App.Shell.SetStatus("已断开 EasyTier 连接");
    }

    async void BtnRefreshPeers_Click(object sender, RoutedEventArgs e) => await RefreshPeersAsync();

    async Task RefreshPeersAsync()
    {
        if (!_connected) return;
        var text = await EasyTierService.QueryPeersAsync();
        if (string.IsNullOrWhiteSpace(text))
        {
            PeerBox.Text = $"本机 IP：{EasyTierService.VirtualIp}\n\n暂时无法从 EasyTier 获取节点信息，可稍后再刷新。";
            return;
        }
        PeerBox.Text = text.Trim();
    }
}