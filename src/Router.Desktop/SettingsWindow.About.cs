using System.ComponentModel;
using System.Diagnostics;
using ChromeUrlRouter.Windows;
using ChromeUrlRouter.Windows.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// About page (ShiftGate public branding, 26.11.2026): name, slogan, description, developer and links, privacy,
/// technology, version and build. No network access: links open in the default browser only when clicked.
/// The license line is added once the license is approved.
/// </summary>
internal sealed partial class SettingsWindow
{
    private const string LinkedInUrl = "https://www.linkedin.com/in/atimofieiev/";
    private const string GitHubUrl = "https://github.com/akatimofey";
    private const string RepositoryUrl = "https://github.com/akatimofey/shiftgate-app";

    private void BuildAboutPage(StackPanel body)
    {
        var hero = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        if (Ui.AppIconImage(72) is { } icon)
        {
            hero.Children.Add(icon);
        }

        var names = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(T(UiKey.AppTitle), 28, bold: true));
        names.Children.Add(Ui.Text(T(UiKey.AboutSlogan), 16));
        names.Children.Add(Ui.Text(T(UiKey.AboutShort), 13, secondary: true));
        hero.Children.Add(names);
        body.Children.Add(hero);
        body.Children.Add(Ui.Text(T(UiKey.AboutLong), 14, secondary: true, wrap: true));

        var developer = new StackPanel { Spacing = 6 };
        developer.Children.Add(Ui.Text(T(UiKey.AboutDeveloperTitle), 16, bold: true));
        developer.Children.Add(Ui.Text(T(UiKey.AboutDeveloperName), 14));
        var links = new WrapPanel { HorizontalSpacing = 4, VerticalSpacing = 0 };
        links.Children.Add(Link(T(UiKey.AboutLinkedIn), LinkedInUrl));
        links.Children.Add(Link(T(UiKey.AboutGitHub), GitHubUrl));
        links.Children.Add(Link(T(UiKey.AboutRepository), RepositoryUrl));
        developer.Children.Add(links);
        developer.Children.Add(Ui.Text(T(UiKey.AboutLinksNote), 12, secondary: true, wrap: true));
        body.Children.Add(Ui.Card(developer));

        var columns = new Grid { ColumnSpacing = 16 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var privacy = List(T(UiKey.AboutPrivacyTitle), "", [T(UiKey.AboutPrivacyNoTelemetry), T(UiKey.AboutPrivacyNoTracking), T(UiKey.AboutPrivacyLocal), T(UiKey.AboutPrivacyNoServices)]);
        var technology = List(T(UiKey.AboutTechTitle), "", [".NET 10", "Native AOT", "WinUI 3", "Windows App SDK"]);
        columns.Children.Add(privacy);
        Grid.SetColumn(technology, 1);
        columns.Children.Add(technology);
        body.Children.Add(columns);

        var info = new StackPanel { Spacing = 6 };
        info.Children.Add(Ui.Text(T(UiKey.AboutInfoTitle), 16, bold: true));
        info.Children.Add(Ui.Text(T(UiKey.AboutVersion) + ": " + AppVersion.Current, 14));
        if (AppVersion.SourceRevision is { } revision)
        {
            info.Children.Add(Ui.Text(T(UiKey.AboutBuild) + ": " + revision, 14, secondary: true));
        }

        info.Children.Add(Ui.Text(T(UiKey.AboutRoots), 14, wrap: true));
        info.Children.Add(Ui.Text(T(UiKey.AboutCopyright), 12, secondary: true));
        body.Children.Add(Ui.Card(info));
    }

    private static Border List(string title, string glyph, string[] items)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Ui.Text(title, 16, bold: true));
        foreach (string item in items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14, Foreground = Ui.Res("AccentTextFillColorPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Ui.Text(item, 14));
            panel.Children.Add(row);
        }

        var card = Ui.Card(panel);
        card.VerticalAlignment = VerticalAlignment.Stretch;
        return card;
    }

    // Explicit user action only; the URL is a constant of this page.
    private static HyperlinkButton Link(string text, string url)
    {
        var button = new HyperlinkButton { Content = text, Padding = new Thickness(0, 4, 12, 4) };
        ToolTipService.SetToolTip(button, url);
        button.Click += (_, _) =>
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }))
                {
                }
            }
            catch (Win32Exception)
            {
                // No browser registered: nothing to open, nothing to report.
            }
        };
        return button;
    }
}
