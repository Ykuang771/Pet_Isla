using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class SleepMotion
    {
        const int W = 627, H = 288;
        const int TuckFrames = 16;
        const int BreathSteps = 24;
        const double BreathPeriod = 5.4;
        const double Scale = 0.244954;
        static readonly Rect Canvas = new Rect(25.2069, 174.4 - 282 * Scale, W * Scale, H * Scale);
        public readonly Rect Bounds = new Rect(Canvas.X, Canvas.Y - 3, Canvas.Width, Canvas.Height + 3);
        public readonly DrawingImage Rest;
        private readonly BitmapSource[] frames = new BitmapSource[TuckFrames];
        private readonly byte[] restPixels;
        private readonly byte[] tuckedPixels;
        private readonly BitmapSource[] restBreath = new BitmapSource[BreathSteps];
        private readonly BitmapSource[] tuckedBreath = new BitmapSource[BreathSteps];
        private readonly float[] wChest, wHip, wBoot, wPony, wLtips, wAhoge, wHead;

        static BitmapSource Layer(byte[] pixels)
        {
            var result = BitmapSource.Create(W, H, 96, 96, PixelFormats.Pbgra32, null, pixels, W * 4);
            result.Freeze();
            return result;
        }

        static double Clamp(double x) { return Math.Min(1, Math.Max(0, x)); }

        static double Smooth(double t)
        {
            t = Clamp(t);
            return t * t * (3.0 - 2.0 * t);
        }

        static double Gauss2d(double x, double y, double cx, double cy, double sx, double sy)
        {
            double dx = (x - cx) / sx;
            double dy = (y - cy) / sy;
            return Math.Exp(-0.5 * (dx * dx + dy * dy));
        }

        static double BreathWave(double phase)
        {
            return Math.Pow(0.5 * (1.0 - Math.Cos(phase)), 1.35);
        }

        // Two exposures per drawing, then the same sleeping cel as the floor route.
        public static DrawingImage[] Settle()
        {
            var frames = new DrawingImage[5];
            int[] bottom = { 375, 372, 776, 775, 1165 };
            int[] left = { 36, 657, 48, 654, 42 };
            int[] right = { 590, 1202, 595, 1207, 595 };
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepSettle.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var sheet = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Pbgra32, null, 0);
                for (int i = 0; i < frames.Length; i++)
                {
                    int width = right[i] - left[i] + 16;
                    const int height = 326;
                    var data = new byte[width * height * 4];
                    sheet.CopyPixels(new Int32Rect(left[i] - 8, bottom[i] - height + 5, width, height), data, width * 4, 0);
                    MotionFrames.RemoveDetachedPixels(data, width);
                    for (int p = 0; p < data.Length; p += 4)
                        if (data[p + 3] < 24) Array.Clear(data, p, 4);
                    Art.ApplyRestPalettePixels(data, true, 18, 12, 7.5);
                    var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, data, width * 4);
                    bitmap.Freeze();
                    double unit = (116 + i * 1.45) / (width - 16);
                    double baseY = 176.1 - i * 0.375;
                    frames[i] = MotionFrames.Drawing(bitmap, new Rect(34 - i * .94 - 8 * unit,
                        baseY - (height - 5) * unit, width * unit, height * unit));
                }
            }
            return frames;
        }

        public SleepMotion()
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepTuck.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                sheet = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Pbgra32, null, 0);
            }
            for (int i = 0; i < TuckFrames; i++)
            {
                var src = new byte[W * H * 4];
                sheet.CopyPixels(new Int32Rect((i % 2) * W, (i / 2) * H, W, H), src, W * 4, 0);
                MotionFrames.RemoveDetachedPixels(src, W);
                for (int p = 0; p < src.Length; p += 4)
                    if (src[p + 3] < 24) Array.Clear(src, p, 4);
                if (i == 0) restPixels = src;
                if (i == TuckFrames - 1) tuckedPixels = src;
                frames[i] = Layer(src);
            }

            // Precompute v14 calm deep-sleep multi-zone anatomical weights with strict 0.00px floor lock.
            int total = W * H;
            wChest = new float[total];
            wHip = new float[total];
            wBoot = new float[total];
            wPony = new float[total];
            wLtips = new float[total];
            wAhoge = new float[total];
            wHead = new float[total];
            for (int y = 0; y < H; y++)
            {
                double floorPin = Smooth((248.0 - y) / 24.0);
                for (int x = 0; x < W; x++)
                {
                    int idx = y * W + x;
                    if (x >= 122 && y >= 250) continue; // hard floor contact pinned 0.00px
                    wChest[idx] = (float)(Gauss2d(x, y, 292.0, 155.0, 62.0, 48.0) * floorPin * Smooth((x - 205.0) / 35.0));
                    wHip[idx]   = (float)(Gauss2d(x, y, 428.0, 168.0, 68.0, 52.0) * floorPin * Smooth((535.0 - x) / 45.0));
                    wBoot[idx]  = (float)(Gauss2d(x, y, 535.0, 200.0, 42.0, 32.0) * Smooth((x - 485.0) / 35.0));
                    wPony[idx]  = (float)(Gauss2d(x, y, 325.0, 114.0, 68.0, 34.0) * Smooth((158.0 - y) / 32.0) * Smooth((x - 225.0) / 45.0));
                    wLtips[idx] = (float)(Gauss2d(x, y, 88.0, 232.0, 36.0, 32.0) * Smooth((138.0 - x) / 28.0) * Smooth((276.0 - y) / 14.0));
                    wAhoge[idx] = (float)(Gauss2d(x, y, 96.0, 116.0, 26.0, 22.0) * Smooth((132.0 - x) / 20.0) * Smooth((150.0 - y) / 20.0));
                    wHead[idx]  = (float)(Gauss2d(x, y, 185.0, 130.0, 55.0, 50.0) * Smooth((215.0 - y) / 45.0) * Smooth((245.0 - x) / 35.0));
                }
            }
            Rest = At(0, 0, 0, 0);
        }

        private BitmapSource RenderBreathFrame(byte[] src, double phase)
        {
            double inhChest = BreathWave(phase);
            double inhHip = BreathWave(phase - 0.35);
            double inhHair = BreathWave(phase - 0.65);

            var dst = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int idx = y * W + x;
                    double dy =
                        -4.4 * inhChest * wChest[idx]
                        - 3.2 * inhHip * wHip[idx]
                        - 1.0 * inhHip * wBoot[idx]
                        - 2.4 * inhHair * wPony[idx]
                        - 1.2 * inhHair * wLtips[idx]
                        - 2.2 * inhHair * wAhoge[idx]
                        - 0.6 * inhChest * wHead[idx];
                    double dx =
                        -0.8 * inhChest * wChest[idx]
                        + 0.9 * inhHip * wHip[idx]
                        + 0.6 * inhHip * wBoot[idx]
                        + 1.9 * inhHair * wPony[idx]
                        - 2.5 * inhHair * wLtips[idx];

                    double sx = x - dx;
                    double sy = y - dy;
                    int x0 = (int)Math.Floor(sx);
                    int y0 = (int)Math.Floor(sy);
                    if (x0 < 0 || y0 < 0 || x0 >= W - 1 || y0 >= H - 1) continue;
                    double fx = sx - x0;
                    double fy = sy - y0;
                    double w00 = (1.0 - fx) * (1.0 - fy);
                    double w10 = fx * (1.0 - fy);
                    double w01 = (1.0 - fx) * fy;
                    double w11 = fx * fy;

                    int p00 = (y0 * W + x0) * 4;
                    int p10 = p00 + 4;
                    int p01 = p00 + W * 4;
                    int p11 = p01 + 4;
                    int dp = idx * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        double v = src[p00 + c] * w00 + src[p10 + c] * w10 + src[p01 + c] * w01 + src[p11 + c] * w11;
                        dst[dp + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5));
                    }
                }
            }
            return Layer(dst);
        }

        private BitmapSource BreathBitmap(bool tucked, int step)
        {
            var cache = tucked ? tuckedBreath : restBreath;
            if (cache[step] == null)
            {
                double phase = step * (2.0 * Math.PI / BreathSteps);
                cache[step] = RenderBreathFrame(tucked ? tuckedPixels : restPixels, phase);
            }
            return cache[step];
        }

        public DrawingImage At(double seconds, double strength, double tuck, double follow)
        {
            int i = (int)Math.Round((TuckFrames - 1) * Clamp(tuck));
            if (i == 0 && strength == 0 && Rest != null) return Rest;

            BitmapSource bmp;
            if (strength > 0.05 && (i == 0 || i == TuckFrames - 1))
            {
                double cyc = ((seconds % BreathPeriod) + BreathPeriod) % BreathPeriod;
                int step = ((int)Math.Round(cyc / BreathPeriod * BreathSteps)) % BreathSteps;
                bmp = BreathBitmap(i == TuckFrames - 1, step);
            }
            else
            {
                bmp = frames[i];
            }

            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, MotionFrames.Width, MotionFrames.Height));
                dc.DrawImage(bmp, Canvas);
            }
            drawing.Freeze();
            var result = new DrawingImage(drawing);
            result.Freeze();
            return result;
        }
    }
}
