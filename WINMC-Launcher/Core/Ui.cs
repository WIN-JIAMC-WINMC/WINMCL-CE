using System.Windows;

namespace Winmc.Core;

public interface IPage
{
    void OnShow();
}

public static class Ui
{
    public static void Info(string message) =>
        MessageBox.Show(message, "WINMC 启动器", MessageBoxButton.OK, MessageBoxImage.Information);

    public static void Warn(string message) =>
        MessageBox.Show(message, "WINMC 启动器", MessageBoxButton.OK, MessageBoxImage.Warning);

    public static bool Confirm(string message) =>
        MessageBox.Show(message, "WINMC 启动器", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public static string AccountDisplay
    {
        get
        {
            var acc = Accounts.Active;
            var name = string.IsNullOrWhiteSpace(acc?.Name)
                ? (string.IsNullOrWhiteSpace(App.Config.PlayerName) ? "Steve" : App.Config.PlayerName)
                : acc.Name;
            return acc == null ? name : $"{name}（{Accounts.TypeName(acc.Type)}）";
        }
    }
}