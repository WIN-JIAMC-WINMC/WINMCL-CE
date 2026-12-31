using System.IO;
using System.Net;
using System.Net.Http;

namespace Winmc.Core;

/// <summary>统一的 HTTP 访问：自动走 BMCLAPI 镜像、失败回退官方源、带重试。</summary>
public static class Net
{
    public static readonly HttpClient Http;

    static Net()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 64
        };
        Http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("WINMCLauncher/1.0");
    }

    /// <summary>单次请求的超时控制：避免连接卡死时整轮下载被拖住。</summary>
    static CancellationTokenSource Timeout(CancellationToken ct, int seconds)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    public static string Mirror(string url)
    {
        if (string.IsNullOrEmpty(url)) return url;
        if (App.Config == null || !App.Config.UseMirror) return url;

        return url
            .Replace("https://piston-meta.mojang.com", "https://bmclapi2.bangbang93.com")
            .Replace("https://launchermeta.mojang.com", "https://bmclapi2.bangbang93.com")
            .Replace("https://launcher.mojang.com", "https://bmclapi2.bangbang93.com")
            .Replace("https://piston-data.mojang.com", "https://bmclapi2.bangbang93.com")
            .Replace("https://resources.download.minecraft.net", "https://bmclapi2.bangbang93.com/assets")
            .Replace("https://libraries.minecraft.net", "https://bmclapi2.bangbang93.com/maven")
            .Replace("https://files.minecraftforge.net/maven", "https://bmclapi2.bangbang93.com/maven")
            .Replace("https://maven.fabricmc.net", "https://bmclapi2.bangbang93.com/maven")
            .Replace("https://meta.fabricmc.net", "https://bmclapi2.bangbang93.com/fabric-meta")
            .Replace("https://meta.quiltmc.org", "https://bmclapi2.bangbang93.com/quilt-meta");
    }

    static IEnumerable<string> Candidates(string url)
    {
        var mirrored = Mirror(url);
        if (mirrored != url) yield return mirrored;
        yield return url;
    }

    public static async Task<string> GetStringAsync(string url, int retry = 3, CancellationToken ct = default)
    {
        Exception last = null;
        for (int i = 0; i < retry; i++)
        {
            foreach (var u in Candidates(url))
            {
                try
                {
                    using var t = Timeout(ct, 30);
                    using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseContentRead, t.Token);
                    if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {u}");
                    return await resp.Content.ReadAsStringAsync(t.Token);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { last = ex; }
            }
            await Task.Delay(400 * (i + 1), ct);
        }
        throw new IOException($"请求失败：{url}\n{last?.Message}");
    }

    public static async Task<byte[]> GetBytesAsync(string url, int retry = 3, CancellationToken ct = default)
    {
        Exception last = null;
        for (int i = 0; i < retry; i++)
        {
            foreach (var u in Candidates(url))
            {
                try
                {
                    using var t = Timeout(ct, 60);
                    using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseContentRead, t.Token);
                    if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {u}");
                    return await resp.Content.ReadAsByteArrayAsync(t.Token);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { last = ex; }
            }
            await Task.Delay(400 * (i + 1), ct);
        }
        throw new IOException($"下载失败：{url}\n{last?.Message}");
    }

    /// <summary>下载到本地文件，先写 .tmp 再原子替换，避免半截文件。</summary>
    public static async Task DownloadFileAsync(string url, string localPath, IProgress<long> progress = null,
        CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        Exception last = null;
        for (int i = 0; i < 3; i++)
        {
            foreach (var u in Candidates(url))
            {
                var tmp = localPath + ".tmp";
                try
                {
                    using var headerTimeout = Timeout(ct, 30);
                    using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, headerTimeout.Token);
                    if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                    var total = resp.Content.Headers.ContentLength ?? -1;
                    long done = 0;
                    await using (var src = await resp.Content.ReadAsStreamAsync(headerTimeout.Token))
                    await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        while (true)
                        {
                            // 单次读取 60 秒没数据即视为连接卡死，换下一个地址重试
                            using var readTimeout = Timeout(ct, 60);
                            var read = await src.ReadAsync(buffer, readTimeout.Token);
                            if (read <= 0) break;
                            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                            done += read;
                            if (progress != null && total > 0) progress.Report(done * 100 / total);
                        }
                        await dst.FlushAsync(ct);
                    }
                    if (File.Exists(localPath)) File.Delete(localPath);
                    File.Move(tmp, localPath);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                    try { if (File.Exists(localPath + ".tmp")) File.Delete(localPath + ".tmp"); } catch { }
                }
            }
            await Task.Delay(400 * (i + 1), ct);
        }
        throw new IOException($"下载失败：{Path.GetFileName(localPath)}\n{last?.Message}");
    }
}