using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class InputCounter : IDisposable
    {
        private readonly string writerName = @"Local\WisadelInputCounter-v1";
        private readonly string path;
        private readonly string history;
        private Mutex writer;
        private CounterModel model;
        private bool dirty;
        private decimal? savedTotal;
        private DateTime nextRead;

        public InputCounter()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string shared = @"D:\VibeCoding\Codex_Pet\wisadel\counter\data";
            path = Environment.GetEnvironmentVariable("WISADEL_STATS_PATH") ??
                Path.Combine(Directory.Exists(shared) ? shared : Path.Combine(local, "IslaDesktop"), "stats.json");
            string companionData = Environment.GetEnvironmentVariable("WISADEL_DATA") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wisadel-companion");
            history = Path.Combine(Directory.Exists(companionData) ? companionData : Path.Combine(local, "WisadelCompanion"),
                "counter-backups");
            if (!string.Equals(Path.GetDirectoryName(path), shared, StringComparison.OrdinalIgnoreCase))
                history = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "counter-backups");
        }

        internal InputCounter(string path, string history, string writerName)
        {
            this.path = path;
            this.history = history;
            this.writerName = writerName;
        }

        public bool IsWriting { get { return model != null; } }
        public decimal? Total { get { return model == null ? savedTotal : Sum(model.Data.Total); } }

        private static decimal Sum(Counts counts)
        {
            return (decimal)counts.Keyboard + counts.Left + counts.Right + counts.Middle + counts.Side;
        }

        public void Update(bool rawInputRegistered, bool refresh)
        {
            if (rawInputRegistered && writer == null) TryBecomeWriter();
            if (writer != null) Save();
            else if (refresh) RefreshTotal();
        }

        private void TryBecomeWriter()
        {
            Mutex candidate;
            bool created;
            try { candidate = new Mutex(true, writerName, out created); }
            catch (UnauthorizedAccessException) { return; }
            if (!created) { candidate.Dispose(); return; }
            try
            {
                model = new CounterModel(StatsStore.Load(path, history));
                writer = candidate;
            }
            catch (IOException) { candidate.ReleaseMutex(); candidate.Dispose(); }
            catch (UnauthorizedAccessException) { candidate.ReleaseMutex(); candidate.Dispose(); }
        }

        public void RefreshTotal()
        {
            if (model != null || DateTime.UtcNow < nextRead) return;
            nextRead = DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                if (!File.Exists(path) && !File.Exists(path + ".bak")) return;
                decimal total = Sum(StatsStore.Load(path, history).Total);
                if (!savedTotal.HasValue || total > savedTotal.Value) savedTotal = total;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void ClearHeldKeys() { if (model != null) model.Held.Clear(); }
        public void Mouse(ushort flags) { dirty |= model.Mouse(flags); }
        public void Keyboard(int make, int flags, int key)
        {
            // Raw identity stays in memory solely to suppress auto-repeat.
            if (key != 255) dirty |= model.Keyboard(make | (key << 16) | ((flags & 6) << 8), (flags & 1) != 0);
        }

        private void Save()
        {
            if (!dirty) return;
            try
            {
                StatsStore.Save(path, model.Data, history);
                dirty = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose()
        {
            if (writer == null) return;
            Save();
            writer.ReleaseMutex();
            writer.Dispose();
        }
    }

    internal sealed class InputCountBadge : Window
    {
        internal const double StandingClearance = 32;

        internal static double FeetCenter(DrawingImage frame, Rect bounds)
        {
            var drawing = (DrawingGroup)frame.Drawing;
            var image = drawing.Children[1] as ImageDrawing;
            var bitmap = image == null ? null : image.ImageSource as BitmapSource;
            if (bitmap == null) return bounds.Left + bounds.Width / 2;
            if (bitmap.Format != PixelFormats.Pbgra32 && bitmap.Format != PixelFormats.Bgra32)
                bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);

            // Sample the lowest part of the drawn silhouette to exclude the hair and shoulders.
            int width = bitmap.PixelWidth;
            int rows = Math.Min(bitmap.PixelHeight, (int)Math.Ceiling(9 * bitmap.PixelHeight / bounds.Height));
            int stride = width * 4;
            var pixels = new byte[rows * stride];
            bitmap.CopyPixels(new Int32Rect(0, bitmap.PixelHeight - rows, width, rows), pixels, stride, 0);
            int left = width, right = -1;
            for (int row = 0; row < rows; row++)
            for (int x = 0; x < width; x++)
            {
                if (pixels[row * stride + x * 4 + 3] < 32) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
            double center = right < 0 ? .5 : (left + right + 1) / (2.0 * width);
            return bounds.Left + center * bounds.Width;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowStyle(IntPtr window, int index, int style);

        private readonly TextBlock label = new TextBlock
        {
            FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
            TextWrapping = TextWrapping.NoWrap
        };
        private readonly Border frame;
        private readonly Window pet;
        private decimal? displayedTotal;
        private Dock? lastSide;

        public InputCountBadge(Window pet)
        {
            this.pet = pet;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            frame = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(208, 208, 208)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Child = label,
                IsHitTestVisible = false
            };
            Content = frame;
            AutomationProperties.SetName(this, "键鼠累计点击次数");
            SourceInitialized += delegate
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                const int extended = -20, transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
                SetWindowStyle(handle, extended, GetWindowStyle(handle, extended) | transparent | noActivate | toolWindow);
            };
        }

        public void Place(decimal? total, Rect character, double feetCenter, Rect workArea, bool dragging = false)
        {
            if (!total.HasValue) { if (IsVisible) Hide(); return; }
            if (displayedTotal != total)
            {
                displayedTotal = total;
                label.Text = total.Value.ToString("N0", CultureInfo.CurrentCulture);
            }
            SetOpacity(1);
            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Point? position = FindPosition(character, feetCenter, workArea, frame.DesiredSize, dragging ? lastSide : null);
            if (!position.HasValue) { if (IsVisible) Hide(); return; }
            lastSide = position.Value.X >= character.Right ? (Dock?)Dock.Right :
                position.Value.X + frame.DesiredSize.Width <= character.Left ? Dock.Left : (Dock?)null;
            if (Left != position.Value.X) Left = position.Value.X;
            if (Top != position.Value.Y) Top = position.Value.Y;
            if (Topmost != pet.Topmost) Topmost = pet.Topmost;
            if (!IsVisible)
            {
                if (Owner == null) Owner = pet;
                Show();
            }
        }

        internal void SetOpacity(double opacity)
        {
            if (frame.Opacity != opacity) frame.Opacity = opacity;
        }

        internal static double OpacityAfterExit(double elapsed)
        {
            const double hold = 1, fade = .22;
            return Clamp(1 - (elapsed - hold) / fade, 0, 1);
        }

        internal static Point? FindPosition(Rect character, double feetCenter, Rect area, Size size, Dock? preferredSide = null)
        {
            const double gap = 4;
            if (size.Width > area.Width || size.Height > area.Height) return null;
            double x = Clamp(feetCenter - size.Width / 2, area.Left, area.Right - size.Width);
            double below = character.Bottom + gap;
            if (below >= area.Top && below + size.Height <= area.Bottom) return new Point(x, below);

            double left = character.Left - gap - size.Width;
            double right = character.Right + gap;
            double y = Clamp(character.Top + 28, area.Top, area.Bottom - size.Height);
            bool fitsLeft = left >= area.Left && left + size.Width <= area.Right;
            bool fitsRight = right >= area.Left && right + size.Width <= area.Right;
            if (fitsLeft && (!fitsRight || (preferredSide.HasValue ? preferredSide == Dock.Left :
                character.Left - area.Left >= area.Right - character.Right)))
                return new Point(left, y);
            if (fitsRight) return new Point(right, y);

            double above = character.Top - gap - size.Height;
            if (above >= area.Top && above + size.Height <= area.Bottom) return new Point(x, above);
            return null;
        }

        private static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(value, max)); }
    }
}
