using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Winmc.Core;

public class ProgressInfo
{
    public string Stage { get; set; } = "";
    public int Done { get; set; }
    public int Total { get; set; }
    public string Message { get; set; } = "";
    public double Percent => Total <= 0 ? 0 : Math.Round(Done * 100.0 / Total, 1);
    public override string ToString() => $"{Stage} {Done}/{Total} {Message}";
}

public class AssetIndexRef
{
    public string id { get; set; }
    public string url { get; set; }
    public string sha1 { get; set; }
    public long size { get; set; }
}

public class Artifact
{
    public string path { get; set; }
    public string url { get; set; }
    public string sha1 { get; set; }
    public long size { get; set; }
}

public class LibDownloads
{
    public Artifact artifact { get; set; }
    public Dictionary<string, Artifact> classifiers { get; set; }
    public Artifact client { get; set; }
}

public class RuleOs
{
    public string name { get; set; }
    public string arch { get; set; }
    public string version { get; set; }
}

public class Rule
{
    public string action { get; set; }
    public RuleOs os { get; set; }
    public Dictionary<string, bool> features { get; set; }
}

public class ExtractRule
{
    public List<string> exclude { get; set; }
}

public class Library
{
    public string name { get; set; }
    public string url { get; set; }
    public LibDownloads downloads { get; set; }
    public Dictionary<string, string> natives { get; set; }
    public List<Rule> rules { get; set; }
    public ExtractRule extract { get; set; }
}

public class JavaVersionInfo
{
    public string component { get; set; }
    public int majorVersion { get; set; }
}

public class LoggingFile
{
    public string id { get; set; }
    public string url { get; set; }
    public string sha1 { get; set; }
    public long size { get; set; }
}

public class LoggingClient
{
    public string argument { get; set; }
    public LoggingFile file { get; set; }
    public string type { get; set; }
}

public class LoggingInfo
{
    public LoggingClient client { get; set; }
}

public class VersionDownloads
{
    public Artifact client { get; set; }
    public Artifact server { get; set; }
}

public class VersionArguments
{
    public List<JsonElement> game { get; set; }
    public List<JsonElement> jvm { get; set; }
}

public class VersionMeta
{
    public string id { get; set; }
    public string inheritsFrom { get; set; }
    public string mainClass { get; set; }
    public string assets { get; set; }
    public string type { get; set; }
    public string minecraftArguments { get; set; }
    public AssetIndexRef assetIndex { get; set; }
    public List<Library> libraries { get; set; }
    public VersionArguments arguments { get; set; }
    public JavaVersionInfo javaVersion { get; set; }
    public LoggingInfo logging { get; set; }
    public VersionDownloads downloads { get; set; }
    public string releaseTime { get; set; }
}

/// <summary>把 inheritsFrom 链合并后的完整版本信息。</summary>
public class ResolvedVersion
{
    public string Id { get; set; }
    public List<string> Chain { get; } = new();          // 子版本在前
    public string MainClass { get; set; }
    public string Assets { get; set; } = "legacy";
    public AssetIndexRef AssetIndex { get; set; }
    public List<Library> Libraries { get; } = new();
    public List<JsonElement> GameArgs { get; } = new();
    public List<JsonElement> JvmArgs { get; } = new();
    public string OldArguments { get; set; }
    public int JavaMajor { get; set; } = 0;
    public LoggingInfo Logging { get; set; }
    public Artifact ClientDownload { get; set; }
    public string Type { get; set; } = "release";
    public string BaseVersionId { get; set; }             // 提供原版 client.jar 的版本
}

public static class VersionResolver
{
    static readonly JsonSerializerOptions Opt = new() { PropertyNameCaseInsensitive = true };

    public static VersionMeta Load(string versionId)
    {
        var file = Paths.VersionJson(versionId);
        if (!File.Exists(file)) return null;
        return JsonSerializer.Deserialize<VersionMeta>(File.ReadAllText(file), Opt);
    }

    public static List<string> ListInstalled()
    {
        var list = new List<string>();
        if (!Directory.Exists(Paths.VersionsDir)) return list;
        foreach (var dir in Directory.GetDirectories(Paths.VersionsDir))
        {
            var id = Path.GetFileName(dir);
            if (File.Exists(Path.Combine(dir, id + ".json"))) list.Add(id);
        }
        return list.OrderByDescending(x => x).ToList();
    }

    public static bool IsInstalled(string versionId)
    {
        var meta = Load(versionId);
        if (meta == null) return false;
        if (meta.inheritsFrom != null && !IsInstalled(meta.inheritsFrom)) return false;
        // 至少要拿到原版 client.jar 才算装好
        return FindJarFile(versionId) != null;
    }

    public static string FindJarFile(string versionId)
    {
        var current = versionId;
        var guard = 0;
        while (!string.IsNullOrEmpty(current) && guard++ < 10)
        {
            var jar = Paths.VersionJar(current);
            if (File.Exists(jar)) return jar;
            var meta = Load(current);
            if (meta == null) return null;
            current = meta.inheritsFrom;
        }
        return null;
    }

    public static ResolvedVersion Resolve(string versionId)
    {
        var metas = new List<VersionMeta>();
        var current = versionId;
        var guard = 0;
        while (!string.IsNullOrEmpty(current) && guard++ < 16)
        {
            var meta = Load(current);
            if (meta == null) throw new FileNotFoundException($"找不到版本 {current} 的 JSON，请先安装该版本。");
            metas.Add(meta);
            current = meta.inheritsFrom;
        }

        var rv = new ResolvedVersion { Id = versionId };

        // 子在前、父在后：合并时后出现的父级只补充缺失字段
        foreach (var m in metas)
        {
            rv.Chain.Add(m.id);
            rv.MainClass ??= m.mainClass;
            if (!string.IsNullOrEmpty(m.assets)) rv.Assets = m.assets;
            rv.AssetIndex ??= m.assetIndex;
            rv.Logging ??= m.logging;
            if (rv.JavaMajor == 0 && m.javaVersion != null) rv.JavaMajor = m.javaVersion.majorVersion;
            rv.OldArguments ??= m.minecraftArguments;
            rv.Type = m.type ?? rv.Type;
            if (rv.ClientDownload == null && m.downloads?.client?.url != null)
            {
                rv.ClientDownload = m.downloads.client;
                rv.BaseVersionId = m.id;
            }
            if (rv.AssetIndex != null && string.IsNullOrEmpty(rv.Assets))
                rv.Assets = rv.AssetIndex.id;
        }

        // 参数与库按 父 → 子 顺序拼接
        for (int i = metas.Count - 1; i >= 0; i--)
        {
            var m = metas[i];
            if (m.libraries != null) rv.Libraries.AddRange(m.libraries);
            if (m.arguments?.game != null) rv.GameArgs.AddRange(m.arguments.game);
            if (m.arguments?.jvm != null) rv.JvmArgs.AddRange(m.arguments.jvm);
        }

        rv.BaseVersionId ??= versionId;
        if (rv.JavaMajor == 0) rv.JavaMajor = 8;
        if (rv.AssetIndex != null) rv.Assets = rv.AssetIndex.id ?? rv.Assets;
        return rv;
    }

    public static bool RuleAllowed(List<Rule> rules, Dictionary<string, bool> features = null)
    {
        if (rules == null || rules.Count == 0) return true;

        var allowed = false;
        foreach (var rule in rules)
        {
            var matches = true;
            if (rule.os != null)
            {
                var osName = rule.os.name;
                if (!string.IsNullOrEmpty(osName) && osName != "windows") matches = false;
                if (!string.IsNullOrEmpty(rule.os.arch) && rule.os.arch != "x64" && rule.os.arch != "x86_64") matches = false;
                if (!string.IsNullOrEmpty(rule.os.version))
                {
                    try { if (!System.Text.RegularExpressions.Regex.IsMatch(Environment.OSVersion.Version.ToString(), rule.os.version)) matches = false; }
                    catch { }
                }
            }
            if (rule.features != null)
            {
                foreach (var kv in rule.features)
                {
                    var has = features != null && features.TryGetValue(kv.Key, out var v) && v;
                    if (has != kv.Value) matches = false;
                }
            }
            if (matches) allowed = rule.action == "allow";
        }
        return allowed;
    }

    /// <summary>把 groupId:artifactId:version[:classifier] 转成 maven 相对路径。</summary>
    public static string MavenPath(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var ext = "jar";
        var at = name.IndexOf('@');
        if (at > 0) { ext = name[(at + 1)..]; name = name[..at]; }

        var parts = name.Split(':');
        if (parts.Length < 3) return null;
        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var classifier = parts.Length > 3 ? "-" + parts[3] : "";
        return $"{group}/{artifact}/{version}/{artifact}-{version}{classifier}.{ext}";
    }

    public static string LibraryRelativePath(Library lib)
    {
        if (!string.IsNullOrEmpty(lib.downloads?.artifact?.path)) return lib.downloads.artifact.path;
        return MavenPath(lib.name);
    }

    public static string LibraryUrl(Library lib)
    {
        if (!string.IsNullOrEmpty(lib.downloads?.artifact?.url)) return lib.downloads.artifact.url;
        var rel = LibraryRelativePath(lib);
        if (rel == null) return null;
        var baseUrl = string.IsNullOrEmpty(lib.url) ? "https://libraries.minecraft.net/" : lib.url;
        if (!baseUrl.EndsWith('/')) baseUrl += "/";
        return baseUrl + rel;
    }
}