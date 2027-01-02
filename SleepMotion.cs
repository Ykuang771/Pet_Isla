using System;
using System.Collections.Generic;
using System.IO;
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
        internal static readonly Rect Canvas = new Rect(25.2069, 174.4 - 282 * Scale, W * Scale, H * Scale);
        public static readonly Rect SleepBounds = new Rect(Canvas.X, Canvas.Y - 3, Canvas.Width, Canvas.Height + 3);
        public readonly Rect Bounds = SleepBounds;
        public readonly DrawingImage Rest;

        private const float TapScale = 4096f;
        private const double InvTapScale = 1.0 / 4096.0;

        private struct SleepTap
        {
            public short X, Y, Cx, Cy, Hx, Hy, Rx, Ry;
        }

        private readonly MotionCodec.StreamingClip tuckStream;
        private readonly byte[] restPixels;
        private byte[] tuckedPixels;
        private readonly byte[] breathScratch = new byte[W * H * 4];
        private readonly SleepTap[] taps;
        private int lastRestBreathStep = -1, lastTuckedBreathStep = -1;
        private DrawingImage lastRestBreath, lastTuckedBreath;

        // Reusable live WriteableBitmap for zero-WIC-allocation desktop playback!
        private WriteableBitmap liveWb;
        private DrawingImage liveDrawing;
        private int liveStateKey = int.MinValue;

        internal static DrawingImage WrapDrawing(BitmapSource bmp)
        {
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

#if BAKE
        internal static MotionClipFrame[] BakeTuckFrames()
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepTuck.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                sheet = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Pbgra32, null, 0);
            }
            var result = new MotionClipFrame[TuckFrames];
            for (int i = 0; i < TuckFrames; i++)
            {
                var src = new byte[W * H * 4];
                sheet.CopyPixels(new Int32Rect((i % 2) * W, (i / 2) * H, W, H), src, W * 4, 0);
                MotionFrames.RemoveDetachedPixels(src, W);
                for (int p = 0; p < src.Length; p += 4)
                    if (src[p + 3] < 24) Array.Clear(src, p, 4);
                result[i] = new MotionClipFrame(src, W, H, Canvas);
            }
            return result;
        }
#endif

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

        public static DrawingImage LoadRestOnly(MotionPack pack)
        {
            var f0 = MotionCodec.DecodeFirstFrameRaw(pack, "sleep/tuck");
            return WrapDrawing(Layer(f0.Pixels));
        }

        public SleepMotion(MotionPack pack, DrawingImage sharedRest = null)
        {
            // Decode ONLY frame 0 on startup (~722 KB instead of 16 x 722 KB = 11.55 MB!).
            // Frames 1..15 stream strictly on demand during the brief head-tuck animation and release right after!
            var f0 = MotionCodec.DecodeFirstFrameRaw(pack, "sleep/tuck");
            if (f0.Width != W || f0.Height != H) throw new InvalidDataException("Invalid sleep tuck dimensions");
            restPixels = f0.Pixels;
            Rest = sharedRest ?? WrapDrawing(Layer(restPixels));
            tuckStream = new MotionCodec.StreamingClip(pack, "sleep/tuck");

            // Two-pass exact allocation of compact 16-byte Q4.12 fixed-point anatomical taps (~1.8 MB,
            // zero List doubling LOH spike, 1/4096 px precision, strict 0.00px floor contact lock).
            int count = BuildTaps(null);
            taps = new SleepTap[count];
            BuildTaps(taps);
        }

        private static int BuildTaps(SleepTap[] dest)
        {
            int n = 0;
            for (int y = 0; y < H; y++)
            {
                double floorPin = Smooth((248.0 - y) / 24.0);
                double pnyY = Smooth((158.0 - y) / 32.0);
                double ltpY = Smooth((276.0 - y) / 14.0);
                double ahoY = Smooth((150.0 - y) / 20.0);
                double hedY = Smooth((215.0 - y) / 45.0);
                for (int x = 0; x < W; x++)
                {
                    if (x >= 122 && y >= 250) continue; // hard floor contact pinned 0.00px
                    float wc = (float)(Gauss2d(x, y, 292.0, 155.0, 62.0, 48.0) * floorPin * Smooth((x - 205.0) / 35.0));
                    float wh = (float)(Gauss2d(x, y, 428.0, 168.0, 68.0, 52.0) * floorPin * Smooth((535.0 - x) / 45.0));
                    float wb = (float)(Gauss2d(x, y, 535.0, 200.0, 42.0, 32.0) * Smooth((x - 485.0) / 35.0));
                    float wp = (float)(Gauss2d(x, y, 325.0, 114.0, 68.0, 34.0) * pnyY * Smooth((x - 225.0) / 45.0));
                    float wl = (float)(Gauss2d(x, y, 88.0, 232.0, 36.0, 32.0) * Smooth((138.0 - x) / 28.0) * ltpY);
                    float wa = (float)(Gauss2d(x, y, 96.0, 116.0, 26.0, 22.0) * Smooth((132.0 - x) / 20.0) * ahoY);
                    float wd = (float)(Gauss2d(x, y, 185.0, 130.0, 55.0, 50.0) * hedY * Smooth((245.0 - x) / 35.0));
                    float cx = -0.8f * wc;
                    float cy = -4.4f * wc - 0.6f * wd;
                    float hx = 0.9f * wh + 0.6f * wb;
                    float hy = -3.2f * wh - 1.0f * wb;
                    float rx = 1.9f * wp - 2.5f * wl;
                    float ry = -2.4f * wp - 1.2f * wl - 2.2f * wa;
                    if (Math.Abs(cx) + Math.Abs(hx) + Math.Abs(rx) < 0.005f &&
                        Math.Abs(cy) + Math.Abs(hy) + Math.Abs(ry) < 0.005f) continue;
                    if (dest != null)
                    {
                        dest[n] = new SleepTap {
                            X = (short)x, Y = (short)y,
                            Cx = (short)Math.Round(cx * TapScale), Cy = (short)Math.Round(cy * TapScale),
                            Hx = (short)Math.Round(hx * TapScale), Hy = (short)Math.Round(hy * TapScale),
                            Rx = (short)Math.Round(rx * TapScale), Ry = (short)Math.Round(ry * TapScale)
                        };
                    }
                    n++;
                }
            }
            return n;
        }

        private void RenderBreathPixels(byte[] src, double phase)
        {
            double sChest = BreathWave(phase) * InvTapScale;
            double sHip = BreathWave(phase - 0.35) * InvTapScale;
            double sHair = BreathWave(phase - 0.65) * InvTapScale;

            var dst = breathScratch;
            Buffer.BlockCopy(src, 0, dst, 0, dst.Length);
            int rowStride = W * 4;
            for (int k = 0; k < taps.Length; k++)
            {
                SleepTap tap = taps[k];
                double dx = sChest * tap.Cx + sHip * tap.Hx + sHair * tap.Rx;
                double dy = sChest * tap.Cy + sHip * tap.Hy + sHair * tap.Ry;
                double sx = tap.X - dx;
                double sy = tap.Y - dy;
                int x0 = (int)Math.Floor(sx);
                int y0 = (int)Math.Floor(sy);
                int dp = (tap.Y * W + tap.X) * 4;
                if (x0 < 0 || y0 < 0 || x0 >= W - 1 || y0 >= H - 1)
                {
                    dst[dp] = dst[dp + 1] = dst[dp + 2] = dst[dp + 3] = 0;
                    continue;
                }
                double fx = sx - x0;
                double fy = sy - y0;
                double w00 = (1.0 - fx) * (1.0 - fy);
                double w10 = fx * (1.0 - fy);
                double w01 = (1.0 - fx) * fy;
                double w11 = fx * fy;

                int p00 = (y0 * W + x0) * 4;
                int p10 = p00 + 4;
                int p01 = p00 + rowStride;
                int p11 = p01 + 4;
                for (int c = 0; c < 4; c++)
                {
                    double v = src[p00 + c] * w00 + src[p10 + c] * w10 + src[p01 + c] * w01 + src[p11 + c] * w11;
                    dst[dp + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5));
                }
            }
        }

        private byte[] EnsureTuckedPixels()
        {
            if (tuckedPixels == null)
            {
                tuckedPixels = tuckStream.GetPixelsCopy(TuckFrames - 1);
                // Release streaming scratch buffers (~1.62 MB LOH) immediately during the long tucked hold!
                tuckStream.Release();
            }
            return tuckedPixels;
        }

        private DrawingImage BreathDrawing(bool tucked, int step)
        {
            if (tucked)
            {
                if (lastTuckedBreathStep != step || lastTuckedBreath == null)
                {
                    double phase = step * (2.0 * Math.PI / BreathSteps);
                    RenderBreathPixels(EnsureTuckedPixels(), phase);
                    lastTuckedBreath = WrapDrawing(Layer(breathScratch));
                    lastTuckedBreathStep = step;
                }
                return lastTuckedBreath;
            }
            if (lastRestBreathStep != step || lastRestBreath == null)
            {
                double phase = step * (2.0 * Math.PI / BreathSteps);
                RenderBreathPixels(restPixels, phase);
                lastRestBreath = WrapDrawing(Layer(breathScratch));
                lastRestBreathStep = step;
            }
            return lastRestBreath;
        }

        private void EnsureLiveBuffer()
        {
            if (liveWb != null) return;
            liveWb = new WriteableBitmap(W, H, 96, 96, PixelFormats.Pbgra32, null);
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, MotionFrames.Width, MotionFrames.Height));
                dc.DrawImage(liveWb, Canvas);
            }
            liveDrawing = new DrawingImage(group);
        }

        // Zero-allocation desktop live rendering via a single reusable WriteableBitmap!
        public DrawingImage AtLive(double seconds, double strength, double tuck, double follow)
        {
            int i = (int)Math.Round((TuckFrames - 1) * Clamp(tuck));
            if (i == 0 && tuckedPixels != null)
            {
                tuckedPixels = null;
                tuckStream.Release();
            }
            if (i == 0 && strength == 0) return Rest;

            EnsureLiveBuffer();
            if (strength > 0.05 && (i == 0 || i == TuckFrames - 1))
            {
                double cyc = ((seconds % BreathPeriod) + BreathPeriod) % BreathPeriod;
                int step = ((int)Math.Round(cyc / BreathPeriod * BreathSteps)) % BreathSteps;
                bool tucked = i == TuckFrames - 1;
                int key = (tucked ? 1000 : 2000) + step;
                if (liveStateKey != key)
                {
                    double phase = step * (2.0 * Math.PI / BreathSteps);
                    RenderBreathPixels(tucked ? EnsureTuckedPixels() : restPixels, phase);
                    liveWb.WritePixels(new Int32Rect(0, 0, W, H), breathScratch, W * 4, 0);
                    liveStateKey = key;
                }
                return liveDrawing;
            }

            int tuckKey = 3000 + i;
            if (liveStateKey != tuckKey)
            {
                if (i == 0) liveWb.WritePixels(new Int32Rect(0, 0, W, H), restPixels, W * 4, 0);
                else tuckStream.CopyFrameToWriteable(i, liveWb);
                liveStateKey = tuckKey;
            }
            return liveDrawing;
        }

        // Pure immutable frames (for SelfTest & pixel-exact audits).
        public DrawingImage At(double seconds, double strength, double tuck, double follow)
        {
            int i = (int)Math.Round((TuckFrames - 1) * Clamp(tuck));
            if (i == 0 && strength == 0 && Rest != null) return Rest;

            if (strength > 0.05 && (i == 0 || i == TuckFrames - 1))
            {
                double cyc = ((seconds % BreathPeriod) + BreathPeriod) % BreathPeriod;
                int step = ((int)Math.Round(cyc / BreathPeriod * BreathSteps)) % BreathSteps;
                return BreathDrawing(i == TuckFrames - 1, step);
            }
            if (i == 0) return Rest;
            return tuckStream.GetFrame(i, WrapDrawing);
        }

        public void ReleaseTransient()
        {
            tuckStream.Release();
            tuckedPixels = null;
            lastRestBreath = null;
            lastTuckedBreath = null;
            lastRestBreathStep = lastTuckedBreathStep = -1;
        }
    }
}
