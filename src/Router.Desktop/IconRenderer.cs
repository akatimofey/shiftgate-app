using System.Runtime.InteropServices.WindowsRuntime;
using ChromeUrlRouter.Windows.Shell;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Imaging = global::Windows.Graphics.Imaging;
using Streams = global::Windows.Storage.Streams;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Generated environment icon: a circle in the profile color with a thin white ring and the initials (the design
/// from the user's sketch). Rendered once at 256 px by WinUI and scaled down by the Windows imaging codec to every
/// standard .ico size; no extra libraries.
/// </summary>
internal static class IconRenderer
{
    public static Grid Build(string color, string initials, double size)
    {
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Fill = Ui.ColorBrush(color) });
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(Microsoft.UI.Colors.White),
            StrokeThickness = Math.Max(1, size * 0.045),
            Margin = new Thickness(size * 0.1),
        });
        double fontScale = initials.Length switch { <= 1 => 0.44, 2 => 0.36, _ => 0.28 };
        grid.Children.Add(new TextBlock
        {
            Text = initials,
            FontSize = Math.Max(6, size * fontScale),
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextLineBounds = TextLineBounds.Tight,
        });
        return grid;
    }

    /// <summary>PNG frames for <see cref="IcoFile.StandardSizes"/>. <paramref name="host"/> must be in the live tree.</summary>
    public static async Task<IReadOnlyList<(int Size, byte[] Png)>> RenderAsync(Panel host, string color, string initials)
    {
        double scale = host.XamlRoot?.RasterizationScale is > 0 and var s ? s : 1.0;
        var element = Build(color, initials, 256 / scale);
        Canvas.SetLeft(element, -4096);
        Canvas.SetTop(element, -4096);
        host.Children.Add(element);
        try
        {
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(element);
            byte[] pixels = (await bitmap.GetPixelsAsync()).ToArray();
            var frames = new List<(int Size, byte[] Png)>();
            foreach (int size in IcoFile.StandardSizes)
            {
                frames.Add((size, await EncodePngAsync(pixels, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, (uint)size)));
            }

            return frames;
        }
        finally
        {
            host.Children.Remove(element);
        }
    }

    private static async Task<byte[]> EncodePngAsync(byte[] pixels, uint width, uint height, uint size)
    {
        using var stream = new Streams.InMemoryRandomAccessStream();
        var encoder = await Imaging.BitmapEncoder.CreateAsync(Imaging.BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(Imaging.BitmapPixelFormat.Bgra8, Imaging.BitmapAlphaMode.Premultiplied, width, height, 96, 96, pixels);
        encoder.BitmapTransform.ScaledWidth = size;
        encoder.BitmapTransform.ScaledHeight = size;
        encoder.BitmapTransform.InterpolationMode = Imaging.BitmapInterpolationMode.Fant;
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        using var reader = new Streams.DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
