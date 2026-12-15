using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace IslaDesktop
{
    internal enum Pose { Idle, Contact, Recoil, Passing, Reach, ContactFar, RecoilFar, PassingFar, ReachFar, Sit, SitFront, SitSide, Lie, Crouch, Air, Climb, ClimbFar, Dance, DanceFar, Pat, Tea, PushOff, Rise, Descend, Land, Biscuit, Sip, IdleBlink, IdleLook }

    internal sealed class Sprite
    {
        public readonly BitmapSource Image;
        public readonly double Width, Height, AnchorX, AnchorY;

        public Sprite(BitmapSource image, double height, double anchorX, double anchorY)
        {
            Image = image;
            Height = height;
            Width = height * image.PixelWidth / image.PixelHeight;
            AnchorX = anchorX;
            AnchorY = anchorY;
        }
    }

    internal static class Art
    {
        // Keep the gait cel as the palette reference. The cool, lavender-only
        // grade preserves the skin, necktie and neutral fabric highlights.
        public static Sprite MatchHair(Sprite sprite, double lift)
        {
            var source = new FormatConvertedBitmap(sprite.Image, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 12) continue;
                int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
                double lavender = ToneRamp((blue - green - 7) / 8.0) * ToneRamp((blue - red - 2) / 6.0) *
                    ToneRamp((red - green + 3) / 7.0) * ToneRamp((28 - (red - green)) / 12.0) *
                    ToneRamp((green - 81) / 51.0);
                double exposure = lift * (1 - ToneRamp((green - 193) / 51.0));
                pixels[i] = ToneChannel(blue, (exposure - 1.5) * lavender);
                pixels[i + 1] = ToneChannel(green, (exposure + 3) * lavender);
                pixels[i + 2] = ToneChannel(red, exposure * lavender);
            }
            var matched = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            matched.Freeze();
            return new Sprite(matched, sprite.Height, sprite.AnchorX, sprite.AnchorY);
        }

        // Bring the painted rest cels into the gait palette without changing
        // their alpha, skin, warm trim or the darkest ink.
        public static Sprite MatchRestPalette(Sprite sprite, double hairLift, double clothLift, double separation)
        {
            var source = new FormatConvertedBitmap(sprite.Image, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 12) continue;
                int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
                double cool = ToneRamp((blue - red + 9) / 9.0) * ToneRamp((17 - (red - green)) / 9.0);
                double midtone = cool * ToneRamp((green - 88) / 48.0);
                double hair = ToneRamp((blue - green - separation + 4) / 8.0);
                double fabric = 1 - hair;
                double lift = midtone * (1 - ToneRamp((green - 218) / 34.0));

                double fabricLight = (red + green + blue) / 3.0 + clothLift;
                fabricLight -= .48 * Math.Max(0, fabricLight - 219);
                double hairLight = hairLift * lift;
                double fabricAmount = .70 * midtone * fabric;
                double hairAmount = .76 * midtone * hair;
                pixels[i] = ToneChannel(blue, hairLight * hair + fabricAmount * (fabricLight + 4 - blue) +
                    hairAmount * -Math.Max(0, blue - green - 13));
                pixels[i + 1] = ToneChannel(green, hairLight * hair + fabricAmount * (fabricLight - green));
                pixels[i + 2] = ToneChannel(red, hairLight * hair + fabricAmount * (fabricLight - 2 - red) +
                    hairAmount * -Math.Max(0, red - green - 3));
            }
            var matched = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            matched.Freeze();
            return new Sprite(matched, sprite.Height, sprite.AnchorX, sprite.AnchorY);
        }

        private static byte ToneChannel(int value, double offset)
        {
            return (byte)Math.Round(Math.Max(0, Math.Min(255, value + offset)));
        }

        private static double ToneRamp(double value)
        {
            double t = Ramp(value);
            return t * t * (3 - 2 * t);
        }

        private static Sprite MatchWalkPalette(Sprite sprite)
        {
            var source = new FormatConvertedBitmap(sprite.Image, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            double scale = sprite.Height / source.PixelHeight;
            double left = MotionFrames.AnchorX - sprite.AnchorX * sprite.Width;
            double top = MotionFrames.AnchorY - sprite.AnchorY * sprite.Height;
            for (int y = 0; y < source.PixelHeight; y++)
            for (int x = 0; x < source.PixelWidth; x++)
            {
                int at = y * stride + x * 4;
                if (pixels[at + 3] == 0) continue;
                int b = pixels[at], g = pixels[at + 1], r = pixels[at + 2];
                double px = left + x * scale, py = top + y * scale;
                double hairArea = Math.Max(ToneRamp((56 - py) / 4), ToneRamp((83 - px) / 6) * ToneRamp((107 - py) / 8));
                double hair = hairArea * ToneRamp((b - r - 3) / 10.0) *
                    ToneRamp((b - g - 3) / 10.0) * ToneRamp((r - 82) / 52.0);
                double cloth = (1 - hairArea) * ToneRamp((16 - Math.Abs(r - g)) / 10.0) *
                    ToneRamp((b - r + 1) / 9.0) * ToneRamp((r - 122) / 55.0);
                // Bring the pale walking highlights back to the standing skin palette.
                // The warm-color mask leaves the red iris and orange piping intact.
                double skin = ToneRamp((r - 154) / 30.0) * ToneRamp((r - b - 13) / 18.0) *
                    ToneRamp((g - b - 3) / 7.0) * ToneRamp((54 - (g - b)) / 14.0) *
                    ToneRamp((59 - (r - g)) / 21.0);
                double light = ToneRamp((g - 171) / 48.0);
                pixels[at] = ToneChannel(b, -7 * hair - 6 * cloth - (2 + 17 * light) * skin);
                pixels[at + 1] = ToneChannel(g, -4 * hair - 7 * cloth - (1 + 15 * light) * skin);
                pixels[at + 2] = ToneChannel(r, -4 * hair - 5 * cloth - (1 + 7 * light) * skin);
            }
            var matched = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            matched.Freeze();
            return new Sprite(matched, sprite.Height, sprite.AnchorX, sprite.AnchorY);
        }

        public static Dictionary<Pose, Sprite> Load()
        {
            var art = new Dictionary<Pose, Sprite>();
            var baseImage = Resource("Base.png");
            art.Add(Pose.Idle, Cut(baseImage, new Int32Rect(0, 0, baseImage.PixelWidth, baseImage.PixelHeight), 154, .55, 1));
            var poses = Resource("Poses.png");
            var extra = Resource("Extra.png");
            var finish = Resource("Finish.png");
            var walk = Resource("WalkRedraw.png");
            // Coordinates relative to each cell of the walk atlas. All eight frames share this support line.
            var gaitOrigin = new Point(225, 431);
            for (int i = 0; i < MotionFrames.Walk.Length; i++)
                art.Add(MotionFrames.Walk[i], MatchWalkPalette(Cut(walk, Cell(walk, 4, 2, i % 4, i / 4),
                    154, .5, 1, gaitOrigin)));
            art.Add(Pose.Crouch, Cut(poses, Cell(poses, 3, 3, 1, 1), 117, .50, 1));
            art.Add(Pose.Air, Cut(poses, new Int32Rect(836, 410, 418, 385), 103, .60, .98));
            art.Add(Pose.Climb, Cut(poses, Cell(poses, 3, 3, 0, 2), 154, .96, 1));
            art.Add(Pose.Dance, Cut(poses, Cell(poses, 3, 3, 1, 2), 159, .55, 1));
            art.Add(Pose.Tea, Cut(poses, Cell(poses, 3, 3, 2, 2), 153, .57, 1));
            art.Add(Pose.Pat, Cut(extra, Cell(extra, 3, 2, 0, 1), 152, .54, 1));
            art.Add(Pose.ClimbFar, Cut(extra, Cell(extra, 3, 2, 1, 1), 155, .97, 1));
            art.Add(Pose.DanceFar, Cut(extra, Cell(extra, 3, 2, 2, 1), 160, .55, 1));
            art.Add(Pose.PushOff, Cut(finish, Cell(finish, 3, 2, 0, 0), 163, .46, 1));
            art.Add(Pose.Rise, Cut(finish, Cell(finish, 3, 2, 1, 0), 119, .55, .98));
            art.Add(Pose.Descend, Cut(finish, Cell(finish, 3, 2, 2, 0), 142, .59, 1));
            art.Add(Pose.Land, Cut(finish, Cell(finish, 3, 2, 0, 1), 125, .53, 1));
            art.Add(Pose.Biscuit, Cut(finish, Cell(finish, 3, 2, 1, 1), 154, .55, 1));
            art.Add(Pose.Sip, Cut(finish, Cell(finish, 3, 2, 2, 1), 154, .55, 1));
            return art;
        }

        public static Sprite LoadWalkingUniform()
        {
            var uniform = Resource("WalkUniform.png");
            return Cut(uniform, new Int32Rect(0, 0, uniform.PixelWidth, uniform.PixelHeight), 55.0, 0, 0);
        }

        private static BitmapSource Resource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }

        private static Int32Rect Cell(BitmapSource sheet, int columns, int rows, int column, int row)
        {
            int x = column * sheet.PixelWidth / columns, y = row * sheet.PixelHeight / rows;
            return new Int32Rect(x, y, (column + 1) * sheet.PixelWidth / columns - x, (row + 1) * sheet.PixelHeight / rows - y);
        }

        private static Sprite Cut(BitmapSource source, Int32Rect cell, double height, double anchorX, double anchorY,
            Point? origin = null)
        {
            var region = new FormatConvertedBitmap(new CroppedBitmap(source, cell), PixelFormats.Bgra32, null, 0);
            int width = region.PixelWidth, scan = 4 * width;
            int length = width * region.PixelHeight;
            var pixels = new byte[length * 4];
            region.CopyPixels(pixels, scan, 0);
            var labels = new int[length];
            var flood = new int[length];
            int component = 0, largest = 0, largestSize = 0;
            int threshold = origin.HasValue ? 135 : 145;
            for (int i = 0; i < length; i++)
            {
                if (labels[i] != 0 || pixels[i * 4 + 3] < threshold) continue;
                component++;
                int first = 0, last = 0;
                AddPixel(i, component, labels, pixels, flood, ref last, threshold);
                while (first < last)
                {
                    int pixel = flood[first++];
                    if (pixel % width > 0) AddPixel(pixel - 1, component, labels, pixels, flood, ref last, threshold);
                    if (pixel % width + 1 < width) AddPixel(pixel + 1, component, labels, pixels, flood, ref last, threshold);
                    if (pixel >= width) AddPixel(pixel - width, component, labels, pixels, flood, ref last, threshold);
                    if (pixel + width < length) AddPixel(pixel + width, component, labels, pixels, flood, ref last, threshold);
                }
                if (last > largestSize) { largestSize = last; largest = component; }
            }
            if (largest == 0) throw new InvalidDataException("No opaque component in sprite cell");

            int l = width, t = region.PixelHeight, r = 0, b = 0;
            for (int y = 0; y < region.PixelHeight; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    int alpha = index * 4 + 3;
                    int opacity = pixels[alpha];
                    bool body = labels[index] == largest;
                    bool edge = opacity > 32 && HasBodyNeighbor(labels, largest, width, region.PixelHeight, x, y);
                    pixels[alpha] = (byte)(!body && !edge ? 0 : (opacity >= 248 ? 255 : (opacity - 32) * 255 / 216));
                    if (pixels[alpha] == 0) continue;
                    ApplySkinTone(pixels, alpha - 3);
                    l = Math.Min(l, x); r = Math.Max(r, x + 1);
                    t = Math.Min(t, y); b = Math.Max(b, y + 1);
                }
            if (r <= l || b <= t) throw new InvalidDataException("Empty sprite cell");
            var cleaned = BitmapSource.Create(width, region.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, scan);
            var trimmed = new CroppedBitmap(cleaned, new Int32Rect(l, t, r - l, b - t));
            trimmed.Freeze();
            if (origin.HasValue)
            {
                if (t > 16) throw new InvalidDataException("The walk sprite lost its hair tuft.");
                var pivot = origin.Value;
                return new Sprite(trimmed, height / 420 * (b - t),
                    (pivot.X - l) / (r - l), (pivot.Y - t) / (b - t));
            }
            return new Sprite(trimmed, height, anchorX, anchorY);
        }

        private static void ApplySkinTone(byte[] pixels, int offset)
        {
            int blue = pixels[offset], green = pixels[offset + 1], red = pixels[offset + 2];
            int warmth = red - blue, hue = green - blue;
            if (warmth <= 17 || warmth >= 112 || hue <= 5 || hue >= 56 || green <= 112) return;

            // Preserve the red eyes, orange trim and cool uniform. Ease into the grade at skin shadows.
            double mask = Ramp((warmth - 17) / 12.0) * Ramp((112 - warmth) / 29.0) *
                Ramp((hue - 5) / 8.0) * Ramp((56 - hue) / 16.0) * Ramp((green - 112) / 48.0);
            double light = Ramp((green - 145) / 75.0);
            pixels[offset] = (byte)Math.Min(255, blue + Math.Round((12 + 9 * light) * mask));
            pixels[offset + 1] = (byte)Math.Min(255, green + Math.Round((6 + 6 * light) * mask));
            pixels[offset + 2] = (byte)Math.Min(255, red + Math.Round(2 * mask));
        }

        private static double Ramp(double value)
        {
            return Math.Max(0, Math.Min(1, value));
        }

        private static void AddPixel(int pixel, int component, int[] labels, byte[] pixels, int[] flood, ref int last, int threshold)
        {
            if (labels[pixel] != 0 || pixels[4 * pixel + 3] < threshold) return;
            labels[pixel] = component;
            flood[last++] = pixel;
        }

        private static bool HasBodyNeighbor(int[] labels, int body, int width, int height, int x, int y)
        {
            for (int row = Math.Max(0, y - 2); row <= Math.Min(height - 1, y + 2); row++)
                for (int column = Math.Max(0, x - 2); column <= Math.Min(width - 1, x + 2); column++)
                    if (labels[row * width + column] == body) return true;
            return false;
        }
    }

    internal sealed class JumpArc
    {
        private const double Gravity = 930;
        private readonly Point start, end;
        private readonly double initialVelocity, timeScale;
        public readonly double Duration;
        public readonly double ApexTime;

        public JumpArc(Point start, Point end, double rise, double minimumDuration = 0)
        {
            this.start = start;
            this.end = end;
            double apex = Math.Min(start.Y, end.Y) - rise;
            double up = Math.Sqrt(2 * (start.Y - apex) / Gravity);
            double down = Math.Sqrt(2 * (end.Y - apex) / Gravity);
            initialVelocity = -Gravity * up;
            Duration = Math.Max(up + down, minimumDuration);
            timeScale = (up + down) / Duration;
            ApexTime = up / timeScale;
        }

        public Point At(double seconds)
        {
            if (seconds <= 0) return start;
            if (seconds >= Duration) return end;
            double flightTime = seconds * timeScale;
            return new Point(start.X + (end.X - start.X) * seconds / Duration,
                start.Y + initialVelocity * flightTime + Gravity * flightTime * flightTime * .5);
        }
    }

    internal sealed class DesktopSurfaces
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr parent);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Drawing.Point point);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder title, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, StringBuilder name, int capacity);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr handle, uint command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
            int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowStyle(IntPtr handle, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static extern int GetWindowTextLength(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out NativeRect rect, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out int value, int size);

        private readonly uint processId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        private ScreenSurface foreground;
        public double ScaleX = 1;
        public double ScaleY = 1;

        public static bool IsWindowAtPoint(IntPtr window, Drawing.Point point)
        {
            // The layered window hit test follows the sprite's alpha and ignores mouse capture.
            return window != IntPtr.Zero && WindowFromPoint(point) == window;
        }

        public static void CheckTaskbarOrder(IntPtr pet)
        {
            if (pet == IntPtr.Zero || !IsWindowVisible(pet)) return;
            // Inspect only windows ahead of the pet. Never rely on a cached Explorer handle.
            var name = new StringBuilder(96);
            for (var h = GetWindow(pet, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
            {
                if (!IsWindowVisible(h) || GetClassName(h, name, name.Capacity) == 0) continue;
                string cls = name.ToString();
                if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd") continue;
                KeepAboveTaskbar(pet, h);
                return;
            }
        }

        public static void KeepAboveTaskbar(IntPtr pet, IntPtr taskbar)
        {
            if (pet == IntPtr.Zero || taskbar == IntPtr.Zero || !IsWindowVisible(pet)) return;
            // Explorer can raise the bar again when clicked.
            if (!IsAbove(taskbar, pet)) return;
            const uint noSizeMoveOrActivation = 0x0001 | 0x0002 | 0x0010 | 0x0200;
            SetWindowPos(pet, new IntPtr(-1), 0, 0, 0, 0, noSizeMoveOrActivation);
        }

        internal static bool IsAbove(IntPtr upper, IntPtr lower)
        {
            for (var above = GetWindow(lower, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
                if (above == upper) return true;
            return false;
        }

        public ScreenSurface Read(IntPtr handle)
        {
            if (handle == IntPtr.Zero || handle == GetShellWindow() || !IsWindowVisible(handle) || IsIconic(handle)) return null;
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            if (pid == processId) return null;
            var className = new StringBuilder(96);
            GetClassName(handle, className, className.Capacity);
            var windowClass = className.ToString();
            if (windowClass == "WorkerW" || windowClass == "Progman") return null;
            int cloaked;
            if (DwmGetWindowAttribute(handle, 14, out cloaked, 4) == 0 && cloaked != 0) return null;
            NativeRect native;
            bool taskbar = windowClass == "Shell_TrayWnd" || windowClass == "Shell_SecondaryTrayWnd";
            if (taskbar ? !GetWindowRect(handle, out native) :
                DwmGetWindowAttribute(handle, 9, out native, Marshal.SizeOf(typeof(NativeRect))) != 0 && !GetWindowRect(handle, out native)) return null;
            if (native.Right <= native.Left || native.Bottom <= native.Top) return null;
            // Owned application windows can still have a regular title bar and a visible sill.
            var owner = GetWindow(handle, 4);
            bool regularWindow = owner == IntPtr.Zero || ((GetWindowStyle(handle, -20) & 0x80) == 0 && GetWindowTextLength(handle) > 0);
            bool canLand = native.Right - native.Left >= 210 * ScaleX && native.Bottom - native.Top >= 105 * ScaleY && regularWindow;
            if (taskbar) canLand = native.Right - native.Left > 2 * (native.Bottom - native.Top);
            if (!taskbar && (GetWindowStyle(handle, -20) & 0x20) != 0) return null;
            return new ScreenSurface(handle, new Rect(native.Left / ScaleX, native.Top / ScaleY,
                (native.Right - native.Left) / ScaleX, (native.Bottom - native.Top) / ScaleY), canLand, taskbar);
        }

        public SurfaceStack Snapshot()
        {
            var surfaces = new List<ScreenSurface>();
            var seen = new HashSet<IntPtr>();
            for (var handle = GetTopWindow(IntPtr.Zero); handle != IntPtr.Zero && seen.Add(handle); handle = GetWindow(handle, 2))
            {
                var surface = Read(handle);
                if (surface != null) surfaces.Add(surface);
            }
            return new SurfaceStack(surfaces);
        }

        public void ObserveForeground()
        {
            var next = Read(GetForegroundWindow());
            if (next != null) foreground = next;
        }

        public string ForegroundTitle()
        {
            ObserveForeground();
            if (foreground == null || Read(foreground.Handle) == null) return "";
            var title = new StringBuilder(73);
            GetWindowText(foreground.Handle, title, title.Capacity);
            return title.ToString().Replace("&", "&&");
        }

        public Rect WorkingArea(Point position)
        {
            var screen = System.Windows.Forms.Screen.FromPoint(new Drawing.Point((int)(position.X * ScaleX), (int)(position.Y * ScaleY)));
            var area = screen.WorkingArea;
            return new Rect(area.X / ScaleX, area.Y / ScaleY, area.Width / ScaleX, area.Height / ScaleY);
        }

        public IEnumerable<Rect> ScreenBounds()
        {
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var bounds = screen.Bounds;
                yield return new Rect(bounds.X / ScaleX, bounds.Y / ScaleY, bounds.Width / ScaleX, bounds.Height / ScaleY);
            }
        }
    }

    internal sealed class ScreenSurface
    {
        public readonly IntPtr Handle;
        public readonly Rect Frame;
        public readonly bool CanLand;
        public readonly bool IsTaskbar;
        public readonly double SeatY;
        public ScreenSurface(IntPtr handle, Rect frame, bool canLand = true, bool taskbar = false, double? seatY = null)
        {
            Handle = handle;
            Frame = frame;
            CanLand = canLand;
            IsTaskbar = taskbar;
            SeatY = seatY ?? frame.Top;
        }
    }

    internal sealed class SurfaceStack
    {
        public readonly IReadOnlyList<ScreenSurface> Windows;
        public SurfaceStack(IReadOnlyList<ScreenSurface> windows) { Windows = windows; }

        public ScreenSurface Find(IntPtr handle)
        {
            foreach (var window in Windows) if (window.Handle == handle) return window;
            return null;
        }

        public double? NearestExposed(ScreenSurface target, double preferredX, Rect seat, IEnumerable<Rect> screens,
            double minX, double maxX)
        {
            if (!target.CanLand) return null;
            double y = target.SeatY;
            double seatBottom = target.IsTaskbar ? Math.Min(0, seat.Bottom) : seat.Bottom;
            var spans = new List<Tuple<double, double>>();
            foreach (var screen in screens)
            {
                if (y + seat.Top < screen.Top || y + seatBottom > screen.Bottom) continue;
                double left = Math.Max(minX, Math.Max(target.Frame.Left, screen.Left - seat.Left));
                double right = Math.Min(maxX, Math.Min(target.Frame.Right - 1, screen.Right - seat.Right));
                if (left <= right) spans.Add(Tuple.Create(left, right));
            }
            bool found = false;
            foreach (var other in Windows)
            {
                if (other.Handle == target.Handle) { found = true; break; }
                if (other.Frame.Bottom <= y + seat.Top || other.Frame.Top >= y + seatBottom) continue;
                double start = other.Frame.Left - seat.Right, end = other.Frame.Right - seat.Left;
                for (int i = spans.Count - 1; i >= 0; i--)
                {
                    var span = spans[i];
                    if (end <= span.Item1 || start >= span.Item2) continue;
                    spans.RemoveAt(i);
                    if (span.Item1 < start) spans.Add(Tuple.Create(span.Item1, start));
                    if (end < span.Item2) spans.Add(Tuple.Create(end, span.Item2));
                }
            }
            double? nearest = null;
            if (!found) return null;
            foreach (var span in spans)
            {
                double x = Math.Max(span.Item1, Math.Min(preferredX, span.Item2));
                if (!nearest.HasValue || Math.Abs(x - preferredX) < Math.Abs(nearest.Value - preferredX)) nearest = x;
            }
            return nearest;
        }
    }

    internal static class SillGeometry
    {
        public static Tuple<ScreenSurface, Point> NearestDrop(SurfaceStack stack, Point intended, Point cursor, Rect seat, Rect[] screens)
        {
            return NearestDrop(stack, intended, seat, screens) ??
                NearestDrop(stack, cursor, seat, screens);
        }

        public static Tuple<ScreenSurface, Point> NearestDrop(SurfaceStack stack, Point intended, Rect seat, Rect[] screens)
        {
            const double radius = 38;
            Tuple<ScreenSurface, Point> nearest = null;
            double best = radius * radius;
            foreach (var window in stack.Windows)
            {
                double edgeDistance = Math.Abs(window.Frame.Top - intended.Y);
                if (window.IsTaskbar && intended.Y >= window.Frame.Top && intended.Y <= window.Frame.Bottom)
                    edgeDistance = 0;
                if (!window.CanLand || edgeDistance > radius) continue;
                var surface = window.IsTaskbar ? BottomTaskbarSeat(window, screens) : window;
                if (surface == null) continue;
                var x = stack.NearestExposed(surface, intended.X, seat, screens, intended.X - radius, intended.X + radius);
                if (!x.HasValue) continue;
                var point = new Point(x.Value, surface.SeatY);
                double distance = (point - intended).LengthSquared;
                if (window.IsTaskbar)
                    distance = (x.Value - intended.X) * (x.Value - intended.X) + edgeDistance * edgeDistance;
                if (distance > best || (nearest != null && distance == best)) continue;
                best = distance;
                nearest = Tuple.Create(surface, point);
            }
            return nearest;
        }

        public static ScreenSurface BottomTaskbarSeat(ScreenSurface surface, IEnumerable<Rect> screens)
        {
            foreach (var screen in screens)
            {
                if (surface.Frame.Right <= screen.Left || surface.Frame.Left >= screen.Right ||
                    surface.Frame.Bottom < screen.Bottom - 2) continue;
                double visibleHeight = screen.Bottom - surface.Frame.Top;
                if (visibleHeight < 16 || visibleHeight > 96) continue;
                return surface;
            }
            return null;
        }

        public static Rect SeatFootprint(Rect bounds, double scale, bool facingLeft)
        {
            double left = facingLeft ? -bounds.Right : bounds.Left;
            return new Rect(left * scale, bounds.Top * scale, bounds.Width * scale, bounds.Height * scale);
        }

        public static JumpArc WindowJump(Point origin, Point landing, double scale)
        {
            return new JumpArc(origin, landing, 46 * scale, Math.Abs(landing.X - origin.X) / 1250);
        }
    }
}
