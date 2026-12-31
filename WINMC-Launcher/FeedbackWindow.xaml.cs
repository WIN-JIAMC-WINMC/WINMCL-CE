using System.Windows;
using Winmc.Core;

namespace Winmc;

public partial class FeedbackWindow : Window
{
    public FeedbackWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => TxtContent.Focus();
        DiagText.Text = BuildDiag();
        HeadSub.Text = $"{CloudAccount.Brand} · v{CloudAccount.LauncherVersion}" +
                       (CloudAccount.IsLoggedIn ? $" · 已登录 {App.Config.CloudUser}" : " · 未登录也可提交");
    }

    static string BuildDiag()
    {
        var os = Environment.OSVersion.VersionString;
        var login = CloudAccount.IsLoggedIn ? $"已登录账号：{App.Config.CloudUser}" : "未登录（匿名提交）";
        return $"反馈会自动带上这些信息，方便定位：\n版本 {CloudAccount.LauncherVersion} · 牌名 {CloudAccount.Brand} · {os}\n{login}";
    }

    void TxtContent_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        Counter.Text = $"{TxtContent.Text.Length} / 2000";
    }

    async void BtnSend_Click(object sender, RoutedEventArgs e)
    {
        var content = TxtContent.Text.Trim();
        if (content.Length < 5)
        {
            ShowMsg("再多写几个字吧，至少 5 个字，不然没法判断问题。", false);
            TxtContent.Focus();
            return;
        }

        var category = (CategoryCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? "其他";
        BtnSend.IsEnabled = false;
        BtnSend.Content = "提交中…";
        ShowMsg("正在提交…", true);
        try
        {
            var id = await CloudAccount.SendFeedbackAsync(category, content, TxtContact.Text.Trim());
            ShowMsg($"收到，编号 #{id}。谢谢，我们会逐条看。", true);
            Log.Info($"反馈已提交（#{id}，{category}）");
            LogHint.Text = "详细过程已写进运行日志，需要的话点左下角「查看运行日志」。";
            LogHint.Visibility = Visibility.Visible;
            TxtContent.Text = "";
        }
        catch (Exception ex)
        {
            ShowMsg("没能提交：" + ex.Message, false);
        }
        finally
        {
            BtnSend.IsEnabled = true;
            BtnSend.Content = "提交反馈";
        }
    }

    void ShowMsg(string text, bool ok)
    {
        Msg.Text = (ok ? "✔ " : "✖ ") + text;
        Msg.Foreground = ok
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x86, 0xEF, 0xAC))
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFC, 0xA5, 0xA5));
        Msg.Visibility = Visibility.Visible;
    }

    void BtnLog_Click(object sender, RoutedEventArgs e)
    {
        if (Owner is MainWindow mw) mw.ShowLogWindow();
        else
        {
            var w = new LogWindow { Owner = this };
            w.Show();
        }
    }

    void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
