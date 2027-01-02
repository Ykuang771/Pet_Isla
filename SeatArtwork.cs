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
            "entry-Sit", "entry-SitFront", "entry-SitSide", "upright-turn",
            "Blink-Sit", "Kick-SitSide", "Blink-SitSide", "idle-SitFront"
        };

        private static readonly string[] BakeOnlyClips =
        {
            "idle-Sit", "idle-SitSide"
        };

        public static int FrameCount(string name)
        {
            switch (name)
            {
                case "idle-Sit": case "idle-SitSide": return 1;
                case "idle-SitFront": return 1; // only blink donor [2] is needed at runtime
                case "entry-Sit": case "entry-SitFront": case "entry-SitSide": return 9;
                case "upright-turn": return 4;
                case "Kick-SitSide": return 14;
                case "Blink-Sit": return 1; // only blink donor [2] is needed at runtime
                case "Blink-SitSide": return 3;
                default: throw new InvalidDataException("Unknown seated clip: " + name);
            }
        }

        private static int AtlasFrameCount(string name)
        {
            switch (name)
            {
                case "idle-Sit": case "idle-SitSide": return 1;
                case "idle-SitFront": return 6;
                case "entry-Sit": case "entry-SitFront": case "entry-SitSide": return 9;
                case "upright-turn": return 4;
                case "Kick-SitSide": return 14;
                case "Blink-Sit": case "Blink-SitSide": return 3;
                default: return 0;
            }
        }

        public static Dictionary<string, Sprite[]> Load()
        {
            var result = new Dictionary<string, Sprite[]>();
            foreach (string name in ClipNames) result.Add(name, new Sprite[AtlasFrameCount(name)]);
            foreach (string name in BakeOnlyClips) result.Add(name, new Sprite[AtlasFrameCount(name)]);
            LoadAtlas(result, "SeatCels.png", "SeatCels.csv");
            LoadAtlas(result, "SeatEntry.png", "SeatEntry.csv");
            LoadTurnSheet(result["upright-turn"]);
            foreach (var clip in result)
                if (Array.IndexOf(clip.Value, null) >= 0) throw new InvalidDataException("Missing seated cel: " + clip.Key);
            return result;
        }

        private static void LoadTurnSheet(Sprite[] target)
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TurnToWalk.png"))
                sheet = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            const int cw = 400, ch = 600;
            const double anchorX = 200.0 / cw, anchorY = 560.0 / ch, logicalHeight = ch / 3.0;
            // TurnToWalk.png columns 0..3 go from 3/4 standing -> 90deg side profile;
            // UprightTurn plays 0 (90deg side) -> 3 (3/4 standing).
            for (int i = 0; i < target.Length; i++)
            {
                int col = target.Length - 1 - i;
                var crop = new CroppedBitmap(sheet, new Int32Rect(col * cw, 0, cw, ch));
                crop.Freeze();
                target[i] = new Sprite(crop, logicalHeight, anchorX, anchorY);
            }
        }

        private static void LoadAtlas(Dictionary<string, Sprite[]> result, string imageResource, string manifestResource)
        {
            var assembly = Assembly.GetExecutingAssembly();
            BitmapSource atlas;
            using (var stream = assembly.GetManifestResourceStream(imageResource))
                atlas = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            using (var reader = new StreamReader(assembly.GetManifestResourceStream(manifestResource)))
            {
                if (reader.ReadLine() != "clip,index,left,top,width,height,pivotX,pivotY,scale")
                    throw new InvalidDataException("Invalid seated cel manifest");
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] fields = line.Split(',');
                    if (fields.Length != 9) throw new InvalidDataException("Invalid seated cel: " + line);
                    Sprite[] frames;
                    if (!result.TryGetValue(fields[0], out frames)) continue;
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
        }

        internal static Sprite MatchFloorPalette(Sprite cel, int index)
        {
            // The palm-to-elbow cels were painted in two darker batches.
            // Match their fabric and hair to the same standing reference.
            switch (index)
            {
                case 0: return Art.MatchRestPalette(cel, 1, -3, 11);
                case 9: case 10: case 11: case 13:
                    return Art.MatchRestPalette(cel, 18, 24, 17);
                case 12: case 14:
                    return Art.MatchRestPalette(cel, 27, 30, 19);
                case 17: case 18:
                    return Art.MatchRestPalette(cel, 13, 7, 13);
                default: return Art.MatchRestPalette(cel, 7, 7, 13);
            }
        }

        private static int Number(string[] fields, int index)
        {
            return int.Parse(fields[index], CultureInfo.InvariantCulture);
        }
    }
}
