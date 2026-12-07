using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace IslaDesktop
{
    internal sealed class UsagePanel : Popup
    {
        private static readonly CultureInfo Numbers = CultureInfo.InvariantCulture;
        private static readonly Brush Ink = Brush("#173044");
        private static readonly Brush Muted = Brush("#526A7C");
        private static readonly Brush Rule = Brush("#D9E4EA");
        private readonly TextBlock tokens = Label("—", 25, Ink, true);
        private readonly TextBlock dollars = Label("—", 25, Ink, true);
        private readonly TextBlock note = Label("正在读取用量…", 11, Muted);
        private static readonly Brush SessionColor = Brush("#117C73");
        private static readonly Brush WeekColor = Brush("#446DB1");
        private readonly QuotaDisplay codex = new QuotaDisplay("Codex");
        private readonly QuotaDisplay antigravity = new QuotaDisplay("Antigravity");
        private readonly DispatcherTimer localTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        private readonly DispatcherTimer geminiTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        private bool readingLocal, readingGemini, running;
        private DateTimeOffset geminiFetched;
        private Dock panelSide;
        private Rect petBounds, sideArea;

        public UsagePanel(UIElement target)
        {
            PlacementTarget = target;
            Placement = PlacementMode.Custom;
            CustomPopupPlacementCallback = PlacePanel;
            StaysOpen = false;
            AllowsTransparency = true;

            var body = new StackPanel();
            var heading = Label("今日用量", 15, Ink, true);
            body.Children.Add(heading);
            var metrics = TwoColumns(Metric("Token", tokens), Metric("API 等价金额（USD）", dollars));
            metrics.Margin = new Thickness(0, 11, 0, 5);
            body.Children.Add(metrics);
            body.Children.Add(note);
            body.Children.Add(new Border { Background = Rule, Height = 1, Margin = new Thickness(0, 12, 0, 10) });
            body.Children.Add(Label("剩余额度", 12, Ink, true));
            var rings = TwoColumns(codex.View, antigravity.View);
            rings.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(rings);
            Child = new Border {
                Child = body, Width = 304, Padding = new Thickness(16, 13, 16, 12),
                Background = Brush("#F8FBFD"), BorderBrush = Rule, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14)
            };
            Child.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { IsOpen = false; e.Handled = true; }
            };
            localTimer.Tick += RefreshLocal;
            geminiTimer.Tick += RefreshGemini;
            Opened += delegate
            {
                codex.RefreshClock();
                antigravity.RefreshClock();
            };
        }

        public void ShowBeside(Rect pet, Rect workArea)
        {
            var frame = (FrameworkElement)Child;
            frame.LayoutTransform = Transform.Identity;
            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double scale = GetPanelSlot(pet, workArea, frame.DesiredSize, out panelSide, out sideArea);
            if (scale <= 0) return;
            petBounds = pet;
            if (scale < 1) frame.LayoutTransform = new ScaleTransform(scale, scale);
            IsOpen = true;
        }

        private CustomPopupPlacement[] PlacePanel(Size popup, Size target, Point offset)
        {
            // WPF passes device pixels to a custom popup placement callback.
            var source = PresentationSource.FromVisual(PlacementTarget);
            Matrix dpi = source == null ? Matrix.Identity : source.CompositionTarget.TransformToDevice;
            var size = new Size(popup.Width / dpi.M11, popup.Height / dpi.M22);
            Point location = GetPanelOrigin(petBounds, sideArea, panelSide, size);
            Vector pixelOffset = dpi.Transform(location - petBounds.Location);
            return new[] { new CustomPopupPlacement(new Point(pixelOffset.X, pixelOffset.Y), PopupPrimaryAxis.None) };
        }

        internal static double GetPanelSlot(Rect pet, Rect area, Size panel, out Dock side, out Rect slot)
        {
            const double gap = 10;
            var left = LimitTo(pet.Left - gap, area.Left, area.Right);
            var right = LimitTo(pet.Right + gap, area.Left, area.Right);
            var top = LimitTo(pet.Top - gap, area.Top, area.Bottom);
            var bottom = LimitTo(pet.Bottom + gap, area.Top, area.Bottom);
            var candidates = new[] {
                new Rect(area.Left, area.Top, left - area.Left, area.Height),
                new Rect(right, area.Top, area.Right - right, area.Height),
                new Rect(area.Left, area.Top, area.Width, top - area.Top),
                new Rect(area.Left, bottom, area.Width, area.Bottom - bottom)
            };
            var sides = new[] { Dock.Left, Dock.Right, Dock.Top, Dock.Bottom };
            slot = Rect.Empty;
            side = Dock.Left;
            double scale = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                Rect candidate = candidates[i];
                double fit = Math.Min(1, Math.Min(candidate.Width / panel.Width, candidate.Height / panel.Height));
                if (fit <= scale) continue;
                slot = candidate;
                side = sides[i];
                scale = fit;
                if (scale == 1) break;
            }
            return scale;
        }

        internal static Point GetPanelOrigin(Rect pet, Rect area, Dock side, Size panel)
        {
            double x = LimitTo(pet.Left + (pet.Width - panel.Width) / 2, area.Left, area.Right - panel.Width);
            double y = LimitTo(pet.Top, area.Top, area.Bottom - panel.Height);
            switch (side)
            {
                case Dock.Left: x = area.Right - panel.Width; break;
                case Dock.Right: x = area.Left; break;
                case Dock.Top: y = area.Bottom - panel.Height; break;
                case Dock.Bottom: y = area.Top; break;
            }
            return new Point(x, y);
        }

        private static double LimitTo(double value, double min, double max)
        { return Math.Max(min, Math.Min(max, value)); }

        public void Start()
        {
            if (running) return;
            running = true;
            localTimer.Start();
            geminiTimer.Start();
            RefreshLocal(this, EventArgs.Empty);
            RefreshGemini(this, EventArgs.Empty);
        }

        public void Stop()
        {
            running = false;
            localTimer.Stop();
            geminiTimer.Stop();
            IsOpen = false;
        }

        private async void RefreshLocal(object sender, EventArgs e)
        {
            if (readingLocal) return;
            readingLocal = true;
            try
            {
                var usage = Task.Run(() => ReadOrNull(ReadUsage));
                var snapshot = await Task.Run(() => ReadOrNull(ReadCodex));
                if (running)
                {
                    if (snapshot != null) codex.Show(snapshot);
                    else codex.RefreshClock();
                    antigravity.RefreshClock();
                }
                var daily = await usage;
                if (running) ShowUsage(daily);
            }
            finally { readingLocal = false; }
        }

        private async void RefreshGemini(object sender, EventArgs e)
        {
            if (readingGemini) return;
            readingGemini = true;
            try
            {
                var snapshot = await Task.Run(() => ReadOrNull(ReadGemini));
                if (!running) return;
                if (snapshot != null) geminiFetched = DateTimeOffset.UtcNow;
                if (snapshot != null || DateTimeOffset.UtcNow - geminiFetched > TimeSpan.FromMinutes(5))
                    antigravity.Show(snapshot);
                else antigravity.RefreshClock();
            }
            finally { readingGemini = false; }
        }

        private void ShowUsage(Usage usage)
        {
            if (usage == null)
            {
                tokens.Text = dollars.Text = "—";
                note.Text = "本机账本暂不可用";
                return;
            }
            tokens.Text = FormatTokens(usage.Tokens);
            dollars.Text = usage.Dollars.HasValue ? "$" + usage.Dollars.Value.ToString("#,0.00", Numbers) : "—";
            var details = new List<string> { "北京时间 04:00 起" };
            if (usage.Unpriced > 0) details.Add("含未计价 Token");
            if (usage.Updated.HasValue && DateTimeOffset.UtcNow - usage.Updated.Value > TimeSpan.FromMinutes(5))
                details.Add("采集于 " + usage.Updated.Value.ToOffset(TimeSpan.FromHours(8)).ToString("HH:mm", Numbers));
            note.Text = string.Join(" · ", details);
        }

        private static string FormatTokens(long total)
        {
            if (total >= 100000000) return (total / 100000000m).ToString("0.00", Numbers) + "亿";
            var tenThousands = Math.Min(total / 10000m, 9999.99m);
            return tenThousands.ToString("0.00", Numbers) + "万";
        }

        private static Usage ReadUsage()
        {
            var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
            string day = now.AddHours(-4).ToString("yyyy-MM-dd", Numbers);
            // The collector keeps these totals current even while the dashboard is closed.
            var cached = ReadOrNull(() => ReadUsageCache(now));
            if (cached != null && now - cached.Updated <= TimeSpan.FromMinutes(2)) return cached;
            Usage live = ReadOrNull(() =>
            {
                var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8765/api/usage?period=today&source=all");
                request.Proxy = null;
                request.AllowAutoRedirect = false;
                request.Timeout = 2000;
                request.ReadWriteTimeout = 2000;
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var result = Json(reader.ReadToEnd());
                    var summary = Object(result, "summary");
                    if (String(result, "calendarEnd") != day || !Number(summary, "requests").HasValue) return null;
                    long total = (long)(Number(summary, "tokens") ?? 0);
                    long unpriced = (long)(Number(summary, "unpriced") ?? 0);
                    decimal? nanos = Number(summary, "usdNanos");
                    return new Usage(total, unpriced, total == 0 ? 0m : nanos / 1000000000m, Date(result, "collectorAt"));
                }
            });
            return live ?? cached;
        }

        private static Usage ReadUsageCache(DateTimeOffset now)
        {
            var cache = ReadCache("usage-summary.json");
            var start = Date(cache, "daily_start");
            var end = Date(cache, "daily_end");
            var count = Number(cache, "daily_tokens");
            if (Value(cache, "ready") as bool? != true || !count.HasValue ||
                !start.HasValue || !end.HasValue || now < start.Value || now >= end.Value) return null;
            long unknown = (long)(Number(cache, "daily_unpriced_tokens") ?? 0);
            decimal? usd = count > 0 && count == unknown ? null : Number(cache, "daily_usd_estimate");
            return new Usage((long)count.Value, unknown, usd, Date(cache, "updated"));
        }

        private static Quotas ReadCodex()
        {
            return ParseCodex(ReadCache("quota.json"));
        }

        private static Quotas ParseCodex(Dictionary<string, object> result)
        {
            var fetched = Date(result, "fetchedUtc");
            if (String(result, "status") != "ok" || !fetched.HasValue) return null;
            return Quotas.From(
                ReadCodexWindow(Object(result, "fiveHour"), 300),
                ReadCodexWindow(Object(result, "week"), 10080), fetched);
        }

        private static Quota ReadCodexWindow(Dictionary<string, object> window, int duration)
        {
            var used = Number(window, "usedPercent");
            var seconds = Number(window, "resetsAt");
            if (Number(window, "windowDurationMins") != duration || !used.HasValue || used < 0 || used > 100) return null;
            return new Quota(100m - used.Value, seconds > 0 ? Epoch.AddSeconds((double)seconds.Value) : (DateTimeOffset?)null);
        }

        private static Quotas ReadGemini()
        {
            string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
            using (var process = Process.Start(new ProcessStartInfo {
                FileName = File.Exists(installed) ? installed : "agy.exe", Arguments = "usage --json",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            }))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    return null;
                }
                if (process.ExitCode != 0 || !Task.WaitAll(new Task[] { stdout, stderr }, 1000)) return null;
                return ParseGemini(Json(stdout.Result));
            }
        }

        private static Quotas ParseGemini(Dictionary<string, object> result)
        {
            Quota session = null, week = null;
            var command = Object(result, "command");
            foreach (var group in Objects(Object(command, "data"), "groups"))
            {
                foreach (var bucket in Objects(group, "buckets"))
                {
                    var fraction = Number(bucket, "remaining_fraction");
                    if (!fraction.HasValue || fraction < 0 || fraction > 1) continue;
                    var reset = Date(bucket, "reset_time");
                    var quota = new Quota(fraction.Value * 100m, reset > Epoch ? reset : null);
                    if (String(bucket, "id") == "gemini-5h" && String(bucket, "window") == "5h") session = quota;
                    if (String(bucket, "id") == "gemini-weekly" && String(bucket, "window") == "weekly") week = quota;
                }
            }
            return Quotas.From(session, week);
        }

        private static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private static T ReadOrNull<T>(Func<T> read) where T : class
        {
            try { return read(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (WebException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (ArgumentException) { return null; }
            catch (OverflowException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (AggregateException) { return null; }
        }

        private static Dictionary<string, object> ReadCache(string name)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wisadel-companion", name);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file)) return Json(reader.ReadToEnd());
        }

        private static Dictionary<string, object> Json(string raw)
        {
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
        }

        private static object Value(Dictionary<string, object> fields, string name)
        {
            object value;
            return fields != null && fields.TryGetValue(name, out value) ? value : null;
        }

        private static Dictionary<string, object> Object(Dictionary<string, object> fields, string name)
        {
            return Value(fields, name) as Dictionary<string, object>;
        }

        private static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> fields, string name)
        {
            var list = Value(fields, name) as System.Collections.IList;
            if (list == null) yield break;
            foreach (var entry in list)
            {
                var item = entry as Dictionary<string, object>;
                if (item != null) yield return item;
            }
        }

        private static string String(Dictionary<string, object> fields, string name) { return Value(fields, name) as string; }

        private static decimal? Number(Dictionary<string, object> fields, string name)
        {
            decimal result;
            return decimal.TryParse(Convert.ToString(Value(fields, name), Numbers), NumberStyles.Float, Numbers, out result)
                ? (decimal?)result : null;
        }

        private static DateTimeOffset? Date(Dictionary<string, object> fields, string name)
        {
            object raw = Value(fields, name);
            if (raw is DateTime) return new DateTimeOffset((DateTime)raw);
            var text = raw as string;
            long millis;
            if (text != null && text.StartsWith("/Date(", StringComparison.Ordinal) &&
                text.EndsWith(")/", StringComparison.Ordinal) &&
                long.TryParse(text.Substring(6, text.Length - 8), NumberStyles.Integer, Numbers, out millis))
                return Epoch.AddMilliseconds(millis);
            DateTimeOffset result;
            return DateTimeOffset.TryParse(text, Numbers, DateTimeStyles.None, out result)
                ? (DateTimeOffset?)result : null;
        }

        private static Brush Brush(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }

        private static TextBlock Label(string text, double size, Brush color, bool strong = false)
        {
            return new TextBlock { Text = text, Foreground = color, FontSize = size,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };
        }

        private static FrameworkElement Metric(string title, TextBlock value)
        {
            var column = new StackPanel();
            column.Children.Add(Label(title, 11, Muted));
            column.Children.Add(value);
            return column;
        }

        private static Grid TwoColumns(UIElement left, UIElement right)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(left);
            grid.Children.Add(right);
            Grid.SetColumn(right, 1);
            return grid;
        }

        private sealed class Usage
        {
            public readonly long Tokens, Unpriced;
            public readonly decimal? Dollars;
            public readonly DateTimeOffset? Updated;
            public Usage(long tokens, long unpriced, decimal? dollars, DateTimeOffset? updated)
            { Tokens = tokens; Unpriced = unpriced; Dollars = dollars; Updated = updated; }
        }

        private sealed class Quota
        {
            public readonly decimal Remaining;
            public readonly DateTimeOffset? Reset;
            public Quota(decimal remaining, DateTimeOffset? reset) { Remaining = remaining; Reset = reset; }
        }

        private sealed class Quotas
        {
            public readonly Quota Session, Week;
            public readonly DateTimeOffset? Fetched;

            private Quotas(Quota session, Quota week, DateTimeOffset? fetched)
            { Session = session; Week = week; Fetched = fetched; }

            public static Quotas From(Quota session, Quota week, DateTimeOffset? fetched = null)
            { return session == null && week == null ? null : new Quotas(session, week, fetched); }
        }

        private static string WeekCountdown(DateTimeOffset reset, DateTimeOffset now)
        {
            if (reset <= now) return "等待刷新";
            int hours = Math.Max(1, (int)(reset - now).TotalHours);
            return (hours / 24).ToString(Numbers) + "d" + (hours % 24).ToString(Numbers) + "h后重置";
        }

        private sealed class QuotaDisplay : FrameworkElement
        {
            public readonly StackPanel View = new StackPanel();
            private readonly TextBlock sessionValue = Label("—", 12, Ink, true);
            private readonly TextBlock weekValue = Label("—", 12, Ink, true);
            private readonly TextBlock sessionReset = Label(" ", 10, Muted);
            private readonly TextBlock weekReset = Label(" ", 10, Muted);
            private readonly TextBlock freshness = Label("", 10, Muted);
            private Quotas snapshot;
            private Quota session, week;

            public QuotaDisplay(string name)
            {
                Width = Height = 66;
                HorizontalAlignment = HorizontalAlignment.Center;
                View.Children.Add(this);
                var title = Label(name, 12, Ink, true);
                title.Margin = new Thickness(0, 4, 0, 7);
                title.TextAlignment = TextAlignment.Center;
                View.Children.Add(title);
                View.Children.Add(WindowRow("5 小时", SessionColor, sessionValue, sessionReset));
                View.Children.Add(WindowRow("周额度", WeekColor, weekValue, weekReset));
                freshness.TextAlignment = TextAlignment.Center;
                freshness.MinHeight = 14;
                freshness.Visibility = Visibility.Hidden;
                View.Children.Add(freshness);
            }

            private static FrameworkElement WindowRow(string label, Brush color, TextBlock value, TextBlock reset)
            {
                var row = new StackPanel { Width = 106, Margin = new Thickness(0, 0, 0, 4) };
                var line = new DockPanel();
                var title = Label(label, 11, Muted);
                var swatch = new Border {
                    Background = color, Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
                };
                line.Children.Add(swatch);
                line.Children.Add(title);
                value.TextAlignment = TextAlignment.Right;
                line.Children.Add(value);
                row.Children.Add(line);
                reset.TextAlignment = TextAlignment.Right;
                row.Children.Add(reset);
                return row;
            }

            public void Show(Quotas quotas)
            {
                snapshot = quotas;
                RefreshClock();
            }

            public void RefreshClock()
            {
                var now = DateTimeOffset.UtcNow;
                session = Current(snapshot == null ? null : snapshot.Session, now);
                week = Current(snapshot == null ? null : snapshot.Week, now);
                ShowWindow(session, sessionValue, sessionReset, now, false, snapshot != null && snapshot.Session != null);
                ShowWindow(week, weekValue, weekReset, now, true, snapshot != null && snapshot.Week != null);
                var fetched = snapshot == null ? null : snapshot.Fetched;
                bool cached = fetched.HasValue && now - fetched.Value > TimeSpan.FromMinutes(5);
                freshness.Visibility = cached ? Visibility.Visible : Visibility.Hidden;
                freshness.Text = cached
                    ? "缓存 · " + fetched.Value.ToOffset(TimeSpan.FromHours(8)).ToString("MM-dd HH:mm", Numbers) : "";
                InvalidateVisual();
            }

            private static Quota Current(Quota quota, DateTimeOffset now)
            { return quota != null && quota.Reset <= now ? null : quota; }

            private static void ShowWindow(Quota quota, TextBlock value, TextBlock reset,
                DateTimeOffset now, bool weekly, bool wasReported)
            {
                value.Text = quota == null ? "—" : decimal.Round(quota.Remaining).ToString(Numbers) + "%";
                reset.ToolTip = null;
                if (quota == null) { reset.Text = wasReported ? "等待刷新" : "暂不可用"; return; }
                if (!quota.Reset.HasValue) { reset.Text = "未开始计时"; return; }
                var localReset = quota.Reset.Value.ToOffset(TimeSpan.FromHours(8));
                reset.Text = weekly ? WeekCountdown(quota.Reset.Value, now) : localReset.ToString("HH:mm", Numbers) + " 重置";
                if (weekly) reset.ToolTip = localReset.ToString("MM-dd HH:mm", Numbers) + " 重置";
            }

            protected override void OnRender(DrawingContext drawing)
            {
                var center = new Point(33, 33);
                DrawRing(drawing, center, 29, WeekColor, week);
                DrawRing(drawing, center, 20, SessionColor, session);
            }

            private static void DrawRing(DrawingContext drawing, Point center, double radius, Brush color, Quota quota)
            {
                const double stroke = 4;
                drawing.DrawEllipse(null, new Pen(Rule, stroke), center, radius, radius);
                decimal remaining = quota == null ? 0 : quota.Remaining;
                var pen = new Pen(color, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                if (remaining >= 100) drawing.DrawEllipse(null, pen, center, radius, radius);
                else if (remaining > 0)
                {
                    double angle = (double)remaining * 2 * Math.PI / 100;
                    var end = center + new Vector(radius * Math.Sin(angle), -radius * Math.Cos(angle));
                    var arc = new StreamGeometry();
                    using (var path = arc.Open())
                    {
                        path.BeginFigure(center - new Vector(0, radius), false, false);
                        path.ArcTo(end, new Size(radius, radius), 0, remaining > 50, SweepDirection.Clockwise, true, false);
                    }
                    drawing.DrawGeometry(null, pen, arc);
                }
            }
        }
    }
}
