using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace WinmclCe;

static class Program
{
    const string Product = "WINMCL_CE · 2.6.0";
    const string MainFile = "WINMC-Launcher.exe";

    static string TargetDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WINMCL_CE");

    static readonly (string Name, string Resource)[] Files =
    {
        (MainFile, "payload.WINMC-Launcher.exe"),
        ("README-WINMCL_CE.txt", "payload.README-WINMCL_CE.txt"),
        ("VERSION.txt", "payload.VERSION.txt"),
    };

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        try
        {
            Directory.CreateDirectory(TargetDir);
            var ui = new SplashForm();
            ui.Show();
            Application.DoEvents();

            foreach (var (name, res) in Files)
            {
                var dest = Path.Combine(TargetDir, name);
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res);
                if (s == null) throw new InvalidOperationException("包内缺少 " + name);
                var len = s.Length;
                if (File.Exists(dest) && new FileInfo(dest).Length == len) continue;
                ui.SetText("正在释放 " + name + "…");
                Application.DoEvents();
                var tmp = dest + ".part";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    s.CopyTo(fs, 1 << 16);
                File.Move(tmp, dest, true);
            }

            ui.Close();

            var exe = Path.Combine(TargetDir, MainFile);
            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = TargetDir,
                Arguments = string.Join(" ", args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a)),
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("WINMCL_CE 启动失败：\r\n\r\n" + ex.Message,
                Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    sealed class SplashForm : Form
    {
        readonly Label _label = new()
        {
            Text = "正在准备 WINMCL_CE…",
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 46,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(234, 241, 251),
        };

        public SplashForm()
        {
            Text = Product;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            ClientSize = new Size(380, 96);
            BackColor = Color.FromArgb(11, 15, 23);
            Font = new Font("Microsoft YaHei UI", 9F);
            TopMost = true;

            // 节日期间引导页也换上节日主色，并直接写出祝福
            var festival = Winmc.Core.Festival.Current;
            if (festival != null)
            {
                try
                {
                    var argb = int.Parse(festival.Accent.TrimStart('#'), System.Globalization.NumberStyles.HexNumber);
                    BackColor = Color.FromArgb(255, (argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF);
                }
                catch { }
                Text = $"{festival.Title} · {Product}";
                _label.Text = $"{festival.Title}！正在准备 WINMCL_CE…";
            }
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var bar = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 26,
                Dock = DockStyle.Bottom,
                Height = 4,
            };

            Controls.Add(_label);
            Controls.Add(bar);
        }

        public void SetText(string t)
        {
            _label.Text = t;
            Refresh();
        }
    }
}