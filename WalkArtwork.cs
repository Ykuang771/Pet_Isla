using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed partial class WalkCycle
    {
        private static readonly Brush Ink = Paint(60, 55, 63);
        private static readonly Brush Cloth = Paint(215, 218, 224);
        private static readonly Brush ClothShade = Paint(183, 189, 197);
        private static readonly Brush ClothLight = Paint(231, 234, 240);
        private static readonly Brush Skin = Paint(251, 230, 215);
        private static readonly Brush SkinShade = Paint(237, 209, 199);
        private static readonly Brush SkinLight = Paint(253, 234, 221);
        private static readonly Brush FarSkin = Paint(233, 204, 196);
        private static readonly Brush FarSkinShade = Paint(211, 175, 168);
        private static readonly Brush FarSkinLight = Paint(238, 211, 202);
        private static readonly Brush Trim = Paint(225, 141, 67);
        private static readonly Pen ClothEdge = Edge(Ink, .59);
        private static readonly Pen SkinEdge = Edge(Paint(143, 118, 110), .55);
        private static readonly Pen FarSkinEdge = Edge(Paint(131, 105, 105), .51);
        private static readonly Pen FoldEdge = Edge(Paint(163, 169, 178), .42);
        private static readonly Pen FoldLight = Edge(ClothLight, .50);
        private static readonly Pen KneeCrease = Edge(Paint(218, 188, 181), .43);

        private static readonly Geometry Bodice = Shape("M 85,54 C 90,53 95,55 98,61 Q 103,67 104,76 L 103,87 Q 103,90 101,92 Q 91,92 84.3,89 Q 82.4,85 83.8,77 Z");
        private static readonly Geometry BodiceCel = Shape("M 86,53 Q 94,52 99,63 L 101.8,68 101.1,78 102,87 101.2,91.4 98.2,91.2 97.4,88.8 92.6,88.6 91.2,85 91.6,75 91.6,71 93,67 93,63 90,58 86,57 Z");
        private static readonly Geometry UnderarmFold = Shape("M 86,67 Q 88.7,71.8 93.2,73.1 L 91.9,75 Q 87.7,73.5 86,72 Q 86.1,76.1 89.7,80.2 Q 86.6,80.2 84.1,76.8 Z");
        private static readonly Geometry BackWaistFold = Shape("M 84.5,81.1 Q 86.5,86.4 92.5,88.9 Q 88.2,89 84.6,87.5 Q 83.8,85.8 84.5,81.1 Z");
        private static readonly Geometry Waist = Shape("M 84.7,87.6 Q 92.3,90.3 101.5,89.9 L 101.6,91.8 Q 93.6,92.3 84.1,89.7 Z");
        private static readonly Geometry Skirt = Shape("M 84.6,88.2 Q 92.5,91.2 101.5,90.4 C 101.4,96 102.6,101.4 104.2,107.4 Q 93.2,109.6 79.4,106.3 Q 80.4,99.9 84.6,88.2 Z");
        private static readonly Geometry SkirtCel = Shape("M 84,90.3 L 91.6,91.6 92.7,95.8 93.4,98.1 92.5,104.4 Q 86.3,104.5 80.5,102.6 Z");
        private static readonly Geometry SkirtShade = Shape("M 84.7,89.9 Q 87.8,91.6 90,91.9 Q 85.7,95.2 83,105 L 80.4,105.3 Q 81.5,97.3 84.7,89.9 Z M 97.1,91.1 L 99,91.2 Q 98.8,98.4 102.8,106.2 L 100,106.7 Q 97.4,101.7 97.1,91.1 Z");
        private static readonly Geometry SkirtHem = Shape("M 79.8,104.3 Q 91.9,107.2 103.7,105.5 L 104,107 Q 92.4,108.9 79.5,105.8 Z");
        private static readonly Geometry SkirtSeam = Shape("M 94.4,108 Q 94.9,103 95,99.8 M 94.8,101 L 94.9,97.1");
        private static readonly Geometry SkirtTrim = Shape("M 94.83,100.1 L 94.9,97.7");
        // The hips still occlude the far hand where the skirt hem overlaps the upper thighs.
        private static readonly Geometry HipCover = Shape("M 79.2,106.05 Q 91.9,109.3 104.25,107.1 L 104.35,113.4 Q 92,115.5 79.65,112.5 Z");
        private static readonly Pen SkirtStitch = Edge(Ink, .82);
        private static readonly Pen SkirtTab = Edge(Trim, .83);
        private static readonly Geometry Tie = Shape("M 94.5,56.7 Q 96.3,57 97.8,60.1 L 102.2,68 103.6,74 104.4,85.8 Q 104.3,89 103.4,90.1 Q 101.6,89.8 100.9,87.3 L 101.1,75.3 Q 99.6,64.7 94.5,56.7 Z");
        private static readonly Geometry ShoulderCel = Shape("M 87,56.3 C 89.8,55.6 92.4,58.6 93,61.3 Q 94.7,65.6 91.7,70.5 L 84.2,71.4 Q 82,67.6 82.3,63.3 Q 82.9,58.6 87,56.3 Z");
        private static readonly Geometry HandCel = Shape("M 86.4,105.4 Q 88.9,105.8 91.9,105.1 L 92.9,107.3 Q 93.8,111.1 92.8,112.6 L 91.6,114.1 Q 89.9,115.1 88.8,114.4 Q 86.2,113.3 86.4,109.1 Z");
        private static readonly Point BootOrigin = new Point(103.2, 164.9);
        // Boot contact follows the heel and toe of the painted sole.
        private static readonly Geometry Boot = Shape("M -6.4,-8.1 3.7,-9.1 3.8,-2.4 Q 4.6,.3 9.5,2.5 L 13.4,4.5 Q 15.2,6 14.7,7.5 Q 12.3,8.9 6.2,8.85 L .3,7.95 -4.6,8.55 Q -6.2,8.1 -6.2,6 L -6,1.2 Z");
        private static readonly Geometry BootCel = Shape("M 94,154.7 L 96.5,156.8 Q 101.5,156.7 106.5,155.4 L 110,153.8 121,175 94,175 Z");
        private static readonly Rect FrameBounds = new Rect(0, 0, MotionFrames.Width, MotionFrames.Height);

        // The source sections trace the borders of the illustrated sleeve,
        // including the upper band, orange piping and the dark cuff.
        private static readonly double[,] SleeveCel =
        {
            { 70.1, 84.10, 91.75 }, { 72.4, 84.03, 91.77 },
            { 77.8, 84.12, 91.32 }, { 84.4, 83.99, 91.56 },
            { 89.8, 83.67, 91.87 }, { 95.5, 83.62, 92.12 },
            { 99.4, 83.73, 92.32 }, { 102.5, 83.56, 92.56 },
            { 105.8, 83.91, 92.69 }
        };

        private readonly BitmapSource source, farSource, skirtSource;
        private readonly Rect sourceBounds, skirtBounds;
        private readonly byte[] celPixels;
        private readonly int celWidth, celHeight;

        public WalkCycle(BitmapSource source, Rect bounds, BitmapSource skirtSource, Rect skirtBounds)
        {
            this.source = source;
            sourceBounds = bounds;
            this.skirtSource = skirtSource;
            this.skirtBounds = skirtBounds;
            var cel = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            celWidth = cel.PixelWidth;
            celHeight = cel.PixelHeight;
            celPixels = new byte[celWidth * celHeight * 4];
            cel.CopyPixels(celPixels, celWidth * 4, 0);
            var shaded = (byte[])celPixels.Clone();
            for (int i = 0; i < shaded.Length; i += 4)
                for (int channel = 0; channel < 3; channel++)
                    shaded[i + channel] = ShadeFar(shaded[i + channel], channel);
            farSource = BitmapSource.Create(celWidth, celHeight, 96, 96, PixelFormats.Pbgra32, null, shaded, celWidth * 4);
            farSource.Freeze();
        }

        public DrawingImage Draw(double phase, double strength, BitmapSource hair)
        {
            var stride = new Stride(phase, strength);
            var body = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(body, BitmapScalingMode.HighQuality);
            using (var dc = body.Open())
            {
                // The far arm passes behind the hips and both thighs.
                DrawFarArm(dc, stride);
                DrawLeg(dc, stride.FarLeg, true);
                DrawLeg(dc, stride.NearLeg, false);
                dc.PushTransform(new TranslateTransform(0, stride.Bob));
                dc.PushTransform(new RotateTransform(stride.TorsoPitch, 91, 105));
                DrawUniform(dc, stride);
                dc.PushTransform(new RotateTransform(stride.HeadLag, 90.3, 53.7));
                dc.DrawImage(hair, HairBounds);
                dc.Pop();
                dc.Pop();
                dc.Pop();
                DrawArm(dc, stride.NearArm, false);
            }
            var frame = new DrawingGroup();
            using (var dc = frame.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, FrameBounds);
                dc.DrawDrawing(body);
            }
            var drawing = new DrawingImage(frame);
            drawing.Freeze();
            return drawing;
        }

        private void DrawFarArm(DrawingContext dc, Stride stride)
        {
            var cover = HipCover.Clone();
            var skirtMotion = Matrix.Identity;
            skirtMotion.RotateAt(stride.HemSwing, 92.5, 89);
            skirtMotion.RotateAt(stride.TorsoPitch, 91, 105);
            skirtMotion.Translate(0, stride.Bob);
            cover.Transform = new MatrixTransform(skirtMotion);
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(FrameBounds), cover));
            DrawArm(dc, stride.FarArm, true);
            dc.Pop();
        }

        private void DrawUniform(DrawingContext dc, Stride stride)
        {
            dc.PushTransform(new RotateTransform(stride.HemSwing, 92.5, 89));
            dc.DrawGeometry(Cloth, ClothEdge, Skirt);
            dc.DrawGeometry(ClothShade, null, SkirtShade);
            DrawCel(dc, skirtSource, skirtBounds, SkirtCel);
            dc.DrawGeometry(Ink, null, SkirtHem);
            dc.DrawGeometry(null, SkirtStitch, SkirtSeam);
            dc.DrawGeometry(null, SkirtTab, SkirtTrim);
            dc.Pop();

            dc.DrawGeometry(Cloth, null, Bodice);
            dc.PushOpacity(.64);
            dc.DrawGeometry(ClothShade, null, UnderarmFold);
            dc.DrawGeometry(ClothShade, null, BackWaistFold);
            dc.Pop();
            DrawCel(dc, source, sourceBounds, BodiceCel);
            dc.DrawGeometry(Ink, null, Waist);
            dc.PushTransform(new RotateTransform(stride.TieSwing, 96.7, 59));
            DrawCel(dc, source, sourceBounds, Tie);
            dc.Pop();
        }

        private void DrawArm(DrawingContext dc, Limb arm, bool far)
        {
            Point shoulder = arm.Root, elbow = arm.Joint, wrist = arm.End;
            Vector upper = elbow - shoulder, lower = wrist - elbow;
            BitmapSource cel = far ? farSource : source;
            double bend = Tilt(upper) - Tilt(lower);

            DrawPart(dc, cel, HandCel, new Point(89.4, 105.6), wrist - lower * .055, Tilt(lower) + arm.EndRotation);
            if (!far) DrawPart(dc, cel, ShoulderCel, new Point(87.7, 63), shoulder, Tilt(upper));
            DrawSleeve(dc, arm, far);

            // Compression is on the inside of the elbow, above the loose forearm fabric.
            Vector inside = Side(upper + lower);
            double fold = .65 + bend / 18;
            dc.PushOpacity(far ? .48 : .79);
            dc.DrawGeometry(null, FoldEdge, LinePath(elbow + inside * 3.2 - upper * .105, c =>
                c.QuadraticBezierTo(elbow + inside * (.9 - fold) - upper * .028, elbow - lower * .06, true, true)));
            dc.DrawGeometry(null, FoldLight, LinePath(elbow + inside * 2.45 + lower * .055, c =>
                c.QuadraticBezierTo(elbow - inside * .12 + lower * .14, elbow - inside * fold + lower * .11, true, true)));
            dc.DrawGeometry(null, FoldEdge, LinePath(wrist - lower * .215 - Side(lower) * 2.95, c =>
                c.QuadraticBezierTo(wrist - lower * .26 - Side(lower) * 1.2, wrist - lower * .255, true, true)));
            dc.Pop();
        }

        private void DrawLeg(DrawingContext dc, Limb leg, bool far)
        {
            Point hip = leg.Root, knee = leg.Joint, ankle = leg.End;
            Vector thigh = knee - hip, shin = ankle - knee;
            Vector hipSide = Side(thigh), kneeSide = Side(thigh + shin), ankleSide = Side(shin);
            Vector tangent = new Vector(-kneeSide.Y, kneeSide.X);
            double flex = Math.Abs(Vector.AngleBetween(thigh, shin));
            Point frontKnee = knee + kneeSide * (4.05 + .26 * Ease(flex / 40));
            Point backKnee = knee - kneeSide * 3.30;
            Matrix foot = new RotateTransform(leg.EndRotation).Value;
            Point frontAnkle = ankle + foot.Transform(new Vector(1.8, -7.0));
            Point backAnkle = ankle + foot.Transform(new Vector(-3.6, -7.0));
            var legShape = ClosedPath(hip - hipSide * 6.42 - thigh * .10, c =>
            {
                c.QuadraticBezierTo(hip - thigh * .26, hip + hipSide * 6.2 - thigh * .08, true, true);
                c.BezierTo(hip + thigh * .31 + hipSide * 6.4, frontKnee - tangent * 6.4, frontKnee, true, true);
                c.BezierTo(frontKnee + tangent * 3.1, knee + shin * .52 + ankleSide * 3.25, frontAnkle, true, true);
                c.QuadraticBezierTo(ankle + foot.Transform(new Vector(-.9, -5.5)), backAnkle, true, true);
                c.BezierTo(knee + shin * .54 - ankleSide * 3.48, knee + shin * .29 - ankleSide * 5.27, backKnee + shin * .10, true, true);
                c.QuadraticBezierTo(backKnee - shin * .025, backKnee - thigh * .08, true, true);
                c.BezierTo(backKnee - thigh * .26, hip + thigh * .40 - hipSide * 6.22, hip - hipSide * 6.42 - thigh * .10, true, true);
            });
            dc.DrawGeometry(far ? FarSkin : Skin, far ? FarSkinEdge : SkinEdge, legShape);
            dc.PushClip(legShape);
            var shade = far ? FarSkinShade : SkinShade;
            dc.DrawGeometry(shade, null, ClosedPath(hip - hipSide * 7.8 - thigh * .25, c =>
            {
                c.LineTo(hip + hipSide * 7 - thigh * .12, true, true);
                c.BezierTo(hip + hipSide * 5.3 + thigh * .075, hip - hipSide * 1.8 + thigh * .22, hip - hipSide * 3.3 + thigh * .37, true, true);
                c.QuadraticBezierTo(backKnee + kneeSide * 1.16 - thigh * .16, backKnee + kneeSide * 1.17, true, true);
                c.BezierTo(backKnee + shin * .12, knee + shin * .4 - ankleSide * 3.28, backAnkle + ankleSide * .80, true, true);
                c.LineTo(backAnkle - ankleSide * 2.1, true, true);
                c.LineTo(knee + shin * .37 - ankleSide * 6.1, true, true);
                c.LineTo(backKnee - kneeSide * 2.5, true, true);
                c.LineTo(hip - hipSide * 7.1, true, true);
            }));
            dc.DrawGeometry(far ? FarSkinLight : SkinLight, null, ClosedPath(hip + hipSide * 2.65 + thigh * .29, c =>
            {
                c.QuadraticBezierTo(frontKnee - kneeSide * .8 - tangent * 4, frontKnee - kneeSide * 1.05 + shin * .11, true, true);
                c.QuadraticBezierTo(knee + shin * .46 + ankleSide * 2.42, frontAnkle - ankleSide * .45, true, true);
                c.QuadraticBezierTo(knee + shin * .46 + ankleSide * .64, knee + kneeSide * .3 + shin * .10, true, true);
                c.QuadraticBezierTo(knee - tangent * 4.4, hip + hipSide * 2.65 + thigh * .29, true, true);
            }));
            dc.PushOpacity((far ? .5 : .85) * Ease((flex - 12) / 27));
            dc.DrawGeometry(null, KneeCrease, LinePath(backKnee + kneeSide * .68, c =>
                c.QuadraticBezierTo(knee - kneeSide * 1.55 + shin * .065, knee - kneeSide * .39 + shin * .027, true, true)));
            dc.Pop();
            dc.Pop();
            DrawPart(dc, far ? farSource : source, BootCel, BootOrigin, ankle, leg.EndRotation);
        }

        private static void DrawCel(DrawingContext dc, BitmapSource cel, Rect bounds, Geometry clip)
        {
            dc.PushClip(clip);
            dc.DrawImage(cel, bounds);
            dc.Pop();
        }

        private void DrawPart(DrawingContext dc, BitmapSource cel, Geometry clip, Point pivot, Point position, double angle)
        {
            dc.PushTransform(new TranslateTransform(position.X, position.Y));
            dc.PushTransform(new RotateTransform(angle));
            dc.PushTransform(new TranslateTransform(-pivot.X, -pivot.Y));
            DrawCel(dc, cel, sourceBounds, clip);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        private void DrawSleeve(DrawingContext dc, Limb arm, bool far)
        {
            const int density = 4;
            Vector upper = arm.Joint - arm.Root, lower = arm.End - arm.Joint;
            Vector upperSide = Side(upper), lowerSide = Side(lower), elbowSide = Side(upper + lower);
            int rows = SleeveCel.GetLength(0);
            var left = new Point[rows];
            var right = new Point[rows];
            Rect bounds = Rect.Empty;
            for (int i = 0; i < rows; i++)
            {
                double y = SleeveCel[i, 0];
                bool above = y <= 84.4;
                double t = above ? (y - 70.1) / 14.3 : (y - 84.4) / 21.4;
                Point center = above ? arm.Root + upper * (.34 + .66 * t) : arm.Joint + lower * t;
                Vector side = above ? upperSide + (elbowSide - upperSide) * t : elbowSide + (lowerSide - elbowSide) * t;
                double radius = (SleeveCel[i, 2] - SleeveCel[i, 1]) * .5;
                left[i] = center - side * radius;
                right[i] = center + side * radius;
                bounds.Union(left[i]);
                bounds.Union(right[i]);
            }
            int x = (int)Math.Floor(bounds.Left * density), y0 = (int)Math.Floor(bounds.Top * density);
            int width = (int)Math.Ceiling(bounds.Right * density) - x;
            int height = (int)Math.Ceiling(bounds.Bottom * density) - y0;
            var pixels = new byte[width * height * 4];
            var origin = new Vector(x, y0);
            for (int i = 1; i < rows; i++)
            {
                Point a = Scale(left[i - 1], density) - origin, b = Scale(right[i - 1], density) - origin;
                Point c = Scale(left[i], density) - origin, d = Scale(right[i], density) - origin;
                Point sa = SourcePoint(i - 1, 1), sb = SourcePoint(i - 1, 2), sc = SourcePoint(i, 1), sd = SourcePoint(i, 2);
                PaintTriangle(pixels, width, height, a, b, c, sa, sb, sc, far);
                PaintTriangle(pixels, width, height, c, b, d, sc, sb, sd, far);
            }
            var bitmap = BitmapSource.Create(width, height, 96 * density, 96 * density, PixelFormats.Pbgra32, null, pixels, width * 4);
            bitmap.Freeze();
            dc.DrawImage(bitmap, new Rect(x / (double)density, y0 / (double)density, bitmap.Width, bitmap.Height));
        }

        private Point SourcePoint(int row, int side)
        {
            return new Point((SleeveCel[row, side] - sourceBounds.Left) * celWidth / sourceBounds.Width - .5,
                (SleeveCel[row, 0] - sourceBounds.Top) * celHeight / sourceBounds.Height - .5);
        }

        private static Point Scale(Point p, double density)
        {
            return new Point(p.X * density, p.Y * density);
        }

        private void PaintTriangle(byte[] output, int width, int height, Point a, Point b, Point c,
            Point sa, Point sb, Point sc, bool far)
        {
            int left = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
            int right = Math.Min(width, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
            int top = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
            int bottom = Math.Min(height, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
            Vector ab = b - a, ac = c - a, texB = sb - sa, texC = sc - sa;
            double area = Vector.CrossProduct(ab, ac);
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    var p = new Vector(x + .5 - a.X, y + .5 - a.Y);
                    double u = Vector.CrossProduct(p, ac) / area;
                    double v = Vector.CrossProduct(ab, p) / area;
                    if (u < -1e-6 || v < -1e-6 || u + v > 1.000001) continue;
                    Point sample = sa + texB * u + texC * v;
                    int sx = (int)sample.X, sy = (int)sample.Y;
                    double fx = sample.X - sx, fy = sample.Y - sy;
                    int at = (sy * celWidth + sx) * 4, target = (y * width + x) * 4, scan = celWidth * 4;
                    for (int channel = 0; channel < 4; channel++, at++, target++)
                    {
                        byte value = (byte)Math.Round((celPixels[at] * (1 - fx) + celPixels[at + 4] * fx) * (1 - fy) +
                            (celPixels[at + scan] * (1 - fx) + celPixels[at + scan + 4] * fx) * fy);
                        output[target] = far && channel < 3 ? ShadeFar(value, channel) : value;
                    }
                }
        }

        private static byte ShadeFar(byte value, int channel)
        {
            return (byte)Math.Round(value * (channel == 0 ? .93 : channel == 1 ? .89 : .91));
        }
    }
}
