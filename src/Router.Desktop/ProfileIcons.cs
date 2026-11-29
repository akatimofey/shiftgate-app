using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Streams = global::Windows.Storage.Streams;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Shows a profile's icon inside ShiftGate (Edit profile, profile cards, chooser, route tester) in place of the colour
/// square: the imported .ico, or the icon of the installed Chrome for Personal. The square is drawn first and stays
/// when there is no such icon or it cannot be loaded; the Chrome lookup, file reads and frame choice run off the UI
/// thread, so a window never waits for an icon. The frame is chosen for the element's real pixel size (size times
/// display scale).
/// </summary>
internal static class ProfileIcons
{
    private static readonly ProfileIconCache<BitmapImage> Cache = new();
    private static readonly ConditionalWeakTable<Border, object> Requests = new();

    /// <summary>Call after the profile's icon or icon choice changed (Save, Use generated icon, shortcut repair).</summary>
    public static void Invalidate(string profileId) => Cache.Invalidate(profileId);

    /// <summary>Shows the icon of the profile in <paramref name="badge"/> once loaded; otherwise leaves it.</summary>
    public static void Attach(Border badge, ImportedIconSource source, string profileId, double size)
    {
        ArgumentNullException.ThrowIfNull(badge);
        ArgumentNullException.ThrowIfNull(source);
        if (!source.MayShow(profileId))
        {
            Cancel(badge);
            return;
        }

        var request = new object();
        Requests.AddOrUpdate(badge, request);
        WhenLoaded(badge, async () =>
        {
            int pixels = Pixels(size, badge);
            if (Cache.Get(profileId, pixels, IconStamp.Of) is { } cached)
            {
                Show(badge, request, cached, size);
                return;
            }

            int generation = Cache.Generation(profileId);
            var frame = await Task.Run(() => source.Load(profileId, pixels));
            var bitmap = frame is null ? null : await DecodeAsync(frame.Ico);
            if (frame is not null && bitmap is not null)
            {
                Cache.Put(profileId, pixels, frame.Path, frame.Stamp, generation, bitmap);
                Show(badge, request, bitmap, size);
            }
        });
    }

    /// <summary>Shows any .ico file (the Edit profile preview of a file not saved yet); <paramref name="onFailed"/> otherwise.</summary>
    public static void AttachFile(Border target, string path, double size, Action onFailed)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(onFailed);
        var request = new object();
        Requests.AddOrUpdate(target, request);
        WhenLoaded(target, async () =>
        {
            // The pixel size reads XamlRoot, which is allowed on the UI thread only: compute it before Task.Run.
            int pixels = Pixels(size, target);
            BitmapImage? bitmap = null;
            try
            {
                var frame = await Task.Run(() => ImportedIconSource.LoadFile(path, pixels));
                bitmap = frame is null ? null : await DecodeAsync(frame.Ico);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                bitmap = null;
            }

            if (bitmap is not null)
            {
                Show(target, request, bitmap, size);
            }
            else if (IsCurrent(target, request))
            {
                onFailed();
            }
        });
    }

    /// <summary>Drops a pending load, so a slower earlier request never replaces newer content.</summary>
    public static void Cancel(Border badge) => Requests.Remove(badge);

    private static void WhenLoaded(FrameworkElement element, Func<Task> action)
    {
        if (element.IsLoaded)
        {
            _ = action();
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            element.Loaded -= OnLoaded;
            _ = action();
        }

        element.Loaded += OnLoaded;
    }

    private static int Pixels(double size, FrameworkElement element)
    {
        double scale = element.XamlRoot?.RasterizationScale is > 0 and var s ? s : 1.0;
        return (int)Math.Ceiling(size * scale);
    }

    private static async Task<BitmapImage?> DecodeAsync(byte[] ico)
    {
        try
        {
            using var stream = new Streams.InMemoryRandomAccessStream();
            await stream.WriteAsync(ico.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap.PixelWidth > 0 ? bitmap : null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsCurrent(Border target, object request) => Requests.TryGetValue(target, out var current) && ReferenceEquals(current, request);

    private static void Show(Border target, object request, BitmapImage bitmap, double size)
    {
        if (!IsCurrent(target, request))
        {
            return;
        }

        target.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        target.Child = new Image { Source = bitmap, Width = size, Height = size, Stretch = Stretch.Uniform };
    }
}
