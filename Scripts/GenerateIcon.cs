using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace TaskbarHardwareMonitor.Scripts
{
    /// <summary>
    /// Генератор иконки приложения: плотный тёмно-синий squircle с яркой голубой обводкой,
    /// утолщённым контуром микрочипа и белой линией пульса.
    /// Размеры: 16×16, 24×24, 32×32, 48×48, 256×256.
    /// </summary>
    internal static class IconGeneratorHelper
    {
        public static void Generate()
        {
            string outDir = @"C:\TaskbarHardwareMonitor\Resources";
            if (!Directory.Exists(outDir))
                Directory.CreateDirectory(outDir);

            string icoPath = Path.Combine(outDir, "app.ico");

            int[] sizes = { 16, 24, 32, 48, 256 };
            var pngBytesList = new List<byte[]>();

            foreach (int sz in sizes)
            {
                using Bitmap bmp = DrawIconBitmap(sz);
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                pngBytesList.Add(ms.ToArray());
            }

            using var fs = File.Create(icoPath);
            using var bw = new BinaryWriter(fs);

            // ICONDIR
            bw.Write((ushort)0); // Reserved
            bw.Write((ushort)1); // Type = ICO
            bw.Write((ushort)sizes.Length); // Image count

            int headerSize = 6 + (16 * sizes.Length);
            int offset = headerSize;

            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                byte[] data = pngBytesList[i];

                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Width
                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Height
                bw.Write((byte)0);                    // Color count
                bw.Write((byte)0);                    // Reserved
                bw.Write((ushort)1);                  // Planes
                bw.Write((ushort)32);                 // BitCount
                bw.Write((uint)data.Length);          // Bytes in res
                bw.Write((uint)offset);               // Image offset

                offset += data.Length;
            }

            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write(pngBytesList[i]);
            }

            bw.Flush();
        }

        private static Bitmap DrawIconBitmap(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // Squircle занимает ~88% площади холста
            float pad = size * 0.06f;
            var rect = new RectangleF(pad, pad, size - pad * 2, size - pad * 2);
            float radius = size * 0.18f;

            // Путь скруглённого квадрата
            using var path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();

            // Плотный тёмно-синий градиент (#1E3A8A → #0F172A)
            using var gradientBrush = new LinearGradientBrush(
                rect, Color.FromArgb(255, 30, 58, 138), Color.FromArgb(255, 15, 23, 42),
                LinearGradientMode.Vertical);
            g.FillPath(gradientBrush, path);

            // Яркая голубая обводка (#38BDF8): 2px для 32x32, масштабируемая
            float borderWidth = Math.Max(1.0f, 2.0f * (size / 32.0f));
            using var borderPen = new Pen(Color.FromArgb(255, 56, 189, 248), borderWidth);
            g.DrawPath(borderPen, path);

            // Внутренний контур микрочипа (утолщённый) — голубой #38BDF8
            float chipPad = size * 0.22f;
            var chipRect = new RectangleF(chipPad, chipPad, size - chipPad * 2, size - chipPad * 2);
            float chipRadius = size * 0.06f;

            using var chipPath = new GraphicsPath();
            float cd = chipRadius * 2f;
            chipPath.AddArc(chipRect.X, chipRect.Y, cd, cd, 180, 90);
            chipPath.AddArc(chipRect.Right - cd, chipRect.Y, cd, cd, 270, 90);
            chipPath.AddArc(chipRect.Right - cd, chipRect.Bottom - cd, cd, cd, 0, 90);
            chipPath.AddArc(chipRect.X, chipRect.Bottom - cd, cd, cd, 90, 90);
            chipPath.CloseFigure();

            float chipPenWidth = Math.Max(1.5f, 3.0f * (size / 32.0f));
            using var chipPen = new Pen(Color.FromArgb(255, 56, 189, 248), chipPenWidth);
            g.DrawPath(chipPen, chipPath);

            // Ножки микрочипа — крупные, контрастные, #38BDF8
            using var pinBrush = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
            float pinW = Math.Max(1.5f, 4.0f * (size / 32.0f));
            float pinH = Math.Max(2.0f, 6.0f * (size / 32.0f));

            int pinCount = size >= 48 ? 3 : size >= 24 ? 2 : 1;

            for (int p = 0; p < pinCount; p++)
            {
                float frac = (p + 1f) / (pinCount + 1f);

                // Сверху
                float px = chipRect.X + chipRect.Width * frac - pinW / 2f;
                g.FillRectangle(pinBrush, px, chipRect.Y - pinH, pinW, pinH);
                // Снизу
                g.FillRectangle(pinBrush, px, chipRect.Bottom, pinW, pinH);
                // Слева
                float py = chipRect.Y + chipRect.Height * frac - pinW / 2f;
                g.FillRectangle(pinBrush, chipRect.X - pinH, py, pinH, pinW);
                // Справа
                g.FillRectangle(pinBrush, chipRect.Right, py, pinH, pinW);
            }

            // Белая жирная линия графика-пульса (#FFFFFF)
            float pulseWidth = Math.Max(2.0f, 2.5f * (size / 32.0f));
            using var pulsePen = new Pen(Color.FromArgb(255, 255, 255, 255), pulseWidth)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            var pulsePts = new[]
            {
                new PointF(chipRect.X + chipRect.Width * 0.05f, chipRect.Y + chipRect.Height * 0.50f),
                new PointF(chipRect.X + chipRect.Width * 0.25f, chipRect.Y + chipRect.Height * 0.50f),
                new PointF(chipRect.X + chipRect.Width * 0.38f, chipRect.Y + chipRect.Height * 0.18f),
                new PointF(chipRect.X + chipRect.Width * 0.50f, chipRect.Y + chipRect.Height * 0.82f),
                new PointF(chipRect.X + chipRect.Width * 0.62f, chipRect.Y + chipRect.Height * 0.35f),
                new PointF(chipRect.X + chipRect.Width * 0.75f, chipRect.Y + chipRect.Height * 0.50f),
                new PointF(chipRect.X + chipRect.Width * 0.95f, chipRect.Y + chipRect.Height * 0.50f)
            };

            g.DrawLines(pulsePen, pulsePts);

            return bmp;
        }
    }
}
