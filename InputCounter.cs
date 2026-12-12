using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Line = System.Windows.Shapes.Line;

namespace IslaDesktop
{
    internal sealed class InputCounter : IDisposable
    {
        private readonly string path;
        private CounterModel model;
        private bool dirty;

        public InputCounter()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslaDesktop", "stats.json"))
        {
        }

        internal InputCounter(string path)
        {
            this.path = path;
        }

        public bool IsReady { get { return model != null; } }
        public decimal? Total { get { return model == null ? (decimal?)null : Sum(model.Data.Total); } }

        private static decimal Sum(Counts counts)
        {
            return (decimal)counts.Keyboard + counts.Left + counts.Right + counts.Middle + counts.Side;
        }

        public void Update()
        {
            if (model == null)
            {
                try { model = new CounterModel(StatsStore.Load(path)); }
                catch (IOException) { return; }
                catch (UnauthorizedAccessException) { return; }
            }
            Save();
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
                StatsStore.Save(path, model.Data);
                dirty = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose() { Save(); }
    }

    internal sealed class InputCountBadge : Window
    {
        internal const double StandingClearance = 38;
        private const double ToolbarHeight = 28;
        private const double Gap = 4;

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
            FontSize = 13, FontFamily = CounterFont,
            Foreground = new SolidColorBrush(Color.FromRgb(55, 47, 45)),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(11, 0, 8, 0)
        };
        internal static readonly FontFamily CounterFont =
            new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#DM Serif Display");
        private readonly Button menuButton;
        private readonly Border frame;
        private readonly Window pet;
        private decimal? displayedTotal;
        private Dock? lastSide;
        private double layoutScale = 1;

        internal event Action<System.Drawing.Point> MenuRequested;
        internal string DisplayedNumber { get { return label.Text; } }
        internal Button MenuButton { get { return menuButton; } }
        internal IntPtr Handle { get; private set; }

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
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 72 });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(label);
            menuButton = CreateMenuButton();
            Grid.SetColumn(menuButton, 1);
            content.Children.Add(menuButton);
            var divider = new Border
            {
                Width = 1, Height = 13, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(221, 211, 204)), IsHitTestVisible = false
            };
            Grid.SetColumn(divider, 1);
            content.Children.Add(divider);
            frame = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(255, 250, 245)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(215, 201, 192)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(ToolbarHeight / 2),
                Height = ToolbarHeight,
                Child = content
            };
            Content = frame;
            AutomationProperties.SetName(this, "键鼠计数与功能菜单");
            menuButton.Click += delegate
            {
                var anchor = menuButton.PointToScreen(new Point(menuButton.ActualWidth, 0));
                var request = MenuRequested;
                if (request != null)
                    request(new System.Drawing.Point((int)Math.Round(anchor.X), (int)Math.Round(anchor.Y - 2)));
            };
            SourceInitialized += delegate
            {
                Handle = new WindowInteropHelper(this).Handle;
                const int extended = -20, noActivate = 0x08000000, toolWindow = 0x80;
                SetWindowStyle(Handle, extended, GetWindowStyle(Handle, extended) | noActivate | toolWindow);
            };
        }

        private static Button CreateMenuButton()
        {
            var icon = new Canvas { Width = 12, Height = 12, IsHitTestVisible = false };
            var ink = new SolidColorBrush(Color.FromRgb(104, 79, 66));
            foreach (int y in new[] { 3, 6, 9 })
                icon.Children.Add(new Line
                {
                    X1 = 1, X2 = 11, Y1 = y, Y2 = y, Stroke = ink, StrokeThickness = 1.3,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                });
            var button = new Button
            {
                Content = icon, Width = 31, Focusable = false, Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            AutomationProperties.SetName(button, "功能菜单");
            var shell = new FrameworkElementFactory(typeof(Border));
            shell.Name = "HitArea";
            shell.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(0, 13, 13, 0));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            shell.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = shell };
            foreach (var state in new[] {
                new { Property = IsMouseOverProperty, Color = Color.FromRgb(246, 231, 221) },
                new { Property = Button.IsPressedProperty, Color = Color.FromRgb(237, 216, 203) }
            })
            {
                var trigger = new Trigger { Property = state.Property, Value = true };
                trigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(state.Color), shell.Name));
                template.Triggers.Add(trigger);
            }
            button.Template = template;
            return button;
        }

        public void Place(decimal? total, Rect character, double feetCenter, Rect workArea, bool dragging = false,
            Rect? taskbar = null)
        {
            if (!total.HasValue) { if (IsVisible) Hide(); return; }
            if (displayedTotal != total)
            {
                displayedTotal = total;
                label.Text = total.Value.ToString("N0", CultureInfo.CurrentCulture);
            }
            SetOpacity(1);
            double scale = taskbar.HasValue ? Math.Min(1, taskbar.Value.Height / ToolbarHeight) : 1;
            if (layoutScale != scale)
            {
                layoutScale = scale;
                frame.LayoutTransform = new ScaleTransform(scale, scale);
            }
            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Point? position = taskbar.HasValue
                ? FindTaskbarPosition(character, taskbar.Value, frame.DesiredSize)
                : FindPosition(character, feetCenter, workArea, frame.DesiredSize, dragging ? lastSide : null);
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
            if (size.Width > area.Width || size.Height > area.Height) return null;
            double x = Clamp(feetCenter - size.Width / 2, area.Left, area.Right - size.Width);
            double below = character.Bottom + Gap;
            if (below >= area.Top && below + size.Height <= area.Bottom) return new Point(x, below);

            double y = Clamp(character.Top + 28, area.Top, area.Bottom - size.Height);
            var side = FindSide(character, area, size.Width, y, preferredSide);
            if (side.HasValue) return side;
            double above = character.Top - Gap - size.Height;
            if (above >= area.Top && above + size.Height <= area.Bottom) return new Point(x, above);
            return null;
        }

        internal static Point? FindTaskbarPosition(Rect character, Rect taskbar, Size size)
        {
            if (size.Width > taskbar.Width || size.Height > taskbar.Height + .01) return null;
            double centerY = taskbar.Top + Math.Max(0, (taskbar.Height - size.Height) / 2);
            return FindSide(character, taskbar, size.Width, centerY, null);
        }

        private static Point? FindSide(Rect character, Rect area, double width, double y, Dock? preferredSide)
        {
            double left = character.Left - Gap - width;
            double right = character.Right + Gap;
            bool fitsLeft = left >= area.Left && left + width <= area.Right;
            bool fitsRight = right >= area.Left && right + width <= area.Right;
            if (fitsLeft && (!fitsRight || (preferredSide.HasValue ? preferredSide == Dock.Left :
                character.Left - area.Left >= area.Right - character.Right)))
                return new Point(left, y);
            if (fitsRight) return new Point(right, y);
            return null;
        }

        private static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(value, max)); }
    }
}
