using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Winmc.Core;

public sealed class CloudUser
{
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string McName { get; set; } = "";
    public long CreatedAt { get; set; }
}

/// <summary>
/// 官网账号（winmc.pages.dev）客户端。
/// 只同步配置项，绝不上传微软令牌、外置登录密码或任何账号凭据。
/// 未登录时所有方法都不会被调用，启动器行为与以前完全一致。
/// </summary>
public static class CloudAccount
{
    public const string ApiBase = "https://winmc.pages.dev";
    public const string RegisterUrl = ApiBase + "/account.html";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static bool IsLoggedIn => !string.IsNullOrEmpty(App.Config?.CloudToken);

    static HttpRequestMessage Req(HttpMethod method, string path, object body = null, bool auth = true)
    {
        var req = new HttpRequestMessage(method, ApiBase + path);
        if (auth && IsLoggedIn)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", App.Config.CloudToken);
        if (body != null)
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return req;
    }

    static async Task<JsonElement> SendAsync(HttpRequestMessage req, CancellationToken ct = default)
    {
        using (req)
        {
            using var resp = await Http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); }
            catch { throw new InvalidOperationException($"服务器返回异常（HTTP {(int)resp.StatusCode}）"); }

            using (doc)
            {
                var root = doc.RootElement;
                if (!resp.IsSuccessStatusCode)
                {
                    var msg = root.TryGetProperty("error", out var e) ? e.GetString() : $"请求失败（HTTP {(int)resp.StatusCode}）";
                    if ((int)resp.StatusCode == 401 && IsLoggedIn)
                    {
                        // 云端会话失效（改过密码或过期），本地直接回到未登录状态
                        App.Config.CloudToken = "";
                        App.Config.CloudUser = "";
                        App.Config.Save();
                    }
                    throw new InvalidOperationException(msg);
                }
                return root.Clone();
            }
        }
    }

    static CloudUser ReadUser(JsonElement root)
    {
        var u = root.GetProperty("user");
        return new CloudUser
        {
            Username = u.TryGetProperty("username", out var n) ? n.GetString() ?? "" : "",
            Email = u.TryGetProperty("email", out var m) ? m.GetString() ?? "" : "",
            McName = u.TryGetProperty("mcName", out var mc) ? mc.GetString() ?? "" : "",
            CreatedAt = u.TryGetProperty("createdAt", out var c) ? c.GetInt64() : 0,
        };
    }

    static CloudUser ApplyUser(JsonElement root)
    {
        var user = ReadUser(root);
        App.Config.CloudUser = user.Username;
        App.Config.Save();
        return user;
    }

    public static async Task<CloudUser> LoginAsync(string username, string password)
    {
        var root = await SendAsync(Req(HttpMethod.Post, "/api/auth/login", new { username, password }, false));
        App.Config.CloudToken = root.GetProperty("token").GetString() ?? "";
        App.Config.Save();
        Log.Info("已登录官网账号");
        return ApplyUser(root);
    }

    public static async Task<CloudUser> RegisterAsync(string username, string password, string email = "", string mcName = "")
    {
        var root = await SendAsync(Req(HttpMethod.Post, "/api/auth/register", new { username, password, email, mcName }, false));
        App.Config.CloudToken = root.GetProperty("token").GetString() ?? "";
        App.Config.Save();
        Log.Info("已注册并登录官网账号");
        return ApplyUser(root);
    }

    public static async Task<CloudUser> MeAsync()
    {
        var root = await SendAsync(Req(HttpMethod.Get, "/api/auth/me"));
        return ApplyUser(root);
    }

    public static async Task LogoutAsync()
    {
        try { await SendAsync(Req(HttpMethod.Post, "/api/auth/logout", new { })); }
        catch { /* 网络不通也要允许本地退出 */ }
        App.Config.CloudToken = "";
        App.Config.CloudUser = "";
        App.Config.Save();
        Log.Info("已退出官网账号");
    }

    // ---------------- 设置同步 ----------------

    static readonly string[] SyncKeys =
    {
        "SelectedVersion", "VersionIsolation", "WindowMode", "WindowWidth", "WindowHeight",
        "MaxMemoryMb", "MinMemoryMb", "ExtraJvmArgs", "ExtraGameArgs",
        "UseMirror", "AutoDownloadJava", "DownloadThreads",
        "EnableFestival", "PlayerName", "DefaultServer",
    };

    public static Dictionary<string, object> ExportSettings(AppConfig cfg) => new()
    {
        ["SelectedVersion"] = cfg.SelectedVersion ?? "",
        ["VersionIsolation"] = cfg.VersionIsolation,
        ["WindowMode"] = cfg.WindowMode ?? "windowed",
        ["WindowWidth"] = cfg.WindowWidth,
        ["WindowHeight"] = cfg.WindowHeight,
        ["MaxMemoryMb"] = cfg.MaxMemoryMb,
        ["MinMemoryMb"] = cfg.MinMemoryMb,
        ["ExtraJvmArgs"] = cfg.ExtraJvmArgs ?? "",
        ["ExtraGameArgs"] = cfg.ExtraGameArgs ?? "",
        ["UseMirror"] = cfg.UseMirror,
        ["AutoDownloadJava"] = cfg.AutoDownloadJava,
        ["DownloadThreads"] = cfg.DownloadThreads,
        ["EnableFestival"] = cfg.EnableFestival,
        ["PlayerName"] = cfg.PlayerName ?? "",
        ["DefaultServer"] = cfg.DefaultServer ?? "",
        // GameDir / JavaPath 与具体机器有关，故意不同步
    };

    public static int ImportSettings(AppConfig cfg, JsonElement settings)
    {
        int applied = 0;

        string Str(string key, string current)
        {
            if (settings.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
            {
                applied++;
                return v.GetString() ?? current;
            }
            return current;
        }

        int Num(string key, int current, int min, int max)
        {
            if (settings.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n))
            {
                applied++;
                return Math.Clamp(n, min, max);
            }
            return current;
        }

        bool Bool(string key, bool current)
        {
            if (settings.TryGetProperty(key, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
            {
                applied++;
                return v.GetBoolean();
            }
            return current;
        }

        cfg.SelectedVersion = Str("SelectedVersion", cfg.SelectedVersion);
        cfg.VersionIsolation = Bool("VersionIsolation", cfg.VersionIsolation);
        cfg.WindowMode = Str("WindowMode", cfg.WindowMode);
        cfg.WindowWidth = Num("WindowWidth", cfg.WindowWidth, 640, 7680);
        cfg.WindowHeight = Num("WindowHeight", cfg.WindowHeight, 480, 4320);
        cfg.MaxMemoryMb = Num("MaxMemoryMb", cfg.MaxMemoryMb, 512, 65536);
        cfg.MinMemoryMb = Num("MinMemoryMb", cfg.MinMemoryMb, 256, 65536);
        cfg.ExtraJvmArgs = Str("ExtraJvmArgs", cfg.ExtraJvmArgs);
        cfg.ExtraGameArgs = Str("ExtraGameArgs", cfg.ExtraGameArgs);
        cfg.UseMirror = Bool("UseMirror", cfg.UseMirror);
        cfg.AutoDownloadJava = Bool("AutoDownloadJava", cfg.AutoDownloadJava);
        cfg.DownloadThreads = Num("DownloadThreads", cfg.DownloadThreads, 1, 64);
        cfg.EnableFestival = Bool("EnableFestival", cfg.EnableFestival);
        cfg.PlayerName = Str("PlayerName", cfg.PlayerName);
        cfg.DefaultServer = Str("DefaultServer", cfg.DefaultServer);

        _ = SyncKeys; // 字段清单见上，便于对照服务端文档
        return applied;
    }

    public static async Task<DateTimeOffset> UploadSettingsAsync()
    {
        var payload = new { settings = ExportSettings(App.Config) };
        var root = await SendAsync(Req(HttpMethod.Put, "/api/sync/settings", payload));
        var at = root.GetProperty("updatedAt").GetInt64();
        App.Config.CloudSyncedAt = at;
        App.Config.Save();
        Log.Info("设置已上传到云端");
        return DateTimeOffset.FromUnixTimeSeconds(at);
    }

    /// <summary>拉取云端设置并应用到本地，返回云端更新时间。</summary>
    public static async Task<(DateTimeOffset At, int Applied)> PullSettingsAsync()
    {
        var root = await SendAsync(Req(HttpMethod.Get, "/api/sync/settings"));
        var at = root.TryGetProperty("updatedAt", out var a) ? a.GetInt64() : 0;
        var applied = 0;
        if (root.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object)
            applied = ImportSettings(App.Config, s);

        App.Config.CloudSyncedAt = at;
        App.Config.Save();
        Log.Info($"已从云端拉取设置（{applied} 项）");
        return (DateTimeOffset.FromUnixTimeSeconds(at), applied);
    }

    /// <summary>当前启动器品牌名，直接取进程程序集名（WINMC-Launcher / LV999-Launcher 等）。</summary>
    public static string Brand => AppDomain.CurrentDomain.FriendlyName;

    /// <summary>启动器版本，取可执行文件版本号的主次版本（2.1.0.0 → 2.1）。</summary>
    public static string LauncherVersion
    {
        get
        {
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(path))
                {
                    var fv = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                    var v = fv.FileVersion ?? "";
                    var parts = v.Split('.');
                    if (parts.Length >= 2) return parts[0] + "." + parts[1];
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
            catch { /* 版本号读失败不影响反馈 */ }
            var asm = typeof(CloudAccount).Assembly.GetName().Version;
            return asm == null ? "" : $"{asm.Major}.{asm.Minor}";
        }
    }

    /// <summary>提交一条反馈，返回反馈编号。未登录也能提交（匿名）。</summary>
    public static async Task<long> SendFeedbackAsync(string category, string content, string contact)
    {
        var root = await SendAsync(Req(HttpMethod.Post, "/api/feedback", new
        {
            category,
            content,
            contact,
            brand = Brand,
            version = LauncherVersion,
            page = "launcher",
        }));
        return root.TryGetProperty("id", out var id) ? id.GetInt64() : 0;
    }

    // ---------------- 绑定游戏角色 ----------------

    public sealed class GameBinding
    {
        public string Kind { get; set; } = "";
        public string PlayerName { get; set; } = "";
        public string Uuid { get; set; } = "";
        public string Server { get; set; } = "";
        public bool Verified { get; set; }
        public long UpdatedAt { get; set; }

        public string KindText => Kind switch
        {
            "microsoft" => "微软正版",
            "yggdrasil" => "外置登录",
            "offline" => "离线账户",
            _ => Kind,
        };
    }

    static GameBinding ReadBinding(JsonElement root)
    {
        if (!root.TryGetProperty("binding", out var b) || b.ValueKind != JsonValueKind.Object) return null;
        return new GameBinding
        {
            Kind = b.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "",
            PlayerName = b.TryGetProperty("playerName", out var n) ? n.GetString() ?? "" : "",
            Uuid = b.TryGetProperty("uuid", out var u) ? u.GetString() ?? "" : "",
            Server = b.TryGetProperty("server", out var s) ? s.GetString() ?? "" : "",
            Verified = b.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True,
            UpdatedAt = b.TryGetProperty("updatedAt", out var t) ? t.GetInt64() : 0,
        };
    }

    public static async Task<GameBinding> GetGameBindingAsync()
    {
        var root = await SendAsync(Req(HttpMethod.Get, "/api/bind/game"));
        return ReadBinding(root);
    }

    public static async Task<GameBinding> BindCurrentGameAsync()
    {
        var (kind, name, uuid, server) = CurrentGameAccount();
        var root = await SendAsync(Req(HttpMethod.Post, "/api/bind/game", new
        {
            kind, playerName = name, uuid, server,
        }));
        var b = ReadBinding(root);
        Log.Info($"已绑定游戏角色：{name}（{kind}）");
        return b;
    }

    public static async Task UnbindGameAsync()
    {
        await SendAsync(Req(HttpMethod.Delete, "/api/bind/game"));
        Log.Info("已解除游戏角色绑定");
    }

    /// <summary>取启动器当前正在用的游戏账户（类型、昵称、UUID、验证服务器）。</summary>
    public static (string Kind, string Name, string Uuid, string Server) CurrentGameAccount()
    {
        var cfg = App.Config;
        if (string.Equals(cfg.AccountType, "microsoft", StringComparison.OrdinalIgnoreCase))
        {
            var acc = cfg.Accounts?.FirstOrDefault(a => a.Type == "microsoft");
            if (acc != null && !string.IsNullOrWhiteSpace(acc.Name))
                return ("microsoft", acc.Name, (acc.Uuid ?? "").Replace("-", ""), "");
        }
        if (string.Equals(cfg.AccountType, "yggdrasil", StringComparison.OrdinalIgnoreCase))
        {
            var acc = cfg.Accounts?.FirstOrDefault(a => a.Type == "yggdrasil");
            if (acc != null && !string.IsNullOrWhiteSpace(acc.Name))
                return ("yggdrasil", acc.Name, (acc.Uuid ?? "").Replace("-", ""), acc.Server ?? cfg.YggdrasilServer ?? "");
        }
        var offlineName = string.IsNullOrWhiteSpace(cfg.PlayerName) ? "Steve" : cfg.PlayerName.Trim();
        var offlineUuid = (cfg.PlayerUuid is { Length: 32 or 36 }
            ? cfg.PlayerUuid.Replace("-", "")
            : Accounts.OfflineUuid(offlineName).Replace("-", ""));
        return ("offline", offlineName, offlineUuid.ToLowerInvariant(), "");
    }

    /// <summary>下载完成后静默上报，失败不影响启动器本身。</summary>
    public static async void RecordDownload(string pkg)
    {
        if (!IsLoggedIn || string.IsNullOrWhiteSpace(pkg)) return;
        try
        {
            await SendAsync(Req(HttpMethod.Post, "/api/sync/downloads", new { pkg, brand = Brand }));
        }
        catch (Exception ex)
        {
            Log.Warn("下载记录上报失败（不影响使用）：" + ex.Message);
        }
    }

    public static string LastSyncText()
    {
        if (App.Config.CloudSyncedAt <= 0) return "还没有同步过";
        var t = DateTimeOffset.FromUnixTimeSeconds(App.Config.CloudSyncedAt).ToLocalTime();
        return "上次同步 " + t.ToString("yyyy-MM-dd HH:mm");
    }
}
