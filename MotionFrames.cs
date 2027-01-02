using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class MotionFrames
    {
        public const int Width = 182, Height = 231, AnchorX = 91, AnchorY = 174;
        internal const int Density = 2, IdleDensity = 3;
        private const int PixelWidth = Width * Density, PixelHeight = Height * Density, Steps = 8;
        public static readonly Pose[] Walk = { Pose.Contact, Pose.Recoil, Pose.Passing, Pose.Reach,
            Pose.ContactFar, Pose.RecoilFar, Pose.PassingFar, Pose.ReachFar };
        public static readonly Pose[] SeatPoses = { Pose.Sit, Pose.SitFront, Pose.SitSide };
        private static readonly Pose[] IdleGestures = { Pose.IdleBlink, Pose.IdleLook };
        private const int WalkFrames = WalkCycle.FrameCount;
        private const int PatFrames = PatCycle.FrameCount;
        private const int ShyFrames = ShyCycle.FrameCount;
        private const int WalkIntroSteps = 2;
        private const int StandingFrames = 120;
        private const double StandingPeriod = 4, StandingEyeBoundary = 52;
        private const double NearEyeX = 89.88, NearEyeY = 46.3, FarEyeX = 98.68, FarEyeY = 46.0;
        private readonly DrawingImage[] standing = new DrawingImage[StandingFrames];
        private readonly DrawingImage[,] standingBlinks = new DrawingImage[StandingFrames, Steps];
        private readonly DrawingImage[] walkIntro = new DrawingImage[WalkIntroSteps];
        private readonly DrawingImage[] walking = new DrawingImage[WalkFrames];
        private readonly DrawingImage[] patting = new DrawingImage[PatFrames];
        private readonly DrawingImage[] shying = new DrawingImage[ShyFrames];
        private readonly Dictionary<Pose, SeatedIdleMotion> seatedIdle = new Dictionary<Pose, SeatedIdleMotion>();
        private DrawingImage walkNeutral;
        private readonly Dictionary<string, DrawingImage[]> transitions = new Dictionary<string, DrawingImage[]>();
        private readonly Dictionary<Pose, DrawingImage> stills = new Dictionary<Pose, DrawingImage>();
        private readonly Dictionary<string, DrawingImage[]> restSequences = new Dictionary<string, DrawingImage[]>();
        private readonly Dictionary<Pose, DrawingImage[]> reclines = new Dictionary<Pose, DrawingImage[]>();
        private readonly Dictionary<Pose, Rect> restBounds = new Dictionary<Pose, Rect>();
        private DrawingImage[] floorPlay;
        private Rect[] floorClearance;
        private SleepMotion sleep;
        public Rect FloorRestBounds { get { return floorClearance[floorClearance.Length - 1]; } }
        public Rect WalkingBounds { get; private set; }

        private static string Key(Pose a, Pose b) { return a + "-" + b; }

        private static bool UsesWalkDrawing(Pose a, Pose b)
        {
            return Array.IndexOf(Walk, a) >= 0 || Array.IndexOf(Walk, b) >= 0;
        }

        private static bool UsesCompleteDrawing(Pose a, Pose b)
        {
            return UsesWalkDrawing(a, b) || a == Pose.Lie || b == Pose.Lie ||
                Array.IndexOf(SeatPoses, a) > 0 || Array.IndexOf(SeatPoses, b) > 0;
        }

        public bool Connects(Pose a, Pose b)
        {
            return a == b || UsesCompleteDrawing(a, b) || transitions.ContainsKey(Key(a, b)) || transitions.ContainsKey(Key(b, a));
        }

        public int Validate()
        {
            foreach (Pose pose in Enum.GetValues(typeof(Pose)))
                if (!stills.ContainsKey(pose)) throw new InvalidDataException("Missing key drawing " + pose);
            foreach (var pair in Pairs())
                for (int i = 1; i < Steps; i++)
                    if (At(pair.Item1, pair.Item2, i / (double)Steps) == null)
                        throw new InvalidDataException("Incomplete transition " + Key(pair.Item1, pair.Item2));
            ValidateWalkDrawings();
            PatCycle.Validate(patting);
            ShyCycle.Validate(shying);
            foreach (string name in SeatArtwork.ClipNames)
            {
                var frames = restSequences[name];
                if (frames.Length != SeatArtwork.FrameCount(name) || frames.Any(frame => frame == null))
                    throw new InvalidDataException("Incomplete seated animation " + name);
            }
            return stills.Count + transitions.Values.Sum(frames => frames.Length) + walking.Length + patting.Length + shying.Length + 1 +
                restSequences.Values.Sum(frames => frames.Length);
        }

        private void ValidateWalkDrawings()
        {
            WalkCycle.Validate(walking);
            if (walkIntro.Any(frame => frame == null)) throw new InvalidDataException("Missing walk intro frame");
            if (walkNeutral == null) throw new InvalidDataException("Missing neutral walk drawing");
            for (int i = 0; i < Walk.Length; i++)
            {
                var pose = Walk[i];
                var bounds = VisibleBounds(stills[pose]);
                if (Math.Abs(bounds.Bottom - AnchorY) > 3.5 || bounds.Height < 135)
                    throw new InvalidDataException("Unregistered walk drawing " + pose);
            }
            foreach (var from in stills.Keys)
            foreach (var to in stills.Keys)
            {
                if (!UsesWalkDrawing(from, to)) continue;
                if (transitions.ContainsKey(Key(from, to))) throw new InvalidDataException("Unexpected gait morph " + Key(from, to));
                for (int frame = 0; frame <= 120; frame++)
                    if (At(from, to, frame / 120d) != stills[frame < 60 ? from : to])
                        throw new InvalidDataException("Gait must use a complete drawing: " + Key(from, to));
            }
        }

        public DrawingImage PatAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * PatCycle.Fps);
            if (frame >= PatFrames) frame = PatFrames - 1;
            return patting[frame];
        }

        public DrawingImage ShyAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * ShyCycle.Fps);
            if (frame >= ShyFrames) frame = ShyFrames - 1;
            return shying[frame];
        }

        public DrawingImage WalkingAt(double cycles, double strength)
        {
            if (strength <= 0) return walkNeutral;
            double phase = cycles - Math.Floor(cycles);
            int frame = (int)Math.Round(phase * WalkFrames) % WalkFrames;
            if (strength >= 1) return walking[frame];
            // Only use the hair-ease intro cels when phase is genuinely near neutral/passing;
            // never snap mid-stride legs back to standing!
            if (phase < .06 || phase > .94)
            {
                int idx = Math.Max(0, Math.Min(WalkIntroSteps - 1, (int)Math.Floor(strength * WalkIntroSteps)));
                return walkIntro[idx];
            }
            return walking[frame];
        }

        public DrawingImage SeatEntryAt(Pose pose, double progress)
        {
            var frames = restSequences["entry-" + pose];
            int index = (int)(Math.Max(0, progress) * frames.Length);
            return index < frames.Length ? frames[index] : stills[pose];
        }

        // Turn while the knees are still bent. The walking pivot bends them again.
        internal DrawingImage PartyRiseAt(Pose pose, double progress)
        {
            if (progress < .64) return SeatEntryAt(pose,1-progress/.96);
            if (progress < .76) return restSequences["party-rise"][1];
            return restSequences["party-rise"][0];
        }

        public DrawingImage UprightTurnAt(double progress)
        {
            double normalized = Math.Max(0, Math.Min(1, progress / .28));
            return CelAt(restSequences["upright-turn"], normalized);
        }

        public DrawingImage At(Pose a, Pose b, double t)
        {
            if (UsesCompleteDrawing(a, b)) return stills[t < .5 ? a : b];
            int frame = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * Steps);
            if (a == b || frame == 0) return stills[a];
            if (frame == Steps) return stills[b];
            DrawingImage[] frames;
            if (transitions.TryGetValue(Key(a, b), out frames)) return frames[frame - 1];
            if (transitions.TryGetValue(Key(b, a), out frames)) return frames[Steps - frame - 1];
            throw new InvalidDataException("Missing motion " + Key(a, b));
        }

        public DrawingImage StandingAt(double time, double blink)
        {
            double phase = Math.Max(0, time) % StandingPeriod;
            int frame = (int)(phase * StandingFrames / StandingPeriod);
            var body = standing[frame] ?? stills[Pose.Idle];
            int eye = (int)Math.Round(blink * Steps);
            if (eye == 0) return body;
            var eyes = At(Pose.Idle, Pose.IdleBlink, blink);
            var result = standingBlinks[frame, eye - 1];
            if (result != null) return result;
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                var canvas = new Rect(0, 0, Width, Height);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, Width, StandingEyeBoundary)));
                dc.DrawImage(eyes, canvas);
                dc.Pop();
                dc.PushClip(new RectangleGeometry(new Rect(0, StandingEyeBoundary, Width, Height - StandingEyeBoundary)));
                dc.DrawImage(body, canvas);
                dc.Pop();
            }
            result = new DrawingImage(drawing);
            result.Freeze();
            standingBlinks[frame, eye - 1] = result;
            return result;
        }

        public Rect SeatedBounds(Pose pose = Pose.Sit)
        {
            var bounds = VisibleBounds(stills[pose]);
            bounds.Offset(-AnchorX, -AnchorY);
            return bounds;
        }

        public Rect RestingBounds(Pose pose) { return restBounds[pose]; }

        public DrawingImage SeatedAt(Pose pose, SeatedRest rest)
        {
            if (rest.Recline == 1)
                return sleep.At(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow);
            if (pose != Pose.Lie && rest.Recline == 0)
                return seatedIdle[pose].At(rest.Gesture, rest.Accent, rest.AccentProgress, rest.BreathStrength);
            return RestingAt(pose, rest.Recline, rest.Gesture, rest.Accent, rest.AccentProgress);
        }

        public DrawingImage SeatBracingAt(Pose pose, SeatedRest rest, double progress)
        {
            double accentEnd = rest.Accent == SeatGesture.Kick ? Math.Min(1, (Math.Floor(rest.AccentProgress * 3) + 1) / 3) : 1;
            double accentProgress = rest.AccentProgress + (accentEnd - rest.AccentProgress) * progress;
            return seatedIdle[pose].At(rest.Gesture, rest.Accent, accentProgress, rest.BreathStrength * (1 - progress));
        }

        private static DrawingImage CelAt(DrawingImage[] frames, double progress)
        {
            return frames[(int)Math.Round(progress * (frames.Length - 1))];
        }

        public DrawingImage RestingAt(Pose pose, double recline, double gesture,
            SeatGesture accent = SeatGesture.None, double accentProgress = 0)
        {
            if (pose == Pose.Lie || recline >= 1) return stills[Pose.Lie];
            if (recline > 0) return CelAt(reclines[pose], recline);
            return seatedIdle[pose].At(gesture, accent, accentProgress, 1);
        }

        public DrawingImage FloorSleepAt(SeatedRest rest)
        {
            return rest.Recline == 1 ? sleep.At(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow)
                : FloorRestingAt(rest.Recline);
        }

        public DrawingImage FloorRestingAt(double progress)
        {
            int step = FloorStep(progress);
            if (step == 0) return stills[Pose.Idle];
            if (step >= floorPlay.Length - 1) return stills[Pose.Lie];
            return floorPlay[step];
        }

        public Rect FloorClearanceAt(double progress) { return floorClearance[FloorStep(progress)]; }

        private int FloorStep(double progress) { return (int)Math.Round(progress * (floorClearance.Length - 1)); }

        private void RegisterRestBounds()
        {
            var sr = restSequences["seat-recline"];
            foreach (var pose in SeatPoses)
            {
                var bounds = VisibleBounds(stills[pose]);
                int start = pose == Pose.SitFront ? 20 : pose == Pose.SitSide ? 40 : 0;
                var seq = new DrawingImage[22];
                seq[0] = stills[pose];
                for (int k = 0; k < 20; k++) seq[k + 1] = sr[start + k];
                seq[21] = sleep.Rest;
                reclines.Add(pose, seq);
                foreach (var frame in seq)
                    bounds.Union(VisibleBounds(frame));
                bounds.Union(seatedIdle[pose].Bounds);
                bounds.Union(sleep.Bounds);
                bounds.Offset(-AnchorX, -AnchorY);
                restBounds.Add(pose, bounds);
            }
            var floorFrames = floorPlay;
            floorClearance = new Rect[floorFrames.Length];
            var occupied = VisibleBounds(stills[Pose.Idle]);
            for (int i = 0; i < floorFrames.Length; i++)
            {
                occupied.Union(VisibleBounds(floorFrames[i]));
                if (i == floorFrames.Length - 1) occupied.Union(sleep.Bounds);
                floorClearance[i] = occupied;
                floorClearance[i].Offset(-AnchorX, -AnchorY);
            }
        }

        public static Rect VisibleBounds(DrawingImage frame)
        {
            return ((DrawingGroup)frame.Drawing).Children[1].Bounds;
        }

        private static IEnumerable<Tuple<Pose, Pose>> Pairs()
        {
            foreach (var path in new[] {
                new[] { Pose.Idle, Pose.Crouch, Pose.PushOff, Pose.Rise, Pose.Air, Pose.Descend, Pose.Land, Pose.Sit },
                new[] { Pose.Sit, Pose.Crouch }, new[] { Pose.Sit, Pose.Idle },
                new[] { Pose.Sit, Pose.Pat }, new[] { Pose.Land, Pose.Idle },
                new[] { Pose.Climb, Pose.ClimbFar, Pose.Air },
                new[] { Pose.Idle, Pose.Dance, Pose.DanceFar, Pose.Idle },
                new[] { Pose.Idle, Pose.Pat }, new[] { Pose.Idle, Pose.Tea, Pose.Sip }, new[] { Pose.Tea, Pose.Idle },
                new[] { Pose.Idle, Pose.Biscuit }
            })
                for (int i = 1; i < path.Length; i++) yield return Tuple.Create(path[i - 1], path[i]);
            foreach (Pose pose in Enum.GetValues(typeof(Pose)))
                if (pose != Pose.Idle && !UsesCompleteDrawing(Pose.Idle, pose)) yield return Tuple.Create(Pose.Idle, pose);
        }

        public static void Bake(string path)
        {
            var art = Art.Load();
            var seated = SeatArtwork.Load();
            foreach (var pose in art.Keys.ToArray())
                if (Array.IndexOf(Walk, pose) < 0) art[pose] = Art.MatchRestPalette(art[pose], 1, -3, 11);
            foreach (var clip in seated)
            {
                if (clip.Key == "upright-turn") continue;
                for (int i = 0; i < clip.Value.Length; i++)
                    clip.Value[i] = Art.MatchRestPalette(clip.Value[i], 1, -3, 11);
            }
            var quarter = seated["idle-Sit"][0];
            seated["idle-Sit"][0] = SeatedIdleMotion.RegisterQuarterSeat(quarter, quarter, 1, 9);
            foreach (var clip in seated)
                if (clip.Key.StartsWith("entry-", StringComparison.Ordinal))
                    for (int i = 0; i < clip.Value.Length; i++)
                        clip.Value[i] = SoftenTransitionInk(clip.Value[i]);
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("StandingIdle.png"))
            {
                var idleImg = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                art[Pose.Idle] = new Sprite(idleImg, 154.0, 0.60809, 1.0);
            }
            foreach (var pose in SeatPoses)
                art.Add(pose, seated["idle-" + pose][0]);
            var images = art.ToDictionary(item => item.Key, item => Raster(item.Value, Density));
            var reduced = art.ToDictionary(item => item.Key, item => Raster(item.Value, 1));
            var idlePixels = Raster(art[Pose.Idle], IdleDensity);
            using (var file = File.Create(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (var item in art)
                {
                    bool keepExactCanvas = Array.IndexOf(SeatPoses, item.Key) >= 0;
                    WriteStill(zip, item.Key, item.Value, !keepExactCanvas);
                }
                var walkFrames = WalkCycle.LoadFrames();
                for (int frame = 0; frame < WalkFrames; frame++)
                    WritePng(zip, "stride/" + frame + ".png", walkFrames[frame].Image, SpriteBounds(walkFrames[frame]), true);
                var patFrames = PatCycle.LoadFrames();
                for (int frame = 0; frame < PatFrames; frame++)
                    WritePng(zip, "pat/" + frame + ".png", patFrames[frame].Image, SpriteBounds(patFrames[frame]), true);
                var shyFrames = ShyCycle.LoadFrames();
                for (int frame = 0; frame < ShyFrames; frame++)
                    WritePng(zip, "shy/" + frame + ".png", shyFrames[frame].Image, SpriteBounds(shyFrames[frame]), true);
                // Bake 2 crisp single-cel intro frames (zero double-exposure ghosting!) that softly ease the trailing ponytail
                // between standing-idle-v9 and walk #00 while keeping every leg/boot contour 100% solid.
                var walk0Hi = Raster(walkFrames[0], IdleDensity);
                Write(zip, "walk-intro/0", EaseWalkHair(idlePixels, 1.0, IdleDensity), IdleDensity);
                Write(zip, "walk-intro/1", EaseWalkHair(walk0Hi, -1.0, IdleDensity), IdleDensity);
                foreach (var pose in IdleGestures)
                    Write(zip, pose.ToString(), IdleGesture(idlePixels, pose, 1), IdleDensity);
                Rect standingCrop = SpriteBounds(art[Pose.Idle]);
                byte[] inhalePixels;
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("StandingInhale.png"))
                {
                    var inhale = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    inhalePixels = Raster(inhale, SpriteBounds(art[Pose.Idle]), IdleDensity);
                }
                standingCrop.Inflate(5, 0);
                for (int frame = 0; frame < StandingFrames; frame++)
                {
                    double time = frame * StandingPeriod / StandingFrames;
                    double chest = StandingBreath(time);
                    double hair = StandingBreath(time - .30);
                    if (frame == 0 || chest > 0 || hair > 0)
                        Write(zip, "standing/" + frame, frame == 0 ? idlePixels :
                            StandingBreathPixels(idlePixels, inhalePixels, chest, hair), IdleDensity, standingCrop);
                }
                // Load the refined party-rise cels so waking and floor sleep stay unchanged.
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("PartyRise.png"))
                {
                    var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var rise1 = new CroppedBitmap(sheet, new Int32Rect(0, 0, 512, 512));
                    var rise0 = new CroppedBitmap(sheet, new Int32Rect(512, 0, 512, 512));
                    rise1.Freeze(); rise0.Freeze();
                    double idleH = art[Pose.Idle].Height;
                    seated["party-rise"] = new[] {
                        Art.MatchRestPalette(new Sprite(rise1, idleH, .5, 1), 1, -3, 11),
                        Art.MatchRestPalette(new Sprite(rise0, idleH, .5, 1), 1, -3, 11)
                    };
                }
                // Load the 13-frame V9 rigid-registered Stand-to-Lie (floor) sheet.
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FloorRedraw.png"))
                {
                    var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    const int cw = 440, cellH = 480, cropH = 468;
                    double[] floorCx = { 85.0, 86.0, 84.667, 85.0, 91.0, 95.0, 100.833, 104.667, 105.667, 105.833, 106.0, 106.333, 106.333 };
                    for (int k = 0; k < floorCx.Length; k++)
                    {
                        var crop = new CroppedBitmap(sheet, new Int32Rect((k % 5) * cw, (k / 5) * cellH, cw, cropH));
                        crop.Freeze();
                        var cel = new Sprite(crop, cropH / 3.0, .5, 1.0);
                        Rect bounds = SpriteBounds(cel);
                        bounds.Offset(floorCx[k] - AnchorX, 0.3);
                        WritePng(zip, "seated/floor-redraw/" + k + ".png", cel.Image, bounds, true);
                    }
                }
                // Load the 60-frame V16 Seat-to-Lie video-stabilized sheet (0..19=Sit, 20..39=SitFront, 40..59=SitSide).
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("SeatRecline.png"))
                {
                    var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    const int cw = 480, ch = 560;
                    var bounds = new Rect(22.0, 133.0 / 3.0, cw / 3.0, ch / 3.0);
                    for (int k = 0; k < 60; k++)
                    {
                        var crop = new CroppedBitmap(sheet, new Int32Rect((k % 10) * cw, (k / 10) * ch, cw, ch));
                        crop.Freeze();
                        WritePng(zip, "seated/seat-recline/" + k + ".png", crop, bounds, true);
                    }
                }
                // Write only the runtime-needed seated clips (preserve exact canvas for SeatedIdleMotion donors).
                foreach (string clipName in SeatArtwork.ClipNames)
                {
                    if (clipName == "idle-SitFront" || clipName == "Blink-Sit")
                    {
                        Sprite donor = seated[clipName][2];
                        WritePng(zip, "seated/" + clipName + "/0.png", donor.Image, SpriteBounds(donor), false);
                        continue;
                    }
                    bool tightCrop = clipName.StartsWith("entry-", StringComparison.Ordinal) || clipName == "upright-turn";
                    var frames = seated[clipName];
                    for (int i = 0; i < frames.Length; i++)
                    {
                        Sprite cel = frames[i];
                        WritePng(zip, "seated/" + clipName + "/" + i + ".png", cel.Image, SpriteBounds(cel), tightCrop);
                    }
                }
                var partyRiseFrames = seated["party-rise"];
                for (int i = 0; i < partyRiseFrames.Length; i++)
                    WritePng(zip, "seated/party-rise/" + i + ".png", partyRiseFrames[i].Image, SpriteBounds(partyRiseFrames[i]), true);
                var made = new HashSet<string>();
                foreach (var pair in Pairs())
                {
                    string key = Key(pair.Item1, pair.Item2);
                    if (made.Contains(Key(pair.Item2, pair.Item1)) || !made.Add(key)) continue;
                    if (Array.IndexOf(IdleGestures, pair.Item2) >= 0)
                    {
                        for (int i = 1; i < Steps; i++)
                            Write(zip, key + "/" + i, IdleGesture(idlePixels, pair.Item2, i / (double)Steps), IdleDensity);
                        continue;
                    }
                    var a = images[pair.Item1]; var b = images[pair.Item2];
                    var forward = new PatchFlow(reduced[pair.Item1], reduced[pair.Item2], pair.Item1, pair.Item2);
                    var backward = new PatchFlow(reduced[pair.Item2], reduced[pair.Item1], pair.Item2, pair.Item1);
                    for (int i = 1; i < Steps; i++)
                        Write(zip, key + "/" + i, Warp(a, b, forward, backward, i / (double)Steps));
                }
            }
        }

        // Reduce heavy silhouette ink in the turn and landing cels without recoloring
        // the interior black trim, pupils, orange piping or existing shadows.
        private static Sprite SoftenTransitionInk(Sprite cel, double correction = .54, double fineInk = 0, bool partyInk = false)
        {
            var src = new FormatConvertedBitmap(cel.Image, PixelFormats.Pbgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var data = new byte[w*h*4];
            src.CopyPixels(data, w*4, 0);
            var dst = (byte[])data.Clone();
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int k = (y*w+x)*4;
                double a = data[k+3]/255d;
                if (a == 0) continue;
                double light = (data[k]+2*data[k+1]+data[k+2])/(4*a);
                if (light >= 152) continue;
                double edge = 0;
                for (int v=-3; v<=3; v++)
                for (int u=-3; u<=3; u++)
                {
                    int xx=x+u, yy=y+v;
                    if (xx>=0 && yy>=0 && xx<w && yy<h && data[(yy*w+xx)*4+3]>90) continue;
                    edge = Math.Max(edge, 1 - (u*u+v*v)/11d);
                }
                double lift = edge * correction * (152-light);
                if (partyInk && !(y>h*.12 && y<h*.26 && x>w*.47 && x<w*.85))
                {
                    // Give narrow ink strokes more lift than solid cuffs or the tie.
                    double surround = 0;
                    foreach (int step in new[] { 4, 4*w, 4*w+4, 4*w-4 })
                    {
                        if (x<4 || x>=w-4 || y<4 || y>=h-4) break;
                        int l=k-4*step, r=k+4*step;
                        if (data[l+3]<200 || data[r+3]<200) continue;
                        surround = Math.Max(surround,Math.Min(data[l+1],data[r+1]));
                    }
                    double strength = .13 + .38 * Ease((surround-light-30)/90);
                    lift = Math.Max(lift,strength*(152-light));
                }
                if (fineInk > 0 && y>2 && y<h-3 && x>2 && x<w-3)
                {
                    // Lighten heavy interior ink strokes bounded by light skin, hair, or white uniform
                    // on both sides, while protecting the eye band and solid dark uniform trim.
                    bool face = x > w*.20 && x < w*.54 && y > h*.16 && y < h*.52;
                    int h2 = Math.Min(InkSurround(data,k-8),InkSurround(data,k+8));
                    int v2 = Math.Min(InkSurround(data,k-8*w),InkSurround(data,k+8*w));
                    int h3 = Math.Min(InkSurround(data,k-12),InkSurround(data,k+12));
                    int v3 = Math.Min(InkSurround(data,k-12*w),InkSurround(data,k+12*w));
                    if (!face && Math.Max(Math.Max(h2,v2),Math.Max(h3,v3))>143)
                        lift = Math.Max(lift, fineInk*(146-light));
                }
                for (int c=0; c<3; c++)
                    dst[k+c]=(byte)Math.Min(data[k+3], Math.Round(data[k+c] + lift*a));
            }
            return new Sprite(BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,dst,w*4),
                cel.Height,cel.AnchorX,cel.AnchorY);
        }

        private static int InkSurround(byte[] data, int k)
        {
            int blue=data[k], green=data[k+1], red=data[k+2];
            if (data[k+3]<215 || (red-green<9 && blue-green<5)) return 0;
            return (red + 2*green + blue)/4;
        }

        // Register to the chin and soles. Keep the shoulders, jacket and hands fixed.
        private static Sprite UprightProportions(Sprite sprite, double amount, double center, double chin, int turnIndex = -1)
        {
            const int d = IdleDensity, w = Width * d, h = Height * d;
            var src = Raster(sprite, d);
            var bounds = SpriteBounds(sprite);
            // Add room above the crown only. The bottom edge is also the floor hitbox.
            bounds = new Rect(bounds.X - 7, bounds.Y - 6, bounds.Width + 14, bounds.Height + 6);
            int left = (int)Math.Floor(bounds.Left), top = (int)Math.Floor(bounds.Top);
            int width = (int)Math.Ceiling(bounds.Right) - left, height = (int)Math.Ceiling(bounds.Bottom - 1e-6) - top + (turnIndex >= 0 && turnIndex <= 2 ? 1 : 0);
            byte[] dst = new byte[width * height * d * d * 4];
            var rgba = new double[4];
            for (int j = 0; j < height*d; j++)
            {
                double y = top + j/(double)d;
                double head = amount * Ease((chin + 9 - y)/14);
                double leg = amount * Ease((y - 111)/11) * Ease((158 - y)/10);
                for (int i = 0; i < width*d; i++)
                {
                    double x = left + i/(double)d;
                    double sx = center + (x-center)/(1 + .20*head);
                    double sy = chin + (y-chin)/(1 + .125*head);
                    double mid = 91 - 1.8*Ease((y-118)/34);
                    double offset = x-mid;
                    double axis = 5.7*(2*Ease((offset+1.5)/3)-1);
                    sx += leg * .19 * (offset-axis) * Ease((20-Math.Abs(offset))/6);
                    if (turnIndex >= 0 && turnIndex <= 2)
                    {
                        // Register the overlapping profile boots to the walking silhouette.
                        double profile = 1 - turnIndex * .25;
                        double feet = Ease((y - 146)/12);
                        sx += feet * profile * (.245 * (x - 94) + 1.25);
                        sx += leg * profile * .12 * (x - 94);
                        sy -= .82 * feet;
                        // Keep the gaze level as she pivots onto the leading foot.
                        sy -= head * (.85 + .35 * turnIndex);
                    }
                    Sample(src, sx*d, sy*d, rgba, w, h);
                    for(int c=0;c<4;c++) dst[(j*width*d+i)*4+c]=(byte)Math.Round(rgba[c]);
                }
            }
            RemoveDetachedPixels(dst, width*d);
            var image = BitmapSource.Create(width*d,height*d,96,96,PixelFormats.Pbgra32,null,dst,width*d*4);
            return new Sprite(image,height,(AnchorX-left)/(double)width,(AnchorY-top)/(double)height);
        }

        private static Rect SpriteBounds(Sprite sprite)
        {
            return new Rect(AnchorX - sprite.Width * sprite.AnchorX, AnchorY - sprite.Height * sprite.AnchorY,
                sprite.Width, sprite.Height);
        }

        private static void WriteStill(ZipArchive zip, Pose pose, Sprite sprite, bool tightCrop = false)
        {
            WritePng(zip, pose + ".png", sprite.Image, SpriteBounds(sprite), tightCrop);
        }

        private static BitmapSource TightCropBitmap(BitmapSource image, Rect bounds, out Rect croppedBounds)
        {
            croppedBounds = bounds;
            // If bounds extend outside the logical [0,0,Width,Height] canvas (e.g. upright-turn),
            // preserve original bounds so DrawingImage.Bounds and Stretch.Fill mapping remain 100% identical.
            if (bounds.X < 0 || bounds.Y < 0 || bounds.Right > Width || bounds.Bottom > Height)
                return image;
            var src = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            src.CopyPixels(pixels, stride, 0);
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int o = row + (x << 2);
                    if (pixels[o + 3] == 0)
                    {
                        // Zero hidden RGB under fully transparent pixels (100% visually identical, improves lossless compression).
                        pixels[o] = pixels[o + 1] = pixels[o + 2] = 0;
                        continue;
                    }
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (maxX < minX) { minX = minY = maxX = maxY = 0; }
            else
            {
                // Preserve a 2px transparent guard ring (where present in source) so WPF HighQuality resampling
                // samples identical zero-alpha neighbors at silhouette boundaries with zero edge-clamp drift.
                minX = Math.Max(0, minX - 2);
                minY = Math.Max(0, minY - 2);
                maxX = Math.Min(w - 1, maxX + 2);
                maxY = Math.Min(h - 1, maxY + 2);
                if (Math.Abs(bounds.Width * IdleDensity - w) < 1e-6 && Math.Abs(bounds.Height * IdleDensity - h) < 1e-6)
                {
                    // Align crop offsets to exact logical integer steps (mod 3) so WPF's 32-bit float
                    // MIL/Direct3D transform lands on bit-identical sub-pixel coordinates (0-LSB diff!).
                    minX -= minX % IdleDensity;
                    minY -= minY % IdleDensity;
                    int wantW = ((maxX - minX + 1) + (IdleDensity - 1)) / IdleDensity * IdleDensity;
                    if (w % IdleDensity != 0) wantW = Math.Min(w - minX, ((maxX - minX + 1 - (w % IdleDensity) + IdleDensity - 1) / IdleDensity) * IdleDensity + (w % IdleDensity));
                    maxX = Math.Min(w - 1, minX + Math.Max(1, wantW) - 1);
                    int wantH = ((maxY - minY + 1) + (IdleDensity - 1)) / IdleDensity * IdleDensity;
                    if (h % IdleDensity != 0) wantH = Math.Min(h - minY, ((maxY - minY + 1 - (h % IdleDensity) + IdleDensity - 1) / IdleDensity) * IdleDensity + (h % IdleDensity));
                    maxY = Math.Min(h - 1, minY + Math.Max(1, wantH) - 1);
                }
            }
            int cw = maxX - minX + 1, ch = maxY - minY + 1;
            double cx = bounds.X + (minX * bounds.Width) / w;
            double cy = bounds.Y + (minY * bounds.Height) / h;
            double cbw = (cw * bounds.Width) / w;
            double cbh = (ch * bounds.Height) / h;
            if (Math.Abs(bounds.Width * IdleDensity - w) < 1e-6 && Math.Abs(bounds.Height * IdleDensity - h) < 1e-6)
            {
                double rx = Math.Round(bounds.X * IdleDensity);
                if (Math.Abs(rx - bounds.X * IdleDensity) < 1e-6) cx = (rx + minX) / IdleDensity;
                double ry = Math.Round(bounds.Y * IdleDensity);
                if (Math.Abs(ry - bounds.Y * IdleDensity) < 1e-6) cy = (ry + minY) / IdleDensity;
                cbw = cw / (double)IdleDensity;
                cbh = ch / (double)IdleDensity;
            }
            croppedBounds = new Rect(cx, cy, cbw, cbh);
            var outPx = new byte[cw * ch * 4];
            for (int y = 0; y < ch; y++)
                Buffer.BlockCopy(pixels, ((minY + y) * w + minX) * 4, outPx, y * cw * 4, cw * 4);
            var bmp = BitmapSource.Create(cw, ch, src.DpiX, src.DpiY, PixelFormats.Bgra32, null, outPx, cw * 4);
            bmp.Freeze();
            return bmp;
        }

        private static void WritePng(ZipArchive zip, string name, BitmapSource image, Rect bounds, bool tightCrop = false)
        {
            if (tightCrop) image = TightCropBitmap(image, bounds, out bounds);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var png = new MemoryStream())
            using (var writer = new BinaryWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open()))
            {
                encoder.Save(png);
                writer.Write(bounds.X);
                writer.Write(bounds.Y);
                writer.Write(bounds.Width);
                writer.Write(bounds.Height);
                png.Position = 0;
                png.CopyTo(writer.BaseStream);
            }
        }

        internal static DrawingImage Drawing(BitmapSource bitmap, Rect bounds)
        {
            var drawing = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Width, Height));
                dc.DrawImage(bitmap, bounds);
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        private static void Write(ZipArchive zip, string name, byte[] pixels, int density = Density, Rect? crop = null)
        {
            int width = Width * density, height = Height * density;
            int left = width, right = 0, top = height, bottom = 0;
            if (crop.HasValue)
            {
                Rect bounds = crop.Value;
                left = Math.Max(0, (int)Math.Floor(bounds.Left * density));
                right = Math.Min(width, (int)Math.Ceiling(bounds.Right * density));
                top = Math.Max(0, (int)Math.Floor(bounds.Top * density));
                bottom = Math.Min(height, (int)Math.Ceiling(bounds.Bottom * density));
            }
            else
            {
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        if (pixels[(y * width + x) * 4 + 3] <= 3) continue;
                        left = Math.Min(left, x); right = Math.Max(right, x + 1);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
                    }
            }
            if (right <= left || bottom <= top) throw new InvalidDataException("Empty frame " + name);
            using (var writer = new BinaryWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open()))
            {
                writer.Write((ushort)left); writer.Write((ushort)top);
                writer.Write((ushort)(right - left)); writer.Write((ushort)(bottom - top));
                for (int y = top; y < bottom; y++) writer.Write(pixels, (y * width + left) * 4, (right - left) * 4);
            }
        }

        public static MotionFrames Load()
        {
            var bank = new MotionFrames();
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Motions.zip"))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.EndsWith(".png", StringComparison.Ordinal))
                    {
                        using (var data = new BinaryReader(entry.Open()))
                        using (var png = new MemoryStream())
                        {
                            var bounds = new Rect(data.ReadDouble(), data.ReadDouble(), data.ReadDouble(), data.ReadDouble());
                            data.BaseStream.CopyTo(png);
                            png.Position = 0;
                            var original = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                            if (entry.FullName.StartsWith("stride/", StringComparison.Ordinal))
                            {
                                bank.walking[int.Parse(Path.GetFileNameWithoutExtension(entry.Name))] = Drawing(original, bounds);
                            }
                            else if (entry.FullName.StartsWith("pat/", StringComparison.Ordinal))
                            {
                                bank.patting[int.Parse(Path.GetFileNameWithoutExtension(entry.Name))] = Drawing(original, bounds);
                            }
                            else if (entry.FullName.StartsWith("shy/", StringComparison.Ordinal))
                            {
                                bank.shying[int.Parse(Path.GetFileNameWithoutExtension(entry.Name))] = Drawing(original, bounds);
                            }
                            else if (entry.FullName.StartsWith("seated/", StringComparison.Ordinal))
                            {
                                string clip = entry.FullName.Split('/')[1];
                                DrawingImage[] frames;
                                if (!bank.restSequences.TryGetValue(clip, out frames))
                                {
                                    frames = new DrawingImage[clip == "party-rise" ? 2 : clip == "floor-redraw" ? 13 : clip == "seat-recline" ? 60 : SeatArtwork.FrameCount(clip)];
                                    bank.restSequences.Add(clip, frames);
                                }
                                frames[int.Parse(Path.GetFileNameWithoutExtension(entry.Name))] = Drawing(original, bounds);
                            }
                            else
                            {
                                var pose = (Pose)Enum.Parse(typeof(Pose), Path.GetFileNameWithoutExtension(entry.Name));
                                bank.stills.Add(pose, Drawing(original, bounds));
                            }
                        }
                        continue;
                    }
                    byte[] pixels;
                    string[] parts = entry.FullName.Split('/');
                    int density = parts[0] == "standing" || parts[0] == "walk-intro" || parts[0] == "IdleBlink" || parts[0] == "IdleLook" ||
                        parts[0] == "Idle-IdleBlink" || parts[0] == "Idle-IdleLook" ? IdleDensity : Density;
                    int x, y, width, height;
                    using (var data = new BinaryReader(entry.Open()))
                    {
                        x = data.ReadUInt16(); y = data.ReadUInt16(); width = data.ReadUInt16(); height = data.ReadUInt16();
                        if (width == 0 || height == 0 || x + width > Width * density || y + height > Height * density)
                            throw new InvalidDataException(entry.FullName);
                        pixels = data.ReadBytes(width * height * 4);
                        if (pixels.Length != width * height * 4) throw new InvalidDataException(entry.FullName);
                    }
                    var bitmap = BitmapSource.Create(width, height, 96 * density, 96 * density, PixelFormats.Pbgra32, null, pixels, width * 4);
                    bitmap.Freeze();
                    var image = Drawing(bitmap, new Rect(x / (double)density, y / (double)density, bitmap.Width, bitmap.Height));
                    if (parts[0] == "standing") bank.standing[int.Parse(parts[1])] = image;
                    else if (parts[0] == "walk-intro") bank.walkIntro[int.Parse(parts[1])] = image;
                    else if (parts.Length == 1) bank.stills.Add((Pose)Enum.Parse(typeof(Pose), parts[0]), image);
                    else
                    {
                        DrawingImage[] frames;
                        if (!bank.transitions.TryGetValue(parts[0], out frames))
                            bank.transitions.Add(parts[0], frames = new DrawingImage[Steps - 1]);
                        frames[Int32.Parse(parts[1]) - 1] = image;
                    }
                }
            bank.stills[Pose.Idle] = bank.standing[0];
            bank.standing[0] = null;
            bank.walkNeutral = bank.stills[Pose.Idle];
            var walkingBounds = VisibleBounds(bank.walkNeutral);
            for (int frame = 0; frame < WalkFrames; frame++)
            {
                if (bank.walking[frame] == null) throw new InvalidDataException("Missing stride frame " + frame);
                walkingBounds.Union(VisibleBounds(bank.walking[frame]));
            }
            // Use one clearance rectangle for both directions so the badge does not sway with the gait.
            walkingBounds.Union(new Rect(Width - walkingBounds.Right, walkingBounds.Top, walkingBounds.Width, walkingBounds.Height));
            bank.WalkingBounds = walkingBounds;
            bank.seatedIdle.Add(Pose.SitSide, new SeatedIdleMotion(Pose.SitSide, bank.stills[Pose.SitSide],
                bank.restSequences["Kick-SitSide"], bank.restSequences["Blink-SitSide"]));
            bank.seatedIdle.Add(Pose.SitFront, new SeatedIdleMotion(Pose.SitFront, bank.stills[Pose.SitFront],
                new DrawingImage[0], new[] { bank.restSequences["idle-SitFront"][0] }));
            bank.seatedIdle.Add(Pose.Sit, new SeatedIdleMotion(Pose.Sit, bank.stills[Pose.Sit],
                new DrawingImage[0], new[] { bank.restSequences["Blink-Sit"][0] }));
            bank.sleep = new SleepMotion();
            bank.stills[Pose.Lie] = bank.sleep.Rest;
            var floorRedraw = bank.restSequences["floor-redraw"];
            bank.floorPlay = new DrawingImage[floorRedraw.Length + 2];
            bank.floorPlay[0] = bank.stills[Pose.Idle];
            for (int i = 0; i < floorRedraw.Length; i++) bank.floorPlay[i + 1] = floorRedraw[i];
            bank.floorPlay[bank.floorPlay.Length - 1] = bank.sleep.Rest;
            bank.RegisterRestBounds();
            return bank;
        }

        private static byte[] Raster(Sprite sprite, int density)
        {
            return Raster(sprite.Image, SpriteBounds(sprite), density);
        }

        private static byte[] Raster(DrawingImage image, int density)
        {
            var drawing = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
            using (var dc = drawing.RenderOpen())
                dc.DrawImage(image, new Rect(0, 0, Width, Height));
            var raster = new RenderTargetBitmap(Width * density, Height * density, 96 * density, 96 * density, PixelFormats.Pbgra32);
            raster.Render(drawing);
            var pixels = new byte[Width * Height * density * density * 4];
            raster.CopyPixels(pixels, Width * density * 4, 0);
            return pixels;
        }

        private static byte[] Raster(BitmapSource image, Rect bounds, int density)
        {
            var drawing = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
            using (var dc = drawing.RenderOpen())
                dc.DrawImage(image, bounds);
            var raster = new RenderTargetBitmap(Width * density, Height * density, 96 * density, 96 * density, PixelFormats.Pbgra32);
            raster.Render(drawing);
            var pixels = new byte[Width * Height * density * density * 4];
            raster.CopyPixels(pixels, Width * density * 4, 0);
            return pixels;
        }

        private static int BottomAlphaRow(byte[] pixels)
        {
            for (int y = PixelHeight - 1; y >= 0; y--)
                for (int x = 0; x < PixelWidth; x++)
                    if (pixels[(y * PixelWidth + x) * 4 + 3] > 3) return y;
            return PixelHeight - 1;
        }

        private static byte[] Warp(byte[] a, byte[] b, PatchFlow forward, PatchFlow backward, double t, bool clampBottom = false)
        {
            var frame = new byte[PixelWidth * PixelHeight * 4];
            var p = new double[4]; var q = new double[4];
            int maxY = clampBottom ? Math.Max(BottomAlphaRow(a), BottomAlphaRow(b)) : PixelHeight - 1;
            double first = (1 - t) * (1 - t), second = t * t;
            double blend = second / (first + second);
            for (int y = 0; y <= maxY; y++)
                for (int x = 0; x < PixelWidth; x++)
                {
                    double logicalX = x / (double)Density, logicalY = y / (double)Density;
                    Vector f = forward.At(logicalX, logicalY), g = backward.At(logicalX, logicalY);
                    f = forward.At(logicalX - f.X * t, logicalY - f.Y * t);
                    g = backward.At(logicalX - g.X * (1 - t), logicalY - g.Y * (1 - t));
                    Sample(a, x - f.X * t * Density, y - f.Y * t * Density, p);
                    Sample(b, x - g.X * (1 - t) * Density, y - g.Y * (1 - t) * Density, q);
                    int offset = (y * PixelWidth + x) * 4;
                    double summed = p[3] * (1 - blend) + q[3] * blend;
                    if (summed <= 79) continue;
                    double alpha = (summed - 79) * 255 / (255 - 79), contrast = alpha / summed;
                    double inkBlend = blend;
                    if (p[3] > 224 && q[3] > 224 && Math.Abs((p[0] + 2 * p[1] + p[2]) - (q[0] + 2 * q[1] + q[2])) > 190)
                        inkBlend = blend < .5 ? blend * .42 : 1 - (1 - blend) * .42;
                    for (int c = 0; c < 3; c++) frame[offset + c] = (byte)Math.Round(Math.Min(alpha, (p[c] * (1 - inkBlend) + q[c] * inkBlend) * contrast));
                    frame[offset + 3] = (byte)Math.Round(alpha);
                }
            RemoveDetachedPixels(frame);
            return frame;
        }

        // Crisp single-cel ponytail-tip ease (zero alpha crossfade or leg ghosting).
        // direction = +1 fans standing-idle-v9 hair gently outward toward walk #00;
        // direction = -1 tucks walk #00 hair gently inward toward standing-idle-v9.
        private static byte[] EaseWalkHair(byte[] src, double direction, int density)
        {
            int pw = Width * density, ph = Height * density;
            var dst = new byte[pw * ph * 4];
            var px = new double[4];
            for (int y = 0; y < ph; y++)
            {
                double ly = y / (double)density;
                double tailV = Ease((ly - 42.0) / 28.0) * Ease((122.0 - ly) / 14.0);
                for (int x = 0; x < pw; x++)
                {
                    double lx = x / (double)density;
                    double leftTail = Ease((76.0 - lx) / 14.0) * tailV;
                    double sx = lx + direction * 2.4 * leftTail;
                    double sy = ly - direction * 0.9 * leftTail;
                    Sample(src, sx * density, sy * density, px, pw, ph);
                    int at = (y * pw + x) * 4;
                    for (int c = 0; c < 4; c++) dst[at + c] = (byte)Math.Round(px[c]);
                }
            }
            return dst;
        }

        private static double StandingBreath(double time)
        {
            if (time < 0 || time >= 3.6) return 0;
            return Ease(time / 1.35) * Ease((3.6 - time) / 2.05);
        }

        private static void MatchStandingIrises(byte[] pixels)
        {
            const int width = Width * IdleDensity;
            for (int y = 45 * IdleDensity; y < 50 * IdleDensity; y++)
            for (int x = 88 * IdleDensity; x < 100 * IdleDensity; x++)
            {
                double dx = x / (double)IdleDensity, dy = y / (double)IdleDensity;
                double near = IrisOutline(dx, dy, NearEyeX, NearEyeY, 1.5);
                double far = IrisOutline(dx, dy, FarEyeX, FarEyeY, 1.3);
                int offset = (y * width + x) * 4;
                int blue = pixels[offset], green = pixels[offset + 1], red = pixels[offset + 2];
                double tint = Math.Max(near, far) * Ease((red - green - 10) / 35.0) *
                    Ease((green - blue - 3) / 12.0);
                pixels[offset + 1] = (byte)Math.Max(0, green - Math.Round((.55 * (green - blue) + 14) * tint));
                pixels[offset] = (byte)Math.Min(pixels[offset + 3], blue + Math.Round(.42 * (red - green) * tint));
            }
        }

        private static double IrisOutline(double x, double y, double centerX, double centerY, double radius)
        {
            double dx = (x - centerX) / radius, dy = (y - centerY) / 1.65;
            return Ease((1 - dx * dx - dy * dy) * 2.3);
        }

        private static byte[] StandingBreathPixels(byte[] idle, byte[] inhale, double chest, double hair)
        {
            var frame = (byte[])idle.Clone();
            var pixel = new double[4];
            var painted = new double[4];
            const int width = Width * IdleDensity, height = Height * IdleDensity;
            for (int y = (int)StandingEyeBoundary * IdleDensity; y < 125 * IdleDensity; y++)
            for (int x = 46 * IdleDensity; x < 122 * IdleDensity; x++)
            {
                double dx = x / (double)IdleDensity, dy = y / (double)IdleDensity;
                double jacket = Ease((dy - StandingEyeBoundary) / 11) * Ease((125 - dy) / 14) *
                    Ease((dx - 68) / 13) * Ease((114 - dx) / 10);
                double lift = jacket * (.85 + .55 * Ease((93 - dy) / 24));
                double tip = Ease((dy - 56) / 25) * Ease((117 - dy) / 15);
                double leftTail = Ease((78 - dx) / 14) * tip;
                double rightTail = Ease((dx - 103) / 10) * tip;
                double sx = dx + hair * (2.1 * leftTail - 1.8 * rightTail);
                double sy = dy + lift * chest + hair * (1.75 * leftTail + 1.34 * rightTail);
                Sample(idle, sx * IdleDensity, sy * IdleDensity, pixel, width, height);

                // Register the painted folds to the moving jacket before mixing them.
                // Feather inside the coat so the old face, arms, and hem contour stay crisp.
                double paintMix = .12 * chest * Ease((dx - 82) / 5) * Ease((105 - dx) / 4) *
                    Ease((dy - 61) / 9) * Ease((110 - dy) / 9);
                if (paintMix > 0)
                {
                    Sample(inhale, sx * IdleDensity, sy * IdleDensity, painted, width, height);
                    if (painted[3] > 245 && pixel[3] > 245)
                        for (int c = 0; c < 3; c++) pixel[c] += (painted[c] - pixel[c]) * paintMix;
                }
                int at = (y * width + x) * 4;
                for (int c = 0; c < 4; c++) frame[at + c] = (byte)Math.Round(pixel[c]);
            }
            return frame;
        }

        private static byte[] IdleGesture(byte[] idle, Pose pose, double amount)
        {
            var frame = new byte[idle.Length];
            var pixel = new double[4];
            const int width = Width * IdleDensity, height = Height * IdleDensity;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double dx = x / (double)IdleDensity, dy = y / (double)IdleDensity;
                    double head = Ease((76 - dy) / 25);
                    double sx = dx, sy = dy;
                    switch (pose)
                    {
                        case Pose.IdleBlink:
                            sy += BlinkOffset(dx, dy, NearEyeX, NearEyeY, 2.65) * amount;
                            sy += BlinkOffset(dx, dy, FarEyeX, FarEyeY, 2.1) * amount;
                            break;
                        case Pose.IdleLook:
                            sx += (2.2 + (dy - 44) * .065) * head * amount;
                            sy -= (dx - 94) * .075 * head * amount;
                            break;
                    }
                    Sample(idle, sx * IdleDensity, sy * IdleDensity, pixel, width, height);
                    int at = (y * width + x) * 4;
                    for (int c = 0; c < 4; c++) frame[at + c] = (byte)Math.Round(pixel[c]);
                }
            return frame;
        }

        private static double BlinkOffset(double x, double y, double centerX, double centerY, double radius)
        {
            double vertical = y - centerY;
            return vertical * 2.2 * Ease(1 - Math.Abs(x - centerX) / (radius + 1.8)) *
                Ease(1 - Math.Abs(vertical) / 3.0);
        }

        private static double Ease(double value)
        {
            value = Math.Max(0, Math.Min(1, value));
            return value * value * (3 - 2 * value);
        }

        internal static void RemoveDetachedPixels(byte[] frame, int width = PixelWidth)
        {
            var component = new int[frame.Length / 4];
            var queue = new int[component.Length];
            int largest = 0, size = 0, tag = 0;
            for (int pixel = 0; pixel < component.Length; pixel++)
            {
                if (component[pixel] != 0 || frame[pixel * 4 + 3] < 32) continue;
                int begin = 0, end = 0;
                tag++;
                AddPixel(frame, component, queue, tag, pixel, ref end);
                while (begin < end)
                {
                    int at = queue[begin++];
                    if (at % width > 0) AddPixel(frame, component, queue, tag, at - 1, ref end);
                    if (at % width < width - 1) AddPixel(frame, component, queue, tag, at + 1, ref end);
                    if (at >= width) AddPixel(frame, component, queue, tag, at - width, ref end);
                    if (at + width < component.Length) AddPixel(frame, component, queue, tag, at + width, ref end);
                }
                if (end > size) { size = end; largest = tag; }
            }
            for (int i = 0; i < component.Length; i++)
            {
                if (component[i] == 0 || component[i] == largest) continue;
                Array.Clear(frame, i * 4, 4);
            }
        }

        private static void AddPixel(byte[] frame, int[] component, int[] queue, int tag, int p, ref int end)
        {
            if (component[p] != 0 || frame[p * 4 + 3] < 32) return;
            component[p] = tag;
            queue[end++] = p;
        }

        // Head, shoulder, hip, then each knee, ankle, elbow and wrist. Coordinates use the shared foot anchor.
        private static readonly Dictionary<Pose, int[]> Landmarks = new Dictionary<Pose, int[]>
        {
            { Pose.Crouch,     new[] { 116,71, 103,92, 83,118, 103,133, 87,161, 106,129, 91,159, 83,105, 66,114, 90,103, 73,110 } },
            { Pose.PushOff,    new[] { 97,35, 91,60, 82,96, 117,116, 145,127, 62,121, 41,159, 108,52, 128,41, 110,33, 119,19 } },
            { Pose.Rise,       new[] { 102,76, 98,96, 88,126, 113,136, 87,153, 100,134, 80,167, 93,110, 107,108, 110,113, 124,109 } },
            { Pose.Air,        new[] { 111,91, 96,108, 81,134, 110,141, 75,161, 103,138, 83,153, 79,117, 60,123, 86,110, 66,116 } },
            { Pose.Descend,    new[] { 97,48, 88,73, 75,109, 95,131, 114,157, 100,130, 121,159, 68,88, 54,110, 72,90, 57,106 } },
            { Pose.Land,       new[] { 104,62, 92,86, 84,114, 101,132, 84,162, 97,133, 88,164, 99,105, 116,106, 109,101, 123,94 } }
        };

        private static void Sample(byte[] pixels, double x, double y, double[] values, int width = PixelWidth, int height = PixelHeight)
        {
            int l = (int)Math.Floor(x), t = (int)Math.Floor(y);
            if (l < 0 || t < 0 || l >= width - 1 || t >= height - 1) { Array.Clear(values, 0, 4); return; }
            double u = x - l, v = y - t;
            int stride = width * 4, index = t * stride + 4 * l;
            for (int c = 0; c < 4; c++, index++) values[c] =
                (pixels[index] * (1 - u) + pixels[index + 4] * u) * (1 - v) +
                (pixels[index + stride] * (1 - u) + pixels[index + stride + 4] * u) * v;
        }

        // Search overlapping patches of silhouette and luminosity on the aligned key drawings.
        private sealed class PatchFlow
        {
            private const int DefaultGap = 7, DefaultSearch = 28;
            private readonly int gap, columns, rows;
            private readonly Vector[] field;

            public PatchFlow(byte[] from, byte[] to, Pose fromPose, Pose toPose, int gap = DefaultGap, int defaultSearch = DefaultSearch)
            {
                this.gap = gap;
                columns = Width / gap + 1;
                rows = Height / gap + 1;
                var a = Features(from); var b = Features(to);
                int[] fromJoints, toJoints;
                Landmarks.TryGetValue(fromPose, out fromJoints);
                Landmarks.TryGetValue(toPose, out toJoints);
                bool guided = fromJoints != null && toJoints != null;
                var vectors = new Vector[columns * rows];
                var weight = new int[vectors.Length];
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                    {
                        int x = column * gap, y = row * gap, at = row * columns + column;
                        int energy = 0;
                        for (int j = -4; j <= 4; j += 2)
                            for (int i = -4; i <= 4; i += 2) energy += Value(a, x + i, y + j) >> 8;
                        if (energy < 200) continue;
                        weight[at] = energy;
                        Vector expected = guided ? Estimate(fromJoints, toJoints, x, y) : new Vector();
                        int expectedX = (int)Math.Round(expected.X), expectedY = (int)Math.Round(expected.Y);
                        int search = guided ? 16 : defaultSearch;
                        int constraint = guided ? 112 : 6;
                        int bestX = 0, bestY = 0, best = Int32.MaxValue;
                        for (int dy = expectedY - search; dy <= expectedY + search; dy += 4)
                            for (int dx = expectedX - search; dx <= expectedX + search; dx += 4)
                                Consider(a, b, x, y, dx, dy, expectedX, expectedY, constraint, ref bestX, ref bestY, ref best);
                        int coarseX = bestX, coarseY = bestY;
                        for (int dy = coarseY - 3; dy <= coarseY + 3; dy++)
                            for (int dx = coarseX - 3; dx <= coarseX + 3; dx++)
                                Consider(a, b, x, y, dx, dy, expectedX, expectedY, constraint, ref bestX, ref bestY, ref best);
                        vectors[at] = guided ? new Vector(bestX, bestY) * .77 + expected * .23 : new Vector(bestX, bestY);
                    }
                field = new Vector[vectors.Length];
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                    {
                        int at = row * columns + column;
                        Vector sum = new Vector();
                        int total = 0;
                        for (int j = Math.Max(0, row - 2); j <= Math.Min(rows - 1, row + 2); j++)
                            for (int i = Math.Max(0, column - 2); i <= Math.Min(columns - 1, column + 2); i++)
                            {
                                int n = j * columns + i;
                                int importance = weight[n] * (7 - 2 * (Math.Abs(i - column) + Math.Abs(j - row)));
                                if (importance <= 0) continue;
                                sum += vectors[n] * importance;
                                total += importance;
                            }
                        field[at] = total > 0 ? sum / total : new Vector();
                    }
            }

            private static Vector Estimate(int[] a, int[] b, int x, int y)
            {
                Vector sum = new Vector();
                double total = 0;
                for (int i = 0; i < a.Length; i += 2)
                {
                    int dx = x - a[i], dy = y - a[i + 1];
                    double falloff = dx * dx + dy * dy + 65;
                    double weight = 1 / (falloff * falloff);
                    sum += new Vector(b[i] - a[i], b[i + 1] - a[i + 1]) * weight;
                    total += weight;
                }
                return sum / total;
            }

            private static void Consider(int[] a, int[] b, int x, int y, int dx, int dy, int expectedX, int expectedY, int constraint, ref int bestX, ref int bestY, ref int best)
            {
                int shiftX = dx - expectedX, shiftY = dy - expectedY;
                int cost = constraint * (shiftX * shiftX + shiftY * shiftY);
                for (int j = -4; j <= 4; j += 2)
                    for (int i = -4; i <= 4; i += 2)
                    {
                        int p = Value(a, x + i, y + j), q = Value(b, x + i + dx, y + j + dy);
                        int opacity = (p >> 8) - (q >> 8), light = (p & 255) - (q & 255);
                        cost += opacity * opacity / 2 + light * light;
                    }
                if (cost < best) { best = cost; bestX = dx; bestY = dy; }
            }

            private static int[] Features(byte[] pixels)
            {
                var values = new int[Width * Height];
                for (int i = 0; i < values.Length; i++)
                {
                    int offset = i * 4;
                    values[i] = (pixels[offset + 3] << 8) | ((pixels[offset] + 2 * pixels[offset + 1] + pixels[offset + 2]) >> 2);
                }
                return values;
            }

            private static int Value(int[] values, int x, int y)
            {
                return (uint)x < Width && (uint)y < Height ? values[y * Width + x] : 0;
            }

            public Vector At(double x, double y)
            {
                double column = Math.Max(0, Math.Min(columns - 1.001, x / gap));
                double row = Math.Max(0, Math.Min(rows - 1.001, y / gap));
                int i = (int)column, j = (int)row;
                double u = column - i, v = row - j;
                int index = j * columns + i;
                return (field[index] * (1 - u) + field[index + 1] * u) * (1 - v) +
                    (field[index + columns] * (1 - u) + field[index + columns + 1] * u) * v;
            }
        }
    }
}
