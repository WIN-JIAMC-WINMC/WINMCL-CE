using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Winmc.Core;

namespace Winmc.Views;

public partial class FeedbackPage : UserControl, IPage
{
    sealed class Item
    {
        public long Id;
        public string User = "";
        public string Brand = "";
        public string Version = "";
        public string Category = "";
        public string Content = "";
        public long CreatedAt;
        public string Status = "new";
    }

    static readonly (string Key, string Label)[] Order =
    {
        ("doing", "正在处理"),
        ("new", "等待处理"),
        ("done", "已完成"),
        ("spam", "已忽略"),
        ("dup", "重复"),
    };

    bool _loaded;
    bool _busy;

    public FeedbackPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (!_loaded) ReloadAsync(); };
    }

    public void OnShow() => ReloadAsync();

    static string Bucket(string st) => st == "read" ? "new" : (Order.Any(o => o.Key == st) ? st : "new");

    async void ReloadAsync()
    {
        if (_busy) return;
        _busy = true;
        _loaded = true;
        try
        {
            TxtSummary.Text = "正在读取反馈…";
            var json = await Net.GetStringAsync(CloudAccount.ApiBase + "/api/feedback/public", 2);
            var items = new List<Item>();
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in arr.EnumerateArray())
                    {
                        items.Add(new Item
                        {
                            Id = e.TryGetProperty("id", out var v1) ? v1.GetInt64() : 0,
                            User = Str(e, "username"),
                            Brand = Str(e, "brand"),
                            Version = Str(e, "version"),
                            Category = Str(e, "category"),
                            Content = Str(e, "content"),
                            CreatedAt = e.TryGetProperty("created_at", out var v2) && v2.ValueKind == JsonValueKind.Number
                                ? v2.GetInt64() : 0,
                            Status = Str(e, "status"),
                        });
                    }
                }
            }

            Build(items);
            TxtSummary.Text = $"共 {items.Count} 条反馈 · 读取时间 {DateTime.Now:HH:mm:ss}";
            TxtHint.Text = "联系方式与 IP 不会公开";
        }
        catch (Exception ex)
        {
            TxtSummary.Text = "读取失败：" + ex.Message;
            Log.Warn("读取反馈看板失败：" + ex);
        }
        finally
        {
            _busy = false;
        }
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    static string FirstLine(string s)
    {
        var line = s.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "（无内容）";
        return line.Length > 90 ? line.Substring(0, 90) + "…" : line;
    }

    static string Rest(string s)
    {
        var lines = s.Replace("\r", "").Split('\n');
        if (lines.Length <= 1) return "";
        return string.Join("\n", lines.Skip(1)).Trim();
    }

    static string When(long unix)
    {
        if (unix <= 0) return "";
        return DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }

    void Build(List<Item> items)
    {
        GroupsHost.Children.Clear();
        foreach (var (key, label) in Order)
        {
            var group = items.Where(i => Bucket(i.Status) == key).ToList();
            GroupsHost.Children.Add(BuildGroup(key, label, group));
        }
        if (items.Count == 0)
        {
            GroupsHost.Children.Add(new TextBlock
            {
                Text = "还没有反馈。点右上角「写反馈」提交第一条。",
                FontSize = 12.5,
                Margin = new Thickness(4, 10, 4, 10),
                Foreground = (Brush)FindResource("SubTextBrush"),
            });
        }
    }

    Border BuildGroup(string key, string label, List<Item> group)
    {
        var host = new StackPanel();
        var open = group.Count > 0;

        var arrow = new TextBlock
        {
            Text = open ? "▾" : "▸",
            FontSize = 12,
            Width = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("SubTextBrush"),
        };
        var title = new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextBrush"),
        };
        var count = new TextBlock
        {
            Text = $"{group.Count} 条",
            FontSize = 11.5,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("SubTextBrush"),
        };

        var head = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(arrow);
        row.Children.Add(title);
        row.Children.Add(count);
        head.Children.Add(row);

        var body = new StackPanel { Margin = new Thickness(6, 2, 0, 8) };
        body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (group.Count == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = "这一栏还是空的。",
                FontSize = 12,
                Margin = new Thickness(4, 4, 0, 4),
                Foreground = (Brush)FindResource("SubTextBrush"),
            });
        }
        foreach (var it in group) body.Children.Add(BuildItem(it));

        bool isOpen = open;
        head.MouseLeftButtonUp += (_, _) =>
        {
            isOpen = !isOpen;
            body.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
            arrow.Text = isOpen ? "▾" : "▸";
        };
        head.Cursor = System.Windows.Input.Cursors.Hand;

        host.Children.Add(head);
        host.Children.Add(body);

        return new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(12, 10, 12, 6),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            Child = host,
        };
    }

    Border BuildItem(Item it)
    {
        var panel = new StackPanel { Margin = new Thickness(4, 6, 4, 8) };

        panel.Children.Add(new TextBlock
        {
            Text = FirstLine(it.Content),
            FontSize = 12.8,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("TextBrush"),
        });

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        meta.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(999),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)FindResource("LineBrush"),
            Padding = new Thickness(7, 1, 7, 1),
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(it.Category) ? "其他" : it.Category,
                FontSize = 10.5,
                Foreground = (Brush)FindResource("AccentDarkBrush"),
            },
        });
        var who = string.IsNullOrWhiteSpace(it.User) ? "游客" : "@" + it.User;
        var tail = new List<string> { who };
        if (!string.IsNullOrWhiteSpace(it.Brand) && it.Brand != "website") tail.Add(it.Brand);
        if (!string.IsNullOrWhiteSpace(it.Version) && it.Version != "web") tail.Add(it.Version);
        tail.Add(When(it.CreatedAt));
        tail.Add("#" + it.Id);
        meta.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", tail.Where(x => !string.IsNullOrWhiteSpace(x))),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("SubTextBrush"),
        });
        panel.Children.Add(meta);

        var rest = Rest(it.Content);
        if (!string.IsNullOrWhiteSpace(rest))
        {
            panel.Children.Add(new TextBlock
            {
                Text = rest,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = (Brush)FindResource("SubTextBrush"),
            });
        }

        return new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = (Brush)FindResource("LineBrush"),
            Child = panel,
        };
    }

    void BtnWrite_Click(object sender, RoutedEventArgs e)
    {
        var w = new FeedbackWindow { Owner = Window.GetWindow(this) };
        w.ShowDialog();
    }

    void BtnRefresh_Click(object sender, RoutedEventArgs e) => ReloadAsync();

    void BtnSite_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(CloudAccount.ApiBase + "/feedback.html") { UseShellExecute = true }); }
        catch (Exception ex) { Ui.Warn("打不开浏览器：" + ex.Message); }
    }
}
