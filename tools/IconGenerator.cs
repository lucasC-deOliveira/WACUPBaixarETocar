using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

internal static class IconGenerator
{
    private static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };

    private static int Main(string[] args)
    {
        if (args.Length < 1 || args.Length > 2)
        {
            Console.Error.WriteLine("Usage: IconGenerator.exe output.ico [preview.png]");
            return 2;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        var frames = new List<byte[]>();
        foreach (int size in Sizes) frames.Add(Render(size));

        using (var output = new FileStream(args[0], FileMode.Create, FileAccess.Write))
        using (var writer = new BinaryWriter(output))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)frames.Count);
            int offset = 6 + frames.Count * 16;
            for (int i = 0; i < frames.Count; i++)
            {
                int size = Sizes[i];
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(frames[i].Length);
                writer.Write(offset);
                offset += frames[i].Length;
            }
            foreach (byte[] frame in frames) writer.Write(frame);
        }
        if (args.Length == 2) File.WriteAllBytes(args[1], frames[frames.Count - 1]);
        return 0;
    }

    private static byte[] Render(int size)
    {
        using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var memory = new MemoryStream())
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.ScaleTransform(size / 1024f, size / 1024f);

            using (var tile = RoundedRectangle(new RectangleF(40, 40, 944, 944), 244))
            using (var fill = new LinearGradientBrush(new Rectangle(40, 40, 944, 944),
                ColorTranslator.FromHtml("#242039"), ColorTranslator.FromHtml("#0E111B"), 45f))
                graphics.FillPath(fill, tile);

            using (var tile = RoundedRectangle(new RectangleF(50, 50, 924, 924), 232))
            using (var border = new Pen(Gradient(new Rectangle(52, 52, 920, 920), "#CF84FF", "#43E4F2"), 18f))
                graphics.DrawPath(border, tile);

            // Classic player faceplate.
            using (var face = RoundedRectangle(new RectangleF(142, 208, 740, 594), 84))
            using (var fill = new LinearGradientBrush(new Rectangle(142, 208, 740, 594),
                ColorTranslator.FromHtml("#1C1B29"), ColorTranslator.FromHtml("#141824"), 90f))
            using (var border = new Pen(Color.FromArgb(190, 75, 73, 103), 12f))
            {
                graphics.FillPath(fill, face);
                graphics.DrawPath(border, face);
            }

            // Three small control lights anchor the retro faceplate.
            Color[] lights = { ColorTranslator.FromHtml("#CF84FF"), ColorTranslator.FromHtml("#43E4F2"), ColorTranslator.FromHtml("#F75E9B") };
            for (int i = 0; i < lights.Length; i++)
            {
                using (var brush = new SolidBrush(lights[i])) graphics.FillEllipse(brush, 222 + i * 48, 252, 18, 18);
            }

            // The play button is the central, readable silhouette at small sizes.
            using (var disc = new SolidBrush(ColorTranslator.FromHtml("#282342"))) graphics.FillEllipse(disc, 344, 306, 336, 336);
            using (var ring = new Pen(Gradient(new Rectangle(340, 302, 344, 344), "#CB84FF", "#42E4F2"), 18f))
                graphics.DrawEllipse(ring, 352, 314, 320, 320);
            using (var play = new SolidBrush(ColorTranslator.FromHtml("#F7F2FF")))
            using (var triangle = new GraphicsPath())
            {
                triangle.AddPolygon(new[] { new PointF(470, 400), new PointF(470, 548), new PointF(592, 474) });
                graphics.FillPath(play, triangle);
            }

            // Equalizer bars add the music cue without relying on text or logos.
            int[] heights = { 104, 178, 128, 224, 150, 194, 112 };
            float[] xs = { 236, 310, 384, 458, 532, 606, 680 };
            for (int i = 0; i < heights.Length; i++)
            {
                var bounds = new RectangleF(xs[i], 738 - heights[i], 38, heights[i]);
                using (var bar = RoundedRectangle(bounds, 18))
                using (var brush = new LinearGradientBrush(Rectangle.Round(bounds),
                    i % 2 == 0 ? ColorTranslator.FromHtml("#CB84FF") : ColorTranslator.FromHtml("#42E4F2"),
                    ColorTranslator.FromHtml("#8A75EF"), 90f))
                    graphics.FillPath(brush, bar);
            }

            bitmap.Save(memory, ImageFormat.Png);
            return memory.ToArray();
        }
    }

    private static LinearGradientBrush Gradient(Rectangle bounds, string start, string end)
    {
        return new LinearGradientBrush(bounds, ColorTranslator.FromHtml(start), ColorTranslator.FromHtml(end), 35f);
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
