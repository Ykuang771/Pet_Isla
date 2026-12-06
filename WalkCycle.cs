using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed partial class WalkCycle
    {
        public const double CycleDistance = 56;
        private const double Stance = .61, Thigh = 26.7, Shin = 33.4;
        private const double UpperArm = 21.1, Forearm = 20.1;
        private const double Ground = 173.5;
        internal static readonly Rect HairBounds = new Rect(44, 16, 66, 90);

        private static readonly Geometry Head = Shape("M 45,16 L 109,16 110,53 98,57 93,57 89,55 83,57 81,71 81,93 79,103 49,104 Z");

        public BitmapSource BakeHair(double phase, double strength)
        {
            const int padding = 8, density = 3;
            int width = celWidth + padding * 2, height = celHeight + padding * 2, stride = width * 4;
            var sourcePixels = new byte[height * stride];
            for (int row = 0; row < celHeight; row++)
                Buffer.BlockCopy(celPixels, row * celWidth * 4, sourcePixels, (row + padding) * stride + 4 * padding, celWidth * 4);
            var pixels = (byte[])sourcePixels.Clone();
            double beat = 4 * Math.PI * phase;
            double sideSway = Math.Sin(.5 * beat - 1.55);
            var paddedBounds = sourceBounds;
            double scale = sourceBounds.Width / celWidth;
            paddedBounds.Inflate(padding * scale, padding * scale);
            for (int y = 0; y < height && strength > 0 && paddedBounds.Top + y * scale < 106; y++)
            {
                double py = paddedBounds.Top + y * scale;
                for (int x = 0; x < width; x++)
                {
                    double px = paddedBounds.Left + x * scale;
                    double tail = Ease((82 - px) / 13) * Ease((py - 42) / 48);
                    double tuft = Ease((27 - py) / 7) * Ease((px - 89) / 6);
                    if (tail + tuft == 0) continue;
                    double dx = strength * ((-.75 + 1.85 * Math.Sin(beat - 1.3 - tail * .75) + .65 * sideSway) * tail +
                        1.45 * Math.Sin(beat - .88) * tuft);
                    double dy = strength * (.75 * Math.Cos(beat - 1.3 - tail * .75) * tail + .5 * Math.Cos(beat - .88) * tuft);
                    double sx = x - dx / scale, sy = y - dy / scale;
                    int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy), target = y * stride + x * 4;
                    if (ix < 0 || iy < 0 || ix >= width - 1 || iy >= height - 1)
                    {
                        Array.Clear(pixels, target, 4);
                        continue;
                    }
                    int at = iy * stride + ix * 4;
                    double u = sx - ix, v = sy - iy;
                    for (int channel = 0; channel < 4; channel++, at++, target++)
                        pixels[target] = (byte)Math.Round((sourcePixels[at] * (1 - u) + sourcePixels[at + 4] * u) * (1 - v) +
                            (sourcePixels[at + stride] * (1 - u) + sourcePixels[at + stride + 4] * u) * v);
                }
            }
            var moved = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-HairBounds.X, -HairBounds.Y));
                dc.PushClip(Head);
                dc.DrawImage(moved, paddedBounds);
                dc.Pop();
                dc.Pop();
            }
            var rendered = new RenderTargetBitmap((int)HairBounds.Width * density, (int)HairBounds.Height * density,
                96 * density, 96 * density, PixelFormats.Pbgra32);
            rendered.Render(visual);
            return rendered;
        }

        private struct Stride
        {
            public readonly Limb NearLeg, FarLeg, NearArm, FarArm;
            public readonly double Bob, TorsoPitch, HemSwing, TieSwing, HeadLag;

            public Stride(double phase, double strength, double armSwing = 1)
            {
                double step = 4 * Math.PI * phase;
                double cycle = 2 * Math.PI * phase;
                // Weight settles just after contact and rises as the feet pass.
                Bob = (1.04 * Math.Cos(step - .95) + .23 * Math.Sin(2 * step - .7)) * strength;
                TorsoPitch = (.65 + .47 * Math.Sin(step - 1.05) + .23 * Math.Cos(cycle + .4)) * strength;
                HemSwing = (1.65 * Math.Sin(step - 2.35) + 1.0 * Math.Sin(cycle - 1.4)) * strength;
                TieSwing = (1.8 * Math.Sin(step - 2.7) + .65 * Math.Sin(cycle - 1.6)) * strength;
                HeadLag = .44 * Math.Sin(step - 2.0) * strength;
                double hipTurn = .62 * Math.Cos(cycle - .5) * strength;
                NearLeg = Leg(phase, new Point(89.1 + hipTurn, 105.8 + Bob), 89.1, strength);
                FarLeg = Leg(phase + .5, new Point(94.4 - hipTurn, 105.8 + Bob), 94.4, strength);
                var upperBody = new RotateTransform(TorsoPitch, 91, 105);
                NearArm = Arm(phase, upperBody.Transform(new Point(87.3, 63)) + new Vector(0, Bob), strength * armSwing);
                FarArm = Arm(phase + .5, upperBody.Transform(new Point(96.5, 62.7)) + new Vector(0, Bob), strength * armSwing);
            }
        }

        private struct Limb
        {
            public readonly Point Root, Joint, End;
            public readonly double EndRotation, Lift;
            public Limb(Point root, Point joint, Point end, double angle = 0, double lift = 0)
            {
                Root = root; Joint = joint; End = end; EndRotation = angle; Lift = lift;
            }
        }

        private static Limb Leg(double phase, Point hip, double restX, double strength)
        {
            phase -= Math.Floor(phase);
            double halfStride = CycleDistance * Stance / 2;
            double x, lift, angle;
            if (phase < Stance)
            {
                double stance = phase / Stance;
                x = halfStride - phase * CycleDistance;
                lift = 0;
                angle = -10 * (1 - Ease(stance / .21)) + 18 * Ease((stance - .77) / .23);
            }
            else
            {
                double swing = (phase - Stance) / (1 - Stance);
                // Match the velocity at toe-off and heel strike, as well as the positions.
                x = -halfStride - swing * (1 - Stance) * CycleDistance + CycleDistance * Ease(swing);
                lift = 5.2 * Math.Pow(Math.Sin(Math.PI * swing), 2) * (1.23 - .46 * swing);
                angle = 18 - 28 * Ease(swing);
            }
            angle *= strength;
            lift *= strength;
            double radians = Radians(angle);
            double contactX = angle < 0 ? -6.1 : 13.8;
            double rollX = contactX * (1 - Math.Cos(radians)) + 8.6 * Math.Sin(radians);
            // The sole rolls from heel to toe without the outline sinking into the floor.
            var rotatedBoot = Boot.Clone();
            rotatedBoot.Transform = new RotateTransform(angle);
            double height = rotatedBoot.GetRenderBounds(null).Bottom;
            var ankle = new Point(restX + (x - 2) * strength + rollX, Ground - height - lift);
            Vector span = ankle - hip, axis = span / span.Length;
            double along = (Thigh * Thigh - Shin * Shin + span.LengthSquared) / (2 * span.Length);
            double bend = Math.Sqrt(Math.Max(0, Thigh * Thigh - along * along));
            var knee = hip + axis * along + Side(span) * bend;
            return new Limb(hip, knee, ankle, angle, lift);
        }

        private static Limb Arm(double phase, Point shoulder, double strength)
        {
            double beat = 2 * Math.PI * (phase - .055);
            double swing = -Math.Cos(beat) + .10 * Math.Sin(2 * beat - .35);
            double shoulderPitch = (-5 + 16 * swing) * strength - 1.5;
            double elbowFlex = 7 + (6 + 5 * -Math.Cos(beat - .43)) * strength;
            Point elbow = shoulder + Down(shoulderPitch) * UpperArm;
            Point wrist = elbow + Down(shoulderPitch + elbowFlex) * Forearm;
            return new Limb(shoulder, elbow, wrist, 1.1 + 3.6 * Math.Sin(beat - .48) * strength);
        }

        public static void Validate()
        {
            const int samples = 512;
            var prior = new Stride(-1d / samples, 1);
            double coordination = 0;
            for (int i = 0; i < samples; i++)
            {
                double phase = i / (double)samples;
                var stride = new Stride(phase, 1);
                var near = stride.NearLeg;
                var far = stride.FarLeg;
                foreach (var leg in new[] { near, far })
                {
                    Vector thigh = leg.Joint - leg.Root, shin = leg.End - leg.Joint;
                    double flex = Math.Abs(Vector.AngleBetween(thigh, shin));
                    if (Math.Abs(thigh.Length - Thigh) > .001 || Math.Abs(shin.Length - Shin) > .001 ||
                        Vector.Multiply(thigh, Side(leg.End - leg.Root)) <= 0 || flex < 4 || flex > 68)
                        throw new InvalidDataException("Invalid knee motion");
                }
                foreach (var arm in new[] { stride.NearArm, stride.FarArm })
                {
                    Vector upper = arm.Joint - arm.Root, lower = arm.End - arm.Joint;
                    double flex = Tilt(upper) - Tilt(lower);
                    if (Math.Abs(upper.Length - UpperArm) > .001 || Math.Abs(lower.Length - Forearm) > .001 ||
                        flex < 7.99 || flex > 18.01 || Math.Abs(arm.EndRotation) > 4.71)
                        throw new InvalidDataException("Invalid elbow motion");
                }
                if (near.Lift > 0 && far.Lift > 0)
                    throw new InvalidDataException("Walking lost ground contact");
                if ((near.End - prior.NearLeg.End).Length > .5 || (far.End - prior.FarLeg.End).Length > .5 ||
                    (stride.NearArm.End - prior.NearArm.End).Length > .26 ||
                    (stride.FarArm.End - prior.FarArm.End).Length > .26)
                    throw new InvalidDataException("Discontinuous walking motion");
                coordination += (near.End.X - far.End.X - near.Root.X + far.Root.X) *
                    (stride.NearArm.End.X - stride.FarArm.End.X - stride.NearArm.Root.X + stride.FarArm.Root.X);
                prior = stride;
            }
            if (coordination / samples > -100)
                throw new InvalidDataException("Arms and legs are not in counterstep");
        }

        private static double Ease(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t * t * (3 - 2 * t);
        }

        private static double Radians(double angle) { return angle * Math.PI / 180; }
        private static Vector Down(double angle) { return new Vector(Math.Sin(Radians(angle)), Math.Cos(Radians(angle))); }
        private static double Tilt(Vector down) { return -Math.Atan2(down.X, down.Y) * 180 / Math.PI; }
        private static Vector Side(Vector down) { return new Vector(down.Y, -down.X) / down.Length; }

        private static Geometry Shape(string path)
        {
            var shape = Geometry.Parse(path);
            shape.Freeze();
            return shape;
        }

        private static Geometry ClosedPath(Point start, Action<StreamGeometryContext> segments)
        {
            return Path(start, segments, true);
        }

        private static Geometry LinePath(Point start, Action<StreamGeometryContext> segments)
        {
            return Path(start, segments, false);
        }

        private static Geometry Path(Point start, Action<StreamGeometryContext> segments, bool closed)
        {
            var path = new StreamGeometry();
            using (var c = path.Open())
            {
                c.BeginFigure(start, closed, closed);
                segments(c);
            }
            return path;
        }

        private static Brush Paint(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        private static Pen Edge(Brush brush, double width)
        {
            var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }
    }
}
