using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace Winmc.Core;

/// <summary>一次服务器状态快照。</summary>
public sealed class ServerSnapshot
{
    public bool Online;
    public int Players;
    public int Max;
    public string Version = "";
    public int Latency = -1;     // TCP 往返毫秒，-1 表示没测到
    public string Note = "";
    public DateTime At = DateTime.Now;

    public string PlayerText => Online ? $"{Players}/{Max}" : "—";
    public string LatencyText => Latency < 0 ? "" : $"{Latency} ms";
    public string VersionText => string.IsNullOrEmpty(Version) ? "" : Version;

    /// <summary>给界面用的一行摘要。</summary>
    public string Summary
    {
        get
        {
            if (!Online) return string.IsNullOrEmpty(Note) ? "离线" : "离线 · " + Note;
            var parts = new List<string> { $"在线 {Players}/{Max}" };
            if (!string.IsNullOrEmpty(Version)) parts.Add(Version);
            if (Latency >= 0) parts.Add($"{Latency} ms");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// 服务器状态：用 mcsrvstat 拿在线人数和版本，再对真实 IP:端口测一次 TCP 延迟。
/// 结果缓存 45 秒，界面轮询不会把公共接口打爆。
/// </summary>
public static class ServerStatus
{
    static ServerSnapshot _cache;
    static DateTime _cacheAt = DateTime.MinValue;
    static string _cacheKey = "";
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static ServerSnapshot Last => _cache;

    public static async Task<ServerSnapshot> QueryAsync(string address, bool force = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(address)) return _cache ?? new ServerSnapshot { Note = "未配置地址" };

        var key = address.Trim();
        if (!force && _cache != null && _cacheKey == key && (DateTime.Now - _cacheAt).TotalSeconds < 45)
            return _cache;

        await Gate.WaitAsync(ct);
        try
        {
            if (!force && _cache != null && _cacheKey == key && (DateTime.Now - _cacheAt).TotalSeconds < 45)
                return _cache;

            var snap = await FetchAsync(key, ct);
            _cache = snap;
            _cacheKey = key;
            _cacheAt = DateTime.Now;
            return snap;
        }
        finally { Gate.Release(); }
    }

    static (string host, int port) Split(string address)
    {
        var idx = address.LastIndexOf(':');
        if (idx > 0 && int.TryParse(address[(idx + 1)..], out var p) && p > 0 && p < 65536)
            return (address[..idx], p);
        return (address, 25565);
    }

    static async Task<ServerSnapshot> FetchAsync(string address, CancellationToken ct)
    {
        var snap = new ServerSnapshot();
        var (host, port) = Split(address);

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            var url = $"https://api.mcsrvstat.us/3/{Uri.EscapeDataString(host)}:{port}";
            using var resp = await Net.Http.GetAsync(url, cts.Token);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;

            snap.Online = root.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("players", out var players) && players.ValueKind == JsonValueKind.Object)
            {
                if (players.TryGetProperty("online", out var po) && po.TryGetInt32(out var pv)) snap.Players = pv;
                if (players.TryGetProperty("max", out var pm) && pm.TryGetInt32(out var mv)) snap.Max = mv;
            }
            if (root.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.String)
                snap.Version = ver.GetString() ?? "";

            // 用接口返回的真实 IP:端口测延迟，能穿透 SRV 记录
            var ip = root.TryGetProperty("ip", out var ipEl) && ipEl.ValueKind == JsonValueKind.String ? ipEl.GetString() : host;
            var realPort = root.TryGetProperty("port", out var portEl) && portEl.TryGetInt32(out var rp) ? rp : port;
            if (snap.Online && !string.IsNullOrEmpty(ip))
                snap.Latency = await TcpLatencyAsync(ip, realPort, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            snap.Online = false;
            snap.Note = "状态获取失败";
            Log.Warn($"服务器状态查询失败：{ex.Message}");
        }

        return snap;
    }

    static async Task<int> TcpLatencyAsync(string host, int port, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            var sw = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, port, cts.Token);
            sw.Stop();
            return (int)sw.ElapsedMilliseconds;
        }
        catch { return -1; }
    }
}