// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace DualBootBridge
{
    internal static class Artwork
    {
        internal static Bitmap Draw(int size)
        {
            var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(image))
            using (var fill = new LinearGradientBrush(new Rectangle(0, 0, 64, 64),
                       Color.FromArgb(21, 186, 227), Color.FromArgb(49, 76, 217), 58f))
            using (var stroke = new Pen(Color.White, size <= 24 ? 5.8f : 5f))
            using (var edge = new Pen(Color.FromArgb(140, Color.White), 1.6f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 64f, size / 64f);
                g.FillEllipse(fill, 1, 1, 62, 62);
                g.DrawEllipse(edge, 2, 2, 60, 60);
                stroke.StartCap = stroke.EndCap = LineCap.Round;
                stroke.LineJoin = LineJoin.Round;
                g.DrawLines(stroke, new[] { new Point(16, 24), new Point(48, 24), new Point(39, 15) });
                g.DrawLines(stroke, new[] { new Point(48, 40), new Point(16, 40), new Point(25, 49) });
            }
            return image;
        }

#if BUILD_ICON
        public static void Main(string[] args)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            using (var writer = new BinaryWriter(File.Open(args[0], FileMode.CreateNew)))
            {
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)sizes.Length);
                byte[][] images = new byte[sizes.Length][];
                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; ++i)
                {
                    int size = sizes[i];
                    using (Bitmap image = Draw(size))
                    using (var ms = new MemoryStream())
                    {
                        image.Save(ms, ImageFormat.Png);
                        images[i] = ms.ToArray();
                    }
                    writer.Write((byte)(size % 256));
                    writer.Write((byte)(size % 256));
                    writer.Write((ushort)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(images[i].Length);
                    writer.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var picture in images) writer.Write(picture);
            }
        }
#endif
    }
}
