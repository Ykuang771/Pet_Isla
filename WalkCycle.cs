using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal static class WalkCycle
    {
        public const double CycleDistance = 68;
        public const int FrameCount = 41;
#if BAKE
        private const int Columns = 7, CellWidth = 272, CellHeight = 464;
        private const double CellAnchorX = 152.0, CellAnchorY = 464.0;

        public static Sprite[] LoadFrames()
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WalkCycle.png"))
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
                throw new InvalidDataException("Invalid walk cycle frame count");
            for (int i = 0; i < FrameCount; i++)
            {
                if (frames[i] == null)
                    throw new InvalidDataException("Missing walk frame " + i);
                var bounds = MotionFrames.VisibleBounds(frames[i]);
                if (bounds.IsEmpty || bounds.Width < 25 || bounds.Height < 135)
                    throw new InvalidDataException("Invalid walk frame bounds " + i);
                if (Math.Abs(bounds.Bottom - MotionFrames.AnchorY) > 3.5)
                    throw new InvalidDataException("Walk frame lost ground contact " + i + ": bottom=" + bounds.Bottom);
            }
        }
    }
}
