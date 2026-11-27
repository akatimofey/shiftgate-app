using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ChromeUrlRouter.Desktop;

/// <summary>Small helpers for code-built WinUI views (theme brushes, cards, text, icon buttons).</summary>
internal static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>
    /// Plain system window background (light #F3F3F3, dark #202020). Mica is not used: it tints the window with
    /// the desktop wallpaper colours, which looked yellow-green instead of white (feedback 25.11.2026).
    /// </summary>
    public static Brush WindowBackground() => Res("SolidBackgroundFillColorBaseBrush");

    /// <summary>Window, taskbar and Alt+Tab icon; the EXE resource icon covers Explorer and Task Manager.</summary>
    public static void SetAppIcon(Window window)
    {
        if (File.Exists(AppIconPath))
        {
            window.AppWindow.SetIcon(AppIconPath);
        }
    }

    /// <summary>
    /// The app icon as an image; null when the file is missing. Small sizes (title rows) use the ICO frames; larger
    /// ones (About) use the 512 px PNG, because WinUI scales the nearest ICO frame up and the mark looks blurred.
    /// </summary>
    public static Image? AppIconImage(double size)
    {
        string path = size > 32 && File.Exists(AppLogoPath) ? AppLogoPath : AppIconPath;
        if (!File.Exists(path))
        {
            return null;
        }

        return new Image
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            // Decoded at up to 3x for high-DPI displays (300 %), never above the source size.
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path)) { DecodePixelWidth = (int)Math.Min(512, size * 3) },
        };
    }

    private static string AppIconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");

    private static string AppLogoPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");

    /// <summary>
    /// A colour choice button that keeps its colour on hover and press. A plain Button replaces Background with
    /// the theme's pointer-over brush, so every swatch turned white under the mouse.
    /// </summary>
    public static Button ColorChoice(string color, double size, double radius)
    {
        var fill = ColorBrush(color);
        var ring = Res("TextFillColorPrimaryBrush");
        var button = new Button { Width = size, Height = size, Padding = new Thickness(0), Background = fill, BorderBrush = ring, CornerRadius = new CornerRadius(radius) };
        foreach (string key in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
        {
            button.Resources[key] = fill;
        }

        foreach (string key in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
        {
            button.Resources[key] = ring;
        }

        // Hover feedback without losing the colour.
        button.PointerEntered += (_, _) => button.Opacity = 0.85;
        button.PointerExited += (_, _) => button.Opacity = 1;
        return button;
    }

    public static SolidColorBrush ColorBrush(string hex) => new(global::Windows.UI.Color.FromArgb(
        255,
        byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

    public static Border Card(UIElement child, Thickness? padding = null) => new()
    {
        Child = child,
        Padding = padding ?? new Thickness(16),
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        Background = Res("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = Res("CardStrokeColorDefaultBrush"),
    };

    public static TextBlock Text(string text, double size = 14, bool bold = false, bool secondary = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = secondary ? Res("TextFillColorSecondaryBrush") : Res("TextFillColorPrimaryBrush"),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static StackPanel PageHeader(string title, string subtitle)
    {
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(Text(title, 28, bold: true));
        header.Children.Add(Text(subtitle, 14, secondary: true, wrap: true));
        return header;
    }

    /// <summary>Title and description on the left, a control on the right (wraps on narrow windows).</summary>
    public static Border SettingRow(string title, string description, UIElement control)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Text(title, 14, bold: true));
        texts.Children.Add(Text(description, 12, secondary: true, wrap: true));
        grid.Children.Add(texts);
        Grid.SetColumn((FrameworkElement)control, 1);
        grid.Children.Add(control);
        return Card(grid);
    }

    public static Border Swatch(string color, string initial, double size, double radius, double fontSize) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(radius),
        Background = ColorBrush(color),
        Child = new TextBlock
        {
            Text = initial,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// <summary>
    /// Accent button through lightweight styling resources. Casting the "AccentButtonStyle" resource to Style
    /// throws InvalidCastException under Native AOT, so the accent states are set per button instead.
    /// </summary>
    public static Button AccentButton(string text)
    {
        var button = new Button { Content = text };
        (string Key, string Brush)[] map =
        [
            ("ButtonBackground", "AccentFillColorDefaultBrush"),
            ("ButtonBackgroundPointerOver", "AccentFillColorSecondaryBrush"),
            ("ButtonBackgroundPressed", "AccentFillColorTertiaryBrush"),
            ("ButtonBackgroundDisabled", "AccentFillColorDisabledBrush"),
            ("ButtonForeground", "TextOnAccentFillColorPrimaryBrush"),
            ("ButtonForegroundPointerOver", "TextOnAccentFillColorPrimaryBrush"),
            ("ButtonForegroundPressed", "TextOnAccentFillColorSecondaryBrush"),
            ("ButtonForegroundDisabled", "TextOnAccentFillColorDisabledBrush"),
            ("ButtonBorderBrush", "AccentFillColorDefaultBrush"),
            ("ButtonBorderBrushPointerOver", "AccentFillColorSecondaryBrush"),
            ("ButtonBorderBrushPressed", "AccentFillColorTertiaryBrush"),
        ];
        foreach (var (key, brush) in map)
        {
            button.Resources[key] = Res(brush);
        }

        return button;
    }

    public static Button IconButton(string glyph, string accessibleName, RoutedEventHandler onClick)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
            Width = 36,
            Height = 32,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(button, accessibleName);
        ToolTipService.SetToolTip(button, accessibleName);
        button.Click += onClick;
        return button;
    }

    public static string InitialOf(string name)
    {
        var first = name.EnumerateRunes().FirstOrDefault(r => System.Text.Rune.IsLetterOrDigit(r));
        return first.Value == 0 ? "?" : first.ToString().ToUpperInvariant();
    }
}
