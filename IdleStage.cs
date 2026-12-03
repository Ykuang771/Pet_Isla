using System;
using System.Windows;
using System.Windows.Media;

namespace IslaDesktop
{
    internal enum IdlePerformance { Tea, Letter }

    internal sealed class IdleStage : FrameworkElement
    {
        private static readonly Brush Blue = Brush("#B5EAF3");
        private static readonly Brush Amber = Brush("#FAD9A3");
        private static readonly Brush Dark = Brush("#273044");
        private static readonly Brush Ivory = Brush("#FAEBCA");
        private static readonly Brush Aqua = Brush("#426676");
        private static readonly Brush Light = Brush("#FFF6DE");
        private static readonly Pen Rim = new Pen(Ivory, .8);
        private IdlePerformance scene;
        private double time;
        private double fade;
        private bool mirror;

        public IdleStage()
        {
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
        }

        public void Show(IdlePerformance next, double seconds, bool facingLeft)
        {
            scene = next;
            time = seconds;
            mirror = facingLeft;
            fade = Ease(seconds / .8) * Ease((Duration(next) - seconds) / 1.15);
            Visibility = Visibility.Visible;
            InvalidateVisual();
        }

        public void Clear()
        {
            if (Visibility != Visibility.Collapsed) Visibility = Visibility.Collapsed;
        }

        public static double Duration(IdlePerformance scene)
        {
            return scene == IdlePerformance.Tea ? 8.2 : 7.5;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (fade <= 0) return;
            dc.PushTransform(new ScaleTransform(ActualWidth / MotionFrames.Width, ActualHeight / MotionFrames.Height));
            dc.PushTransform(new ScaleTransform(mirror ? -1 : 1, 1, 91, 0));
            dc.PushOpacity(fade);
            var light = scene == IdlePerformance.Tea ? Amber : Blue;
            dc.PushOpacity(.22);
            dc.DrawEllipse(light, null, new Point(91, 178), 49, 10);
            dc.Pop();
            dc.DrawEllipse(null, new Pen(light, .55), new Point(91, 176), 52 + Math.Sin(time * 2) * 2, 11);
            DrawMotes(dc, light);
            if (scene == IdlePerformance.Tea) DrawTeaTable(dc);
            else DrawLetter(dc);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        private void DrawMotes(DrawingContext dc, Brush light)
        {
            for (int i = 0; i < 14; i++)
            {
                double travel = (time * .32 + i * .183) % 1;
                double x = 23 + (i * 53 % 132) + Math.Sin(time * 1.8 + i) * 5;
                double y = 177 - travel * (64 + i % 4 * 13);
                double radius = .55 + i % 3 * .23;
                dc.PushOpacity(Math.Sin(travel * Math.PI) * .75);
                dc.DrawEllipse(light, null, new Point(x, y), radius, radius);
                dc.Pop();
            }
        }

        private void DrawTeaTable(DrawingContext dc)
        {
            double lift = (1 - Ease((time - .35) / .95)) * 14;
            dc.PushTransform(new TranslateTransform(0, lift));
            dc.DrawRoundedRectangle(Dark, Rim, new Rect(138, 130, 4, 36), 1.5, 1.5);
            dc.DrawEllipse(Dark, Rim, new Point(140, 166), 12, 3.5);
            dc.DrawEllipse(Dark, Rim, new Point(140, 131), 23, 7.5);
            dc.DrawEllipse(Aqua, Rim, new Point(140, 128), 23, 6.5);
            dc.DrawEllipse(Dark, Rim, new Point(143, 124), 9, 3);
            double transfer = Ease((time - 1.9) / 1.10) * (1 - Ease((time - 5.65) / 1.55));
            // The character's tea pose supplies the close-up cup once it reaches her hands.
            dc.PushTransform(new TranslateTransform(-34 * transfer, -36 * transfer));
            dc.PushOpacity(1 - Ease((transfer - .32) / .53));
            dc.DrawRoundedRectangle(Ivory, Rim, new Rect(137, 114, 11, 9), 3, 3);
            dc.DrawEllipse(Ivory, Rim, new Point(142.5, 113), 6.5, 2.5);
            for (int i = 0; i < 3; i++)
            {
                double f = (time * .48 + i / 3.0) % 1;
                double y = 112 - 17 * f;
                double x = 143 + Math.Sin(time * 2.8 + i) * (2 + f * 4);
                dc.PushOpacity(Math.Sin(Math.PI * f) * .48);
                dc.DrawEllipse(Light, null, new Point(x, y), 1.6 + f * 1.3, 1 + f * 2.2);
                dc.Pop();
            }
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        private void DrawLetter(DrawingContext dc)
        {
            double approach = Ease((time - .5) / 1.7);
            double release = Ease((time - 4.45) / 1.95);
            double x = 155 - approach * 44 + release * 43;
            double y = 127 - approach * 48 - release * 36 + Math.Sin(time * 3.3) * 2;
            dc.DrawEllipse(null, new Pen(Blue, .7), new Point(x, y), 9 + release * 9, 6 + release * 8);
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new RotateTransform(-23 + Math.Sin(time * 3.2) * 15 + release * 28));
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(new Point(-10, 4), true, true);
                g.PolyLineTo(new[] { new Point(13, -2), new Point(-4, -6), new Point(-.5, -.5) }, true, false);
            }
            dc.DrawGeometry(Ivory, Rim, outline);
            dc.DrawLine(new Pen(Aqua, .6), new Point(-.5, -.5), new Point(13, -2));
            dc.Pop();
            dc.Pop();
        }

        private static SolidColorBrush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static double Ease(double value)
        {
            value = Math.Min(1, Math.Max(0, value));
            return value * value * (3 - 2 * value);
        }
    }
}
