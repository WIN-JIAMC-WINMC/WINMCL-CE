using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Winmc.Core;

public class LoaderOption
{
    public string McVersion { get; set; }
    public string LoaderVersion { get; set; }
    public string Label => $"{McVersion} · {LoaderVersion}";
}

public static class LoaderInstallers
{
    // ---------------- Fabric ----------------
    public static async Task<List<LoaderOption>> GetFabricVersionsAsync(string mc, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await Net.GetStringAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}", 2, ct));
        var list = new List<LoaderOption>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var loader = item.GetProperty("loader");
            list.Add(new LoaderOption
            {
                McVersion = mc,
                LoaderVersion = loader.GetProperty("version").GetString()
            });
        }
        return list;
    }

    public static async Task<string> InstallFabricAsync(string mc, string loaderVersion, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        var id = $"fabric-loader-{loaderVersion}-{mc}";
        progress?.Report(new ProgressInfo { Stage = "Fabric", Message = "获取安装配置…" });
        var json = await Net.GetStringAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}/{loaderVersion}/profile/json", 2, ct);

        Directory.CreateDirectory(Paths.VersionDir(id));
        File.WriteAllText(Paths.VersionJson(id), json);
        await VersionService.InstallAsync(id, progress, ct);
        return id;
    }

    // ---------------- Quilt ----------------
    public static async Task<List<LoaderOption>> GetQuiltVersionsAsync(string mc, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await Net.GetStringAsync($"https://meta.quiltmc.org/v3/versions/loader/{mc}", 2, ct));
        var list = new List<LoaderOption>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var loader = item.GetProperty("loader");
            list.Add(new LoaderOption { McVersion = mc, LoaderVersion = loader.GetProperty("version").GetString() });
        }
        return list;
    }

    public static async Task<string> InstallQuiltAsync(string mc, string loaderVersion, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        var id = $"quilt-loader-{loaderVersion}-{mc}";
        progress?.Report(new ProgressInfo { Stage = "Quilt", Message = "获取安装配置…" });
        var json = await Net.GetStringAsync($"https://meta.quiltmc.org/v3/versions/loader/{mc}/{loaderVersion}/profile/json", 2, ct);
        Directory.CreateDirectory(Paths.VersionDir(id));
        File.WriteAllText(Paths.VersionJson(id), json);
        await VersionService.InstallAsync(id, progress, ct);
        return id;
    }

    // ---------------- Forge ----------------
    public static async Task<List<LoaderOption>> GetForgeVersionsAsync(string mc, CancellationToken ct = default)
    {
        var list = new List<LoaderOption>();
        string json = null;
        try { json = await Net.GetStringAsync($"https://bmclapi2.bangbang93.com/forge/minecraft/{mc}", 2, ct); }
        catch { }

        if (!string.IsNullOrEmpty(json) && json.TrimStart().StartsWith("["))
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("version", out var v))
                    list.Add(new LoaderOption { McVersion = mc, LoaderVersion = v.GetString() });
            }
        }

        if (list.Count == 0)
        {
            // 回退：从 Forge maven 的 metadata 读取
            var meta = await Net.GetStringAsync(
                "https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/maven-metadata.xml", 2, ct);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(meta, "<version>([^<]+)</version>"))
            {
                var full = m.Groups[1].Value;
                if (full.StartsWith(mc + "-"))
                    list.Add(new LoaderOption { McVersion = mc, LoaderVersion = full[(mc.Length + 1)..] });
            }
        }

        return list.OrderByDescending(x => x.LoaderVersion, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<string> InstallForgeAsync(string mc, string forgeVersion, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        var versionId = $"{mc}-forge-{forgeVersion}";
        var full = $"{mc}-{forgeVersion}";
        var installer = Path.Combine(Paths.TempDir, $"forge-{full}-installer.jar");
        var url = $"https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/{full}/forge-{full}-installer.jar";

        progress?.Report(new ProgressInfo { Stage = "Forge", Message = "下载 Forge 安装器…" });
        await Net.DownloadFileAsync(url, installer, null, ct);

        progress?.Report(new ProgressInfo { Stage = "Forge", Message = "正在运行 Forge 安装器（需要几分钟）…" });
        await RunInstallerAsync(installer, progress, ct);

        if (!File.Exists(Paths.VersionJson(versionId)))
        {
            // 部分版本的目录名可能不同，兜底搜索
            var found = Directory.GetDirectories(Paths.VersionsDir)
                .Select(Path.GetFileName)
                .FirstOrDefault(d => d.Contains(forgeVersion) && d.StartsWith(mc));
            if (found != null) versionId = found;
            else throw new IOException("Forge 安装器没有生成版本文件，请检查 Java 是否正常。");
        }

        await VersionService.InstallAsync(versionId, progress, ct);
        return versionId;
    }

    // ---------------- NeoForge ----------------
    public static async Task<List<LoaderOption>> GetNeoForgeVersionsAsync(string mc, CancellationToken ct = default)
    {
        // 1.20.4 -> 20.4 ; 1.21.1 -> 21.1
        var parts = mc.Split('.');
        if (parts.Length < 3) return new List<LoaderOption>();
        var prefix = $"{parts[1]}.{parts[2]}";

        using var doc = JsonDocument.Parse(await Net.GetStringAsync(
            "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge", 2, ct));

        var list = new List<LoaderOption>();
        foreach (var v in doc.RootElement.GetProperty("versions").EnumerateArray())
        {
            var ver = v.GetString();
            if (ver.StartsWith(prefix + "."))
                list.Add(new LoaderOption { McVersion = mc, LoaderVersion = ver });
        }
        return list.OrderByDescending(x => x.LoaderVersion, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<string> InstallNeoForgeAsync(string mc, string loaderVersion, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        var versionId = $"neoforge-{loaderVersion}";
        var installer = Path.Combine(Paths.TempDir, $"neoforge-{loaderVersion}-installer.jar");
        var url = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{loaderVersion}/neoforge-{loaderVersion}-installer.jar";

        progress?.Report(new ProgressInfo { Stage = "NeoForge", Message = "下载 NeoForge 安装器…" });
        await Net.DownloadFileAsync(url, installer, null, ct);

        progress?.Report(new ProgressInfo { Stage = "NeoForge", Message = "正在运行 NeoForge 安装器（需要几分钟）…" });
        await RunInstallerAsync(installer, progress, ct);

        if (!File.Exists(Paths.VersionJson(versionId)))
        {
            var found = Directory.GetDirectories(Paths.VersionsDir)
                .Select(Path.GetFileName)
                .FirstOrDefault(d => d.Contains(loaderVersion));
            if (found != null) versionId = found;
            else throw new IOException("NeoForge 安装器没有生成版本文件。");
        }

        await VersionService.InstallAsync(versionId, progress, ct);
        return versionId;
    }

    static async Task RunInstallerAsync(string installerJar, IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        var java = JavaService.FindBest(17) ?? JavaService.FindBest(8);
        if (java == null)
        {
            await JavaService.ScanAsync(true);
            java = JavaService.FindBest(8);
        }
        if (java == null) throw new InvalidOperationException("需要 Java 才能运行安装器，请先在设置里指定 java.exe。");

        var psi = new ProcessStartInfo(java.Path)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Paths.GameDir
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installerJar);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(Paths.GameDir);

        using var p = Process.Start(psi);
        p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress?.Report(new ProgressInfo { Stage = "安装器", Message = e.Data }); };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress?.Report(new ProgressInfo { Stage = "安装器", Message = e.Data }); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new IOException($"安装器退出码 {p.ExitCode}，请查看日志。");
    }
}