using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Winmc.Core;

namespace Winmc;

/// <summary>账户列表：启动器记住的每一个登录身份都在这里，点一下就是「用这个账户登录」。</summary>
public partial class AccountWindow : Window
{
    readonly IReadOnlyList<SavedAccount> _demo;

    public AccountWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Reload();
    }

    /// <summary>截图 / 预览用：直接渲染一份不落盘的示例账户，不动真实配置。</summary>
    public AccountWindow(IReadOnlyList<SavedAccount> demo) : this()
    {
        _demo = demo;
    }

    void Reload()
    {
        var list = _demo ?? Accounts.All();
        var active = _demo != null ? _demo.FirstOrDefault() : Accounts.Active;

        ListHost.Children.Clear();
        foreach (var acc in list)
            ListHost.Children.Add(BuildRow(acc, active != null && acc.Id == active.Id));

        TxtHint.Text = $"共 {list.Count} 个账户 · 点一下切换，右键删除";
    }

    static Brush TypeBrush(string type) => new SolidColorBrush(type switch
    {
        "microsoft" => Color.FromRgb(0x25, 0x63, 0xEB),
        "yggdrasil" => Color.FromRgb(0x7C, 0x3A, 0xED),
        _ => Color.FromRgb(0x2F, 0x8F, 0x6B),
    });

    Border BuildRow(SavedAccount acc, bool isActive)
    {
        var avatar = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = TypeBrush(acc.Type),
            Child = new TextBlock
            {
                Text = Accounts.Initial(acc.Name),
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var info = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(acc.Name) ? "（未命名）" : acc.Name,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        info.Children.Add(new TextBlock
        {
            Text = Accounts.Subtitle(acc),
            FontSize = 11.5,
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = (Brush)FindResource("SubTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(avatar);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        if (isActive)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(999),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("AccentBrush"),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "✓ 使用中",
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("AccentBrush"),
                },
            };
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }

        var row = new Border
        {
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 6),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = isActive ? (Brush)FindResource("AccentBrush") : Brushes.Transparent,
            Background = isActive ? new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)) : Brushes.Transparent,
            Child = grid,
            Cursor = Cursors.Hand,
        };

        row.MouseEnter += (_, _) =>
        {
            if (!isActive) row.Background = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
        };
        row.MouseLeave += (_, _) =>
        {
            if (!isActive) row.Background = Brushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, _) => Pick(acc);

        var menu = new ContextMenu();
        var itemUse = new MenuItem { Header = "使用这个账户" };
        itemUse.Click += (_, _) => Pick(acc);
        var itemDel = new MenuItem { Header = "删除这个账户" };
        itemDel.Click += (_, _) =>
        {
            if (Accounts.Remove(acc))
            {
                Reload();
                App.Shell.RefreshAccount();
            }
        };
        menu.Items.Add(itemUse);
        menu.Items.Add(new Separator());
        menu.Items.Add(itemDel);
        row.ContextMenu = menu;

        return row;
    }

    void Pick(SavedAccount acc)
    {
        if (_demo != null) return;

        Accounts.Activate(acc);
        Reload();
        App.Shell.RefreshAccount();
        TxtHint.Text = $"已切换到「{acc.Name}」，下次启动游戏就用它登录";
    }

    void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        AddPanel.Visibility = AddPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (AddPanel.Visibility == Visibility.Visible)
        {
            TxtNewName.Text = "";
            TxtNewName.Focus();
        }
    }

    void BtnAddOffline_Click(object sender, RoutedEventArgs e) => AddOffline();

    void TxtNewName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddOffline();
    }

    void AddOffline()
    {
        var name = (TxtNewName.Text ?? "").Trim();
        if (name.Length == 0)
        {
            TxtHint.Text = "先填一个昵称再加。";
            return;
        }
        var acc = Accounts.AddOffline(name);
        TxtNewName.Text = "";
        AddPanel.Visibility = Visibility.Collapsed;
        Reload();
        App.Shell.RefreshAccount();
        TxtHint.Text = $"已添加离线账户「{acc.Name}」并使用中";
    }

    void BtnGoMicrosoft_Click(object sender, RoutedEventArgs e) => GoSettings("microsoft");

    void BtnGoYggdrasil_Click(object sender, RoutedEventArgs e) => GoSettings("yggdrasil");

    void GoSettings(string type)
    {
        Views.SettingsPage.PendingAddType = type;
        Close();
        App.Shell.NavigateTo("settings");
    }

    void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
