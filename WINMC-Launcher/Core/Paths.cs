using System.IO;

namespace Winmc.Core;

/// <summary>启动器与游戏目录的统一入口。</summary>
public static class Paths
{
    public static string BaseDir { get; } = AppContext.BaseDirectory;

    /// <summary>存在 portable.flag 时，所有数据放在程序目录下。</summary>
    public static bool Portable { get; } = File.Exists(Path.Combine(BaseDir, "portable.flag"));

    public static string DataDir => Portable
        ? Path.Combine(BaseDir, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WINMCLauncher");

    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string JavaDir => Path.Combine(DataDir, "java");
    public static string EasyTierDir => Path.Combine(DataDir, "easytier");
    public static string ConfigFile => Path.Combine(DataDir, "config.json");
    public static string TempDir => Path.Combine(DataDir, "temp");

    public static string GameDir => string.IsNullOrWhiteSpace(App.Config?.GameDir)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft")
        : App.Config.GameDir;

    public static string VersionsDir => Path.Combine(GameDir, "versions");
    public static string LibrariesDir => Path.Combine(GameDir, "libraries");
    public static string AssetsDir => Path.Combine(GameDir, "assets");
    public static string ModsDir => Path.Combine(GameDir, "mods");

    public static string VersionDir(string id) => Path.Combine(VersionsDir, id);
    public static string VersionJson(string id) => Path.Combine(VersionDir(id), id + ".json");
    public static string VersionJar(string id) => Path.Combine(VersionDir(id), id + ".jar");

    public static void EnsureAll()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogDir);
        Directory.CreateDirectory(TempDir);
    }

    public static void EnsureGameDir()
    {
        Directory.CreateDirectory(GameDir);
        Directory.CreateDirectory(VersionsDir);
        Directory.CreateDirectory(LibrariesDir);
        Directory.CreateDirectory(AssetsDir);
        Directory.CreateDirectory(ModsDir);
    }
}