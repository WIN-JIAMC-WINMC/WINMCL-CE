using System.Diagnostics;
using System.IO;

namespace Winmc.Core;

public class JavaInfo
{
    public string Path { get; set; }
    public int Major { get; set; }
    public string Version { get; set; }
    public override string ToString() => $"Java {Major}  ·  {Path}";
}

public static class JavaService
{
    static List<JavaInfo> _cache = new();

    /// <summary>读 PE 头判断这个 java.exe 是 32 位、64 位还是 arm64，失败时按进程位数兜底。</summary>
    public static string DetectArch(string exePath)
    {
        try
        {
            using var fs = File.OpenRead(exePath);
            using var br = new BinaryReader(fs);
            fs.Seek(0x3C, SeekOrigin.Begin);
            var peOffset = br.ReadInt32();
            if (peOffset <= 0 || peOffset > 4096) throw new InvalidDataException();
            fs.Seek(peOffset + 4, SeekOrigin.Begin);
            var machine = br.ReadUInt16();
            return machine switch
            {
                0x014c => "x86",
                0x8664 => "x64",
                0xAA64 => "arm64",
                _ => Fallback()
            };
        }
        catch { return Fallback(); }

        static string Fallback() =>
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                == System.Runtime.InteropServices.Architecture.Arm64
                ? "arm64"
                : System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                    == System.Runtime.InteropServices.Architecture.X86 ? "x86" : "x64";
    }

    /// <summary>读 dll 的 PE machine，用于校验解压出来的 natives 位数。</summary>
    public static int PeMachine(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            using var br = new BinaryReader(fs);
            fs.Seek(0x3C, SeekOrigin.Begin);
            var peOffset = br.ReadInt32();
            if (peOffset <= 0 || peOffset > 4096) return 0;
            fs.Seek(peOffset + 4, SeekOrigin.Begin);
            return br.ReadUInt16();
        }
        catch { return 0; }
    }

    public static async Task<List<JavaInfo>> ScanAsync(bool force = false)
    {
        if (!force && _cache.Count > 0) return _cache;

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return;
            if (File.Exists(exe)) candidates.Add(exe);
        }

        // 用户指定
        TryAdd(App.Config?.JavaPath);

        // JAVA_HOME
        var jh = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(jh)) TryAdd(System.IO.Path.Combine(jh, "bin", "java.exe"));

        // 启动器自己下载的 / Mojang 运行时
        foreach (var root in new[] { Paths.JavaDir, System.IO.Path.Combine(Paths.GameDir, "runtime") })
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var exe in Directory.EnumerateFiles(root, "java.exe", SearchOption.AllDirectories))
                    candidates.Add(exe);
            }
            catch { }
        }

        // 常见安装位置
        var roots = new List<string>
        {
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Java"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Eclipse Adoptium"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Zulu"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BellSoft"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Eclipse Adoptium"),
        };
        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var exe in Directory.EnumerateFiles(root, "java.exe", SearchOption.AllDirectories))
                    candidates.Add(exe);
            }
            catch { }
        }

        // PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var p in pathEnv.Split(';'))
        {
            try
            {
                var exe = System.IO.Path.Combine(p.Trim(), "java.exe");
                if (File.Exists(exe)) candidates.Add(exe);
            }
            catch { }
        }

        var list = new List<JavaInfo>();
        var gate = new object();
        await Task.Run(() =>
        {
            Parallel.ForEach(candidates, exe =>
            {
                var info = Probe(exe);
                if (info != null) lock (gate) list.Add(info);
            });
        });

        _cache = list.OrderByDescending(j => j.Major).ThenBy(j => j.Path).ToList();
        return _cache;
    }

    /// <summary>清空探测缓存：用户改了 java.exe 路径或刚装完运行时后调用。</summary>
    public static void InvalidateCache()
    {
        _cache = new List<JavaInfo>();
    }

    static JavaInfo Probe(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            var err = p.StandardError.ReadToEnd();
            var output = err + p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(6000)) { try { p.Kill(); } catch { } }

            var m = System.Text.RegularExpressions.Regex.Match(output, "version \"([^\"]+)\"");
            if (!m.Success) return null;
            var ver = m.Groups[1].Value;
            int major;
            if (ver.StartsWith("1.")) int.TryParse(ver.Split('.')[1], out major);
            else int.TryParse(ver.Split('.')[0], out major);
            if (major <= 0) return null;

            return new JavaInfo { Path = exe, Major = major, Version = ver };
        }
        catch { return null; }
    }

    /// <summary>优先选与版本要求一致的 Java，其次选更高的；都没有返回 null。</summary>
    public static JavaInfo FindBest(int requiredMajor)
    {
        if (_cache.Count == 0) return null;
        var exact = _cache.FirstOrDefault(j => j.Major == requiredMajor);
        if (exact != null) return exact;
        var higher = _cache.Where(j => j.Major > requiredMajor).OrderBy(j => j.Major).FirstOrDefault();
        if (higher != null) return higher;
        return _cache.OrderByDescending(j => j.Major).First();
    }

    public static async Task<JavaInfo> EnsureAsync(int requiredMajor, IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        await ScanAsync();
        var found = FindBest(requiredMajor);
        if (found != null && found.Major >= requiredMajor) return found;

        if (App.Config?.AutoDownloadJava == true)
        {
            progress?.Report(new ProgressInfo { Stage = "Java", Message = $"未找到 Java {requiredMajor}，正在下载…" });
            var path = await DownloadJreAsync(requiredMajor, progress, ct);
            await ScanAsync(true);
            var info = _cache.FirstOrDefault(j => j.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (info != null) return info;
        }

        if (found != null) return found;
        throw new InvalidOperationException($"没有找到可用的 Java {requiredMajor}，请在设置里手动指定 java.exe。");
    }

    public static async Task<string> DownloadJreAsync(int major, IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        var url = $"https://api.adoptium.net/v3/binary/latest/{major}/ga/windows/x64/jdk/hotspot/normal/eclipse?project=jdk";
        var zip = System.IO.Path.Combine(Paths.TempDir, $"jdk{major}.zip");
        progress?.Report(new ProgressInfo { Stage = "Java", Message = $"下载 Java {major} 运行时…" });

        await Net.DownloadFileAsync(url, zip, new Progress<long>(v =>
            progress?.Report(new ProgressInfo { Stage = "Java", Done = (int)v, Total = 100, Message = $"下载 Java {major} 运行时 {v}%" })), ct);

        var target = System.IO.Path.Combine(Paths.JavaDir, "jdk" + major);
        progress?.Report(new ProgressInfo { Stage = "Java", Message = "解压运行时…" });
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.CreateDirectory(target);
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, target);
        try { File.Delete(zip); } catch { }

        var exe = Directory.EnumerateFiles(target, "java.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (exe == null) throw new IOException("Java 解压后没有找到 java.exe");
        Log.Info($"已安装 Java {major}：{exe}");
        return exe;
    }
}