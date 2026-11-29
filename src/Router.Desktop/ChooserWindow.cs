using System.Globalization;
using System.Runtime.InteropServices;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Routing;
using ChromeUrlRouter.Windows.Settings;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// The chooser (FR-16), rendered from <see cref="ChooserModel"/> as in design/ui-mockups:
/// Standard: list with names, address, safety banners, "Always open … in", Cancel.
/// Minimal: profile icons only (names optional), Esc on the left, address on the right, no buttons.
/// Number keys choose, Esc cancels; focus starts on a cancel control so Enter never routes by accident.
/// </summary>
internal sealed partial class ChooserWindow : Window
{
    private const double StandardWidth = 520;
    private const int MaxVisibleRows = 6;

    private readonly ChooserModel model;
    private readonly AppSettings settings;
    private readonly string language;
    private readonly Action<ChooserDecision?> onDone;
    private readonly ImportedIconSource icons;
    private CheckBox? remember;
    private Control? initialFocus;
    private FrameworkElement? standardBody;
    private FrameworkElement? standardFooter;
    private bool done;
    private double width;
    private double height;

    public ChooserWindow(ChooserModel model, AppSettings settings, string language, ImportedIconSource icons, Action<ChooserDecision?> onDone)
    {
        this.model = model;
        this.icons = icons;
        this.settings = settings;
        this.language = language;
        this.onDone = onDone;

        Title = T(UiKey.AppTitle);
        Ui.SetAppIcon(this);
        var root = settings.IsMinimal ? BuildMinimal() : BuildStandard();
        ((Panel)root).Background = Ui.WindowBackground();
        AddKeyboard(root);
        Content = root;

        // Dialog presenter: close button only (no minimize/maximize); Minimal has no title bar at all.
        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsAlwaysOnTop = true;
        presenter.IsResizable = false;
        if (settings.IsMinimal)
        {
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        }

        AppWindow.SetPresenter(presenter);
        PlaceNearCursor();

        // Once loaded: fit the window to the measured content (names, language, DPI), then focus a cancel control
        // so Enter can never route the link by accident.
        root.Loaded += (_, _) =>
        {
            FitToContent(root);
            FocusWithoutVisual();
        };
        Activated += OnFirstActivated;
        Closed += (_, _) => Finish(null);
    }

    private string T(UiKey key, params (string Name, string Value)[] values) => UiStrings.Get(language, key, values);

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static SolidColorBrush ColorBrush(string hex) => new(global::Windows.UI.Color.FromArgb(
        255,
        byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

    private FrameworkElement BuildStandard()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Title row in the content area (window background runs under it); caption buttons stay system-drawn.
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add((UIElement?)Ui.AppIconImage(16) ?? new FontIcon { Glyph = "", FontSize = 14, Foreground = Res("AccentTextFillColorPrimaryBrush") });
        titleRow.Children.Add(new TextBlock { Text = T(UiKey.AppTitle), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(titleRow);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(titleRow);

        var body = new StackPanel { Spacing = 16, Padding = new Thickness(24, 8, 24, 20) };
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        body.Children.Add(new TextBlock { Text = T(UiKey.ChooserHeading), FontSize = 20, FontWeight = FontWeights.SemiBold });

        var hostLines = new StackPanel { Spacing = 2 };
        var shown = model.Destination ?? model.Safety;
        hostLines.Children.Add(new TextBlock { Text = model.DisplayHost, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        hostLines.Children.Add(new TextBlock
        {
            Text = (model.DestinationAddress ?? model.Address) + (model.HasHiddenQuery ? " · " + T(UiKey.QueryHidden) : string.Empty),
            FontSize = 12,
            Foreground = Res("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        bool showUnicode = shown.IsInternational && !shown.IsLookalike;
        if (showUnicode)
        {
            hostLines.Children.Add(new TextBlock { Text = T(UiKey.DisplaysAs, ("host", shown.UnicodeHost)), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush") });
        }

        if (model.Destination is not null)
        {
            hostLines.Children.Add(new TextBlock { Text = T(UiKey.ViaSafeLinks) + " · " + model.Safety.AsciiHost, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        }

        var hostGrid = new Grid { ColumnSpacing = 12 };
        hostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hostGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hostGrid.Children.Add(new FontIcon { Glyph = "", FontSize = 16, Foreground = Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(hostLines, 1);
        hostGrid.Children.Add(hostLines);
        body.Children.Add(new Border
        {
            Child = hostGrid,
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = Res("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = Res("CardStrokeColorDefaultBrush"),
        });

        bool banner = (model.Safety.IsSafeLinks && settings.ShowSafeLinksNote) || model.IsLookalike;
        if (model.IsLookalike)
        {
            var suspicious = model.Safety.IsLookalike ? model.Safety : model.Destination!;
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = T(UiKey.LookalikeBanner, ("host", suspicious.UnicodeHost)) });
        }
        else if (model.Safety.IsSafeLinks && settings.ShowSafeLinksNote)
        {
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Message = T(UiKey.SafeLinksBanner) });
        }

        var list = new StackPanel { Spacing = 8 };
        AutomationProperties.SetName(list, T(UiKey.ProfilesGroup));
        foreach (var item in model.Items)
        {
            list.Children.Add(StandardButton(item));
        }

        int visibleRows = Math.Min(model.Items.Count, MaxVisibleRows);
        double listHeight = (visibleRows * 52) + ((visibleRows - 1) * 8);
        body.Children.Add(new ScrollViewer { Content = list, MaxHeight = listHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        if (model.CanRemember)
        {
            var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
            label.Inlines.Add(new Run { Text = T(UiKey.RememberBefore) });
            label.Inlines.Add(new Run { Text = model.RememberHost, FontWeight = FontWeights.SemiBold });
            label.Inlines.Add(new Run { Text = T(UiKey.RememberAfter) });
            var labelStack = new StackPanel();
            labelStack.Children.Add(label);
            labelStack.Children.Add(new TextBlock { Text = T(UiKey.RememberNote), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap });
            remember = new CheckBox { Content = labelStack };
            body.Children.Add(remember);
        }

        var footer = new Grid { Padding = new Thickness(24, 14, 24, 14), ColumnSpacing = 12, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Res("CardStrokeColorDefaultBrush"), Background = Res("LayerFillColorDefaultBrush") };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(new TextBlock
        {
            Text = T(UiKey.Footer, ("count", Math.Min(model.Items.Count, ChooserModel.MaxKeys).ToString(CultureInfo.InvariantCulture))),
            FontSize = 12,
            Foreground = Res("TextFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var cancel = new Button { Content = T(UiKey.Cancel), MinWidth = 96 };
        cancel.Click += (_, _) => Finish(null);
        Grid.SetColumn(cancel, 1);
        footer.Children.Add(cancel);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        initialFocus = cancel;
        standardBody = body;
        standardFooter = footer;

        width = StandardWidth;
        height = 40 + 8 + 28 + 16
            + (showUnicode ? 84 : 66) + 16
            + (banner ? 76 + 16 : 0)
            + listHeight
            + (model.CanRemember ? 16 + 58 : 0)
            + 20 + 61;
        return root;
    }

    private Button StandardButton(ChooserItem item)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Swatch(item, 32, 6, 14));
        var name = new TextBlock { Text = item.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (item.Key.Length > 0)
        {
            var key = new Border
            {
                Child = new TextBlock { Text = item.Key, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush") },
                Padding = new Thickness(7, 1, 7, 1),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1, 1, 1, 2),
                BorderBrush = Res("ControlStrokeColorDefaultBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(key, 2);
            grid.Children.Add(key);
        }

        var button = new Button
        {
            Content = grid,
            Height = 52,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 0, 12, 0),
        };
        AutomationProperties.SetName(button, AccessibleName(item));
        button.Click += (_, _) => Pick(item);
        return button;
    }

    private FrameworkElement BuildMinimal()
    {
        double tileWidth = settings.ShowNames ? 88 : 64;
        int perRow = Math.Min(Math.Max(model.Items.Count, 1), ChooserModel.MaxKeys);
        int rows = (int)Math.Ceiling(model.Items.Count / (double)perRow);
        double tileHeight = 6 + 56 + (settings.ShowNames ? 22 : 0);
        width = Math.Max(280, 32 + (perRow * tileWidth) + ((perRow - 1) * 8));
        int maxHostChars = (int)((width - 100) / 7.5);

        var root = new StackPanel { Spacing = 12, Padding = new Thickness(16, 14, 16, 16) };

        // Esc on the left like window controls in Windows (FR-20), the address on the right.
        var top = new Grid { ColumnSpacing = 8, Height = 24 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var esc = new Button { Content = "Esc", FontSize = 11, Padding = new Thickness(6, 0, 6, 0), MinHeight = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(esc, T(UiKey.EscCancels));
        AutomationProperties.SetName(esc, T(UiKey.Cancel));
        esc.Click += (_, _) => Finish(null);
        top.Children.Add(esc);
        initialFocus = esc;

        var icon = new FontIcon
        {
            Glyph = model.IsLookalike ? "" : "",
            FontSize = 13,
            Foreground = model.IsLookalike ? Res("SystemFillColorCautionBrush") : Res("TextFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(icon, 2);
        top.Children.Add(icon);
        var host = new TextBlock
        {
            Text = ChooserModel.HostMiddle(model.DisplayHost, maxHostChars),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
        };
        ToolTipService.SetToolTip(host, model.Destination is null ? model.Safety.AsciiHost : model.DisplayHost + "\n" + T(UiKey.ViaSafeLinks) + " · " + model.Safety.AsciiHost);
        Grid.SetColumn(host, 3);
        top.Children.Add(host);
        root.Children.Add(top);

        bool banner = (model.Safety.IsSafeLinks && settings.ShowSafeLinksNote) || model.IsLookalike;
        if (banner)
        {
            root.Children.Add(new Border
            {
                Child = new TextBlock { Text = T(model.IsLookalike ? UiKey.LookalikeShort : UiKey.SafeLinksShort), FontSize = 12, TextWrapping = TextWrapping.Wrap },
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(6),
                Background = Res(model.IsLookalike ? "SystemFillColorCautionBackgroundBrush" : "SystemFillColorAttentionBackgroundBrush"),
            });
        }

        var tiles = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        AutomationProperties.SetName(tiles, T(UiKey.ProfilesGroup));
        for (int c = 0; c < perRow; c++)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(tileWidth) });
        }

        for (int r = 0; r < rows; r++)
        {
            tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(tileHeight) });
        }

        for (int i = 0; i < model.Items.Count; i++)
        {
            var tile = MinimalTile(model.Items[i], tileWidth);
            Grid.SetColumn(tile, i % perRow);
            Grid.SetRow(tile, i / perRow);
            tiles.Children.Add(tile);
        }

        root.Children.Add(tiles);

        // "Pin link" = the Standard chooser's "Always open … in": adds an Exact rule for the host (FR-18).
        if (model.CanRemember)
        {
            remember = new CheckBox { Content = new TextBlock { Text = T(UiKey.PinLink), FontSize = 12 }, MinHeight = 28, Padding = new Thickness(6, 4, 0, 0) };
            ToolTipService.SetToolTip(remember, T(UiKey.PinLinkTip, ("host", model.RememberHost!)));
            AutomationProperties.SetName(remember, T(UiKey.PinLinkTip, ("host", model.RememberHost!)));
            root.Children.Add(remember);
        }

        height = 14 + 24 + 12 + (rows * tileHeight) + ((rows - 1) * 8) + 16 + (banner ? 46 + 12 : 0) + (model.CanRemember ? 28 + 12 : 0) + 2;
        return root;
    }

    private Button MinimalTile(ChooserItem item, double tileWidth)
    {
        var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var iconGrid = new Grid();
        iconGrid.Children.Add(Swatch(item, 56, 12, 22));
        if (item.Key.Length > 0)
        {
            iconGrid.Children.Add(new Border
            {
                Child = new TextBlock { Text = item.Key, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Res("TextFillColorSecondaryBrush") },
                MinWidth = 18,
                Height = 18,
                Padding = new Thickness(4, 0, 4, 0),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                BorderBrush = Res("ControlStrokeColorDefaultBrush"),
                Background = Res("SolidBackgroundFillColorBaseBrush"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -6, -7, 0),
            });
        }

        stack.Children.Add(iconGrid);
        if (settings.ShowNames)
        {
            stack.Children.Add(new TextBlock { Text = item.Name, FontSize = 12, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = tileWidth });
        }

        var button = new Button
        {
            Content = stack,
            Width = tileWidth,
            Padding = new Thickness(0, 6, 0, 0),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(button, AccessibleName(item));
        ToolTipService.SetToolTip(button, item.Name);
        button.Click += (_, _) => Pick(item);
        return button;
    }

    /// <summary>The colour square; an imported profile icon replaces it after the window is shown (never delays it).</summary>
    private Border Swatch(ChooserItem item, double size, double radius, double fontSize)
    {
        var swatch = ColorSwatch(item, size, radius, fontSize);
        ProfileIcons.Attach(swatch, icons, item.Id, size);
        return swatch;
    }

    private static Border ColorSwatch(ChooserItem item, double size, double radius, double fontSize) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(radius),
        Background = ColorBrush(item.Color),
        Child = new TextBlock
        {
            Text = item.Initial,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private string AccessibleName(ChooserItem item) =>
        item.Key.Length > 0 ? T(UiKey.ProfileWithKey, ("name", item.Name), ("key", item.Key)) : item.Name;

    private void AddKeyboard(UIElement root)
    {
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        AddAccelerator(root, VirtualKey.Escape, () => Finish(null));
        for (int n = 1; n <= ChooserModel.MaxKeys; n++)
        {
            int number = n;
            AddAccelerator(root, VirtualKey.Number0 + n, () => PickNumber(number));
            AddAccelerator(root, VirtualKey.NumberPad0 + n, () => PickNumber(number));
        }
    }

    private static void AddAccelerator(UIElement root, VirtualKey key, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key };
        accelerator.Invoked += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        root.KeyboardAccelerators.Add(accelerator);
    }

    private void PickNumber(int number)
    {
        var item = model.ItemForKey(number);
        if (item is not null)
        {
            Pick(item);
        }
    }

    private void Pick(ChooserItem item) => Finish(new ChooserDecision(item.Id, remember?.IsChecked == true));

    private void Finish(ChooserDecision? decision)
    {
        if (done)
        {
            return;
        }

        done = true;
        onDone(decision);
        Close();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        FocusWithoutVisual();
    }

    /// <summary>
    /// Keyboard focus starts on the cancel control so Enter can never route the link by accident, but without the
    /// focus rectangle (pointer focus state); the rectangle appears as soon as the user navigates with Tab.
    /// </summary>
    private void FocusWithoutVisual() => initialFocus?.Focus(FocusState.Pointer);

    private void FitToContent(FrameworkElement root)
    {
        // Heights from the real layout pass: body and footer report their natural size even inside a star row.
        root.UpdateLayout();
        double measured = standardBody is not null && standardFooter is not null
            ? 40 + standardBody.DesiredSize.Height + standardFooter.DesiredSize.Height
            : root.DesiredSize.Height;
        measured = Math.Ceiling(measured);
        if (measured > 0 && Math.Abs(measured - height) > 1)
        {
            height = measured;
            PlaceNearCursor();
        }
    }

    private void PlaceNearCursor()
    {
        var point = GetCursorPos(out var cursor) ? new PointInt32(cursor.X, cursor.Y) : new PointInt32(0, 0);
        var area = DisplayArea.GetFromPoint(point, DisplayAreaFallback.Nearest).WorkArea;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;

        // Outer size = content + the real non-client frame (measured, because ResizeClient reserves caption height
        // even when the Minimal window has no title bar), then center the whole window.
        var frame = new SizeInt32(AppWindow.Size.Width - AppWindow.ClientSize.Width, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        var outer = new SizeInt32((int)Math.Ceiling(width * scale) + frame.Width, (int)Math.Ceiling(height * scale) + frame.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - outer.Width) / 2), area.Y + ((area.Height - outer.Height) / 2), outer.Width, outer.Height));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
