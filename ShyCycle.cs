using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal static class ShyCycle
    {
        public const int FrameCount = 104;
        public const double Fps = 28.0;
        public const double Duration = FrameCount / Fps;
#if BAKE
        private const int Columns = 13, CellWidth = 240, CellHeight = 468;
        // standing-idle-v9.png (204x462, AnchorX=0.60809, AnchorY=1.0) sits at pixel (12, 6) inside each 240x468 cell.
        private const double CellAnchorX = 12.0 + 204.0 * 0.60809;
        private const double CellAnchorY = 468.0;

        public static Sprite[] LoadFrames()
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShyCycle.png"))
                sheet = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);

            var frames = new Sprite[FrameCount];
            double logicalHeight = CellHeight / (double)MotionFrames.IdleDensity;
            double anchorX = CellAnchorX / CellWidth;
            double anchorY = CellAnchorY / CellHeight;

            for (int i = 0; i < FrameCount; i++)
            {
                var crop = new CroppedBitmap(sheet, new Int32Rect((i % Columns) * CellWidth, (i / Columns) * CellHeight, CellWidth, CellHeight));
                crop.Freeze();
                frames[i] = new Sprite(crop, logicalHeight, anchorX, anchorY);
            }
            return frames;
        }
#endif

        public static void Validate(DrawingImage[] frames)
        {
            if (frames == null || frames.Length != FrameCount)
                throw new InvalidDataException("Invalid shy cycle frame count");
            for (int i = 0; i < FrameCount; i++)
            {
                if (frames[i] == null)
                    throw new InvalidDataException("Missing shy frame " + i);
                var bounds = MotionFrames.VisibleBounds(frames[i]);
                if (bounds.IsEmpty || bounds.Width < 50 || bounds.Height < 140)
                    throw new InvalidDataException("Invalid shy frame bounds " + i);
                if (Math.Abs(bounds.Bottom - MotionFrames.AnchorY) > 1.5)
                    throw new InvalidDataException("Shy frame lost ground contact " + i + ": bottom=" + bounds.Bottom);
            }
        }
    }
}
