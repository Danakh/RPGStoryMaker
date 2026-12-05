using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rpg.AI.Configuration;

namespace Rpg.Desktop;

/// <summary>
/// The update notice of a desktop application's window (bridge, local Soroto): a newer release with its download button, and the
/// check box that turns the daily check (<see cref="UpdateCheck"/>) on or off. Built again on each render of the window.
/// </summary>
public static class UpdateNotice
{
    public static Control Build(UpdateCheck check, DesktopLanguage l)
    {
        var panel = new StackPanel { Spacing = 4 };
        if (check.Available is { } update)
        {
            var download = new Button { Content = l.T("Télécharger", "Download") };
            download.Click += (_, _) => Open(update.Url);
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = l.T($"Une nouvelle version est disponible : {update.Version} (vous avez {check.CurrentVersion}).",
                            $"A new version is available: {update.Version} (you have {check.CurrentVersion})."),
                        Foreground = Brushes.SeaGreen, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                    },
                    download,
                },
            });
        }
        var enabled = new CheckBox
        {
            Content = l.T($"Chercher une nouvelle version une fois par jour (GitHub, version {check.CurrentVersion})",
                $"Look for a new version once a day (GitHub, version {check.CurrentVersion})"),
            IsChecked = check.Enabled,
        };
        enabled.IsCheckedChanged += async (_, _) =>
        {
            check.Enabled = enabled.IsChecked == true;
            if (check.Enabled)
                await check.CheckAsync(DateTimeOffset.Now);
        };
        panel.Children.Add(enabled);
        return panel;
    }

    /// <summary>Opens a web page in the default browser.</summary>
    public static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No browser: nothing to do from here.
        }
    }
}
