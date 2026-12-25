using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MultiQuest_Management;

internal static class PictureDecoder
{
    internal static bool IsBlack(string path)
    {
        using var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        if (input.Length is <= 0 or > 262144) throw new InvalidDataException();
        var image = new PngBitmapDecoder(
            input,
            BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad).Frames[0];
        if (image.PixelWidth is < 1 or > 4096 ||
            image.PixelHeight is < 1 or > 4096) throw new InvalidDataException();
        var sample = new TransformedBitmap(
            image,
            new ScaleTransform(
                96d / image.PixelWidth,
                54d / image.PixelHeight));
        var rgb = new FormatConvertedBitmap(sample,PixelFormats.Rgb24,null,0);
        byte[] pixels = new byte[96*54*3];
        rgb.CopyPixels(pixels,96*3,0);
        return PictureWatch.IsBlack(pixels);
    }
}
