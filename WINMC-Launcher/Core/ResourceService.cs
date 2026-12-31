using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Winmc.Core;

// ---------------- 数据模型（字段名跟 Modrinth API 对齐，方便直接反序列化） ----------------

public class ResHit
{
    public string project_id { get; set; }
    public string slug { get; set; }
    public string title { get; set; }
    public string description { get; set; }
    public string author { get; set; }
    public string icon_url { get; set; }
    public string project_type { get; set; }
    public long downloads { get; set; }
    public long follows { get; set; }
    public string latest_version { get; set; }
    public List<string> display_categories { get; set; } = new();
    public List<string> versions { get; set; } = new();

    public string SubText => string.IsNullOrEmpty(author)
        ? ResourceService.Count(downloads) + " 次下载"
        : $"{author} · {ResourceService.Count(downloads)} 次下载";

    public string CategoriesText => string.Join(" · ",
        (display_categories ?? new List<string>()).Take(2).Select(ResourceService.CatName));

    public string IconSource => string.IsNullOrWhiteSpace(icon_url) ? null : icon_url;
}

public class ResSearchResult
{
    public List<ResHit> hits { get; set; } = new();
    public int offset { get; set; }
    public int limit { get; set; }
    public int total_hits { get; set; }
}

public class ResHashes
{
    public string sha1 { get; set; }
    public string sha512 { get; set; }
}

public class ResFile
{
    public ResHashes hashes { get; set; }
    public string url { get; set; }
    public string filename { get; set; }
    public bool primary { get; set; }
    public long size { get; set; }
    public string SizeText => ResourceService.Size(size);
}

public class ResDependency
{
    public string version_id { get; set; }
    public string project_id { get; set; }
    public string dependency_type { get; set; }   // required / optional / incompatible / embedded
}

public class ResVersion
{
    public string id { get; set; }
    public string project_id { get; set; }
    public string name { get; set; }
    public string version_number { get; set; }
    public string version_type { get; set; }
    public string date_published { get; set; }
    public List<string> game_versions { get; set; } = new();
    public List<string> loaders { get; set; } = new();
    public List<ResFile> files { get; set; } = new();
    public List<ResDependency> dependencies { get; set; } = new();

    public ResFile MainFile => files?.FirstOrDefault(f => f.primary) ?? files?.FirstOrDefault();

    public string GameText => game_versions == null || game_versions.Count == 0
        ? "通用" : string.Join(", ", game_versions.Take(3)) + (game_versions.Count > 3 ? " 等" : "");

    public string LoaderText => loaders == null || loaders.Count == 0 ? "" : string.Join(" / ", loaders);

    public string LineText
    {
        get
        {
            var parts = new List<string> { version_number ?? name ?? id };
            if (!string.IsNullOrEmpty(GameText)) parts.Add(GameText);
            if (!string.IsNullOrEmpty(LoaderText)) parts.Add(LoaderText);
            return string.Join(" · ", parts);
        }
    }
}

// ---------------- 服务 ----------------

/// <summary>
/// 模组 / 整合包 / 资源包 / 光影 / 数据包的联网搜索与安装。
/// 数据源用 Modrinth 开放 API（和 PCL 下载页同一套），不需要登录、不需要密钥。
/// </summary>
public static class ResourceService
{
    const string Api = "https://api.modrinth.com/v2";

    static readonly JsonSerializerOptions Opt = new() { PropertyNameCaseInsensitive = true };

    /// <summary>下载页的分类，和 Modrinth 的 project_type 一一对应。</summary>
    public static readonly (string key, string name)[] Types =
    {
        ("mod", "模组"),
        ("modpack", "整合包"),
        ("resourcepack", "资源包"),
        ("shader", "光影"),
        ("datapack", "数据包"),
    };

    public static readonly (string key, string name)[] Sorts =
    {
        ("relevance", "相关度"),
        ("downloads", "下载最多"),
        ("follows", "收藏最多"),
        ("updated", "最近更新"),
        ("newest", "最新发布"),
    };

    public static string TypeName(string type)
    {
        foreach (var (key, name) in Types) if (key == type) return name;
        return "资源";
    }

    /// <summary>这个分类可选的加载器（Modrinth 的 categories 值）。</summary>
    public static List<(string key, string name)> LoadersFor(string type) => type switch
    {
        "mod" or "modpack" => new()
        {
            ("", "不限加载器"), ("fabric", "Fabric"), ("forge", "Forge"),
            ("neoforge", "NeoForge"), ("quilt", "Quilt")
        },
        "shader" => new() { ("", "不限加载器"), ("iris", "Iris"), ("optifine", "OptiFine"), ("canvas", "Canvas") },
        "resourcepack" => new() { ("", "不限加载器") },
        _ => new() { ("", "不限加载器") }
    };

    static string Enc(string s) => Uri.EscapeDataString(s ?? "");

    static string Facets(string type, string mc, string loader)
    {
        var groups = new List<string> { $"[\"project_type:{type}\"]" };
        if (!string.IsNullOrWhiteSpace(mc)) groups.Add($"[\"versions:{mc}\"]");
        if (!string.IsNullOrWhiteSpace(loader)) groups.Add($"[\"categories:{loader}\"]");
        return "[" + string.Join(",", groups) + "]";
    }

    static async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "WINMC-Launcher/2.4 (winmc.pages.dev)");
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await Net.Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, t.Token);
        if (!resp.IsSuccessStatusCode)
            throw new IOException($"接口返回 HTTP {(int)resp.StatusCode}（{url}）");
        return await resp.Content.ReadAsStringAsync(t.Token);
    }

    public static async Task<ResSearchResult> SearchAsync(string query, string type, string mc, string loader,
        string sort, int offset, int limit, CancellationToken ct = default)
    {
        var url = $"{Api}/search?query={Enc(query)}&index={Enc(sort)}&limit={limit}&offset={offset}" +
                  $"&facets={Enc(Facets(type, mc, loader))}";
        var json = await GetAsync(url, ct);
        var res = JsonSerializer.Deserialize<ResSearchResult>(json, Opt) ?? new ResSearchResult();
        res.hits ??= new List<ResHit>();
        foreach (var h in res.hits)
        {
            h.display_categories ??= new List<string>();
            h.versions ??= new List<string>();
        }
        return res;
    }

    public static async Task<List<ResVersion>> GetVersionsAsync(string slug, string mc, string loader,
        CancellationToken ct = default)
    {
        var url = $"{Api}/project/{Enc(slug)}/version";
        var q = new List<string>();
        if (!string.IsNullOrWhiteSpace(mc)) q.Add("game_versions=" + Enc($"[\"{mc}\"]"));
        if (!string.IsNullOrWhiteSpace(loader)) q.Add("loaders=" + Enc($"[\"{loader}\"]"));
        if (q.Count > 0) url += "?" + string.Join("&", q);

        var json = await GetAsync(url, ct);
        var list = JsonSerializer.Deserialize<List<ResVersion>>(json, Opt) ?? new List<ResVersion>();
        foreach (var v in list)
        {
            v.files ??= new List<ResFile>();
            v.game_versions ??= new List<string>();
            v.loaders ??= new List<string>();
            v.dependencies ??= new List<ResDependency>();
        }
        return list;
    }

    /// <summary>项目详情里的 body 是 Markdown，粗略清一下再给界面显示。</summary>
    public static async Task<string> GetBodyAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            var json = await GetAsync($"{Api}/project/{Enc(slug)}", ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("body", out var body)) return "";
            var text = body.GetString() ?? "";
            text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", "");            // 图片
            text = Regex.Replace(text, @"\[([^\]]*)\]\([^)]*\)", "$1");          // 链接留文字
            text = Regex.Replace(text, @"<[^>]+>", "");                          // 内嵌 HTML
            text = Regex.Replace(text, @"^#{1,6}\s*", "", RegexOptions.Multiline); // 标题符号
            text = Regex.Replace(text, @"\*\*|__|\|", "");                        // 粗体与表格竖线
            text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
            return text.Length > 2200 ? text[..2200] + "\n…" : text;
        }
        catch
        {
            return "";
        }
    }

    /// <summary>游戏本体版本列表（用于筛选下拉），只取正式版，缓存一次。</summary>
    static List<string> _gameVersions;

    public static async Task<List<string>> GetGameVersionsAsync(CancellationToken ct = default)
    {
        if (_gameVersions != null) return _gameVersions;
        var json = await GetAsync($"{Api}/tag/game_version", ct);
        using var doc = JsonDocument.Parse(json);
        var list = new List<string>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.TryGetProperty("version_type", out var t) && t.GetString() != "release") continue;
            if (el.TryGetProperty("version", out var v)) list.Add(v.GetString());
        }
        _gameVersions = list;
        return list;
    }

    /// <summary>下载要落到哪个文件夹：开了版本隔离就进 versions\&lt;版本&gt;\，否则进游戏根目录。</summary>
    public static string TargetDir(string type, string versionId)
    {
        var root = App.Config.VersionGameDir(versionId);
        return type switch
        {
            "resourcepack" => Path.Combine(root, "resourcepacks"),
            "shader" => Path.Combine(root, "shaderpacks"),
            "datapack" => Path.Combine(root, "datapacks"),
            "modpack" => Path.Combine(Paths.GameDir, "modpacks"),
            _ => Path.Combine(root, "mods")
        };
    }

    public static bool IsInstalled(string type, string versionId, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(versionId)) return false;
        try
        {
            var dir = TargetDir(type, versionId);
            return File.Exists(Path.Combine(dir, fileName));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>下载单个文件到对应目录，带 SHA1 校验；返回最终路径。</summary>
    public static async Task<string> InstallAsync(string type, string versionId, ResFile file,
        IProgress<long> percent = null, CancellationToken ct = default)
    {
        if (file == null || string.IsNullOrWhiteSpace(file.url))
            throw new IOException("这个版本没有可下载的文件。");

        var name = string.IsNullOrWhiteSpace(file.filename)
            ? Path.GetFileName(new Uri(file.url).AbsolutePath)
            : file.filename;

        var dir = TargetDir(type, versionId);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, name);

        await Net.DownloadFileAsync(file.url, target, percent, ct);

        var sha1 = file.hashes?.sha1;
        if (!string.IsNullOrWhiteSpace(sha1))
        {
            try
            {
                await using var fs = File.OpenRead(target);
                var actual = Convert.ToHexString(await SHA1.HashDataAsync(fs, ct));
                if (!string.Equals(actual, sha1, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(target);
                    throw new IOException("文件校验失败（SHA1 不一致），已删除，请重试。");
                }
            }
            catch (IOException) { throw; }
            catch { /* 校验本身出错不阻止使用 */ }
        }

        return target;
    }

    public static string ProjectUrl(string type, string slug) =>
        $"https://modrinth.com/{type}/{slug}";

    // ---------------- 小工具 ----------------

    public static string Count(long n) => n switch
    {
        >= 100_000_000 => $"{n / 100_000_000.0:F1} 亿",
        >= 10_000 => $"{n / 10_000.0:F1} 万",
        _ => n.ToString("N0")
    };

    public static string Size(long bytes) => bytes switch
    {
        <= 0 => "未知",
        >= 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024 / 1024:F1} GB",
        >= 1024 * 1024 => $"{bytes / 1024.0 / 1024:F1} MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB"
    };

    public static string CatName(string id) => id switch
    {
        "fabric" => "Fabric",
        "forge" => "Forge",
        "neoforge" => "NeoForge",
        "quilt" => "Quilt",
        "iris" => "Iris",
        "optifine" => "OptiFine",
        "optimization" => "优化",
        "adventure" => "冒险",
        "decoration" => "装饰",
        "technology" => "科技",
        "magic" => "魔法",
        "worldgen" => "地形",
        "storage" => "存储",
        "utility" => "实用",
        "library" => "前置库",
        "equipment" => "装备",
        "mobs" => "生物",
        "datapack" => "数据包",
        "realistic" => "写实",
        "fantasy" => "奇幻",
        "cartoon" => "卡通",
        "simplistic" => "简洁",
        "combat" => "战斗",
        "challenging" => "硬核",
        "kitchen-sink" => "大杂烩",
        "lightweight" => "轻量",
        _ => id
    };

    /// <summary>从版本 id 猜加载器（版本管理页用的是同一套命名）。</summary>
    public static string LoaderOf(string versionId)
    {
        var lower = (versionId ?? "").ToLowerInvariant();
        if (lower.Contains("neoforge")) return "neoforge";
        if (lower.Contains("fabric")) return "fabric";
        if (lower.Contains("quilt")) return "quilt";
        if (lower.Contains("forge")) return "forge";
        if (lower.Contains("optifine")) return "optifine";
        return "";
    }
}
