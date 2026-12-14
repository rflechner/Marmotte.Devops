using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Marmotte.VisualStudio;

internal static class MarmotteArt
{
    internal static BitmapImage Mascot { get; } = LoadMascot();
    private static readonly Lazy<ObjectAnimationUsingKeyFrames> Walk = new(DecodeWalk);
    internal static ObjectAnimationUsingKeyFrames Animation => Walk.Value;

    private static Stream Open(string name) =>
        typeof(MarmotteArt).Assembly.GetManifestResourceStream("Marmotte." + name)
            ?? throw new InvalidDataException($"Missing artwork: {name}");

    private static BitmapImage LoadMascot()
    {
        using var stream = Open("mascot.png");
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 180;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static ObjectAnimationUsingKeyFrames DecodeWalk()
    {
        using var stream = Open("hiker.gif");
        var gif = new GifBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        int width = gif.Frames[0].PixelWidth, height = gif.Frames[0].PixelHeight;
        var pixels = new int[width * height];
        var patch = new int[pixels.Length];
        var animation = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        var time = TimeSpan.Zero;
        foreach (var frame in gif.Frames)
        {
            // The hiker GIF keeps previous pixels and stores transparent, offset patches.
            var metadata = (BitmapMetadata)frame.Metadata;
            int left = Convert.ToInt32(metadata.GetQuery("/imgdesc/Left"));
            int top = Convert.ToInt32(metadata.GetQuery("/imgdesc/Top"));
            var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            bitmap.CopyPixels(patch, frame.PixelWidth * 4, 0);
            for (int y = 0; y < frame.PixelHeight; y++)
            for (int x = 0; x < frame.PixelWidth; x++)
            {
                int pixel = patch[y * frame.PixelWidth + x];
                if ((pixel >> 24) != 0) pixels[(top + y) * width + left + x] = pixel;
            }

            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            source.Freeze();
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(source, time));
            time += TimeSpan.FromMilliseconds(10 * Convert.ToInt32(metadata.GetQuery("/grctlext/Delay")));
        }
        animation.Duration = time;
        animation.Freeze();
        return animation;
    }
}
