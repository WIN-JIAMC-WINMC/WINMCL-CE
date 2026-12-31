using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Winmc.Core;

public class SavedAccount
{
    /// <summary>账户列表里的稳定标识，旧配置没有时会在读取时补齐。</summary>
    public string Id { get; set; } = "";
    public string Type { get; set; } = "offline"; // offline / microsoft / yggdrasil
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string Server { get; set; } = "";
}

public class AppConfig
{
    // 游戏
    public string GameDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    public string SelectedVersion { get; set; } = "";
    public bool VersionIsolation { get; set; } = true;
    public string WindowMode { get; set; } = "windowed"; // windowed / fullscreen
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;

    // 节日庆祝
    /// <summary>总开关：关掉后既不弹祝福也不换壁纸。</summary>
    public bool EnableFestival { get; set; } = true;
    /// <summary>用户在祝福弹窗勾了「今天不再提示」的日期（yyyy-MM-dd）。</summary>
    public string FestivalMutedOn { get; set; } = "";

    // Java / 内存
    public string JavaPath { get; set; } = "";
    public int MaxMemoryMb { get; set; } = 4096;
    public int MinMemoryMb { get; set; } = 1024;
    public string ExtraJvmArgs { get; set; } = "";
    public string ExtraGameArgs { get; set; } = "";
    public bool AutoDownloadJava { get; set; } = true;

    // 下载
    public bool UseMirror { get; set; } = true;
    public int DownloadThreads { get; set; } = 16;

    // 账户
    public string AccountType { get; set; } = "offline";
    /// <summary>当前使用的账户在 Accounts 列表里的 Id；为空时回落到列表第一个。</summary>
    public string ActiveAccountId { get; set; } = "";
    public string PlayerName { get; set; } = "Steve";
    public string PlayerUuid { get; set; } = "";
    public string MsClientId { get; set; } = "00000000402b5328";
    public string YggdrasilServer { get; set; } = "";
    public string YggdrasilEmail { get; set; } = "";
    public List<SavedAccount> Accounts { get; set; } = new();

    // 联机
    public string EasyTierServer { get; set; } = "tcp://public.easytier.cn:11010";
    public string LastRoomName { get; set; } = "";
    public string LastRoomPassword { get; set; } = "";
    public string LastVirtualIp { get; set; } = "";

    // ---- 官网账号 / 云同步 ----
    /// <summary>官网会话 token（不是密码）。为空表示未登录，所有云功能自动停用。</summary>
    public string CloudToken { get; set; } = "";
    public string CloudUser { get; set; } = "";
    public long CloudSyncedAt { get; set; }
    /// <summary>默认服务器，留空则使用启动器内置地址。可随云端设置一起同步。</summary>
    public string DefaultServer { get; set; } = "";

    public string VersionGameDir(string versionId) =>
        VersionIsolation ? Path.Combine(Paths.VersionsDir, versionId) : GameDir;

    public string VersionModsDir(string versionId) =>
        Path.Combine(VersionGameDir(versionId), "mods");

    static readonly JsonSerializerOptions JsonOpt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(Paths.ConfigFile))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(Paths.ConfigFile), JsonOpt);
                if (cfg != null) return cfg;
            }
        }
        catch (Exception ex)
        {
            Log.Error("读取配置失败，已使用默认配置：" + ex.Message);
        }
        return new AppConfig();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Paths.ConfigFile)!);
            File.WriteAllText(Paths.ConfigFile, JsonSerializer.Serialize(this, JsonOpt));
        }
        catch (Exception ex)
        {
            Log.Error("保存配置失败：" + ex.Message);
        }
    }
}