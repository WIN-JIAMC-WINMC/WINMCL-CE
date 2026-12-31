using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Winmc.Core;

public class ModItem
{
    public string Name { get; set; }
    public string Version { get; set; }
    public string Loader { get; set; }
    public string FileName { get; set; }
    public string FullPath { get; set; }
    public bool Enabled { get; set; }
    public long Size { get; set; }
    public string SizeText => Size > 1024 * 1024 ? $"{Size / 1024.0 / 1024.0:F1} MB" : $"{Size / 1024} KB";
    public string StatusText => Enabled ? "已启用" : "已禁用";
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string SubText => string.Join(" · ", new[] { Loader, Version, SizeText }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
}

public static class ModService
{
    public static List<ModItem> Scan(string modsDir)
    {
        var list = new List<ModItem>();
        if (!Directory.Exists(modsDir)) return list;

        foreach (var file in Directory.GetFiles(modsDir, "*.jar*"))
        {
            var name = Path.GetFileName(file);
            if (!name.EndsWith(".jar") && !name.EndsWith(".jar.disabled")) continue;

            var enabled = name.EndsWith(".jar");
            var item = new ModItem
            {
                FileName = name,
                FullPath = file,
                Enabled = enabled,
                Size = new FileInfo(file).Length
            };

            try { ReadMeta(file, item); } catch { }

            if (string.IsNullOrEmpty(item.Name))
                item.Name = Path.GetFileNameWithoutExtension(name.Replace(".disabled", ""));
            if (string.IsNullOrEmpty(item.Version)) item.Version = "未知版本";
            if (string.IsNullOrEmpty(item.Loader)) item.Loader = GuessLoader(name);

            list.Add(item);
        }

        return list.OrderByDescending(m => m.Enabled).ThenBy(m => m.Name).ToList();
    }

    static string GuessLoader(string fileName)
    {
        if (fileName.Contains("fabric", StringComparison.OrdinalIgnoreCase)) return "Fabric";
        if (fileName.Contains("forge", StringComparison.OrdinalIgnoreCase)) return "Forge";
        return "";
    }

    static void ReadMeta(string path, ModItem item)
    {
        using var zip = ZipFile.OpenRead(path);

        var fabric = zip.GetEntry("fabric.mod.json");
        if (fabric != null)
        {
            using var s = fabric.Open();
            using var doc = JsonDocument.Parse(s);
            var root = doc.RootElement;
            item.Loader = "Fabric";
            if (root.TryGetProperty("name", out var n)) item.Name = n.GetString();
            if (root.TryGetProperty("version", out var v))
                item.Version = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
            return;
        }

        var quilt = zip.GetEntry("quilt.mod.json");
        if (quilt != null)
        {
            using var s = quilt.Open();
            using var doc = JsonDocument.Parse(s);
            if (doc.RootElement.TryGetProperty("quilt_loader", out var ql))
            {
                item.Loader = "Quilt";
                if (ql.TryGetProperty("version", out var v)) item.Version = v.ToString();
                if (ql.TryGetProperty("metadata", out var md) && md.TryGetProperty("name", out var n))
                    item.Name = n.GetString();
            }
            return;
        }

        var toml = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
        if (toml != null)
        {
            using var reader = new StreamReader(toml.Open());
            var text = reader.ReadToEnd();
            item.Loader = zip.GetEntry("META-INF/neoforge.mods.toml") != null ? "NeoForge" : "Forge";
            item.Name = Match(text, "displayName") ?? Match(text, "modId");
            item.Version = Match(text, "version");
            return;
        }

        var mcmod = zip.GetEntry("mcmod.info");
        if (mcmod != null)
        {
            using var s = mcmod.Open();
            using var doc = JsonDocument.Parse(s);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                var first = doc.RootElement[0];
                item.Loader = "Forge";
                if (first.TryGetProperty("name", out var n)) item.Name = n.GetString();
                if (first.TryGetProperty("version", out var v)) item.Version = v.GetString();
            }
        }
    }

    static string Match(string text, string key)
    {
        var m = Regex.Match(text, $@"^\s*{key}\s*=\s*[""']([^""']+)[""']", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static void Toggle(ModItem item)
    {
        var dir = Path.GetDirectoryName(item.FullPath);
        if (dir == null) return;

        if (item.Enabled)
        {
            var target = item.FullPath + ".disabled";
            if (File.Exists(target)) File.Delete(target);
            File.Move(item.FullPath, target);
            item.FullPath = target;
            item.FileName = Path.GetFileName(target);
            item.Enabled = false;
        }
        else
        {
            var target = item.FullPath[..^".disabled".Length];
            if (File.Exists(target)) File.Delete(target);
            File.Move(item.FullPath, target);
            item.FullPath = target;
            item.FileName = Path.GetFileName(target);
            item.Enabled = true;
        }
    }

    public static void Delete(ModItem item)
    {
        if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
    }

    public static List<string> Import(IEnumerable<string> files, string modsDir)
    {
        Directory.CreateDirectory(modsDir);
        var added = new List<string>();
        foreach (var f in files)
        {
            if (!f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(modsDir, Path.GetFileName(f));
            var i = 1;
            while (File.Exists(target))
            {
                target = Path.Combine(modsDir,
                    $"{Path.GetFileNameWithoutExtension(f)} ({i++}){Path.GetExtension(f)}");
            }
            File.Copy(f, target);
            added.Add(target);
        }
        return added;
    }
}