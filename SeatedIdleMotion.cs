using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class SeatedIdleMotion
    {
        public const double BreathSeconds = 4.8, KickSeconds = 2.8, NodSeconds = 1.05;
        private const int Padding = 12, BreathFrames = 144, BreathCacheCap = 8;
        private readonly DrawingImage still;
        private readonly int breathCount;
        private readonly int[] breathCacheSteps = new int[BreathCacheCap];
        private readonly DrawingImage[] breathCacheFrames = new DrawingImage[BreathCacheCap];
        private int breathCacheCursor;
        private WriteableBitmap liveWb;
        private DrawingImage liveDrawing;
        private int liveStep = -1;
        private bool liveWasBreathOnly;
        private readonly byte[][] kicks, blinks;
        private readonly byte[] neutral;
        private readonly byte[] scratch;
        private readonly int width, height, stride, movingRows;
        private readonly bool front, quarter;
        private readonly Displacement[] weights;
        private static readonly float[,] CubicWeights = MakeCubicWeights();
        public readonly Rect Bounds;

        public SeatedIdleMotion(Pose pose, DrawingImage still, DrawingImage[] kickCels, DrawingImage[] blinkCels)
        {
            this.still = still;
            front = pose == Pose.SitFront;
            quarter = pose == Pose.Sit;
            // A 3.6-second half-side cycle gets one exposure per 60 Hz tick.
            breathCount = quarter ? 216 : BreathFrames;
            for (int i = 0; i < BreathCacheCap; i++) breathCacheSteps[i] = -1;
            var drawing = Pixels(still);
            var source = (BitmapSource)drawing.ImageSource;
            double scale = drawing.Rect.Width / source.PixelWidth;
            width = (front || quarter ? source.PixelWidth : ((BitmapSource)Pixels(kickCels[0]).ImageSource).PixelWidth) + Padding * 2;
            height = source.PixelHeight + Padding * 2;
            stride = width * 4;
            movingRows = (front || quarter ? 203 : 191) + Padding;
            Bounds = new Rect(drawing.Rect.X - Padding * scale, drawing.Rect.Y - Padding * scale, width * scale, height * scale);

            neutral = ReadCel(drawing);
            scratch = new byte[neutral.Length];
            kicks = new byte[kickCels.Length + 1][];
            kicks[0] = neutral;
            for (int i = 0; i < kickCels.Length; i++) kicks[i + 1] = ReadCel(Pixels(kickCels[i]));
            bool bothEyes = front || quarter;
            blinks = new byte[bothEyes ? 7 : blinkCels.Length + 1][];
            blinks[0] = neutral;
            for (int i = 1; i < blinks.Length; i++)
                blinks[i] = ReadBlink(Pixels(blinkCels[bothEyes ? 0 : i - 1]), drawing.Rect, scale, i / (double)(blinks.Length - 1));

            weights = new Displacement[width * movingRows];
            for (int y = 0; y < movingRows; y++)
                for (int x = 0; x < width; x++)
                    weights[y * width + x] = new Displacement(x - Padding, y - Padding, pose);
        }

        private DrawingImage FindCachedBreath(int step)
        {
            if (step == 0) return still;
            for (int i = 0; i < BreathCacheCap; i++)
                if (breathCacheSteps[i] == step) return breathCacheFrames[i];
            return null;
        }

        private void CacheBreath(int step, DrawingImage frame)
        {
            if (step == 0) return;
            for (int i = 0; i < BreathCacheCap; i++)
                if (breathCacheSteps[i] == step) { breathCacheFrames[i] = frame; return; }
            breathCacheSteps[breathCacheCursor] = step;
            breathCacheFrames[breathCacheCursor] = frame;
            breathCacheCursor = (breathCacheCursor + 1) % BreathCacheCap;
        }

        public DrawingImage At(double phase, SeatGesture accent, double progress, double breathStrength)
        {
            return Render(phase, accent, progress, breathStrength, false);
        }

        public DrawingImage AtLive(double phase, SeatGesture accent, double progress, double breathStrength)
        {
            return Render(phase, accent, progress, breathStrength, true);
        }

        private DrawingImage Render(double phase, SeatGesture accent, double progress, double breathStrength, bool live)
        {
            if (front && accent != SeatGesture.Blink) accent = SeatGesture.None;
            int step = (int)Math.Round(phase * breathCount) % breathCount;
            if (accent == SeatGesture.None && breathStrength == 1)
            {
                if (live && liveWasBreathOnly && step == liveStep && liveDrawing != null) return liveDrawing;
                if (!live)
                {
                    var cached = FindCachedBreath(step);
                    if (cached != null) return cached;
                }
            }
            double breathAmount = Ease(breathStrength);
            double radians = 2 * Math.PI * step / breathCount;
            double chest = (.5 - .5 * Math.Cos(radians)) * breathAmount;
            double trailingHair = chest * .55 + .225 * (Math.Cos(.82) - Math.Cos(radians - .82)) * breathAmount;
            double otherTail = chest * .55 + .225 * (Math.Cos(1.02) - Math.Cos(radians - 1.02)) * breathAmount;
            double tuft = .50 * (Math.Cos(.55) - Math.Cos(radians - .55)) * breathAmount;
            bool nod = accent == SeatGesture.Nod;
            double head = 0, shoulder = 0, tail = 0;
            double nearKnee = 0, farKnee = 0;
            byte[] source = neutral;
            switch (accent)
            {
                case SeatGesture.Kick:
                    const int repeats = 3;
                    double cycle = Math.Min(repeats - 1e-9, progress * repeats);
                    double beat = cycle - Math.Floor(cycle);
                    double amplitude = 1 - .16 * Math.Floor(cycle);
                    if (quarter)
                    {
                        // The nearer leg leads each stroke. The far leg has
                        // a shorter arc and settles slightly later.
                        nearKnee = .151 * amplitude * KickSwing(beat / .93);
                        farKnee = .142 * amplitude * KickSwing((beat - .038) / .94);
                    }
                    else source = kicks[(int)Math.Round((kicks.Length - 1) * KickSwing(beat) * amplitude)];
                    break;
                case SeatGesture.Blink:
                    double close = Motion(progress, .32, .48);
                    source = blinks[(int)Math.Round((blinks.Length - 1) * close)];
                    break;
                case SeatGesture.Nod:
                    head = Motion(progress, .38, .53);
                    shoulder = .85 * Motion((progress - .08) / .92, .38, .50);
                    tail = .8 * Motion((progress - .14) / .86, .30, .48);
                    break;
                case SeatGesture.Tilt:
                    head = -.57 * Motion(progress, .37, .53);
                    shoulder = -.40 * Motion((progress - .08) / .92, .37, .47);
                    tail = -.50 * Motion((progress - .12) / .88, .35, .48);
                    break;
            }
            bool breathingOnly = head == 0 && shoulder == 0 && tail == 0 && nearKnee == 0 && farKnee == 0 && source == neutral;
            if (breathingOnly)
            {
                if (chest == 0 && trailingHair == 0 && tuft == 0) return still;
                if (breathStrength == 1)
                {
                    if (live && liveWasBreathOnly && step == liveStep && liveDrawing != null) return liveDrawing;
                    if (!live)
                    {
                        var cached = FindCachedBreath(step);
                        if (cached != null) return cached;
                    }
                }
            }
            var pixels = scratch;
            Buffer.BlockCopy(source, 0, pixels, 0, source.Length);
            double armShift = shoulder * (nod ? 2.4 : 4.0);
            double armLift = shoulder * (nod ? 2.3 : 3.9);
            double hairEnvelope = quarter ? .18 + .82 * chest : 1;
            double tuftSwing = tuft * hairEnvelope + .42 * tail;
            double breathing = quarter ? .48 * (.20 * chest + .80 * Ease(chest)) : chest;
            double hairSwing = quarter ? 4.9 * hairEnvelope : 9.6;
            double hairLift = quarter ? 1.25 * hairEnvelope : 3.0;
            for (int y = 0; y < movingRows; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int position = y * width + x;
                    Displacement w = weights[position];
                    if (w.Head == 0 && w.Shoulder == 0 && w.Hair == 0 && w.TuftX == 0) continue;
                    double arm = nod || quarter ? w.NodShoulder : w.Shoulder;
                    double hair = w.HairX > 0 ? otherTail : trailingHair;
                    double dx = breathing * w.BreathX + (hairSwing * hair - 3.4 * tail) * w.HairX +
                        head * w.NodX + armShift * arm + tuftSwing * w.TuftX;
                    double dy = breathing * (-3.1 * w.Shoulder - 1.25 * w.Head) - hair * hairLift * w.Hair +
                        head * w.NodY + armLift * arm + tail * 1.4 * w.Hair + tuftSwing * w.TuftY;
                    if (Math.Abs(dx) < .015 && Math.Abs(dy) < .015) continue;
                    CopySample(source, x - dx, y - dy, pixels, position * 4, width, height);
                }
            }
            if (nearKnee != 0 || farKnee != 0) DrawQuarterKick(pixels, nearKnee, farKnee);
            if (live)
            {
                if (liveWb == null)
                {
                    liveWb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                    var group = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
                    using (var dc = group.Open())
                    {
                        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, MotionFrames.Width, MotionFrames.Height));
                        dc.DrawImage(liveWb, Bounds);
                    }
                    liveDrawing = new DrawingImage(group);
                }
                liveWb.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
                liveWasBreathOnly = breathingOnly && breathStrength == 1;
                liveStep = liveWasBreathOnly ? step : -1;
                return liveDrawing;
            }
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            bitmap.Freeze();
            var frame = MotionFrames.Drawing(bitmap, Bounds);
            if (breathingOnly && breathStrength == 1) CacheBreath(step, frame);
            return frame;
        }

        private struct Displacement
        {
            public readonly float Head, Shoulder, Hair, HairX, BreathX, NodShoulder, NodX, NodY, TuftX, TuftY;
            public Displacement(int x, int y, Pose pose)
            {
                if (pose == Pose.SitFront)
                {
                    // Hair and sleeves lie on opposite sides of the arm edge.
                    // The weights reach zero before the wrists and knees.
                    double fromCentre = Math.Abs(x - 88);
                    Head = (float)(Ease((90 - y) / 22d) * Ease((57 - fromCentre) / 18d));
                    Shoulder = (float)(Ease((163 - y) / 53d) * Ease((y - 66) / 24d) * Ease((44 - fromCentre) / 18d));
                    Hair = (float)(Ease((y - 55) / 91d) * Ease((fromCentre - 33) / 23d) * Ease((203 - y) / 19d));
                    HairX = x < 88 ? -Hair : Hair;
                    BreathX = 0;
                    NodShoulder = NodX = NodY = 0;
                    double frontTuft = Ease((13 - y) / 11d) * Ease((x - 84) / 12d) * Ease((124 - x) / 9d);
                    TuftX = (float)(3.4 * frontTuft);
                    TuftY = (float)(3.4 * frontTuft * Ease((x - 92) / 16d));
                    return;
                }
                if (pose == Pose.Sit)
                {
                    Head = (float)(Ease((90 - y) / 24d) * Ease((x - 52) / 34d));
                    Shoulder = (float)(Ease((178 - y) / 57d) * Ease((x - 55) / 24d) * Ease((y - 70) / 24d) *
                        Ease((137 - x) / 18d));
                    // In this drawing most of the volume sits behind the near
                    // shoulder, with a shorter lock visible on the other side.
                    double nearHair = Ease((y - 56) / 100d) * Ease((68 - x) / 37d) * Ease((192 - y) / 16d);
                    double farHair = .55 * Ease((y - 67) / 72d) * Ease((x - 122) / 19d) * Ease((178 - y) / 25d);
                    Hair = (float)(nearHair + farHair);
                    HairX = (float)(farHair - nearHair);
                    BreathX = .4f * Shoulder + .18f * Head;
                    NodShoulder = (float)(Shoulder * Ease((92 - x) / 19d));
                    NodX = (float)(Head * ((79 - y) * .076 - .60));
                    NodY = (float)(Head * ((x - 102) * .076 + 1.75));
                    double quarterTuft = Ease((15 - y) / 11d) * Ease((x - 99) / 12d) * Ease((131 - x) / 9d);
                    TuftX = (float)(2.7 * quarterTuft);
                    TuftY = (float)(2.75 * quarterTuft * Ease((x - 105) / 15d));
                    return;
                }
                // The palm and hip are outside the moving area. The upper arm
                // tapers to the planted cuff, while the head turns at the neck.
                Head = (float)(Ease((85 - y) / 23d) * Ease((x - 42) / 36d));
                Shoulder = (float)(Ease((187 - y) / 64d) * Ease((x - 56) / 31d) * Ease((y - 57) / 30d) *
                    Ease((184 - x) / 54d));
                Hair = (float)(Ease((y - 59) / 91d) * Ease((79 - x) / 39d) * Ease((191 - y) / 15d));
                HairX = -Hair;
                BreathX = 1.25f * Shoulder + .42f * Head;
                // The delayed nod reaches the shoulder and arm, tapering out
                // before the front of the jacket.
                NodShoulder = (float)(Shoulder * Ease((105 - x) / 22d));
                NodX = (float)(Head * ((76 - y) * .101 - .75));
                NodY = (float)(Head * ((x - 96) * .101 + 1.8));
                // The curved tuft is anchored where it leaves the crown.
                double tuft = Ease((13 - y) / 10d) * Ease((x - 95) / 11d) * Ease((128 - x) / 7d);
                TuftX = (float)(3.7 * tuft);
                TuftY = (float)(3.8 * tuft * Ease((x - 101) / 15d));
            }
        }

        private static double Motion(double progress, double down, double hold)
        {
            if (progress <= 0) return 0;
            if (progress < down) return Ease(progress / down);
            return 1 - Ease((progress - hold) / (1 - hold));
        }

        private static double KickSwing(double phase)
        {
            if (phase <= 0 || phase >= 1) return 0;
            double swing = Math.Sin(Math.PI * phase);
            return swing * swing;
        }

        private static double Ease(double value)
        {
            double t = Math.Max(0, Math.Min(1, value));
            return t * t * (3 - 2 * t);
        }

        private byte[] ReadCel(ImageDrawing drawing)
        {
            var image = new FormatConvertedBitmap((BitmapSource)drawing.ImageSource, PixelFormats.Pbgra32, null, 0);
            double scale = Bounds.Width / width;
            int x = (int)Math.Round((drawing.Rect.X - Bounds.X) / scale);
            int y = (int)Math.Round((drawing.Rect.Y - Bounds.Y) / scale);
            var pixels = new byte[stride * height];
            image.CopyPixels(Int32Rect.Empty, pixels, stride, (y * width + x) * 4);
            return pixels;
        }

#if BAKE
        internal static Sprite RegisterQuarterSeat(Sprite cel, Sprite reference, double legAmount, double handDrop)
        {
            var image = new FormatConvertedBitmap(cel.Image, PixelFormats.Pbgra32, null, 0);
            int width = image.PixelWidth, height = image.PixelHeight, stride = width * 4;
            var source = new byte[stride * (height + 4)];
            image.CopyPixels(Int32Rect.Empty, source, stride, stride * 2);
            var pixels = new byte[stride * height];
            Buffer.BlockCopy(source, stride * 2, pixels, 0, pixels.Length);
            double ratio = (cel.Height / height) / (reference.Height / reference.Image.PixelHeight);
            double refX = reference.AnchorX * reference.Image.PixelWidth, refY = reference.AnchorY * reference.Image.PixelHeight;
            double anchorX = cel.AnchorX * width, anchorY = cel.AnchorY * height;

            for (int y = 0; y < height; y++)
            {
                double registeredY = refY + (y - anchorY) * ratio;
                if (registeredY <= (handDrop == 0 ? 201 : 173)) continue;
                double nearShift = legAmount * NearLegAlignment(registeredY);
                double farShift = legAmount * FarLegAlignment(registeredY);
                double divide = QuarterDivider(registeredY) + .5 * (nearShift + farShift);
                // The wrist disappears behind the knee. Lower the exposed
                // fingers onto the sill while preserving the adjacent knee.
                double handBand = handDrop * Ease((registeredY - 173) / 9) * Ease((208 - registeredY) / 7);
                for (int x = 1; x < width - 2; x++)
                {
                    double registeredX = refX + (x - anchorX) * ratio;
                    if (registeredX < 96) continue;
                    double far = Ease((registeredX - divide + 4.5) / 9);
                    double offset = (nearShift + (farShift - nearShift) * far) / ratio;
                    double hand = handBand * Ease((registeredX - 155) / 4) / ratio;
                    if (offset == 0 && hand == 0) continue;
                    CopySample(source, x - offset, y + 2 - hand, pixels, (y * width + x) * 4, width, height + 4);
                }
            }
            var aligned = BitmapSource.Create(width, height, image.DpiX, image.DpiY, PixelFormats.Pbgra32, null, pixels, stride);
            aligned.Freeze();
            return new Sprite(aligned, cel.Height, cel.AnchorX, cel.AnchorY);
        }
#endif

        // Straighten the nearer shin and keep a visible depth offset between
        // the boots. Both shifts become whole-pixel translations at the cuffs.
        private static double NearLegAlignment(double y) { return 6 * Ease((y - 201) / 43); }
        private static double FarLegAlignment(double y) { return 3 * Ease((y - 201) / 18); }
        private static double QuarterDivider(double y) { return 137 - 5 * Ease((y - 197) / 44); }

        private void DrawQuarterKick(byte[] pixels, double nearAngle, double farAngle)
        {
            // Coordinates are in the neutral cel. Nothing above the knee
            // moves. Below the joint, rotate the original calf and boot
            // together and share the change of motion through the leg gap.
            const double nearX = 124, nearY = 199, farX = 146, farY = 194;
            double nearSin = Math.Sin(nearAngle), nearCos = Math.Cos(nearAngle);
            double farSin = Math.Sin(farAngle), farCos = Math.Cos(farAngle);
            for (int y = 200; y < height - Padding; y++)
            {
                double joint = Ease((y - 199) / 20d);
                double nearHeight = y - nearY, farHeight = y - farY;
                double divide = QuarterDivider(y) + .5 * (NearLegAlignment(y) + FarLegAlignment(y)) +
                    joint * .5 * (nearHeight * nearSin + farHeight * farSin);
                for (int x = 94; x < width - Padding; x++)
                {
                    double far = Ease((x - divide + 4.5) / 9);
                    double travel = joint * (1 - Ease((x - 154) / 4d) * Ease((208 - y) / 6d));
                    if (travel == 0) continue;
                    double nx = nearX + nearCos * (x - nearX) - nearSin * nearHeight;
                    double ny = nearY + nearSin * (x - nearX) + nearCos * nearHeight;
                    double fx = farX + farCos * (x - farX) - farSin * farHeight;
                    double fy = farY + farSin * (x - farX) + farCos * farHeight;
                    double sampleX = x + (nx * (1 - far) + fx * far - x) * travel;
                    double sampleY = y + (ny * (1 - far) + fy * far - y) * travel;
                    int at = ((y + Padding) * width + x + Padding) * 4;
                    CopySample(neutral, sampleX + Padding, sampleY + Padding, pixels, at, width, height);
                }
            }
        }

        private byte[] ReadBlink(ImageDrawing drawing, Rect original, double scale, double closure)
        {
            // Reuse the painted eyelid exposures at the original eye, leaving
            // the outline and all other artwork from the same neutral drawing.
            var image = new FormatConvertedBitmap((BitmapSource)drawing.ImageSource, PixelFormats.Pbgra32, null, 0);
            int imageWidth = image.PixelWidth, imageHeight = image.PixelHeight;
            double blinkScale = drawing.Rect.Width / imageWidth;
            var raw = new byte[imageWidth * imageHeight * 4];
            image.CopyPixels(raw, imageWidth * 4, 0);
            var pixels = (byte[])neutral.Clone();
            var hit = new byte[4];
            var eyeBoxes = front ? new[] { new Int32Rect(64, 47, 26, 22), new Int32Rect(91, 47, 23, 22) } :
                quarter ? new[] { new Int32Rect(90, 45, 21, 19), new Int32Rect(112, 46, 15, 18) } :
                    new[] { new Int32Rect(96, 40, 26, 24) };
            foreach (var box in eyeBoxes)
            for (int y = box.Y; y < box.Y + box.Height; y++)
                for (int x = box.X; x < box.X + box.Width; x++)
                {
                    double mask = Ease(Math.Min(x - box.X, box.X + box.Width - 1 - x) / 5d) *
                        Ease(Math.Min(y - box.Y, box.Y + box.Height - 1 - y) / 5d);
                    int at = ((y + Padding) * width + x + Padding) * 4;
                    if ((front || quarter) && closure < 1)
                    {
                        double edge = Ease(Math.Min(x - box.X, box.X + box.Width - 1 - x) / 6d);
                        CopySample(neutral, x + Padding, EyelidY(y, closure * edge, quarter) + Padding, hit, 0, width, height);
                    }
                    else
                    {
                        // Register the painted lids locally over the neutral
                        // eyes. The donor drawing lowers the whole face.
                        double sx = (original.X + (x + .5 + (front ? 5 : 0)) * scale - drawing.Rect.X) / blinkScale - .5;
                        double sy = (original.Y + (y + .5 + (front ? 9 : 0)) * scale - drawing.Rect.Y) / blinkScale - .5;
                        CopySample(raw, sx, sy, hit, 0, imageWidth, imageHeight);
                    }
                    for (int channel = 0; channel < 3; channel++)
                        pixels[at + channel] = (byte)Math.Min(pixels[at + 3],
                            Math.Round(pixels[at + channel] * (1 - mask) + hit[channel] * mask));
                }
            return pixels;
        }

        private static double EyelidY(int y, double closure, bool quarter)
        {
            // Inverse-sample one eye drawing with the lids moving inward.
            // The brow and cheek stay fixed at the ends of the mapping.
            double brow = quarter ? 46 : 49, top = quarter ? 51 : 54;
            double bottom = quarter ? 60 : 65, cheek = quarter ? 63 : 68;
            double upperLid = top + (quarter ? 4.4 : 5.6) * closure;
            double lowerLid = bottom - (quarter ? 3.5 : 4.5) * closure;
            if (y <= brow || y >= cheek) return y;
            if (y <= upperLid) return brow + (y - brow) * (top - brow) / (upperLid - brow);
            if (y >= lowerLid) return cheek - (cheek - y) * (cheek - bottom) / (cheek - lowerLid);
            return top + (y - upperLid) * (bottom - top) / (lowerLid - upperLid);
        }

        private static ImageDrawing Pixels(DrawingImage image)
        {
            return (ImageDrawing)((DrawingGroup)image.Drawing).Children[1];
        }

        private static float[,] MakeCubicWeights()
        {
            var weights = new float[32, 4];
            for (int i = 0; i < 32; i++)
            {
                float t = i / 32f, square = t * t, cube = square * t;
                // Favor the fine ink over the softness of a linear filter.
                const float tension = -.65f;
                weights[i, 0] = tension * (t - 2 * square + cube);
                weights[i, 1] = 1 - (tension + 3) * square + (tension + 2) * cube;
                weights[i, 2] = -tension * t + (2 * tension + 3) * square - (tension + 2) * cube;
                weights[i, 3] = tension * (square - cube);
            }
            return weights;
        }

        private static void CopySample(byte[] source, double x, double y, byte[] target, int offset, int width, int height)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            if (ix < 1 || ix >= width - 2 || iy < 1 || iy >= height - 2) return;
            int origin = ((iy - 1) * width + ix - 1) * 4;
            int rowStride = width * 4;
            int u = (int)((x - ix) * 32), v = (int)((y - iy) * 32);
            float a = CubicWeights[u, 0], b = CubicWeights[u, 1], c = CubicWeights[u, 2], d = CubicWeights[u, 3];
            int maximum = 255;
            for (int channel = 3; channel >= 0; channel--)
            {
                float value = 0;
                for (int row = 0, index = origin + channel; row < 4; row++, index += rowStride)
                    value += (source[index] * a + source[index + 4] * b + source[index + 8] * c + source[index + 12] * d) * CubicWeights[v, row];
                int bounded = Math.Max(0, Math.Min(maximum, (int)(value + .5f)));
                if (channel == 3)
                {
                    // The cubic filter may overshoot at a silhouette. Keep
                    // coverage within the four pixels surrounding the sample.
                    int centre = (iy * width + ix) * 4 + 3;
                    int a0 = source[centre], a1 = source[centre + 4];
                    int a2 = source[centre + rowStride], a3 = source[centre + rowStride + 4];
                    bounded = Math.Max(Math.Min(Math.Min(a0, a1), Math.Min(a2, a3)),
                        Math.Min(Math.Max(Math.Max(a0, a1), Math.Max(a2, a3)), bounded));
                    maximum = bounded;
                }
                target[offset + channel] = (byte)bounded;
            }
        }
    }
}
