using System.IO;
using System.Windows;
using Winmc.Core;

namespace Winmc;

public partial class LogWindow : Window
{
    public LogWindow()
    {
        InitializeComponent();
        LoadTail();
        Log.OnLog += OnLogLine;
        Closed += (_, _) => Log.OnLog -= OnLogLine;
    }

    void LoadTail()
    {
        try
        {
            var file = Path.Combine(Paths.LogDir, $"launcher-{DateTime.Now:yyyyMMdd}.log");
            if (!File.Exists(file)) return;
            var lines = File.ReadAllLines(file);
            Box.Text = string.Join(Environment.NewLine, lines.TakeLast(300));
            Box.ScrollToEnd();
        }
        catch { }
    }

    void OnLogLine(string line)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Box.AppendText((Box.Text.Length > 0 ? Environment.NewLine : "") + line);
            Box.ScrollToEnd();
        }));
    }

    void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", Paths.LogDir); } catch { }
    }

    void BtnClear_Click(object sender, RoutedEventArgs e) => Box.Clear();

    // 把日志尾巴和环境信息一起复制出去，用户贴到反馈里就能定位问题
    void BtnCopyDiag_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("WINMC 启动器诊断信息");
            sb.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"系统：{Environment.OSVersion}");
            sb.AppendLine($"运行时：{Environment.Version}");
            sb.AppendLine($"版本：{typeof(LogWindow).Assembly.GetName().Version}");
            sb.AppendLine($"游戏目录：{Paths.GameDir}");
            sb.AppendLine("---------------- 日志 ----------------");
            sb.Append(Box.Text);
            Clipboard.SetText(sb.ToString());
            Ui.Info("诊断信息已复制到剪贴板。");
        }
        catch (Exception ex)
        {
            Ui.Warn("复制失败：" + ex.Message);
        }
    }
}