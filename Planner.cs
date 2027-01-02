using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IslaDesktop
{
    public sealed class Todo
    {
        public string Text { get; set; }
        public bool Done { get; set; }
    }

    public sealed class Alarm
    {
        public string Text { get; set; }
        public DateTime EndsUtc { get; set; }
    }

    public sealed class Preferences
    {
        public List<Todo> Tasks { get; set; }
        public List<Alarm> Alarms { get; set; }
        public DateTime? FocusEndsUtc { get; set; }
        public bool Voice { get; set; }
        public bool AlwaysOnTop { get; set; }
        public int SizePercent { get; set; }
        public int SizeDefaultsVersion { get; set; }
        public double? X { get; set; }
        public double? Y { get; set; }

        public Preferences()
        {
            Tasks = new List<Todo>();
            Alarms = new List<Alarm>();
            Voice = true;
            AlwaysOnTop = true;
            SizePercent = Planner.DefaultSizePercent;
        }
    }

    internal sealed class Planner
    {
        public const int DefaultSizePercent = 130;
        public static readonly int[] SizePresets = { 100, 115, 130, 145, 160 };

        private readonly string settingsPath;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public readonly Preferences Data;
        public event Action Changed;
        public event Action<string> Alert;
        public bool SaveFailed { get; private set; }

        public Planner(string settingsPath)
        {
            this.settingsPath = settingsPath;
            Data = Read(settingsPath) ?? Read(settingsPath + ".bak") ?? new Preferences();
            if (Data.Tasks == null) Data.Tasks = new List<Todo>();
            if (Data.Alarms == null) Data.Alarms = new List<Alarm>();
            if (!SizePresets.Contains(Data.SizePercent) || (Data.SizeDefaultsVersion == 0 && Data.SizePercent == 115))
                Data.SizePercent = DefaultSizePercent;
            if (Data.SizeDefaultsVersion == 0) Data.SizeDefaultsVersion = 1;
        }

        private Preferences Read(string path)
        {
            try { return File.Exists(path) ? json.Deserialize<Preferences>(File.ReadAllText(path)) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                string pending = settingsPath + ".tmp";
                File.WriteAllText(pending, json.Serialize(Data));
                if (File.Exists(settingsPath)) File.Replace(pending, settingsPath, settingsPath + ".bak");
                else File.Move(pending, settingsPath);
                SaveFailed = false;
            }
            catch (IOException) { SaveFailed = true; }
            catch (UnauthorizedAccessException) { SaveFailed = true; }
            if (Changed != null) Changed();
        }

        public bool StartFocus(int minutes, DateTime now)
        {
            if (minutes < 1 || minutes > 180) return false;
            Data.FocusEndsUtc = now.AddMinutes(minutes);
            Save();
            return true;
        }

        public bool AddAlarm(string text, string time, DateTime localNow)
        {
            DateTime clock;
            if (!DateTime.TryParseExact(time.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out clock)) return false;
            DateTime local = localNow.Date.Add(clock.TimeOfDay);
            if (local <= localNow) local = local.AddDays(1);
            if (TimeZoneInfo.Local.IsInvalidTime(local)) return false;
            Data.Alarms.Add(new Alarm { EndsUtc = local.ToUniversalTime(), Text = String.IsNullOrWhiteSpace(text) ? "闹钟" : text.Trim() });
            Save();
            return true;
        }

        public void CancelFocus() { Data.FocusEndsUtc = null; Save(); }

        public string FocusText(DateTime now)
        {
            if (!Data.FocusEndsUtc.HasValue) return "当前没有专注计时";
            var left = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling((Data.FocusEndsUtc.Value - now).TotalSeconds)));
            return "专注剩余 " + ((int)left.TotalMinutes).ToString("00") + ":" + left.Seconds.ToString("00");
        }

        public void Tick(DateTime now)
        {
            if (Data.Alarms.Count == 0 && !Data.FocusEndsUtc.HasValue) return;
            var messages = Data.Alarms.Where(alarm => alarm.EndsUtc <= now).OrderBy(alarm => alarm.EndsUtc).Select(alarm => alarm.Text).ToList();
            if (Data.FocusEndsUtc.HasValue && Data.FocusEndsUtc.Value <= now)
            {
                Data.FocusEndsUtc = null;
                messages.Add("专注结束，休息一下吧。");
            }
            if (messages.Count == 0) return;
            Data.Alarms.RemoveAll(alarm => alarm.EndsUtc <= now);
            Save();
            if (Alert != null) Alert(String.Join("\n", messages));
        }
    }

    internal sealed class PlannerWindow : Window
    {
        private readonly Planner planner;
        private readonly StackPanel alarms = new StackPanel();
        private readonly StackPanel tasks = new StackPanel();
        private readonly TextBlock info = new TextBlock { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock focus = new TextBlock { FontSize = 16, Margin = new Thickness(0, 2, 0, 9) };
        private readonly Button cancel;

        public PlannerWindow(Planner planner)
        {
            this.planner = planner;
            Title = "艾拉 · 计划";
            Width = 440;
            Height = 560;
            MinWidth = 380;
            MinHeight = 390;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Background = new SolidColorBrush(Color.FromRgb(245, 247, 251));
            var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 24) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            panel.Children.Add(Heading("专注"));
            panel.Children.Add(focus);
            var duration = Input(55, "25", 3, "专注分钟数");
            var focusRow = Row(panel, duration, MakeButton("开始（分钟）", delegate
            {
                int minutes;
                if (!Int32.TryParse(duration.Text, out minutes) || !planner.StartFocus(minutes, DateTime.UtcNow))
                    info.Text = "请输入 1–180 分钟。";
                else ReportSave();
            }));
            cancel = MakeButton("取消", delegate { planner.CancelFocus(); ReportSave(); });
            focusRow.Children.Add(cancel);

            panel.Children.Add(Heading("闹钟"));
            var clock = Input(66, DateTime.Now.AddMinutes(5).ToString("HH:mm"), 5, "时间 HH:mm");
            var alarm = Input(156, "", 64, "闹钟标签");
            Row(panel, clock, alarm, MakeButton("添加闹钟", delegate
            {
                if (!planner.AddAlarm(alarm.Text, clock.Text, DateTime.Now)) info.Text = "请输入有效的本地时间，例如 08:30。";
                else { alarm.Clear(); ReportSave(); }
            }));
            panel.Children.Add(alarms);

            panel.Children.Add(Heading("待办"));
            var task = Input(222, "", 160, "待办内容");
            Action addTask = delegate
            {
                string title = task.Text.Trim();
                if (title.Length == 0) { info.Text = "请先输入待办内容。"; return; }
                planner.Data.Tasks.Add(new Todo { Text = title });
                planner.Save();
                task.Clear();
                ReportSave();
            };
            task.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { addTask(); e.Handled = true; } };
            Row(panel, task, MakeButton("添加待办", addTask));
            panel.Children.Add(tasks);
            info.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(info);
            planner.Changed += Render;
            Closed += delegate { planner.Changed -= Render; };
            Render();
        }

        private static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontSize = 19, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(37, 42, 57)), Margin = new Thickness(0, 12, 0, 7) };
        }

        private static TextBox Input(double width, string text, int maxLength, string label)
        {
            var field = new TextBox { Text = text, Width = width, MaxLength = maxLength, Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 0, 6, 0), ToolTip = label, VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            return field;
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 5, 0) };
            button.Click += delegate { action(); };
            return button;
        }

        private static WrapPanel Row(Panel parent, params UIElement[] items)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 5) };
            foreach (var item in items) row.Children.Add(item);
            parent.Children.Add(row);
            return row;
        }

        private void ReportSave() { info.Text = planner.SaveFailed ? "保存失败，当前改动仅在运行期间有效。" : ""; }

        public void UpdateClock()
        {
            focus.Text = planner.FocusText(DateTime.UtcNow);
            cancel.IsEnabled = planner.Data.FocusEndsUtc.HasValue;
        }

        private void Render()
        {
            UpdateClock();
            alarms.Children.Clear();
            foreach (var alarm in planner.Data.Alarms.OrderBy(entry => entry.EndsUtc))
            {
                var entry = alarm;
                var label = new TextBlock { Text = alarm.EndsUtc.ToLocalTime().ToString("MM-dd HH:mm") + "  " + alarm.Text,
                    Width = 255, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Row(alarms, label, MakeButton("移除", delegate { planner.Data.Alarms.Remove(entry); planner.Save(); ReportSave(); }));
            }

            tasks.Children.Clear();
            foreach (var task in planner.Data.Tasks)
            {
                var entry = task;
                var check = new CheckBox { Content = new TextBlock { Text = task.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 235 }, IsChecked = task.Done, Width = 255 };
                check.Click += delegate { entry.Done = check.IsChecked == true; planner.Save(); ReportSave(); };
                Row(tasks, check, MakeButton("移除", delegate { planner.Data.Tasks.Remove(entry); planner.Save(); ReportSave(); }));
            }
        }
    }
}
