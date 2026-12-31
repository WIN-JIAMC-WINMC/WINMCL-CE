using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Winmc.Core;

/// <summary>EasyTier 联机：负责下载核心、拉起虚拟局域网、生成房间码。</summary>
public static class EasyTierService
{
    const string FallbackVersion = "2.6.4";
    const string RpcPortal = "127.0.0.1:15888";

    static Process _process;

    public static string CorePath => Path.Combine(Paths.EasyTierDir, "easytier-core.exe");
    public static string CliPath => Path.Combine(Paths.EasyTierDir, "easytier-cli.exe");
    public static bool IsInstalled => File.Exists(CorePath) && File.Exists(CliPath);
    public static bool IsRunning
    {
        get
        {
            try { return _process != null && !_process.HasExited; }
            catch { return false; }
        }
    }

    public static string VirtualIp { get; private set; } = "";

    public static bool IsAdmin
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    public static string GenerateIp()
    {
        // 10.144.144.x，避开 .1（网关）与 .255
        var rnd = new Random();
        return $"10.144.144.{rnd.Next(10, 250)}";
    }

    public static string GeneratePassword()
    {
        const string chars = "abcdefghjkmnpqrstuvwxyz23456789";
        var rnd = new Random();
        return new string(Enumerable.Range(0, 6).Select(_ => chars[rnd.Next(chars.Length)]).ToArray());
    }

    public static string GenerateRoomName()
    {
        const string chars = "abcdefghjkmnpqrstuvwxyz23456789";
        var rnd = new Random();
        return "winmc-" + new string(Enumerable.Range(0, 6).Select(_ => chars[rnd.Next(chars.Length)]).ToArray());
    }

    // ---------------- 房间码 ----------------
    public class RoomInfo
    {
        public string Room { get; set; }
        public string Password { get; set; }
        public string HostIp { get; set; }
        public int Port { get; set; }
    }

    public static string EncodeRoom(RoomInfo room)
    {
        var json = JsonSerializer.Serialize(new { r = room.Room, p = room.Password, i = room.HostIp, t = room.Port, v = 1 });
        return "WINMC1." + Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static RoomInfo TryDecodeRoom(string code)
    {
        try
        {
            code = code.Trim();
            if (code.StartsWith("WINMC1.")) code = code[7..];
            var b64 = code.Replace('-', '+').Replace('_', '/');
            switch (b64.Length % 4)
            {
                case 2: b64 += "=="; break;
                case 3: b64 += "="; break;
            }
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
            var root = doc.RootElement;
            return new RoomInfo
            {
                Room = root.GetProperty("r").GetString(),
                Password = root.GetProperty("p").GetString(),
                HostIp = root.GetProperty("i").GetString(),
                Port = root.GetProperty("t").GetInt32()
            };
        }
        catch { return null; }
    }

    // ---------------- 安装 ----------------
    public static async Task InstallAsync(IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        if (IsInstalled) return;
        Directory.CreateDirectory(Paths.EasyTierDir);

        var urls = new List<string>();
        string version = FallbackVersion;
        try
        {
            using var doc = JsonDocument.Parse(await Net.GetStringAsync("https://api.github.com/repos/EasyTier/EasyTier/releases/latest", 1, ct));
            version = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v') ?? FallbackVersion;
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                if (name.StartsWith("easytier-windows-x86_64") && name.EndsWith(".zip"))
                    urls.Add(asset.GetProperty("browser_download_url").GetString());
            }
        }
        catch (Exception ex)
        {
            Log.Warn("获取 EasyTier 版本信息失败，使用备用下载地址：" + ex.Message);
        }

        urls.Add($"https://ghfast.top/https://github.com/EasyTier/EasyTier/releases/download/v{version}/easytier-windows-x86_64-v{version}.zip");
        urls.Add($"https://sourceforge.net/projects/easytier.mirror/files/v{version}/easytier-windows-x86_64-v{version}.zip/download");

        var zip = Path.Combine(Paths.TempDir, "easytier.zip");
        Exception last = null;
        foreach (var url in urls)
        {
            try
            {
                progress?.Report(new ProgressInfo { Stage = "EasyTier", Message = "下载 EasyTier 核心…" });
                await Net.DownloadFileAsync(url, zip, null, ct);
                if (new FileInfo(zip).Length < 1_000_000) throw new IOException("下载内容不完整");
                last = null;
                break;
            }
            catch (Exception ex) { last = ex; }
        }
        if (last != null) throw new IOException("EasyTier 下载失败，请检查网络后重试。\n" + last.Message);

        progress?.Report(new ProgressInfo { Stage = "EasyTier", Message = "解压核心文件…" });
        var temp = Path.Combine(Paths.TempDir, "easytier-extract");
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        ZipFile.ExtractToDirectory(zip, temp);

        foreach (var exe in Directory.EnumerateFiles(temp, "*.exe", SearchOption.AllDirectories))
            File.Copy(exe, Path.Combine(Paths.EasyTierDir, Path.GetFileName(exe)), true);
        foreach (var dll in Directory.EnumerateFiles(temp, "*.dll", SearchOption.AllDirectories))
            File.Copy(dll, Path.Combine(Paths.EasyTierDir, Path.GetFileName(dll)), true);

        try { Directory.Delete(temp, true); } catch { }

        if (!IsInstalled) throw new IOException("EasyTier 解压后没有找到 easytier-core.exe / easytier-cli.exe。");
        Log.Info("EasyTier 已就绪：" + CorePath);
    }

    // ---------------- 启动 / 停止 ----------------
    public static async Task StartAsync(string room, string password, string ip, string server,
        IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        await InstallAsync(progress, ct);
        Stop();
        await Task.Delay(600, ct);

        var args = $"-i {ip} --network-name {room} --network-secret {password} " +
                   $"-p {server} -r {RpcPortal} --file-log-level info --file-log-dir \"{Paths.LogDir}\"";

        progress?.Report(new ProgressInfo { Stage = "EasyTier", Message = "正在建立虚拟局域网（可能弹出管理员授权）…" });

        if (IsAdmin)
        {
            var psi = new ProcessStartInfo(CorePath)
            {
                Arguments = args,
                WorkingDirectory = Paths.EasyTierDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            _process = new Process { StartInfo = psi };
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) Log.Write("ET", e.Data, false); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Write("ET", e.Data, true); };
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        else
        {
            var psi = new ProcessStartInfo(CorePath)
            {
                Arguments = args,
                WorkingDirectory = Paths.EasyTierDir,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            _process = Process.Start(psi);
        }

        if (_process == null) throw new IOException("EasyTier 启动失败（用户取消了管理员授权？）。");

        VirtualIp = ip;
        App.Config.LastVirtualIp = ip;

        // 等一会确认进程还在
        await Task.Delay(2500, ct);
        if (_process.HasExited)
            throw new IOException($"EasyTier 启动后立即退出（代码 {_process.ExitCode}），请查看日志。");

        Log.Info($"EasyTier 已连接：房间 {room}，本机虚拟 IP {ip}");
        progress?.Report(new ProgressInfo { Stage = "EasyTier", Message = $"已连接，本机 IP {ip}" });
    }

    public static void Stop()
    {
        try
        {
            if (_process != null && !_process.HasExited) _process.Kill(true);
        }
        catch { }

        try
        {
            foreach (var p in Process.GetProcessesByName("easytier-core"))
            {
                try { p.Kill(true); } catch { }
            }
        }
        catch { }

        _process = null;
        VirtualIp = "";
    }

    /// <summary>通过 easytier-cli 拉取当前网络里的节点。</summary>
    public static async Task<string> QueryPeersAsync()
    {
        if (!IsInstalled || !IsRunning) return "";
        try
        {
            var psi = new ProcessStartInfo(CliPath)
            {
                Arguments = $"-p {RpcPortal} peer",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            var output = await p.StandardOutput.ReadToEndAsync();
            var err = await p.StandardError.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(output)) output = err;
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } }
            return output ?? "";
        }
        catch { return ""; }
    }
}