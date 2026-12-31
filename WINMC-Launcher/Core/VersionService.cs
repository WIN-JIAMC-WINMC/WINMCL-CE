using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace Winmc.Core;

public class McVersionEntry
{
    public string id { get; set; }
    public string type { get; set; }
    public string url { get; set; }
    public string releaseTime { get; set; }
    public string Time => string.IsNullOrEmpty(releaseTime) ? "" : releaseTime.Replace("T", " ").Replace("Z", "").Substring(0, 10);

    public string TypeText => type switch
    {
        "release" => "正式版",
        "snapshot" => "快照",
        "old_beta" => "远古 Beta",
        "old_alpha" => "远古 Alpha",
        _ => "其他"
    };
}

public static class VersionService
{
    public const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    const string ManifestMirror = "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json";

    public static List<McVersionEntry> Manifest { get; private set; } = new();

    public static async Task RefreshManifestAsync(CancellationToken ct = default)
    {
        var json = await Net.GetStringAsync(ManifestMirror, 2, ct);
        using var doc = JsonDocument.Parse(json);
        var list = new List<McVersionEntry>();
        foreach (var v in doc.RootElement.GetProperty("versions").EnumerateArray())
        {
            list.Add(new McVersionEntry
            {
                id = v.GetProperty("id").GetString(),
                type = v.GetProperty("type").GetString(),
                url = v.GetProperty("url").GetString(),
                releaseTime = v.TryGetProperty("releaseTime", out var rt) ? rt.GetString() : ""
            });
        }
        Manifest = list;
        Log.Info($"版本列表已更新，共 {list.Count} 个版本");
    }

    public static McVersionEntry FindManifest(string id) => Manifest.FirstOrDefault(v => v.id == id);

    /// <summary>确保版本 JSON 存在（本地没有就从网络拉取）。</summary>
    public static async Task EnsureJsonAsync(string versionId, CancellationToken ct = default)
    {
        var file = Paths.VersionJson(versionId);
        if (File.Exists(file)) return;

        Directory.CreateDirectory(Paths.VersionDir(versionId));

        var entry = FindManifest(versionId);
        string json;
        try
        {
            json = await Net.GetStringAsync($"https://bmclapi2.bangbang93.com/version/{versionId}/json", 2, ct);
            if (!json.TrimStart().StartsWith("{"))
                throw new IOException("返回内容不是版本 JSON");
        }
        catch
        {
            if (entry?.url == null) throw;
            json = await Net.GetStringAsync(entry.url, 2, ct);
        }
        File.WriteAllText(file, json);
    }

    /// <summary>完整安装（或补全）一个版本所有必需文件。</summary>
    public static async Task InstallAsync(string versionId, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        Paths.EnsureGameDir();
        progress?.Report(new ProgressInfo { Stage = "准备", Message = "解析版本信息…" });

        await EnsureJsonAsync(versionId, ct);
        var rv = VersionResolver.Resolve(versionId);

        // 1. 原版 client.jar
        if (rv.ClientDownload != null)
        {
            var jarPath = Paths.VersionJar(rv.BaseVersionId);
            if (!File.Exists(jarPath) || new FileInfo(jarPath).Length != rv.ClientDownload.size)
            {
                progress?.Report(new ProgressInfo { Stage = "游戏本体", Done = 0, Total = 1, Message = "下载 client.jar" });
                await Net.DownloadFileAsync(rv.ClientDownload.url, jarPath, null, ct);
                progress?.Report(new ProgressInfo { Stage = "游戏本体", Done = 1, Total = 1, Message = "client.jar 完成" });
            }
        }

        // 2. 依赖库
        await EnsureLibrariesAsync(rv, progress, ct);

        // 3. 资源文件
        await EnsureAssetsAsync(rv, progress, ct);

        // 4. 日志配置
        if (rv.Logging?.client?.file?.url != null)
        {
            var f = rv.Logging.client.file;
            var path = Path.Combine(Paths.AssetsDir, "log_configs", f.id);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await Net.DownloadFileAsync(f.url, path, null, ct);
            }
        }

        progress?.Report(new ProgressInfo { Stage = "完成", Done = 1, Total = 1, Message = $"{versionId} 安装完成" });
        Log.Info($"版本 {versionId} 安装完成");
    }

    public static async Task EnsureLibrariesAsync(ResolvedVersion rv, IProgress<ProgressInfo> progress, CancellationToken ct,
        string jvmArch = null)
    {
        jvmArch ??= JavaService.DetectArch(null);
        var nativesDir = Path.Combine(Paths.VersionDir(rv.Id), "natives");
        Directory.CreateDirectory(nativesDir);

        var files = new List<(string url, string path, long size)>();
        var nativeJars = new List<(string path, ExtractRule extract)>();

        foreach (var lib in rv.Libraries)
        {
            if (!VersionResolver.RuleAllowed(lib.rules)) continue;
            var rel = VersionResolver.LibraryRelativePath(lib);
            if (rel == null) continue;

            var local = Path.Combine(Paths.LibrariesDir, rel.Replace('/', Path.DirectorySeparatorChar));

            // 新版本格式：native 以 ":natives-windows" 这类独立条目出现
            if (lib.name != null && lib.name.Contains(":natives-"))
            {
                // 严格按 JVM 位数挑一个分类：32 位的 x86 包若一起解压，会覆盖掉 64 位 dll，
                // 结果就是 Sodium 在 preLaunch 阶段报 UnsatisfiedLinkError: lwjgl.dll
                var want = jvmArch switch
                {
                    "arm64" => ":natives-windows-arm64",
                    "x86" => ":natives-windows-x86",
                    _ => ":natives-windows"
                };
                if (!lib.name.EndsWith(want, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(lib.downloads?.artifact?.url))
                {
                    files.Add((lib.downloads.artifact.url, local, lib.downloads.artifact.size));
                    nativeJars.Add((local, lib.extract));
                }
                continue;
            }

            if (!string.IsNullOrEmpty(lib.downloads?.artifact?.url))
                files.Add((lib.downloads.artifact.url, local, lib.downloads.artifact.size));

            if (lib.natives != null && lib.natives.TryGetValue("windows", out var classifier))
            {
                var cls = classifier.Replace("${arch}", jvmArch == "x86" ? "32" : "64");
                if (lib.downloads?.classifiers != null && lib.downloads.classifiers.TryGetValue(cls, out var art) && art.url != null)
                {
                    var npath = Path.Combine(Paths.LibrariesDir, (art.path ?? VersionResolver.MavenPath(lib.name)).Replace('/', Path.DirectorySeparatorChar));
                    files.Add((art.url, npath, art.size));
                    nativeJars.Add((npath, lib.extract));
                }
            }
        }

        await DownloadManyAsync(files, progress, "依赖库", "下载依赖库", ct);

        // 解压 natives：同时放到 natives/ 与 natives/java（新版参数里 java.library.path 指向后者）
        var javaNativesDir = Path.Combine(nativesDir, "java");
        Directory.CreateDirectory(javaNativesDir);
        foreach (var sub in new[] { "jna", "lwjgl", "netty" })
            Directory.CreateDirectory(Path.Combine(nativesDir, sub));

        // 先清掉旧 dll：别的启动器或旧版本可能留下位数不对的文件，靠覆盖解压清不干净
        foreach (var dir in new[] { javaNativesDir, nativesDir })
        {
            foreach (var f in Directory.EnumerateFiles(dir))
                if (f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(f); } catch { }
                }
        }

        foreach (var (jarPath, extract) in nativeJars)
        {
            if (!File.Exists(jarPath)) continue;
            try
            {
                ExtractNatives(jarPath, javaNativesDir, extract);
                ExtractNatives(jarPath, nativesDir, extract);
            }
            catch (Exception ex) { Log.Warn($"解压 natives 失败 {Path.GetFileName(jarPath)}：{ex.Message}"); }
        }

        // 解压完做一次位数体检，位数不对直接报出来，省得又变成游戏里的 UnsatisfiedLinkError
        var probe = Path.Combine(javaNativesDir, "lwjgl.dll");
        if (File.Exists(probe))
        {
            var machine = JavaService.PeMachine(probe);
            var ok = jvmArch switch { "x86" => machine == 0x014c, "arm64" => machine == 0xAA64, _ => machine == 0x8664 };
            if (!ok)
                Log.Warn($"natives 里的 lwjgl.dll 位数（0x{machine:X}）与 Java 架构（{jvmArch}）不一致，可能导致启动失败");
        }
        else if (jvmArch != "x86")
        {
            Log.Warn("natives 目录里没有 lwjgl.dll，Sodium 等模组可能在启动时崩溃");
        }
    }

    static void ExtractNatives(string jarPath, string targetDir, ExtractRule extract)
    {
        using var zip = ZipFile.OpenRead(jarPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            if (entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;
            if (extract?.exclude != null && extract.exclude.Any(e => entry.FullName.StartsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
            if (!entry.FullName.EndsWith(".dll") && !entry.FullName.EndsWith(".so") && !entry.FullName.EndsWith(".dylib")) continue;

            var dest = Path.Combine(targetDir, Path.GetFileName(entry.FullName));
            entry.ExtractToFile(dest, true);
        }
    }

    public static async Task EnsureAssetsAsync(ResolvedVersion rv, IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        if (rv.AssetIndex?.url == null)
        {
            // 1.6 及更早版本没有资源索引，跳过
            return;
        }

        var indexFile = Path.Combine(Paths.AssetsDir, "indexes", rv.AssetIndex.id + ".json");
        if (!File.Exists(indexFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(indexFile)!);
            await Net.DownloadFileAsync(rv.AssetIndex.url, indexFile, null, ct);
        }

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(indexFile, ct));
        var root = doc.RootElement;
        bool mapToResources = root.TryGetProperty("map_to_resources", out var mtr) && mtr.GetBoolean();
        bool isVirtual = root.TryGetProperty("virtual", out var vrt) && vrt.GetBoolean();

        var objects = new List<(string hash, long size)>();
        var nameMap = new List<(string name, string hash)>();
        foreach (var prop in root.GetProperty("objects").EnumerateObject())
        {
            var hash = prop.Value.GetProperty("hash").GetString();
            var size = prop.Value.GetProperty("size").GetInt64();
            objects.Add((hash, size));
            nameMap.Add((prop.Name, hash));
        }

        var distinct = objects.GroupBy(o => o.hash).Select(g => g.First()).ToList();
        var files = new List<(string url, string path, long size)>();
        foreach (var o in distinct)
        {
            var rel = $"{o.hash[..2]}/{o.hash}";
            var local = Path.Combine(Paths.AssetsDir, "objects", rel[..2], o.hash);
            files.Add(($"https://resources.download.minecraft.net/{rel}", local, o.size));
        }

        await DownloadManyAsync(files, progress, "资源文件", "下载游戏资源", ct);

        if (mapToResources || isVirtual)
        {
            var targetRoot = mapToResources
                ? Path.Combine(Paths.GameDir, "resources")
                : Path.Combine(Paths.AssetsDir, "virtual", rv.Assets);
            foreach (var (name, hash) in nameMap)
            {
                var src = Path.Combine(Paths.AssetsDir, "objects", hash[..2], hash);
                var dst = Path.Combine(targetRoot, name.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (!File.Exists(src)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    if (!File.Exists(dst)) File.Copy(src, dst);
                }
                catch { }
            }
        }
    }

    public static async Task DownloadManyAsync(List<(string url, string path, long size)> files,
        IProgress<ProgressInfo> progress, string stage, string message, CancellationToken ct)
    {
        if (files.Count == 0) return;

        int done = 0, total = files.Count;
        int threads = Math.Clamp(App.Config?.DownloadThreads ?? 16, 1, 64);
        using var sem = new SemaphoreSlim(threads);

        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        var tasks = files.Select(async f =>
        {
            await sem.WaitAsync(ct);
            try
            {
                bool ok = File.Exists(f.path) && (f.size <= 0 || new FileInfo(f.path).Length == f.size);
                if (!ok) await Net.DownloadFileAsync(f.url, f.path, null, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add(ex); }
            finally
            {
                sem.Release();
                var d = Interlocked.Increment(ref done);
                if (d % 8 == 0 || d == total)
                    progress?.Report(new ProgressInfo { Stage = stage, Done = d, Total = total, Message = message });
            }
        });

        await Task.WhenAll(tasks);

        if (!errors.IsEmpty)
            throw new IOException($"有 {errors.Count} 个文件下载失败，例如：{errors.First().Message}");
    }

    public static void DeleteVersion(string versionId)
    {
        var dir = Paths.VersionDir(versionId);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Log.Info($"已删除版本 {versionId}");
    }
}