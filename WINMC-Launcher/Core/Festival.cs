using System.Globalization;

namespace Winmc.Core;

/// <summary>一个节日的展示信息：标题、祝福、壁纸与主题色。</summary>
public sealed class FestivalInfo
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>弹窗上的大字祝福，例如「新年快乐」。</summary>
    public string Title { get; init; } = "";
    /// <summary>弹窗正文祝福。</summary>
    public string Message { get; init; } = "";
    /// <summary>首页横幅上的一句短文案。</summary>
    public string Banner { get; init; } = "";
    public string Emoji { get; init; } = "🎉";
    /// <summary>Assets/Festivals 下的壁纸文件名（不含扩展名）。</summary>
    public string Wallpaper { get; init; } = "celebrate";
    /// <summary>节日主色，用于横幅与按钮。</summary>
    public string Accent { get; init; } = "#D97706";
    /// <summary>壁纸偏深色时，标题文字用白色。</summary>
    public bool DarkText { get; init; } = true;
    public string ButtonText { get; init; } = "收下祝福";
}

/// <summary>
/// 节日检测：公历节日直接按日月匹配，农历节日查表（覆盖 2024–2032）。
/// 没有节日时 Current 返回 null，界面完全保持原样。
/// </summary>
public static class Festival
{
    static readonly Dictionary<int, DateTime> SpringFestival = new()
    {
        [2024] = new(2024, 2, 10), [2025] = new(2025, 1, 29), [2026] = new(2026, 2, 17),
        [2027] = new(2027, 2, 6),  [2028] = new(2028, 1, 26), [2029] = new(2029, 2, 13),
        [2030] = new(2030, 2, 3),  [2031] = new(2031, 1, 23), [2032] = new(2032, 2, 11),
    };

    static readonly Dictionary<int, DateTime> DragonBoat = new()
    {
        [2024] = new(2024, 6, 10), [2025] = new(2025, 5, 31), [2026] = new(2026, 6, 19),
        [2027] = new(2027, 6, 9),  [2028] = new(2028, 5, 28), [2029] = new(2029, 6, 16),
        [2030] = new(2030, 6, 5),  [2031] = new(2031, 6, 24), [2032] = new(2032, 6, 12),
    };

    static readonly Dictionary<int, DateTime> Qixi = new()
    {
        [2024] = new(2024, 8, 10), [2025] = new(2025, 8, 29), [2026] = new(2026, 8, 19),
        [2027] = new(2027, 8, 8),  [2028] = new(2028, 8, 26), [2029] = new(2029, 8, 16),
        [2030] = new(2030, 8, 5),  [2031] = new(2031, 8, 24), [2032] = new(2032, 8, 12),
    };

    static readonly Dictionary<int, DateTime> MidAutumn = new()
    {
        [2024] = new(2024, 9, 17), [2025] = new(2025, 10, 6), [2026] = new(2026, 9, 25),
        [2027] = new(2027, 9, 15), [2028] = new(2028, 10, 3), [2029] = new(2029, 9, 22),
        [2030] = new(2030, 9, 12), [2031] = new(2031, 10, 1), [2032] = new(2032, 9, 19),
    };

    static readonly FestivalInfo NewYear = new()
    {
        Key = "newyear", Name = "元旦", Title = "新年快乐",
        Message = "新的一年，愿你在方块世界里继续创造奇迹。\n感谢一直以来的陪伴，今年的冒险也一起走吧！",
        Banner = "新年快乐！新的一年，继续一起挖矿、盖房子、打末影龙。",
        Emoji = "🎆", Wallpaper = "newyear", Accent = "#B45309", ButtonText = "开启新的一年"
    };

    static readonly FestivalInfo Spring = new()
    {
        Key = "spring", Name = "春节", Title = "新春快乐",
        Message = "爆竹声中一岁除，春风送暖入屠苏。\n祝你新春大吉，阖家幸福，游戏把把顺风！",
        Banner = "新春大吉！给你拜年了，红包没有，祝福管够。",
        Emoji = "🧧", Wallpaper = "spring", Accent = "#B91C1C", ButtonText = "过年好"
    };

    static readonly FestivalInfo National = new()
    {
        Key = "national", Name = "国庆节", Title = "国庆快乐",
        Message = "山河锦绣，国泰民安。\n祝你国庆假期玩得开心，也有时间好好享受游戏。",
        Banner = "国庆快乐！假期已就位，服务器见。",
        Emoji = "🇨🇳", Wallpaper = "national", Accent = "#B91C1C", ButtonText = "欢度国庆"
    };

    static readonly FestivalInfo Mid = new()
    {
        Key = "midautumn", Name = "中秋节", Title = "中秋快乐",
        Message = "但愿人长久，千里共婵娟。\n今晚的月亮和游戏里的一样圆，记得抬头看看。",
        Banner = "中秋快乐！吃月饼、赏月亮，也别忘了上线看看。",
        Emoji = "🌕", Wallpaper = "midautumn", Accent = "#4338CA", DarkText = false, ButtonText = "花好月圆"
    };

    static readonly FestivalInfo Christmas = new()
    {
        Key = "christmas", Name = "圣诞节", Title = "圣诞快乐",
        Message = "Merry Christmas！\n愿你的袜子里装满礼物，背包里装满钻石。",
        Banner = "圣诞快乐！圣诞老爷爷说他也在玩 MC。",
        Emoji = "🎄", Wallpaper = "christmas", Accent = "#15803D", ButtonText = "圣诞快乐"
    };

    /// <summary>今天的节日；没有则为 null。</summary>
    public static FestivalInfo Current => For(DateTime.Today);

    /// <summary>壁纸资源路径（pack URI），无节日时返回 null。</summary>
    public static string WallpaperPath(FestivalInfo f) =>
        f == null ? null : $"/Assets/Festivals/{f.Wallpaper}.jpg";

    public static FestivalInfo For(DateTime day)
    {
        foreach (var f in Fixed(day))
            if (f != null) return f;

        var lunar = Lunar(day);
        if (lunar != null) return lunar;
        return null;
    }

    static IEnumerable<FestivalInfo> Fixed(DateTime d)
    {
        switch (d.Month, d.Day)
        {
            case (1, 1):
                yield return NewYear; break;
            case (2, 14):
                yield return new FestivalInfo
                {
                    Key = "valentine", Name = "情人节", Title = "情人节快乐",
                    Message = "愿有人陪你熬夜挖矿，也有人催你早点睡觉。",
                    Banner = "情人节快乐！今天也适合和喜欢的人一起开荒。",
                    Emoji = "💗", Wallpaper = "celebrate", Accent = "#DB2777"
                }; break;
            case (3, 8):
                yield return new FestivalInfo
                {
                    Key = "women", Name = "妇女节", Title = "妇女节快乐",
                    Message = "致敬每一位闪闪发光的她，祝你自在、勇敢、快乐。",
                    Banner = "妇女节快乐！愿你永远自由自在。",
                    Emoji = "🌷", Wallpaper = "celebrate", Accent = "#DB2777"
                }; break;
            case (3, 12):
                yield return new FestivalInfo
                {
                    Key = "arbor", Name = "植树节", Title = "植树节快乐",
                    Message = "种下一棵树，也种下一个春天。\n记得给游戏里的树也补上树苗哦。",
                    Banner = "植树节快乐！砍树记得补种。",
                    Emoji = "🌱", Wallpaper = "celebrate", Accent = "#15803D"
                }; break;
            case (5, 1):
                yield return new FestivalInfo
                {
                    Key = "labour", Name = "劳动节", Title = "劳动节快乐",
                    Message = "辛苦了！今天给自己放个假，好好休息，好好游戏。",
                    Banner = "劳动节快乐！今天不打工，只打游戏。",
                    Emoji = "🛠️", Wallpaper = "celebrate", Accent = "#B45309"
                }; break;
            case (5, 4):
                yield return new FestivalInfo
                {
                    Key = "youth", Name = "青年节", Title = "青年节快乐",
                    Message = "愿你永远好奇，永远热血，永远敢于开新的存档。",
                    Banner = "青年节快乐！保持热爱，奔赴山海。",
                    Emoji = "🔥", Wallpaper = "celebrate", Accent = "#2563EB"
                }; break;
            case (6, 1):
                yield return new FestivalInfo
                {
                    Key = "children", Name = "儿童节", Title = "儿童节快乐",
                    Message = "不管多大，都要保留一点孩子气。\n今天就理直气壮地玩个痛快吧！",
                    Banner = "儿童节快乐！大朋友小朋友都放假。",
                    Emoji = "🎈", Wallpaper = "celebrate", Accent = "#DB2777"
                }; break;
            case (9, 10):
                yield return new FestivalInfo
                {
                    Key = "teacher", Name = "教师节", Title = "教师节快乐",
                    Message = "感谢每一位引路人，也包括教你做红石电路的那位。",
                    Banner = "教师节快乐！谢谢教过你的每一个人。",
                    Emoji = "📚", Wallpaper = "celebrate", Accent = "#B45309"
                }; break;
            case (10, 1) or (10, 2) or (10, 3):
                // 中秋若与国庆重叠，优先显示中秋
                if (!IsMidAutumn(d)) yield return National;
                break;
            case (11, 1):
                yield return new FestivalInfo
                {
                    Key = "halloween", Name = "万圣节", Title = "万圣节快乐",
                    Message = "不给糖就捣蛋！今晚记得关好门，小心苦力怕。",
                    Banner = "万圣节快乐！小心身后的苦力怕。",
                    Emoji = "🎃", Wallpaper = "celebrate", Accent = "#C2410C"
                }; break;
            case (12, 24):
                yield return new FestivalInfo
                {
                    Key = "eve", Name = "平安夜", Title = "平安夜快乐",
                    Message = "愿你今夜平安喜乐，做个好梦。",
                    Banner = "平安夜快乐！记得吃苹果。",
                    Emoji = "🍎", Wallpaper = "christmas", Accent = "#15803D"
                }; break;
            case (12, 25):
                yield return Christmas; break;
        }
    }

    static bool IsMidAutumn(DateTime d) =>
        MidAutumn.TryGetValue(d.Year, out var mid) && mid.Date == d.Date;

    static FestivalInfo Lunar(DateTime d)
    {
        int y = d.Year;

        if (SpringFestival.TryGetValue(y, out var sf))
        {
            if (d.Date == sf.Date) return Spring;
            if (d.Date == sf.AddDays(-1).Date)
                return new FestivalInfo
                {
                    Key = "chuxi", Name = "除夕", Title = "除夕快乐",
                    Message = "一年到头，辛苦了。\n今晚和家人吃顿好饭，明天就是新的一年。",
                    Banner = "除夕快乐！年夜饭和服务器都别落下。",
                    Emoji = "🏮", Wallpaper = "spring", Accent = "#B91C1C", ButtonText = "守岁迎新春"
                };
            if (d.Date == sf.AddDays(14).Date)
                return new FestivalInfo
                {
                    Key = "lantern", Name = "元宵节", Title = "元宵快乐",
                    Message = "正月十五闹元宵，愿你日子像汤圆一样甜。",
                    Banner = "元宵快乐！来碗汤圆，团团圆圆。",
                    Emoji = "🏮", Wallpaper = "spring", Accent = "#B91C1C"
                };
        }

        // 元旦前后若赶上农历新年跨年份，也检查上一年
        if (SpringFestival.TryGetValue(y - 1, out var prev))
        {
            if (d.Date == prev.AddDays(14).Date)
                return new FestivalInfo
                {
                    Key = "lantern", Name = "元宵节", Title = "元宵快乐",
                    Message = "正月十五闹元宵，愿你日子像汤圆一样甜。",
                    Banner = "元宵快乐！来碗汤圆，团团圆圆。",
                    Emoji = "🏮", Wallpaper = "spring", Accent = "#B91C1C"
                };
        }

        if (DragonBoat.TryGetValue(y, out var db) && d.Date == db.Date)
            return new FestivalInfo
            {
                Key = "dragonboat", Name = "端午节", Title = "端午安康",
                Message = "粽叶飘香，龙舟竞渡。\n祝你端午安康，也祝你划船不再撞岸。",
                Banner = "端午安康！吃粽子，划小船。",
                Emoji = "🐉", Wallpaper = "celebrate", Accent = "#15803D"
            };

        if (Qixi.TryGetValue(y, out var qx) && d.Date == qx.Date)
            return new FestivalInfo
            {
                Key = "qixi", Name = "七夕", Title = "七夕快乐",
                Message = "星河滚烫，你是人间理想。\n愿天下有情人终成眷属。",
                Banner = "七夕快乐！今晚的星空格外好看。",
                Emoji = "💫", Wallpaper = "midautumn", Accent = "#4338CA", DarkText = false
            };

        if (IsMidAutumn(d)) return Mid;

        return null;
    }

    /// <summary>今年的全部节日，供设置页做预览。</summary>
    public static List<FestivalInfo> All
    {
        get
        {
            var list = new List<FestivalInfo>();
            for (var d = new DateTime(DateTime.Today.Year, 1, 1); d.Year == DateTime.Today.Year; d = d.AddDays(1))
            {
                var f = For(d);
                if (f != null && list.All(x => x.Key != f.Key)) list.Add(f);
            }
            return list;
        }
    }

    /// <summary>用于自检：列出某一年所有会触发的节日。</summary>
    public static List<(DateTime Day, string Name)> ListYear(int year)
    {
        var result = new List<(DateTime, string)>();
        for (var d = new DateTime(year, 1, 1); d.Year == year; d = d.AddDays(1))
        {
            var f = For(d);
            if (f != null) result.Add((d, f.Name));
        }
        return result;
    }
}
