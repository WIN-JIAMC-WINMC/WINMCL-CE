using System.IO;
using System.IO.Compression;

namespace Winmc.Core;

/// <summary>投影文件（.litematic / .schematic / .schem）的只读解析：只取尺寸、方块统计和作者，不动原文件。</summary>
public static class Schematic
{
    public record BlockStat(string Name, int Count);

    public record Info(
        string FilePath,
        string Name,
        string Author,
        string Format,
        int SizeX,
        int SizeY,
        int SizeZ,
        long Total,
        long FileBytes,
        DateTime Modified,
        List<BlockStat> Top,
        string Error);

    static readonly string[] Exts = { ".litematic", ".schematic", ".schem" };

    public static bool IsSchematic(string path) =>
        Exts.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>常见投影目录：.minecraft/schematics，以及各版本独立目录下的 schematics。</summary>
    public static IEnumerable<string> RootDirs()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Candidates())
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var full = dir;
            try { full = Path.GetFullPath(dir); } catch { }
            if (seen.Add(full) && Directory.Exists(full)) yield return full;
        }
    }

    static IEnumerable<string> Candidates()
    {
        var game = Paths.GameDir;
        yield return Path.Combine(game, "schematics");
        yield return Path.Combine(game, "config", "litematica", "schematics");
        yield return Path.Combine(game, "schematic");
        yield return Paths.DataDir;

        if (Directory.Exists(Paths.VersionsDir))
        {
            foreach (var v in Directory.EnumerateDirectories(Paths.VersionsDir))
            {
                yield return Path.Combine(v, "schematics");
                yield return Path.Combine(v, "config", "litematica", "schematics");
                yield return Path.Combine(v, "saves");
            }
        }
    }

    public static List<string> FindFiles()
    {
        var list = new List<string>();
        foreach (var root in RootDirs())
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    if (!IsSchematic(f)) continue;
                    // saves 目录只收顶层两层，避免把整个存档翻一遍
                    if (root.EndsWith("saves", StringComparison.OrdinalIgnoreCase))
                    {
                        var rel = Path.GetRelativePath(root, f);
                        if (rel.Count(c => c == Path.DirectorySeparatorChar) > 1) continue;
                    }
                    list.Add(f);
                }
            }
            catch (Exception ex) { Log.Warn("扫描投影目录失败：" + ex.Message); }
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase)
                   .OrderByDescending(File.GetLastWriteTime)
                   .ToList();
    }

    // ---------- 解析 ----------

    public static Info Load(string path)
    {
        var fi = new FileInfo(path);
        var format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

        try
        {
            var root = ReadNbt(path);
            return format switch
            {
                "litematic" => FromLitematica(path, fi, root),
                "schematic" => FromSchematic(path, fi, root),
                "schem" => FromSpongeSchem(path, fi, root),
                _ => Simple(path, fi, format, 0, 0, 0, 0, new List<BlockStat>(), "未知格式")
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"解析投影失败 {Path.GetFileName(path)}：{ex.Message}");
            return Simple(path, fi, format, 0, 0, 0, 0, new List<BlockStat>(), "解析失败：" + ex.Message);
        }
    }

    static Info FromLitematica(string path, FileInfo fi, Dictionary<string, object> root)
    {
        var meta = Get<Dictionary<string, object>>(root, "Metadata");
        var name = Get<string>(meta, "Name") ?? Path.GetFileNameWithoutExtension(path);
        var author = Get<string>(meta, "Author") ?? "-";

        int sx = 0, sy = 0, sz = 0;
        var size = Get<Dictionary<string, object>>(meta, "EnclosingSize");
        if (size != null)
        {
            sx = Num(size, "x"); sy = Num(size, "y"); sz = Num(size, "z");
        }

        var hist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        if (Get<Dictionary<string, object>>(root, "Regions") is { } regions)
        {
            foreach (var region in regions.Values.OfType<Dictionary<string, object>>())
            {
                if (sx == 0)
                {
                    var rs = Get<Dictionary<string, object>>(region, "Size");
                    if (rs != null) { sx = Math.Abs(Num(rs, "x")); sy = Math.Abs(Num(rs, "y")); sz = Math.Abs(Num(rs, "z")); }
                }

                var palette = (Get<List<object>>(region, "BlockStatePalette") ?? new List<object>())
                    .OfType<Dictionary<string, object>>()
                    .Select(p => Get<string>(p, "Name") ?? "unknown")
                    .ToList();
                if (palette.Count == 0) continue;

                var states = Get<long[]>(region, "BlockStates");
                if (states == null) continue;

                int bits = Math.Max(2, BitsNeeded(palette.Count));
                long count = (long)states.Length * 64 / bits;
                for (long i = 0; i < count; i++)
                {
                    int idx = ReadBits(states, bits, i);
                    if (idx <= 0 || idx >= palette.Count) continue; // 0 是空气
                    var n = Short(palette[idx]);
                    hist[n] = hist.TryGetValue(n, out var c) ? c + 1 : 1;
                    total++;
                }
            }
        }

        return Simple(path, fi, "litematic", sx, sy, sz, total, TopList(hist), null, name, author);
    }

    static Info FromSchematic(string path, FileInfo fi, Dictionary<string, object> root)
    {
        int w = Num(root, "Width"), h = Num(root, "Height"), l = Num(root, "Length");
        var hist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        var palette = Get<Dictionary<string, object>>(root, "Palette");
        var blocks = Get<byte[]>(root, "Blocks");
        if (palette != null && blocks != null)
        {
            var byId = new Dictionary<int, string>();
            foreach (var kv in palette)
            {
                if (kv.Value is int id) byId[id & 0xFF] = Short(kv.Key);
                else if (kv.Value is short sh) byId[sh & 0xFF] = Short(kv.Key);
                else if (kv.Value is byte b) byId[b] = Short(kv.Key);
            }

            var add = Get<byte[]>(root, "AddBlocks");
            for (int i = 0; i < blocks.Length; i++)
            {
                int id = blocks[i];
                if (add != null)
                {
                    int extra = (i % 2 == 0) ? (add[i / 2] & 0x0F) : ((add[i / 2] >> 4) & 0x0F);
                    id |= extra << 8;
                }
                if (id == 0) continue;
                var n = byId.TryGetValue(id, out var nm) ? nm : "id:" + id;
                hist[n] = hist.TryGetValue(n, out var c) ? c + 1 : 1;
                total++;
            }
        }

        var name = Get<string>(root, "Name") ?? Path.GetFileNameWithoutExtension(path);
        return Simple(path, fi, "schematic", w, h, l, total, TopList(hist), null, name, "-");
    }

    static Info FromSpongeSchem(string path, FileInfo fi, Dictionary<string, object> root)
    {
        int w = Num(root, "Width"), h = Num(root, "Height"), l = Num(root, "Length");
        long total = (long)Math.Max(w, 0) * Math.Max(h, 0) * Math.Max(l, 0);
        var name = Path.GetFileNameWithoutExtension(path);
        var palette = Get<Dictionary<string, object>>(root, "Palette");
        var note = palette == null ? "Sponge 格式：只统计体积，不做方块细分" : "Sponge 格式：方块明细暂未展开";
        return Simple(path, fi, "schem", w, h, l, total, new List<BlockStat>(), note, name, "-");
    }

    static Info Simple(string path, FileInfo fi, string format, int sx, int sy, int sz, long total,
        List<BlockStat> top, string error, string name = null, string author = null)
    {
        return new Info(path, name ?? Path.GetFileNameWithoutExtension(path), author ?? "-", format,
            sx, sy, sz, total, fi.Length, fi.LastWriteTime, top, error);
    }

    static List<BlockStat> TopList(Dictionary<string, int> hist) =>
        hist.OrderByDescending(kv => kv.Value).Take(12).Select(kv => new BlockStat(kv.Key, kv.Value)).ToList();

    static string Short(string blockName)
    {
        if (string.IsNullOrEmpty(blockName)) return "unknown";
        var n = blockName.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase) ? blockName[10..] : blockName;
        return n.Replace('_', ' ');
    }

    // ---------- 位打包的 BlockStates ----------

    static int BitsNeeded(int paletteCount)
    {
        int bits = 0;
        int v = Math.Max(1, paletteCount - 1);
        while (v > 0) { bits++; v >>= 1; }
        return bits;
    }

    static int ReadBits(long[] data, int bits, long index)
    {
        long bitPos = index * bits;
        int startLong = (int)(bitPos >> 6);
        int offset = (int)(bitPos & 63);
        if (startLong >= data.Length) return 0;

        ulong value = (ulong)data[startLong] >> offset;
        int taken = 64 - offset;
        if (taken < bits)
        {
            if (startLong + 1 >= data.Length) return 0;
            value |= (ulong)data[startLong + 1] << taken;
        }
        return (int)(value & ((1UL << bits) - 1));
    }

    // ---------- 最小 NBT 读取 ----------

    static Dictionary<string, object> ReadNbt(string path)
    {
        using var fs = File.OpenRead(path);
        using var buffered = new BufferedStream(fs, 64 * 1024);

        int b1 = buffered.ReadByte(), b2 = buffered.ReadByte();
        if (b1 < 0 || b2 < 0) throw new InvalidDataException("文件是空的");
        buffered.Position = 0;

        Stream decompressed = (b1 == 0x1F && b2 == 0x8B)
            ? new GZipStream(buffered, CompressionMode.Decompress)
            : (b1 == 0x78)
                ? new ZLibStream(buffered, CompressionMode.Decompress)
                : buffered;

        using var br = new BinaryReader(decompressed);
        byte type = br.ReadByte();
        if (type != 10) throw new InvalidDataException("不是标准的 NBT 根节点");
        _ = ReadString(br);
        return (Dictionary<string, object>)ReadTag(br, type);
    }

    static object ReadTag(BinaryReader br, byte type)
    {
        switch (type)
        {
            case 1: return br.ReadByte();
            case 2: return br.ReadInt16();
            case 3: return br.ReadInt32();
            case 4: return br.ReadInt64();
            case 5: return br.ReadSingle();
            case 6: return br.ReadDouble();
            case 7: { int n = br.ReadInt32(); return br.ReadBytes(Math.Max(0, n)); }
            case 8: return ReadString(br);
            case 9:
                {
                    byte t = br.ReadByte();
                    int n = br.ReadInt32();
                    var list = new List<object>(Math.Max(0, Math.Min(n, 1 << 20)));
                    for (int i = 0; i < n; i++) list.Add(ReadTag(br, t));
                    return list;
                }
            case 10:
                {
                    var d = new Dictionary<string, object>(StringComparer.Ordinal);
                    while (true)
                    {
                        byte t = br.ReadByte();
                        if (t == 0) break;
                        string name = ReadString(br);
                        d[name] = ReadTag(br, t);
                    }
                    return d;
                }
            case 11:
                {
                    int n = br.ReadInt32();
                    var arr = new int[Math.Max(0, n)];
                    for (int i = 0; i < arr.Length; i++) arr[i] = br.ReadInt32();
                    return arr;
                }
            case 12:
                {
                    int n = br.ReadInt32();
                    var arr = new long[Math.Max(0, n)];
                    for (int i = 0; i < arr.Length; i++) arr[i] = br.ReadInt64();
                    return arr;
                }
            default:
                throw new NotSupportedException("不认识的 NBT 标签：" + type);
        }
    }

    static string ReadString(BinaryReader br)
    {
        ushort len = br.ReadUInt16();
        return System.Text.Encoding.UTF8.GetString(br.ReadBytes(len));
    }

    static T Get<T>(Dictionary<string, object> d, string key) where T : class =>
        d != null && d.TryGetValue(key, out var v) ? v as T : null;

    static int Num(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v)) return 0;
        return v switch
        {
            byte b => b,
            short s => s,
            int i => i,
            long l => (int)l,
            _ => 0
        };
    }
}