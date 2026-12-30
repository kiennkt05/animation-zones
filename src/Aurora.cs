using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal sealed class AuroraScene : IDisposable
{
    private const int Width = 960;
    private const int Height = 112;
    private const float DesignWidth = 1920;
    private const float DesignHeight = 224;
    private const float Shore = 179;

    private readonly Bitmap sky = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
    private readonly Bitmap terrain;
    private readonly int[] darkSky = new int[Width * Height];
    private readonly int[] pixels = new int[Width * Height];
    private readonly double[] gaussian = new double[257];
    private readonly Star[] stars = new Star[217];
    private readonly Ribbon[] ribbons =
    {
        new Ribbon(0.58, 0.32, 0.13, 0.089, 0.6,  0.55, Color.FromArgb(109, 88, 239)),
        new Ribbon(0.35, 0.35, 0.16, 0.113, 2.8,  0.84, Color.FromArgb(38, 168, 222)),
        new Ribbon(0.44, 0.28, 0.10, 0.124, 0.4,  1.0, Color.FromArgb(52, 224, 157))
    };

    public AuroraScene()
    {
        for (int i = 0; i < gaussian.Length; i++)
            gaussian[i] = Math.Exp(-0.5 * Math.Pow(i / 64.0, 2));
        var random = new Random(1907);
        for (int i = 0; i < stars.Length; i++)
        {
            stars[i] = new Star(
                (float)(random.NextDouble() * DesignWidth),
                (float)(random.NextDouble() * 157),
                (float)(0.31 + Math.Pow(random.NextDouble(), 7) * 1.0),
                36 + random.Next(75), random.NextDouble() * 6.28);
        }
        CreateDarkSky(random);
        terrain = CreateTerrain(random);
    }

    public void Paint(Graphics graphics, Size size, double time)
    {
        UpdateSky(time);
        GraphicsState state = graphics.Save();
        graphics.ScaleTransform(size.Width / DesignWidth, size.Height / DesignHeight);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.Bilinear;
        graphics.DrawImage(sky, 0, 0, DesignWidth, DesignHeight);
        DrawStars(graphics, time);
        DrawMoon(graphics);
        DrawMeteor(graphics, time);
        DrawWater(graphics, time);
        graphics.DrawImageUnscaled(terrain, 0, 0);
        graphics.Restore(state);
    }

    public void Dispose()
    {
        terrain.Dispose();
        sky.Dispose();
    }

    private void CreateDarkSky(Random random)
    {
        for (int y = 0; y < Height; y++)
        {
            double v = y / (double)Height;
            for (int x = 0; x < Width; x++)
            {
                double u = x / (double)Width;
                double haze = Math.Pow(v, 3.7) * (0.45 + 0.55 * Math.Sin(u * Math.PI));
                double violet = Bell((u - 0.82) * 3.7) * Bell((v - 0.62) * 3.0);
                double moon = Bell((u - 0.814) * 19) * Bell((v - 0.29) * 8);
                double grain = random.NextDouble() * 2.5;
                darkSky[y * Width + x] = Pack(4 + 14 * haze + 12 * violet + 9 * moon + grain,
                                              9 + 28 * haze + 7 * violet + 11 * moon + grain,
                                              23 + 36 * haze + 17 * violet + 17 * moon + grain);
            }
        }
    }

    private void UpdateSky(double time)
    {
        Array.Copy(darkSky, pixels, pixels.Length);
        foreach (Ribbon ribbon in ribbons)
        {
            double movement = time * 0.22 + ribbon.Phase;
            for (int x = 0; x < Width; x++)
            {
                double u = x / (double)Width;
                double envelope = Bell((u - ribbon.Center) / ribbon.Span);
                double fold = Math.Sin(u * 19 + movement) + 0.36 * Math.Sin(u * 45 - movement * 0.8);
                double lowerEdge = Height * (0.49 + ribbon.Altitude - ribbon.Arc * Math.Cos((u - 0.32) * 4.8)
                                              + 0.07 * fold + 0.022 * Math.Sin(u * 79 + movement * 0.9));
                double curtain = 0.54 + 0.27 * Math.Sin(u * 128 + fold * 1.35 - movement)
                                      + 0.10 * Math.Sin(u * 239 - movement * 0.46);
                double brightness = envelope * ribbon.Strength *
                                    (0.51 + 0.23 * Math.Sin(u * 16 - movement) + 0.25 * curtain);
                double height = 10 + 11 * curtain + 7 * envelope;
                int minY = Math.Max(0, (int)(lowerEdge - height * 3));
                int maxY = Math.Min(Height - 1, (int)(lowerEdge + 11));
                for (int y = minY; y <= maxY; y++)
                {
                    double offset = y - lowerEdge;
                    double halo = Bell((offset + height * 0.45) / (height * 0.77));
                    double body = Bell((offset + height * 0.16) / (offset > 0 ? 3.4 : height * 0.56));
                    double edge = Bell(offset / 1.8);
                    double power = brightness * (halo * 0.16 + body * (0.21 + curtain * 0.55) + edge * 0.16);
                    double blueFade = Math.Min(1, Math.Max(0, -offset / (height * 2)));
                    int i = y * Width + x;
                    int background = pixels[i];
                    pixels[i] = Pack(
                        ((background >> 16) & 255) + (ribbon.Color.R + blueFade * 28) * power,
                        ((background >> 8) & 255) + ribbon.Color.G * power,
                        (background & 255) + (ribbon.Color.B + blueFade * 45) * power);
                }
            }
        }

        BitmapData data = sky.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, sky.PixelFormat);
        try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
        finally { sky.UnlockBits(data); }
    }

    private void DrawStars(Graphics graphics, double time)
    {
        using (var brush = new SolidBrush(Color.White))
        {
            foreach (Star star in stars)
            {
                int alpha = star.Brightness + (int)(23 * Math.Sin(star.Phase + time * 0.68));
                if (star.Radius > 1)
                {
                    brush.Color = Color.FromArgb(alpha / 5, 149, 195, 254);
                    graphics.FillEllipse(brush, star.X - 3.3f, star.Y - 3.3f, 6.6f, 6.6f);
                }
                brush.Color = Color.FromArgb(alpha, 212, 232, 255);
                graphics.FillEllipse(brush, star.X - star.Radius, star.Y - star.Radius, star.Radius * 2, star.Radius * 2);
            }
        }
    }

    private static void DrawMoon(Graphics graphics)
    {
        const float x = 1562;
        const float y = 65;
        using (var shape = new GraphicsPath(FillMode.Alternate))
        using (var silver = new SolidBrush(Color.FromArgb(239, 248, 252)))
        {
            shape.AddClosedCurve(new[]
            {
                new PointF(x + 2, y - 10), new PointF(x - 7, y - 5), new PointF(x - 6, y + 6),
                new PointF(x + 3, y + 9), new PointF(x + 8, y + 5), new PointF(x + 0, y + 3),
                new PointF(x - 2, y - 4)
            }, 0.54f);
            graphics.FillPath(silver, shape);
        }
    }

    private static void DrawMeteor(Graphics graphics, double time)
    {
        double passage = (time + 7) % 24;
        if (passage >= 1.45) return;

        float x = 1310 - (float)(passage * 191);
        float y = 29 + (float)(passage * 31);
        int alpha = (int)(200 * Math.Sin(passage / 1.45 * Math.PI));
        var head = new PointF(x, y);
        var tail = new PointF(x + 100, y - 16);
        using (var trail = new LinearGradientBrush(head, tail, Color.FromArgb(alpha, 214, 246, 255),
                                                    Color.FromArgb(0, 143, 185, 255)))
        using (var pen = new Pen(trail, 1.15f))
            graphics.DrawLine(pen, head, tail);
    }

    private void DrawWater(Graphics graphics, double time)
    {
        RectangleF lake = new RectangleF(0, Shore, DesignWidth, DesignHeight - Shore);
        using (var water = new LinearGradientBrush(lake, Color.FromArgb(8, 25, 43),
                                                   Color.FromArgb(5, 13, 26), 90f))
            graphics.FillRectangle(water, lake);

        using (var pen = new Pen(Color.White, 1))
        {
            for (int i = 0; i < 97; i++)
            {
                float distance = (float)((i * 0.61803398875) % 1);
                float y = Shore + distance * (DesignHeight - Shore);
                float drift = (float)(Math.Sin(time * 0.36 + i * 6.65) * (5 + 15 * distance));
                float x = (float)(DesignWidth * ((i * 0.31830988618) % 1)) + drift;
                float length = 15 + distance * (10 + (i % 7) * 17);
                double glint = 0.53 + 0.47 * Math.Cos(i * 3.37 + time * 0.45);
                double reflectedLight = 0.55 + 0.45 * Math.Cos((x - 750) / 530);
                pen.Color = Color.FromArgb((int)(11 + 50 * glint * reflectedLight * (1 - distance * 0.66)),
                                            67, 158, 163);
                graphics.DrawLine(pen, x, y, x + length, y);
            }
        }
    }

    private static Bitmap CreateTerrain(Random random)
    {
        var bitmap = new Bitmap((int)DesignWidth, (int)DesignHeight, PixelFormat.Format32bppPArgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            DrawRidge(graphics, random, new[] { 145, 149, 129, 118, 146, 153, 148, 157, 141, 123, 137, 150, 146, 125, 146 },
                      Color.FromArgb(41, 63, 91), Color.FromArgb(24, 46, 66), 7, Shore, true);
            DrawRidge(graphics, random, new[] { 151, 144, 128, 145, 166, 159, 171, 169, 157, 153, 164, 175, 158, 143, 148 },
                      Color.FromArgb(22, 47, 67), Color.FromArgb(14, 34, 51), 5, Shore, true);
            DrawRidge(graphics, random, new[] { 164, 160, 168, 175, 172, 171, 177, 178, 173, 178, 173, 171, 175, 167, 162 },
                      Color.FromArgb(10, 31, 40), Color.FromArgb(7, 24, 31), 3, Shore, false);

            using (var pen = new Pen(Color.FromArgb(49, 84, 104), 0.85f))
                graphics.DrawLine(pen, 192, Shore, 1696, Shore);

            using (var silhouette = new SolidBrush(Color.FromArgb(3, 11, 18)))
            {
                var left = new PointF[39];
                var right = new PointF[40];
                for (int i = 0; i < 37; i++)
                {
                    double taper = i / 36.0;
                    float leftX = i * 12.3f;
                    float leftY = (float)(196 + taper * 27 + random.NextDouble() * 3);
                    left[i] = new PointF(leftX, leftY);
                    float rightX = DesignWidth - i * 11.6f;
                    float rightY = (float)(191 + taper * 33 + random.NextDouble() * 3);
                    right[i] = new PointF(rightX, rightY);
                    if (i % 2 == 0)
                    {
                        DrawPine(graphics, silhouette, leftX, leftY + 2,
                                 (float)((13 + random.NextDouble() * 36) * (1 - taper)));
                        DrawPine(graphics, silhouette, rightX, rightY + 2,
                                 (float)((15 + random.NextDouble() * 39) * (1 - taper)));
                    }
                }
                left[37] = new PointF(451, DesignHeight);
                left[38] = new PointF(0, DesignHeight);
                right[37] = new PointF(1490, DesignHeight);
                right[38] = new PointF(1920, DesignHeight);
                right[39] = right[0];
                graphics.FillPolygon(silhouette, left);
                graphics.FillPolygon(silhouette, right);
            }
        }
        return bitmap;
    }

    private static void DrawRidge(Graphics graphics, Random random, int[] control, Color top, Color bottom,
                                  float roughness, float baseline, bool facets)
    {
        int steps = (control.Length - 1) * 28;
        var outline = new PointF[steps + 3];
        double jagged = 0;
        for (int i = 0; i <= steps; i++)
        {
            double position = i * (control.Length - 1.0) / steps;
            int index = Math.Min(control.Length - 2, (int)position);
            double blend = position - index;
            jagged = jagged * 0.63 + (random.NextDouble() - 0.5) * roughness;
            float y = (float)(control[index] + (control[index + 1] - control[index]) * blend + jagged);
            outline[i] = new PointF(DesignWidth * i / steps, Math.Min(baseline, y));
        }
        outline[steps + 1] = new PointF(DesignWidth, baseline);
        outline[steps + 2] = new PointF(0, baseline);
        using (var gradient = new LinearGradientBrush(new RectangleF(0, 110, DesignWidth, baseline - 110),
                                                       top, bottom, 90))
            graphics.FillPolygon(gradient, outline);

        if (!facets) return;
        using (var shade = new SolidBrush(Color.FromArgb(56, 3, 13, 27)))
        using (var light = new SolidBrush(Color.FromArgb(18, 167, 196, 230)))
        {
            for (int i = 1; i < control.Length - 1; i++)
            {
                if (control[i] >= control[i - 1] || control[i] >= control[i + 1]) continue;
                int peakIndex = i * 28;
                PointF peak = outline[peakIndex];
                PointF slope = outline[peakIndex + 17];
                graphics.FillPolygon(shade, new[] { peak, slope, new PointF(slope.X + 24, baseline),
                                                      new PointF(peak.X + 56, baseline - 6) });
                graphics.FillPolygon(light, new[] { peak, outline[peakIndex - 5],
                                                      new PointF(peak.X - 37, peak.Y + 23),
                                                      new PointF(peak.X - 6, peak.Y + 8) });
            }
        }
    }

    private static void DrawPine(Graphics graphics, Brush brush, float x, float y, float height)
    {
        if (height < 4) return;
        float top = y - height;
        float spread = height * 0.20f;
        graphics.FillPolygon(brush, new[]
        {
            new PointF(x, top), new PointF(x + spread * 0.49f, top + height * 0.38f),
            new PointF(x + spread * 0.24f, top + height * 0.36f),
            new PointF(x + spread * 0.73f, top + height * 0.62f),
            new PointF(x + spread * 0.44f, top + height * 0.61f),
            new PointF(x + spread, y - height * 0.12f), new PointF(x + height * 0.045f, y),
            new PointF(x - height * 0.04f, y), new PointF(x - spread * 0.91f, y - height * 0.10f),
            new PointF(x - spread * 0.40f, top + height * 0.61f),
            new PointF(x - spread * 0.68f, top + height * 0.64f),
            new PointF(x - spread * 0.19f, top + height * 0.36f),
            new PointF(x - spread * 0.48f, top + height * 0.40f)
        });
    }

    private double Bell(double distance)
    {
        int index = (int)(Math.Abs(distance) * 64);
        return index < gaussian.Length ? gaussian[index] : 0;
    }

    private static int Pack(double red, double green, double blue)
    {
        return (255 << 24) | ((int)Math.Min(255, red) << 16) |
            ((int)Math.Min(255, green) << 8) | (int)Math.Min(255, blue);
    }

    private struct Star
    {
        public readonly float X, Y, Radius;
        public readonly int Brightness;
        public readonly double Phase;

        public Star(float x, float y, float radius, int brightness, double phase)
        {
            X = x; Y = y; Radius = radius; Brightness = brightness; Phase = phase;
        }
    }

    private sealed class Ribbon
    {
        public readonly double Center, Span, Altitude, Arc, Phase, Strength;
        public readonly Color Color;

        public Ribbon(double center, double span, double altitude, double arc, double phase, double strength, Color color)
        {
            Center = center; Span = span; Altitude = altitude; Arc = arc; Phase = phase; Strength = strength; Color = color;
        }
    }
}
