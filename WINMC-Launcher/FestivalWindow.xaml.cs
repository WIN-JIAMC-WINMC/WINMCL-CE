using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Winmc.Core;

namespace Winmc;

/// <summary>节日启动祝福弹窗：有节日才弹，没节日这个窗口根本不会被创建。</summary>
public partial class FestivalWindow : Window
{
    readonly FestivalInfo _festival;

    /// <summary>用户勾选了「今天不再提示」。</summary>
    public bool MutedToday { get; private set; }

    public FestivalWindow(FestivalInfo festival)
    {
        _festival = festival;
        InitializeComponent();

        TxtEmoji.Text = festival.Name.Substring(0, 1);
        TxtTitle.Text = festival.Title;
        TxtName.Text = festival.Name;
        TxtMessage.Text = festival.Message;
        BtnOkText.Text = festival.ButtonText;
        BtnBrush.Color = (Color)ColorConverter.ConvertFromString(festival.Accent);

        // 用节日主色给横幅打底：浅色壁纸也能保证白字清晰，同时保留壁纸纹理
        HeroShade.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(festival.Accent))
        {
            Opacity = festival.DarkText ? 0.74 : 0.62
        };

        try
        {
            var uri = new Uri($"pack://application:,,,{Festival.WallpaperPath(festival)}", UriKind.Absolute);
            HeroImage.Source = new BitmapImage(uri);
        }
        catch
        {
            // 壁纸缺失就退回纯色，不影响祝福弹窗本身
            HeroBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(festival.Accent));
        }

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => BtnOk.Focus();
    }

    void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        MutedToday = ChkMute.IsChecked == true;
        DialogResult = true;
        Close();
    }
}
