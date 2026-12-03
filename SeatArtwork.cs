using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal static class SeatArtwork
    {
        public static readonly string[] ClipNames =
        {
            "idle-Sit", "idle-SitFront", "idle-SitSide", "hair-Sit", "hair-SitFront", "hair-SitSide",
            "turn-SitFront", "turn-SitSide", "recline", "floor"
        };

        public static int FrameCount(string name)
        {
            switch (name)
            {
                case "idle-Sit": case "idle-SitFront": case "idle-SitSide": return 6;
                case "turn-SitFront": case "turn-SitSide": return 3;
                case "hair-Sit": case "hair-SitFront": case "hair-SitSide": return 32;
                case "recline": return 17;
                case "floor": return 22;
                default: throw new InvalidDataException("Unknown seated clip: " + name);
            }
        }

        public static Dictionary<string, Sprite[]> Load()
        {
            var result = new Dictionary<string, Sprite[]>();
            foreach (string name in ClipNames) result.Add(name, new Sprite[FrameCount(name)]);
            var assembly = Assembly.GetExecutingAssembly();
            BitmapSource atlas;
            using (var stream = assembly.GetManifestResourceStream("SeatCels.png"))
                atlas = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("SeatCels.csv")))
            {
                if (reader.ReadLine() != "clip,index,left,top,width,height,pivotX,pivotY,scale")
                    throw new InvalidDataException("Invalid seated cel manifest");
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] fields = line.Split(',');
                    if (fields.Length != 9) throw new InvalidDataException("Invalid seated cel: " + line);
                    var frames = result[fields[0]];
                    int index = Number(fields, 1);
                    var crop = new Int32Rect(Number(fields, 2), Number(fields, 3), Number(fields, 4), Number(fields, 5));
                    int pivotX = Number(fields, 6), pivotY = Number(fields, 7);
                    double scale = double.Parse(fields[8], CultureInfo.InvariantCulture);
                    if (index < 0 || index >= frames.Length || frames[index] != null || crop.Width <= 0 || crop.Height <= 0 ||
                        crop.X < 0 || crop.Y < 0 || crop.X + crop.Width > atlas.PixelWidth || crop.Y + crop.Height > atlas.PixelHeight ||
                        pivotX < 0 || pivotX > crop.Width || pivotY < 0 || pivotY > crop.Height || !(scale > 0 && scale <= 1))
                        throw new InvalidDataException("Invalid seated cel placement: " + line);
                    var image = new CroppedBitmap(atlas, crop);
                    image.Freeze();
                    // Cels use one uniform scale and an authored point on the supporting plane.
                    frames[index] = new Sprite(image, crop.Height * scale, (double)pivotX / crop.Width, (double)pivotY / crop.Height);
                }
            }
            foreach (var clip in result)
                if (Array.IndexOf(clip.Value, null) >= 0) throw new InvalidDataException("Missing seated cel: " + clip.Key);
            return result;
        }

        private static int Number(string[] fields, int index)
        {
            return int.Parse(fields[index], CultureInfo.InvariantCulture);
        }
    }
}
