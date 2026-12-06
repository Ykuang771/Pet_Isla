using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed partial class WalkCycle
    {
        private static readonly Brush ClothLight = Paint(220, 220, 227);
        private static readonly Brush Skin = Paint(243, 216, 201);
        private static readonly Brush SkinShade = Paint(222, 186, 169);
        private static readonly Brush SkinLight = Paint(250, 226, 211);
        private static readonly Brush FarSkin = Paint(230, 197, 182);
        private static readonly Brush FarSkinShade = Paint(205, 169, 154);
        private static readonly Brush FarSkinLight = Paint(238, 209, 192);
        private static readonly Pen SkinEdge = Edge(Paint(143, 118, 110), .55);
        private static readonly Pen FarSkinEdge = Edge(Paint(131, 105, 105), .51);
        private static readonly Pen FoldEdge = Edge(Paint(166, 163, 176), .42);
        private static readonly Pen FoldLight = Edge(ClothLight, .50);

        // Keep the far hand behind the hips when the coat overlaps the thighs.
        private static readonly Geometry HipCover = Shape("M 79.2,104.7 Q 92,110.4 103.3,106.8 L 104.35,113.4 Q 92,115.5 79.65,112.5 Z");
        private static readonly Geometry Armhole = Shape("M 84.2,61 Q 86.2,58.3 88.9,59.8 Q 92.1,61.4 92.4,65.5 Q 92.3,69.3 89.2,71.4 Q 86.2,72.4 84.2,69.9 Q 82.8,66.4 84.2,61 Z");
        private static readonly Brush UniformBinding = Paint(65, 62, 66);
        // Trace the inner edges on WalkUniform.png at the standing cel's binding widths.
        private static readonly Geometry BindingExtensions = Shape(
            "M 447,774 Q 516,800 578,820 Q 620,833 653,844 L 651,855 Q 614,844 575,831 Q 509,810 443,784 Z " +
            "M 349,1041 Q 484,1069 602,1084 L 598,1112 Q 477,1099 342,1067 Z");
        private static readonly Geometry Tie = Shape("M 94.5,56.7 Q 96.3,57 97.8,60.1 L 102.2,68 103.6,74 104.4,85.8 Q 104.3,89 103.4,90.1 Q 101.6,89.8 100.9,87.3 L 101.1,75.3 Q 99.6,64.7 94.5,56.7 Z");
        private static readonly Geometry ShoulderCel = Shape("M 87,56.3 C 89.8,55.6 92.4,58.6 93,61.3 Q 94.7,65.6 91.7,70.5 L 84.2,71.4 Q 82,67.6 82.3,63.3 Q 82.9,58.6 87,56.3 Z");
        private static readonly Geometry HandCel = Shape("M 86.4,105.4 Q 88.9,105.8 91.9,105.1 L 92.9,107.3 Q 93.8,111.1 92.8,112.6 L 91.6,114.1 Q 89.9,115.1 88.8,114.4 Q 86.2,113.3 86.4,109.1 Z");
        private static readonly Point BootOrigin = new Point(103.2, 164.9);
        // Boot contact follows the heel and toe of the painted sole.
        private static readonly Geometry Boot = Shape("M -6.4,-8.1 3.7,-9.1 3.8,-2.4 Q 4.6,.3 9.5,2.5 L 13.4,4.5 Q 15.2,6 14.7,7.5 Q 12.3,8.9 6.2,8.85 L .3,7.95 -4.6,8.55 Q -6.2,8.1 -6.2,6 L -6,1.2 Z");
        private static readonly Geometry BootCel = Shape("M 94,154.7 L 96.5,156.8 Q 101.5,156.7 106.5,155.4 L 110,153.8 121,175 94,175 Z");
        private static readonly Geometry BootSideSeam = Shape("M -4.5,-5.4 Q -4.2,-1 -2.4,1.8 Q -1.1,3.3 .4,4.1 M -4.8,2 Q -3.8,3.5 -3.8,5.7");
        private static readonly Geometry BootCreases = Shape("M -2.5,-2.3 Q -.4,-2.7 1.6,-1.5 M .1,1.35 Q 2.6,.95 4.7,2.85");
        private static readonly Geometry BootCap = Shape("M 9.1,2.8 Q 7.9,4.5 7.2,6.7");
        private static readonly Geometry BootWelt = Shape("M -5.3,6.45 Q -2.3,6.65 .1,6.35 Q 4.8,7.65 8.3,7.55 Q 11.8,7.45 14,6.45");
        private static readonly Geometry BootTread = Shape("M -4.15,7.35 L -3.8,8 M -2.25,7.28 L -1.9,7.9 M 8.6,8 L 8.8,8.6 M 10.45,7.9 L 10.62,8.4 M 12.2,7.6 L 12.42,8.04");
        private static readonly Pen BootSeamPen = Edge(Paint(120, 116, 132), .45);
        private static readonly Pen BootCreasePen = Edge(Paint(153, 146, 161), .51);
        private static readonly Pen BootWeltPen = Edge(Paint(121, 117, 130), .47);
        private static readonly Pen BootTreadPen = Edge(Paint(149, 145, 157), .42);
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

        private readonly BitmapSource source, farSource, uniform;
        private readonly Rect sourceBounds, uniformBounds;
        private readonly MatrixTransform uniformBindingPlacement;
        private readonly ImageBrush bootTextureMask;
        private readonly byte[] celPixels, sleevePixels;
        private readonly int celWidth, celHeight;

        public WalkCycle(BitmapSource source, Rect bounds, Sprite coat)
        {
            this.source = source;
            sourceBounds = bounds;
            uniform = coat.Image;
            uniformBounds = new Rect(79.0, 54.6, coat.Width, coat.Height);
            double uniformScale = coat.Height / uniform.PixelHeight;
            uniformBindingPlacement = new MatrixTransform(uniformScale, 0, 0, uniformScale,
                uniformBounds.X - 335 * uniformScale, uniformBounds.Y - 204 * uniformScale);
            uniformBindingPlacement.Freeze();
            bootTextureMask = new ImageBrush(source)
            {
                ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill,
                Viewport = new Rect(bounds.TopLeft - (Vector)BootOrigin, bounds.Size)
            };
            bootTextureMask.Freeze();
            var cel = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            celWidth = cel.PixelWidth;
            celHeight = cel.PixelHeight;
            celPixels = new byte[celWidth * celHeight * 4];
            cel.CopyPixels(celPixels, celWidth * 4, 0);
            sleevePixels = MatchSleeveFabric(celPixels);
            var shaded = (byte[])celPixels.Clone();
            for (int i = 0; i < shaded.Length; i += 4)
                for (int channel = 0; channel < 3; channel++)
                    shaded[i + channel] = ShadeFar(shaded[i + channel], channel);
            farSource = BitmapSource.Create(celWidth, celHeight, 96, 96, PixelFormats.Pbgra32, null, shaded, celWidth * 4);
            farSource.Freeze();
        }

        private static byte[] MatchSleeveFabric(byte[] pixels)
        {
            var matched = (byte[])pixels.Clone();
            for (int i = 0; i < matched.Length; i += 4)
            {
                if (pixels[i + 3] == 0) continue;
                double alpha = pixels[i + 3] / 255d;
                double blue = pixels[i] / alpha, green = pixels[i + 1] / alpha, red = pixels[i + 2] / alpha;
                double spread = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                double light = (red + 2 * green + blue) / 4;
                double mix = Ease((light - 130) / 48) * Ease((26 - spread) / 11) * Ease((blue - red + 9) / 10);
                double cloth = light - 15;
                matched[i] = (byte)Math.Round((blue + (cloth + 5 - blue) * mix) * alpha);
                matched[i + 1] = (byte)Math.Round((green + (cloth - green) * mix) * alpha);
                matched[i + 2] = (byte)Math.Round((red + (cloth - red) * mix) * alpha);
            }
            return matched;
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
            var torsoMotion = Matrix.Identity;
            torsoMotion.RotateAt(stride.TorsoPitch, 91, 105);
            torsoMotion.Translate(0, stride.Bob);
            cover.Transform = new MatrixTransform(torsoMotion);
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(FrameBounds), cover));
            DrawArm(dc, stride.FarArm, true);
            dc.Pop();
        }

        private void DrawUniform(DrawingContext dc, Stride stride)
        {
            dc.DrawGeometry(Skin, null, Armhole);
            dc.DrawImage(uniform, uniformBounds);
            dc.PushTransform(uniformBindingPlacement);
            dc.DrawGeometry(UniformBinding, null, BindingExtensions);
            dc.Pop();
            // Let the tie swing across the new, narrower placket.
            dc.PushTransform(new RotateTransform(4.5 + .55 * stride.TieSwing, 96.7, 59));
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
            Vector hipSide = Side(thigh), kneeSide = Side(thigh + shin), shinSide = Side(shin);
            Vector kneeAxis = new Vector(-kneeSide.Y, kneeSide.X);
            double bend = Ease((Math.Abs(Vector.AngleBetween(thigh, shin)) - 8) / 46);
            Point frontHip = hip + hipSide * 6.35 - thigh * .11;
            Point rearHip = hip - hipSide * 6.35 - thigh * .12;
            Point frontKnee = knee + kneeSide * (4.40 + .63 * bend) - kneeAxis * .54;
            Point rearKnee = knee - kneeSide * (3.15 - .53 * bend);
            Point shinFront = knee + shin * .39 + shinSide * 3.40;
            Point calf = knee + shin * .32 - shinSide * (5.24 + .50 * bend);
            Matrix foot = new RotateTransform(leg.EndRotation).Value;
            Point frontAnkle = ankle + foot.Transform(new Vector(2.55, -6.95));
            Point rearAnkle = ankle + foot.Transform(new Vector(-4.15, -6.95));
            var silhouette = ClosedPath(rearHip, c =>
            {
                c.QuadraticBezierTo(hip - thigh * .24, frontHip, true, true);
                c.BezierTo(hip + thigh * .34 + hipSide * 7.35, frontKnee - kneeAxis * 5.35, frontKnee, true, true);
                c.BezierTo(frontKnee + kneeAxis * 3.65, shinFront - shin * .13, shinFront, true, true);
                c.BezierTo(shinFront + shin * .16, frontAnkle - shin * .19, frontAnkle, true, true);
                c.QuadraticBezierTo(ankle + foot.Transform(new Vector(-.7, -5.50)), rearAnkle, true, true);
                c.BezierTo(rearAnkle - shin * .14, calf + shin * .20, calf, true, true);
                c.BezierTo(calf - shin * .13, rearKnee + shin * .09, rearKnee, true, true);
                c.BezierTo(rearKnee - thigh * .095, hip + thigh * .34 - hipSide * 7.05, rearHip, true, true);
            });
            dc.DrawGeometry(far ? FarSkin : Skin, far ? FarSkinEdge : SkinEdge, silhouette);
            dc.PushClip(silhouette);
            var shade = far ? FarSkinShade : SkinShade;

            // The skirt shadow wraps around the thigh before joining the shallow rear plane.
            dc.DrawGeometry(shade, null, ClosedPath(rearHip - hipSide * 1.3 - thigh * .12, c =>
            {
                c.LineTo(frontHip + hipSide * 1.1 - thigh * .06, true, true);
                c.BezierTo(frontHip + thigh * .17, hip - hipSide * 3.3 + thigh * .09,
                    hip - hipSide * 3.55 + thigh * .32, true, true);
                c.BezierTo(hip - hipSide * 3.75 + thigh * .62, rearKnee + kneeSide * 1.68 - kneeAxis * 2.8,
                    rearKnee + kneeSide * (1.40 + .63 * bend), true, true);
                c.BezierTo(rearKnee + shin * .12 - shinSide * .25, calf + shinSide * 2.10 + shin * .02,
                    rearAnkle + shinSide * .88, true, true);
                c.LineTo(rearAnkle - shinSide * 2.2, true, true);
                c.LineTo(calf - shinSide * 2.8, true, true);
                c.LineTo(rearKnee - kneeSide * 3.1, true, true);
                c.LineTo(rearHip - hipSide * 2.5, true, true);
            }));

            dc.PushOpacity(far ? .58 : .83);
            dc.DrawGeometry(far ? FarSkinLight : SkinLight, null, ClosedPath(hip + thigh * .26 + hipSide * 2.05, c =>
            {
                c.QuadraticBezierTo(frontKnee - kneeAxis * 5.2 - kneeSide * 1.6, frontKnee - kneeSide * .9, true, true);
                c.QuadraticBezierTo(knee + kneeAxis * 5 + kneeSide * 2.0, knee + kneeAxis * 4.8 + kneeSide * .45, true, true);
                c.QuadraticBezierTo(knee - kneeAxis * 3.0 - kneeSide * .25, hip + thigh * .26 + hipSide * 2.05, true, true);
            }));
            dc.DrawGeometry(far ? FarSkinLight : SkinLight, null, ClosedPath(knee + shin * .23 + shinSide * 1.45, c =>
            {
                c.QuadraticBezierTo(shinFront - shinSide * .45, frontAnkle - shin * .16 - shinSide * .38, true, true);
                c.QuadraticBezierTo(knee + shin * .48 - shinSide * .15, knee + shin * .23 + shinSide * 1.45, true, true);
            }));
            dc.Pop();

            // The small knee shadow follows the rounded lower edge of the kneecap during flexion.
            dc.PushOpacity((far ? .45 : .69) * bend);
            dc.DrawGeometry(shade, null, ClosedPath(frontKnee - kneeSide * .63 + kneeAxis * 1.42, c =>
            {
                c.QuadraticBezierTo(knee + kneeSide * 2.3 + kneeAxis * 3.9, knee + kneeSide * .25 + kneeAxis * 2.7, true, true);
                c.QuadraticBezierTo(knee + kneeSide * 1.1 + kneeAxis * 5, frontKnee - kneeSide * .86 + kneeAxis * 3.30, true, true);
            }));
            dc.Pop();
            dc.Pop();
            DrawBoot(dc, ankle, leg.EndRotation, far);
        }

        private void DrawBoot(DrawingContext dc, Point ankle, double angle, bool far)
        {
            DrawPart(dc, far ? farSource : source, BootCel, BootOrigin, ankle, angle);
            dc.PushTransform(new TranslateTransform(ankle.X, ankle.Y));
            dc.PushTransform(new RotateTransform(angle));
            dc.PushClip(Boot);
            dc.PushOpacityMask(bootTextureMask);
            dc.PushOpacity(far ? .65 : .88);
            dc.DrawGeometry(null, BootSeamPen, BootSideSeam);
            dc.DrawGeometry(null, BootCreasePen, BootCreases);
            dc.DrawGeometry(null, BootSeamPen, BootCap);
            dc.DrawGeometry(null, BootWeltPen, BootWelt);
            dc.PushOpacity(.42 + .40 * Ease(Math.Abs(angle) / 18));
            dc.DrawGeometry(null, BootTreadPen, BootTread);
            dc.Pop();
            dc.Pop();
            dc.Pop();
            dc.Pop();
            dc.Pop();
            dc.Pop();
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
                        byte value = (byte)Math.Round((sleevePixels[at] * (1 - fx) + sleevePixels[at + 4] * fx) * (1 - fy) +
                            (sleevePixels[at + scan] * (1 - fx) + sleevePixels[at + scan + 4] * fx) * fy);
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
