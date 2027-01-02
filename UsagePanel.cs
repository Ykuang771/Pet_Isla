using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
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
        private static readonly Brush WarningColor = Brush("#F2C200");
        private readonly QuotaDisplay codex = new QuotaDisplay("Codex");
        private readonly QuotaDisplay antigravity = new QuotaDisplay("Antigravity");
        private readonly DispatcherTimer localTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer codexTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        private readonly DispatcherTimer geminiTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        private bool readingLocal, readingCodex, readingGemini, running, disposed;
        private static readonly object WarmGate = new object();
        private static volatile Quotas warmCodex, warmGemini;
        private static Task<Quotas> pendingCodex, pendingGemini;
        private static int warmStarted;
        private FileSystemWatcher watcher;
        private readonly DispatcherTimer writeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private static readonly string DbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cc-switch", "cc-switch.db");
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
            writeTimer.Tick += delegate { writeTimer.Stop(); RefreshLocal(this, EventArgs.Empty); };
            localTimer.Tick += RefreshLocal;
            Closed += delegate {
                StopPolling();
            };
            codexTimer.Tick += RefreshCodex;
            geminiTimer.Tick += RefreshGemini;
            if (warmCodex != null) codex.Show(warmCodex);
            if (warmGemini != null) antigravity.Show(warmGemini);
            Opened += delegate
            {
                codexTimer.Interval = TimeSpan.FromSeconds(15);
                geminiTimer.Interval = TimeSpan.FromSeconds(30);
                if (warmCodex != null && !codex.HasSnapshot) codex.Show(warmCodex);
                if (warmGemini != null && !antigravity.HasSnapshot) antigravity.Show(warmGemini);
                StartPolling();
                RefreshLocal(this, EventArgs.Empty);
                RefreshCodex(this, EventArgs.Empty);
                RefreshGemini(this, EventArgs.Empty);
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

        private FileSystemWatcher WatchUsage()
        {
            string folder = Path.GetDirectoryName(DbPath);
            if (!Directory.Exists(folder)) return null;
            var files = new FileSystemWatcher(folder, "cc-switch.db*");
            try
            {
                files.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                files.Changed += UsageChanged;
                files.Created += UsageChanged;
                files.Renamed += UsageChanged;
                files.EnableRaisingEvents = true;
                return files;
            }
            catch { files.Dispose(); throw; }
        }

        private void UsageChanged(object sender, FileSystemEventArgs e)
        {
            // Ignore shared-memory activity caused by our own SQLite reads.
            if (e.Name != "cc-switch.db" && e.Name != "cc-switch.db-wal") return;
            Dispatcher.BeginInvoke(new Action(delegate {
                if (running && !writeTimer.IsEnabled) writeTimer.Start();
            }));
        }

        private void StartPolling()
        {
            if (running) return;
            running = true;
            watcher = ReadOrNull(WatchUsage);
            localTimer.Start();
            codexTimer.Start();
            geminiTimer.Start();
        }

        private void StopPolling()
        {
            running = false;
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            writeTimer.Stop();
            localTimer.Stop();
            codexTimer.Stop();
            geminiTimer.Stop();
        }

        internal static string EmptyWorkDir()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslaDesktop", "cli-wd");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch { return Path.GetTempPath(); }
        }

        private static Task<Quotas> FetchCodexShared()
        {
            lock (WarmGate)
            {
                if (pendingCodex == null || pendingCodex.IsCompleted)
                    pendingCodex = Task.Run(() => {
                        var c = ReadOrNull(ReadCodex);
                        if (c != null) warmCodex = c;
                        return c;
                    });
                return pendingCodex;
            }
        }

        private static Task<Quotas> FetchGeminiShared()
        {
            lock (WarmGate)
            {
                if (pendingGemini == null || pendingGemini.IsCompleted)
                    pendingGemini = Task.Run(() => {
                        var g = ReadOrNull(ReadGemini);
                        if (g != null) warmGemini = g;
                        return g;
                    });
                return pendingGemini;
            }
        }

        // Single one-shot background pre-warm at startup so first double-click shows both rings immediately
        // without continuous background polling or loading winsqlite3/FileSystemWatcher.
        internal static void WarmUpQuotasAsync()
        {
            if (System.Threading.Interlocked.Exchange(ref warmStarted, 1) != 0) return;
            FetchCodexShared();
            FetchGeminiShared();
        }

        public void Start()
        {
            if (IsOpen) StartPolling();
        }

        public void Stop()
        {
            disposed = true;
            StopPolling();
            IsOpen = false;
        }

        private async void RefreshLocal(object sender, EventArgs e)
        {
            if (!running || disposed) return;
            if (readingLocal) { writeTimer.Start(); return; }
            readingLocal = true;
            try
            {
                var daily = await Task.Run(() => ReadOrNull(() => ReadCcUsage(DateTimeOffset.UtcNow)));
                if (!disposed)
                {
                    ShowUsage(daily);
                    codex.RefreshClock();
                    antigravity.RefreshClock();
                }
            }
            finally { readingLocal = false; }
        }

        private async void RefreshCodex(object sender, EventArgs e)
        {
            if (readingCodex || disposed) return;
            readingCodex = true;
            codex.SetLoading(true);
            try
            {
                var snapshot = await FetchCodexShared();
                if (!disposed)
                {
                    codex.SetLoading(false);
                    if (snapshot != null) codex.Show(snapshot);
                    else codex.RefreshClock();
                }
            }
            finally { readingCodex = false; }
        }

        private async void RefreshGemini(object sender, EventArgs e)
        {
            if (readingGemini || disposed) return;
            readingGemini = true;
            antigravity.SetLoading(true);
            try
            {
                var snapshot = await FetchGeminiShared();
                if (!disposed)
                {
                    antigravity.SetLoading(false);
                    if (snapshot != null) antigravity.Show(snapshot);
                    else antigravity.RefreshClock();
                }
            }
            finally { readingGemini = false; }
        }

        private void ShowUsage(Usage usage)
        {
            if (usage == null)
            {
                tokens.Text = dollars.Text = "—";
                note.Text = "暂时无法读取 CC Switch";
                return;
            }
            tokens.Text = FormatTokens(usage.Tokens);
            dollars.Text = usage.Dollars.HasValue ? "$" + usage.Dollars.Value.ToString("#,0.00", Numbers) : "—";
            var details = new List<string> { "CC Switch · 00:00 起" };
            if (usage.Unpriced > 0) details.Add("含零金额记录");
            if (usage.Updated.HasValue && DateTimeOffset.UtcNow - usage.Updated.Value > TimeSpan.FromMinutes(5))
                details.Add("末条 " + usage.Updated.Value.ToOffset(TimeSpan.FromHours(8)).ToString("HH:mm", Numbers));
            note.Text = string.Join(" · ", details);
        }

        private static string FormatTokens(long total)
        {
            if (total >= 100000000) return (total / 100000000m).ToString("0.00", Numbers) + "亿";
            var tenThousands = Math.Min(total / 10000m, 9999.99m);
            return tenThousands.ToString("0.00", Numbers) + "万";
        }

        private static Usage ReadCcUsage(DateTimeOffset now)
        {
            long seconds = (long)(now - Epoch).TotalSeconds;
            // Beijing 00:00 is 16:00 UTC on the preceding date.
            long start = seconds - (seconds + 28800) % 86400;
            var row = CcUsage.Read(DbPath, start, seconds + 1);
            if (row == null) return null;
            return new Usage(row.Tokens, row.ZeroCostTokens, row.Dollars,
                row.Latest > 0 ? Epoch.AddSeconds(row.Latest) : (DateTimeOffset?)null);
        }

        private static Quotas ReadCodex()
        {
            return ParseCodex(CodexAppServer.ReadRateLimits());
        }

        private static Quotas ParseCodex(Dictionary<string, object> result)
        {
            var limits = Object(Object(result, "rateLimitsByLimitId"), "codex") ?? Object(result, "rateLimits");
            string id = String(limits, "limitId");
            if (limits == null || (id != null && id != "codex")) return null;
            var primary = Object(limits, "primary");
            var secondary = Object(limits, "secondary");
            return Quotas.From(
                ReadCodexWindow(primary, 300) ?? ReadCodexWindow(secondary, 300),
                ReadCodexWindow(secondary, 10080) ?? ReadCodexWindow(primary, 10080), DateTimeOffset.UtcNow);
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
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = EmptyWorkDir()
            }))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    return null;
                }
                if (process.ExitCode != 0 || !Task.WaitAll(new Task[] { stdout, stderr }, 2000)) return null;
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
            return Quotas.From(session, week, DateTimeOffset.UtcNow);
        }

        private static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private static T ReadOrNull<T>(Func<T> read) where T : class
        {
            try { return read(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (ArgumentException) { return null; }
            catch (OverflowException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (AggregateException) { return null; }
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

        private static Brush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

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
            private bool loading;
            public bool HasSnapshot { get { return snapshot != null; } }

            public void SetLoading(bool value)
            {
                if (loading == value) return;
                loading = value;
                if (snapshot == null) RefreshClock();
            }

            private readonly TextBlock sessionPace = Label("", 10, Ink, true);
            private readonly TextBlock weekPace = Label("", 10, Ink, true);
            private static readonly Brush Fast = Brush("#996000");
            private static readonly Brush VeryFast = Brush("#C13628");

            private readonly TextBlock sessionGap = Label("", 10, Muted);
            private readonly TextBlock weekGap = Label("", 10, Muted);

            // Project the average consumption since the start of this quota window.
            private static string Forecast(decimal remaining, TimeSpan left, bool weekly)
            {
                decimal minutes = weekly ? 7 * 24 * 60 : 300;
                decimal elapsed = minutes - (decimal)left.Ticks / TimeSpan.TicksPerMinute;
                if (remaining <= 0) return "额度已用完";
                if (elapsed <= 0) return "等待计时";
                decimal used = 100m - remaining;
                if (used <= 0) return "尚未使用";
                if (elapsed < 1) return "等待更多数据";
                decimal early = minutes - elapsed * 100m / used;
                if (early < 0)
                {
                    decimal balance = 100m - used * minutes / elapsed;
                    if (balance < 0.5m) return "预计重置时剩不到1%";
                    if (balance >= 99.5m) return "预计重置时剩超99%";
                    return "预计重置时剩 " + decimal.Round(balance).ToString(Numbers) + "%";
                }
                if (early < 1) return "预计重置时用完";
                int total = (int)decimal.Round(early);
                int hours = total / 60;
                string duration;
                if (hours >= 24)
                    duration = (hours / 24) + "天" + (hours % 24 == 0 ? "" : hours % 24 + "小时");
                else
                    duration = (hours == 0 ? "" : hours + "小时") + (total % 60 == 0 ? "" : total % 60 + "分");
                return "预计提前" + duration + "用完";
            }

            private static string Pace(decimal remaining, TimeSpan left, bool weekly)
            {
                long duration = weekly ? TimeSpan.TicksPerDay * 7 : TimeSpan.TicksPerHour * 5;
                decimal deficit = Math.Min(100m, left.Ticks * 100m / duration) - remaining;
                return deficit >= 10m ? "极快" : deficit > 5m ? "偏快" :
                    deficit < -5m ? "宽裕" : "平稳";
            }

            public QuotaDisplay(string name)
            {
                Width = Height = 66;

                HorizontalAlignment = HorizontalAlignment.Center;
                View.Children.Add(this);
                var title = Label(name, 12, Ink, true);
                title.Margin = new Thickness(0, 4, 0, 7);
                title.TextAlignment = TextAlignment.Center;
                View.Children.Add(title);
                View.Children.Add(WindowRow("5 小时", SessionColor, sessionValue, sessionReset, sessionPace, sessionGap));
                View.Children.Add(WindowRow("周额度", WeekColor, weekValue, weekReset, weekPace, weekGap));
                freshness.TextAlignment = TextAlignment.Center;
                freshness.MinHeight = 14;
                freshness.Visibility = Visibility.Hidden;
                View.Children.Add(freshness);
            }

            private static FrameworkElement WindowRow(string label, Brush color, TextBlock value, TextBlock reset, TextBlock pace, TextBlock gap)
            {
                var row = new StackPanel { Width = 120, Margin = new Thickness(0, 0, 0, 4) };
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
                var details = new DockPanel();
                details.Children.Add(pace);
                details.Children.Add(reset);
                row.Children.Add(details);
                gap.MinHeight = 14;
                row.Children.Add(gap);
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
                ShowWindow(session, sessionValue, sessionReset, sessionPace, sessionGap, now, false, snapshot != null && snapshot.Session != null, loading);
                ShowWindow(week, weekValue, weekReset, weekPace, weekGap, now, true, snapshot != null && snapshot.Week != null, loading);
                var fetched = snapshot == null ? null : snapshot.Fetched;
                bool cached = fetched.HasValue && now - fetched.Value > TimeSpan.FromMinutes(5);
                freshness.Visibility = cached ? Visibility.Visible : Visibility.Hidden;
                freshness.Text = cached
                    ? "缓存 · " + fetched.Value.ToOffset(TimeSpan.FromHours(8)).ToString("MM-dd HH:mm", Numbers) : "";
                InvalidateVisual();
            }

            private static Quota Current(Quota quota, DateTimeOffset now)
            { return quota != null && quota.Reset <= now ? null : quota; }

            private static void ShowWindow(Quota quota, TextBlock value, TextBlock reset, TextBlock pace, TextBlock gap,
                DateTimeOffset now, bool weekly, bool wasReported, bool isLoading)
            {
                value.Text = quota == null ? "—" : decimal.Round(quota.Remaining).ToString(Numbers) + "%";
                gap.Text = pace.Text = "";
                if (quota == null) { reset.Text = isLoading ? "读取中…" : (wasReported ? "等待刷新" : "暂不可用"); return; }
                if (!quota.Reset.HasValue) { reset.Text = "未开始计时"; return; }
                var left = quota.Reset.Value - now;
                pace.Text = Pace(quota.Remaining, left, weekly);
                gap.Text = Forecast(quota.Remaining, left, weekly);
                pace.Foreground = pace.Text == "极快" ? VeryFast : pace.Text == "偏快" ? Fast :
                    pace.Text == "宽裕" ? SessionColor : WeekColor;
                var localReset = quota.Reset.Value.ToOffset(TimeSpan.FromHours(8));
                reset.Text = weekly ? WeekCountdown(quota.Reset.Value, now) : localReset.ToString("HH:mm", Numbers) + " 重置";
            }

            protected override void OnRender(DrawingContext drawing)
            {
                var center = new Point(33, 33);
                DrawRing(drawing, center, 29, WeekColor, week);
                DrawRing(drawing, center, 20, SessionColor, session);
            }

            private static void DrawRing(DrawingContext drawing, Point center, double radius, Brush color, Quota quota)
            {
                decimal remaining = quota == null ? 0 : quota.Remaining;
                bool warning = quota != null && remaining <= 20m;
                const double stroke = 4;
                drawing.DrawEllipse(null, new Pen(Rule, stroke), center, radius, radius);
                var pen = new Pen(warning ? WarningColor : color, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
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
