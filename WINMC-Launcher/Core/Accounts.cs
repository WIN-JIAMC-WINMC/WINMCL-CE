using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Winmc.Core;

public class AuthSession
{
    public string Name { get; set; }
    public string Uuid { get; set; }
    public string AccessToken { get; set; }
    public string UserType { get; set; } = "legacy"; // msa / mojang / legacy
    public bool IsYggdrasil { get; set; }
    public string YggdrasilServer { get; set; }
}

public static class Accounts
{
    /// <summary>离线模式 UUID：MD5("OfflinePlayer:"+name)，版本位 3。</summary>
    public static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public static AuthSession Offline()
    {
        var acc = Active;
        var name = string.IsNullOrWhiteSpace(acc?.Name) ? (string.IsNullOrWhiteSpace(App.Config.PlayerName) ? "Steve" : App.Config.PlayerName.Trim()) : acc.Name;
        var uuid = acc?.Uuid is { Length: 32 or 36 } ? acc.Uuid.Replace("-", "") : OfflineUuid(name).Replace("-", "");
        return new AuthSession
        {
            Name = name,
            Uuid = uuid,
            AccessToken = "0",
            UserType = "legacy"
        };
    }

    // ---------------- 账户列表（启动器里保存的所有登录身份） ----------------

    static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>返回全部账户，顺手补齐旧配置缺的 Id、第一个账户和当前账户。</summary>
    public static List<SavedAccount> All()
    {
        var cfg = App.Config;
        bool dirty = false;

        foreach (var a in cfg.Accounts)
        {
            if (string.IsNullOrWhiteSpace(a.Id) || cfg.Accounts.Count(x => x.Id == a.Id) > 1)
            {
                a.Id = NewId();
                dirty = true;
            }
        }

        if (cfg.Accounts.Count == 0)
        {
            var name = string.IsNullOrWhiteSpace(cfg.PlayerName) ? "Steve" : cfg.PlayerName.Trim();
            cfg.Accounts.Add(new SavedAccount { Id = NewId(), Type = "offline", Name = name, Uuid = OfflineUuid(name) });
            dirty = true;
        }

        if (string.IsNullOrWhiteSpace(cfg.ActiveAccountId) || cfg.Accounts.All(a => a.Id != cfg.ActiveAccountId))
        {
            cfg.ActiveAccountId = cfg.Accounts[0].Id;
            cfg.AccountType = cfg.Accounts[0].Type;
            dirty = true;
        }

        if (dirty) cfg.Save();
        return cfg.Accounts;
    }

    public static SavedAccount Active
    {
        get
        {
            var list = All();
            return list.FirstOrDefault(a => a.Id == App.Config.ActiveAccountId) ?? list[0];
        }
    }

    public static SavedAccount ActiveOrFirst(string type)
    {
        var active = Active;
        if (active != null && active.Type == type) return active;
        return App.Config.Accounts.FirstOrDefault(a => a.Type == type);
    }

    /// <summary>把某个账户设为当前使用的账户（下次启动游戏就用它）。</summary>
    public static void Activate(SavedAccount acc)
    {
        if (acc == null) return;
        var cfg = App.Config;
        cfg.ActiveAccountId = acc.Id;
        cfg.AccountType = acc.Type;

        if (acc.Type == "offline")
        {
            cfg.PlayerName = string.IsNullOrWhiteSpace(acc.Name) ? "Steve" : acc.Name;
            cfg.PlayerUuid = string.IsNullOrWhiteSpace(acc.Uuid) ? OfflineUuid(cfg.PlayerName) : acc.Uuid;
        }
        else if (acc.Type == "yggdrasil")
        {
            cfg.YggdrasilServer = acc.Server;
        }

        cfg.Save();
        Log.Info($"切换账户：{acc.Name}（{TypeName(acc.Type)}）");
    }

    public static SavedAccount AddOffline(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) name = "Steve";
        if (name.Length > 16) name = name[..16];

        var cfg = App.Config;
        var same = cfg.Accounts.FirstOrDefault(a => a.Type == "offline" && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (same != null)
        {
            Activate(same);
            return same;
        }

        var acc = new SavedAccount { Id = NewId(), Type = "offline", Name = name, Uuid = OfflineUuid(name) };
        cfg.Accounts.Add(acc);
        cfg.Save();
        Activate(acc);
        return acc;
    }

    public static bool Remove(SavedAccount acc)
    {
        if (acc == null) return false;
        var cfg = App.Config;
        All();
        if (cfg.Accounts.Count <= 1)
        {
            Ui.Warn("至少要留一个账户，不能全删。");
            return false;
        }
        if (!Ui.Confirm($"确定删除账户「{acc.Name}」吗？\n只删启动器里保存的登录信息，游戏存档不受影响。")) return false;

        cfg.Accounts.RemoveAll(a => a.Id == acc.Id);
        if (cfg.ActiveAccountId == acc.Id)
        {
            var next = cfg.Accounts[0];
            cfg.ActiveAccountId = next.Id;
            cfg.AccountType = next.Type;
            if (next.Type == "offline")
            {
                cfg.PlayerName = next.Name;
                cfg.PlayerUuid = next.Uuid;
            }
        }
        cfg.Save();
        Log.Info($"已删除账户：{acc.Name}");
        return true;
    }

    public static string TypeName(string type) => type switch
    {
        "microsoft" => "微软正版登录",
        "yggdrasil" => "外置登录",
        _ => "离线模式"
    };

    /// <summary>列表副标题：登录方式 + 验证来源，跟「第三方验证 / LittleSkin」一个意思。</summary>
    public static string Subtitle(SavedAccount a)
    {
        switch (a?.Type)
        {
            case "microsoft":
                return "微软正版登录 · Microsoft";
            case "yggdrasil":
                var host = "";
                var server = a.Server ?? "";
                try { host = new Uri(server.StartsWith("http") ? server : "https://" + server).Host; }
                catch { host = server; }
                return string.IsNullOrWhiteSpace(host) ? "外置登录 · Yggdrasil" : "外置登录 · " + host;
            default:
                return "离线模式 · 本地";
        }
    }

    /// <summary>头像占位用的首字：中文取首字，英文取首字母大写。</summary>
    public static string Initial(string name)
    {
        var s = (name ?? "").Trim();
        return s.Length == 0 ? "?" : s[..1].ToUpperInvariant();
    }

    // ---------------- 微软登录 ----------------
    static async Task<JsonDocument> PostFormAsync(string url, Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        using var resp = await Net.Http.PostAsync(url, content);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new IOException("微软登录失败：" + text);
        return JsonDocument.Parse(text);
    }

    static async Task<JsonDocument> PostJsonAsync(string url, object body, string bearer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        if (bearer != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
        using var resp = await Net.Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new IOException($"请求 {url} 失败：{text}");
        return JsonDocument.Parse(text);
    }

    /// <summary>
    /// 微软设备码登录。onCode 回调会拿到用户需要打开的网址和代码。
    /// </summary>
    public static async Task<AuthSession> MicrosoftLoginAsync(Action<string, string> onCode, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrWhiteSpace(App.Config.MsClientId) ? "00000000402b5328" : App.Config.MsClientId;

        using var dc = await PostFormAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",
            new() { ["client_id"] = clientId, ["scope"] = "XboxLive.signin offline_access" });

        var userCode = dc.RootElement.GetProperty("user_code").GetString();
        var deviceCode = dc.RootElement.GetProperty("device_code").GetString();
        var verifyUri = dc.RootElement.GetProperty("verification_uri").GetString();
        var interval = dc.RootElement.TryGetProperty("interval", out var itv) ? itv.GetInt32() : 5;

        onCode?.Invoke(verifyUri, userCode);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(verifyUri) { UseShellExecute = true }); } catch { }

        string msToken = null, refresh = null;
        var deadline = DateTime.Now.AddMinutes(15);
        while (DateTime.Now < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(interval, 2)), ct);
            try
            {
                using var tok = await PostFormAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
                    new()
                    {
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                        ["client_id"] = clientId,
                        ["device_code"] = deviceCode
                    });
                msToken = tok.RootElement.GetProperty("access_token").GetString();
                refresh = tok.RootElement.TryGetProperty("refresh_token", out var rf) ? rf.GetString() : null;
                break;
            }
            catch (IOException ex) when (ex.Message.Contains("authorization_pending") || ex.Message.Contains("slow_down"))
            {
                // 用户还没完成授权，继续轮询
            }
        }
        if (msToken == null) throw new TimeoutException("微软登录超时，请重新尝试。");

        var session = await XboxToMinecraftAsync(msToken);

        var cfg = App.Config;
        var acc = cfg.Accounts.FirstOrDefault(a => a.Type == "microsoft" && string.Equals(a.Name, session.Name, StringComparison.OrdinalIgnoreCase));
        if (acc == null)
        {
            acc = new SavedAccount { Id = NewId(), Type = "microsoft", Name = session.Name };
            cfg.Accounts.Add(acc);
        }
        acc.Uuid = session.Uuid;
        acc.AccessToken = session.AccessToken;
        acc.RefreshToken = refresh;
        cfg.Save();
        Activate(acc);
        return session;
    }

    public static async Task<AuthSession> RefreshMicrosoftAsync()
    {
        var acc = ActiveOrFirst("microsoft");
        if (acc == null || string.IsNullOrEmpty(acc.RefreshToken)) throw new InvalidOperationException("没有可用的微软账户，请重新登录。");

        var clientId = string.IsNullOrWhiteSpace(App.Config.MsClientId) ? "00000000402b5328" : App.Config.MsClientId;
        using var tok = await PostFormAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
            new()
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = clientId,
                ["refresh_token"] = acc.RefreshToken,
                ["scope"] = "XboxLive.signin offline_access"
            });

        var msToken = tok.RootElement.GetProperty("access_token").GetString();
        if (tok.RootElement.TryGetProperty("refresh_token", out var rf))
            acc.RefreshToken = rf.GetString();

        var session = await XboxToMinecraftAsync(msToken);
        acc.AccessToken = session.AccessToken;
        acc.Name = session.Name;
        acc.Uuid = session.Uuid;
        App.Config.Save();
        return session;
    }

    static async Task<AuthSession> XboxToMinecraftAsync(string msAccessToken)
    {
        using var xbl = await PostJsonAsync("https://user.auth.xboxlive.com/user/authenticate", new
        {
            Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + msAccessToken },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        });
        var xblToken = xbl.RootElement.GetProperty("Token").GetString();

        using var xsts = await PostJsonAsync("https://xsts.auth.xboxlive.com/xsts/authorize", new
        {
            Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT"
        });

        var xstsToken = xsts.RootElement.GetProperty("Token").GetString();
        var uhs = xsts.RootElement.GetProperty("DisplayClaims").GetProperty("xui")[0].GetProperty("uhs").GetString();

        using var mc = await PostJsonAsync("https://api.minecraftservices.com/authentication/login_with_xbox",
            new { identityToken = $"XBL3.0 x={uhs};{xstsToken}" });
        var mcToken = mc.RootElement.GetProperty("access_token").GetString();

        var req = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + mcToken);
        using var resp = await Net.Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new IOException("该微软账户没有 Minecraft: Java 版的正版资格。");
        using var profile = JsonDocument.Parse(text);

        return new AuthSession
        {
            Name = profile.RootElement.GetProperty("name").GetString(),
            Uuid = profile.RootElement.GetProperty("id").GetString(),
            AccessToken = mcToken,
            UserType = "msa"
        };
    }

    // ---------------- 外置登录（Yggdrasil） ----------------
    public static async Task<AuthSession> YggdrasilLoginAsync(string server, string email, string password, CancellationToken ct = default)
    {
        server = server.TrimEnd('/');
        var clientToken = Guid.NewGuid().ToString("N");
        using var resp = await PostJsonAsync(server + "/authserver/authenticate", new
        {
            username = email,
            password,
            clientToken,
            agent = new { name = "Minecraft", version = 1 },
            requestUser = false
        });

        var session = ReadYggdrasil(resp.RootElement, server);

        var cfg = App.Config;
        var acc = cfg.Accounts.FirstOrDefault(a => a.Type == "yggdrasil"
            && string.Equals(a.Server, server, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Name, session.Name, StringComparison.OrdinalIgnoreCase));
        if (acc == null)
        {
            acc = new SavedAccount { Id = NewId(), Type = "yggdrasil", Name = session.Name, Server = server };
            cfg.Accounts.Add(acc);
        }
        acc.Uuid = session.Uuid;
        acc.AccessToken = session.AccessToken;
        acc.Server = server;
        cfg.YggdrasilServer = server;
        cfg.Save();
        Activate(acc);
        return session;
    }

    public static async Task<AuthSession> RefreshYggdrasilAsync()
    {
        var acc = ActiveOrFirst("yggdrasil");
        if (acc == null) throw new InvalidOperationException("没有可用的外置登录账户。");

        try
        {
            using var resp = await PostJsonAsync(acc.Server.TrimEnd('/') + "/authserver/refresh",
                new { accessToken = acc.AccessToken, clientToken = Guid.NewGuid().ToString("N") });
            var session = ReadYggdrasil(resp.RootElement, acc.Server);
            acc.AccessToken = session.AccessToken;
            acc.Name = session.Name;
            acc.Uuid = session.Uuid;
            App.Config.Save();
            return session;
        }
        catch
        {
            throw new InvalidOperationException($"外置登录凭证已失效，请到设置里用 {acc.Name} 重新登录。");
        }
    }

    static AuthSession ReadYggdrasil(JsonElement root, string server)
    {
        if (root.TryGetProperty("selectedProfile", out var sp) && sp.ValueKind != JsonValueKind.Null)
        {
            return new AuthSession
            {
                Name = sp.GetProperty("name").GetString(),
                Uuid = sp.GetProperty("id").GetString(),
                AccessToken = root.GetProperty("accessToken").GetString(),
                UserType = "mojang",
                IsYggdrasil = true,
                YggdrasilServer = server
            };
        }
        throw new IOException("该账号还没有创建角色，请先在服务器官网创建角色。");
    }

    /// <summary>下载 authlib-injector（外置登录需要）。</summary>
    public static async Task<string> GetAuthlibInjectorAsync(IProgress<string> progress = null, CancellationToken ct = default)
    {
        var local = Path.Combine(Paths.DataDir, "authlib-injector.jar");
        if (File.Exists(local) && new FileInfo(local).Length > 100_000) return local;

        progress?.Report("正在下载 authlib-injector…");
        using var doc = JsonDocument.Parse(await Net.GetStringAsync("https://authlib-injector.yushi.moe/artifact/latest.json", 2, ct));
        var url = doc.RootElement.GetProperty("download_url").GetString();
        await Net.DownloadFileAsync(url, local, null, ct);
        return local;
    }

    public static async Task<AuthSession> BuildAsync(IProgress<string> progress = null, CancellationToken ct = default)
    {
        var acc = Active;
        switch (acc?.Type)
        {
            case "microsoft":
                try { return await RefreshMicrosoftAsync(); }
                catch (Exception ex)
                {
                    Log.Warn("微软账户刷新失败：" + ex.Message);
                    return Offline();
                }
            case "yggdrasil":
                try { return await RefreshYggdrasilAsync(); }
                catch (Exception ex)
                {
                    Log.Warn("外置登录刷新失败：" + ex.Message);
                    return Offline();
                }
            default:
                return Offline();
        }
    }
}