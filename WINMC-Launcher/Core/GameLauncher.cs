using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Winmc.Core;

public static class GameLauncher
{
    public static async Task<Process> LaunchAsync(string versionId, IProgress<ProgressInfo> progress, CancellationToken ct = default)
    {
        Paths.EnsureGameDir();

        progress?.Report(new ProgressInfo { Stage = "启动", Message = "检查游戏文件…" });
        if (!VersionResolver.IsInstalled(versionId))
            await VersionService.InstallAsync(versionId, progress, ct);

        var rv = VersionResolver.Resolve(versionId);

        // Java 先定下来：natives 必须按这个 JVM 的位数来挑（x64 / x86 / arm64）
        progress?.Report(new ProgressInfo { Stage = "启动", Message = $"查找 Java {rv.JavaMajor}…" });
        var java = await JavaService.EnsureAsync(rv.JavaMajor, progress, ct);
        if (java == null) throw new InvalidOperationException("没有找到可用的 Java。");
        var jvmArch = JavaService.DetectArch(java.Path);
        Log.Info($"Java 架构：{jvmArch} · {java.Path}");

        // 每次启动都补齐缺失的依赖库并解压 natives：目录可能由其它启动器创建而文件不全
        try { await VersionService.EnsureLibrariesAsync(rv, progress, ct, jvmArch); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Warn("补齐依赖库失败，继续启动：" + ex.Message); }

        // 资源文件同理：缺文件会导致游戏启动后崩溃
        try { await VersionService.EnsureAssetsAsync(rv, progress, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Warn("补齐资源文件失败，继续启动：" + ex.Message); }
        var gameDir = App.Config.VersionGameDir(versionId);
        var modsDir = Path.Combine(gameDir, "mods");
        Directory.CreateDirectory(gameDir);
        Directory.CreateDirectory(modsDir);

        // 账户
        var session = await Accounts.BuildAsync(new Progress<string>(msg =>
            progress?.Report(new ProgressInfo { Stage = "账户", Message = msg })), ct);

        // 依赖与 classpath
        var classpath = new List<string>();
        var jar = VersionResolver.FindJarFile(versionId) ?? Paths.VersionJar(rv.BaseVersionId);
        if (!File.Exists(jar)) throw new FileNotFoundException("找不到游戏主程序 jar，请重新安装该版本。");
        classpath.Add(jar);

        foreach (var lib in rv.Libraries)
        {
            if (!VersionResolver.RuleAllowed(lib.rules)) continue;
            if (lib.name != null && lib.name.Contains(":natives-")) continue;
            var rel = VersionResolver.LibraryRelativePath(lib);
            if (rel == null) continue;
            var path = Path.Combine(Paths.LibrariesDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path) && !classpath.Contains(path)) classpath.Add(path);
        }

        var nativesDir = Path.Combine(Paths.VersionDir(versionId), "natives");
        Directory.CreateDirectory(nativesDir);
        foreach (var sub in new[] { "java", "jna", "lwjgl", "netty" })
            Directory.CreateDirectory(Path.Combine(nativesDir, sub));

        var args = new List<string>();
        args.Add($"-Xmx{Math.Max(App.Config.MaxMemoryMb, 512)}M");
        args.Add($"-Xms{Math.Max(App.Config.MinMemoryMb, 256)}M");

        if (!string.IsNullOrWhiteSpace(App.Config.ExtraJvmArgs))
            args.AddRange(SplitArgs(App.Config.ExtraJvmArgs));

        // 外置登录注入
        if (session.IsYggdrasil && !string.IsNullOrEmpty(session.YggdrasilServer))
        {
            var injector = await Accounts.GetAuthlibInjectorAsync(
                new Progress<string>(m => progress?.Report(new ProgressInfo { Stage = "账户", Message = m })), ct);
            args.Add($"-javaagent:{injector}={session.YggdrasilServer}");
            args.Add("-Dauthlibinjector.side=client");
        }

        var jvmArgs = new List<string>();
        if (rv.JvmArgs.Count > 0)
            AppendArgumentEntries(rv.JvmArgs, jvmArgs, null);
        else
            jvmArgs.AddRange(new[]
            {
                "-Djava.library.path=" + nativesDir,
                "-Dminecraft.launcher.brand=WINMC",
                "-Dminecraft.launcher.version=1.0.0"
            });

        args.AddRange(jvmArgs);

        var cpString = string.Join(";", classpath);
        bool hasClasspathArg = jvmArgs.Any(a => a == "-cp" || a == "-classpath" || a == "${classpath}");
        if (!hasClasspathArg)
        {
            args.Add("-cp");
            args.Add(cpString);
        }
        args.Add(rv.MainClass);

        // 游戏参数
        var gameArgs = new List<string>();
        if (rv.GameArgs.Count > 0)
            AppendArgumentEntries(rv.GameArgs, gameArgs, new Dictionary<string, bool> { ["is_demo_user"] = false, ["has_custom_resolution"] = true });
        else if (!string.IsNullOrEmpty(rv.OldArguments))
            gameArgs.AddRange(SplitArgs(rv.OldArguments));

        if (!string.IsNullOrWhiteSpace(App.Config.ExtraGameArgs))
            gameArgs.AddRange(SplitArgs(App.Config.ExtraGameArgs));

        var placeholders = BuildPlaceholders(versionId, rv, session, gameDir, jar, nativesDir, cpString);
        args.AddRange(gameArgs.Select(a => Replace(a, placeholders)));

        // 处理 jvm 参数中的占位符
        for (int i = 0; i < args.Count; i++) args[i] = Replace(args[i], placeholders);

        // 确保 java.library.path 存在
        if (!args.Any(a => a.StartsWith("-Djava.library.path")))
            args.Insert(0, "-Djava.library.path=" + nativesDir);

        // LWJGL 自己的搜索路径也补上：Sodium 等模组在 preLaunch 里加载 dll 时优先看这个
        var javaNatives = Path.Combine(nativesDir, "java");
        if (!args.Any(a => a.StartsWith("-Dorg.lwjgl.librarypath")))
            args.Insert(0, "-Dorg.lwjgl.librarypath=" + javaNatives + ";" + nativesDir);

        var psi = new ProcessStartInfo(java.Path)
        {
            WorkingDirectory = gameDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        // 把 natives 放进 PATH：dll 之间的互相依赖（shaderc、spirv-cross 等）也能找到
        var pathKey = psi.Environment.Keys.FirstOrDefault(k => k.Equals("Path", StringComparison.OrdinalIgnoreCase)) ?? "Path";
        var oldPath = psi.Environment.TryGetValue(pathKey, out var pv) ? pv : "";
        psi.Environment[pathKey] = javaNatives + ";" + nativesDir + ";" + oldPath;

        var cmdline = java.Path + " " + string.Join(" ", args.Select(QuoteForLog));
        Log.Info("启动命令：" + cmdline);
        progress?.Report(new ProgressInfo { Stage = "启动", Message = $"{session.Name} 正在进入游戏…" });

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) Log.Write("GAME", e.Data, false); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Write("GAME", e.Data, true); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    static string QuoteForLog(string s) => s.Contains(' ') ? $"\"{s}\"" : s;

    static Dictionary<string, string> BuildPlaceholders(string versionId, ResolvedVersion rv, AuthSession session,
        string gameDir, string jar, string nativesDir, string cpString)
    {
        var resW = App.Config.WindowWidth;
        var resH = App.Config.WindowHeight;
        return new Dictionary<string, string>
        {
            ["auth_player_name"] = session.Name,
            ["version_name"] = versionId,
            ["game_directory"] = gameDir,
            ["assets_root"] = Paths.AssetsDir,
            ["game_assets"] = Path.Combine(Paths.AssetsDir, "virtual", rv.Assets ?? "legacy"),
            ["assets_index_name"] = rv.Assets ?? "legacy",
            ["auth_uuid"] = session.Uuid,
            ["auth_access_token"] = session.AccessToken,
            ["auth_session"] = $"token:{session.AccessToken}:{session.Uuid}",
            ["user_type"] = session.UserType,
            ["version_type"] = rv.Type ?? "release",
            ["user_properties"] = "{}",
            ["clientid"] = "",
            ["auth_xuid"] = "",
            ["resolution_width"] = resW.ToString(),
            ["resolution_height"] = resH.ToString(),
            ["library_directory"] = Paths.LibrariesDir,
            ["classpath_separator"] = ";",
            ["classpath"] = cpString,
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = "WINMC",
            ["launcher_version"] = "1.0.0",
            ["primary_jar"] = jar,
            ["quickPlayPath"] = "",
            ["quickPlaySingleplayer"] = "",
            ["quickPlayMultiplayer"] = "",
            ["quickPlayRealms"] = ""
        };
    }

    static string Replace(string s, Dictionary<string, string> map)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains("${")) return s;
        foreach (var kv in map) s = s.Replace("${" + kv.Key + "}", kv.Value ?? "");
        return s;
    }

    static void AppendArgumentEntries(List<JsonElement> entries, List<string> target, Dictionary<string, bool> features)
    {
        foreach (var entry in entries)
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                target.Add(entry.GetString());
            }
            else if (entry.ValueKind == JsonValueKind.Object)
            {
                var rules = entry.TryGetProperty("rules", out var r) ? JsonSerializer.Deserialize<List<Rule>>(r.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) : null;
                if (!VersionResolver.RuleAllowed(rules, features)) continue;

                if (entry.TryGetProperty("value", out var v))
                {
                    if (v.ValueKind == JsonValueKind.String) target.Add(v.GetString());
                    else if (v.ValueKind == JsonValueKind.Array)
                        foreach (var x in v.EnumerateArray()) target.Add(x.GetString());
                }
            }
        }
    }

    /// <summary>按空格切分参数，支持双引号包裹。</summary>
    public static List<string> SplitArgs(string raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;

        var sb = new StringBuilder();
        bool inQuote = false;
        foreach (var c in raw)
        {
            if (c == '"') { inQuote = !inQuote; continue; }
            if (char.IsWhiteSpace(c) && !inQuote)
            {
                if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            else sb.Append(c);
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }
}