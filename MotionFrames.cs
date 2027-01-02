using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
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
        private const int StandingCacheCap = 4;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minSize, IntPtr maxSize);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetProcessHeap();
        [DllImport("kernel32.dll")]
        private static extern uint GetProcessHeaps(uint numberOfHeaps, IntPtr[] processHeaps);
        [DllImport("kernel32.dll")]
        private static extern UIntPtr HeapCompact(IntPtr hHeap, uint dwFlags);

        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double Now { get { return clock.Elapsed.TotalSeconds; } }

        private byte[] standingIdleCrop, standingInhaleCrop, standingScratch;
        private int standingCropLeft, standingCropTop, standingCropW, standingCropH;
        private struct BreathTap { public int Dst; public short Bx, By; public float ChestY, HairX, HairY, PaintBase; }
        private BreathTap[] standingTaps;
        private int standingTapMinY, standingTapMaxY;
        private readonly double[] breathPixelBuf = new double[4], breathPaintedBuf = new double[4];
        private WriteableBitmap standingLiveWb;
        private DrawingImage standingLiveDrawing;
        private DrawingImage standingBlinkLiveDrawing;
        private ImageDrawing standingBlinkEyeImg, standingBlinkBodyImg;
        private int standingLiveFrame = -1;
        private readonly int[] standingCacheKeys = new int[StandingCacheCap];
        private readonly DrawingImage[] standingCacheImgs = new DrawingImage[StandingCacheCap];
        private int standingCacheCursor;
        private readonly int[] blinkCacheKeys = new int[StandingCacheCap];
        private readonly DrawingImage[] blinkCacheImgs = new DrawingImage[StandingCacheCap];
        private int blinkCacheCursor;
        private double standingLastUsed;

        internal MotionPack Pack { get; private set; }
        private readonly HashSet<string> transitionKeys = new HashSet<string>(StringComparer.Ordinal);
        private DrawingImage walkNeutral;
        private DrawingImage[] walkIntro;
        private DrawingImage[] walking;
        private double walkLastUsed;

        private MotionCodec.StreamingClip patStream;
        private MotionCodec.StreamingClip shyStream;
        private double patLastUsed, shyLastUsed;
        private readonly Dictionary<string, MotionCodec.StreamingClip> streamClips = new Dictionary<string, MotionCodec.StreamingClip>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> streamClipsLastUsed = new Dictionary<string, double>(StringComparer.Ordinal);

        private readonly Dictionary<Pose, SeatedIdleMotion> seatedIdle = new Dictionary<Pose, SeatedIdleMotion>();
        private readonly Dictionary<Pose, double> seatedIdleLastUsed = new Dictionary<Pose, double>();
        private readonly Dictionary<string, DrawingImage[]> transitions = new Dictionary<string, DrawingImage[]>();
        private readonly Dictionary<string, double> transitionsLastUsed = new Dictionary<string, double>();
        private readonly Dictionary<Pose, DrawingImage> stills = new Dictionary<Pose, DrawingImage>();
        private readonly Dictionary<Pose, double> stillsLastUsed = new Dictionary<Pose, double>();
        private readonly Dictionary<string, DrawingImage[]> restSequences = new Dictionary<string, DrawingImage[]>();
        private readonly Dictionary<string, double> restSeqLastUsed = new Dictionary<string, double>();
        private readonly Dictionary<Pose, Rect> seatedBounds = new Dictionary<Pose, Rect>();
        private readonly Dictionary<Pose, Rect> restBounds = new Dictionary<Pose, Rect>();
        private Rect[] floorClearance;
        private SleepMotion sleep;
        private double sleepLastUsed;
        private double lastTrimTime = -100;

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
            return a == b || UsesCompleteDrawing(a, b) || transitionKeys.Contains(Key(a, b)) || transitionKeys.Contains(Key(b, a));
        }

        private DrawingImage GetStill(Pose pose)
        {
            DrawingImage img;
            if (stills.TryGetValue(pose, out img))
            {
                if (pose != Pose.Idle) stillsLastUsed[pose] = Now;
                return img;
            }
            if (pose == Pose.Lie)
                img = sleep != null ? sleep.Rest : SleepMotion.LoadRestOnly(Pack);
            else
                img = MotionCodec.DecodeAllDrawings(Pack, "still/" + pose)[0];
            stills[pose] = img;
            if (pose != Pose.Idle) stillsLastUsed[pose] = Now;
            return img;
        }

        private DrawingImage[] GetTransition(string key)
        {
            DrawingImage[] frames;
            if (!transitions.TryGetValue(key, out frames))
            {
                frames = MotionCodec.DecodeAllDrawings(Pack, "trans/" + key);
                transitions[key] = frames;
            }
            transitionsLastUsed[key] = Now;
            return frames;
        }

        private DrawingImage[] GetRestSequence(string clip)
        {
            DrawingImage[] frames;
            if (!restSequences.TryGetValue(clip, out frames))
            {
                frames = MotionCodec.DecodeAllDrawings(Pack, "seated/" + clip);
                restSequences[clip] = frames;
            }
            restSeqLastUsed[clip] = Now;
            return frames;
        }

        private DrawingImage GetStreamedRestFrame(string clip, int index)
        {
            MotionCodec.StreamingClip sc;
            if (!streamClips.TryGetValue(clip, out sc))
            {
                sc = new MotionCodec.StreamingClip(Pack, "seated/" + clip);
                streamClips[clip] = sc;
            }
            streamClipsLastUsed[clip] = Now;
            return sc.GetFrameLive(index);
        }

        private SeatedIdleMotion GetSeatedIdle(Pose pose)
        {
            SeatedIdleMotion idle;
            if (!seatedIdle.TryGetValue(pose, out idle))
            {
                if (pose == Pose.SitSide)
                {
                    var kicks = MotionCodec.DecodeAllDrawings(Pack, "seated/Kick-SitSide");
                    var blinks = MotionCodec.DecodeAllDrawings(Pack, "seated/Blink-SitSide");
                    idle = new SeatedIdleMotion(Pose.SitSide, GetStill(Pose.SitSide), kicks, blinks);
                }
                else if (pose == Pose.SitFront)
                {
                    var blinks = MotionCodec.DecodeAllDrawings(Pack, "seated/idle-SitFront");
                    idle = new SeatedIdleMotion(Pose.SitFront, GetStill(Pose.SitFront), new DrawingImage[0], blinks);
                }
                else
                {
                    var blinks = MotionCodec.DecodeAllDrawings(Pack, "seated/Blink-Sit");
                    idle = new SeatedIdleMotion(Pose.Sit, GetStill(Pose.Sit), new DrawingImage[0], blinks);
                }
                seatedIdle[pose] = idle;
            }
            seatedIdleLastUsed[pose] = Now;
            return idle;
        }

        private SleepMotion GetSleep()
        {
            if (sleep == null)
                sleep = new SleepMotion(Pack, GetStill(Pose.Lie));
            sleepLastUsed = Now;
            return sleep;
        }

        private void EnsureWalkLoaded()
        {
            if (walking == null) walking = MotionCodec.DecodeAllDrawings(Pack, "stride");
            if (walkIntro == null) walkIntro = MotionCodec.DecodeAllDrawings(Pack, "walk-intro");
            walkLastUsed = Now;
        }

        public int Validate()
        {
            int total = 0;
            foreach (Pose pose in Enum.GetValues(typeof(Pose)))
            {
                if (GetStill(pose) == null) throw new InvalidDataException("Missing key drawing " + pose);
                total++;
            }
            var countedTrans = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in Pairs())
            {
                for (int i = 1; i < Steps; i++)
                    if (At(pair.Item1, pair.Item2, i / (double)Steps) == null)
                        throw new InvalidDataException("Incomplete transition " + Key(pair.Item1, pair.Item2));
                string k1 = Key(pair.Item1, pair.Item2), k2 = Key(pair.Item2, pair.Item1);
                if (!UsesCompleteDrawing(pair.Item1, pair.Item2) && countedTrans.Add(transitionKeys.Contains(k1) ? k1 : k2))
                    total += Steps - 1;
            }
            ValidateWalkDrawings();
            total += WalkFrames + 1;

            var patAll = new DrawingImage[PatFrames];
            for (int i = 0; i < PatFrames; i++) patAll[i] = patStream.GetFrame(i);
            PatCycle.Validate(patAll);
            total += PatFrames;

            var shyAll = new DrawingImage[ShyFrames];
            for (int i = 0; i < ShyFrames; i++) shyAll[i] = shyStream.GetFrame(i);
            ShyCycle.Validate(shyAll);
            total += ShyFrames;

            foreach (string name in SeatArtwork.ClipNames)
            {
                var frames = GetRestSequence(name);
                if (frames.Length != SeatArtwork.FrameCount(name) || frames.Any(frame => frame == null))
                    throw new InvalidDataException("Incomplete seated animation " + name);
                total += frames.Length;
            }
            var pr = GetRestSequence("party-rise");
            if (pr.Length != 2 || pr.Any(f => f == null)) throw new InvalidDataException("Incomplete party-rise");
            total += pr.Length;
            var fr = GetRestSequence("floor-redraw");
            if (fr.Length != 13 || fr.Any(f => f == null)) throw new InvalidDataException("Incomplete floor-redraw");
            total += fr.Length;
            foreach (var pose in SeatPoses)
            {
                var sr = GetRestSequence("seat-recline-" + pose);
                if (sr.Length != 20 || sr.Any(f => f == null)) throw new InvalidDataException("Incomplete seat-recline-" + pose);
                total += sr.Length;
            }
            // Validate SleepMotion & release temporary validation caches so post-Validate RAM stays lean.
            if (GetSleep().Rest == null) throw new InvalidDataException("Incomplete sleep motion");
            EvictAll(false);
            return total;
        }

        private void ValidateWalkDrawings()
        {
            EnsureWalkLoaded();
            WalkCycle.Validate(walking);
            if (walkIntro.Any(frame => frame == null)) throw new InvalidDataException("Missing walk intro frame");
            if (walkNeutral == null) throw new InvalidDataException("Missing neutral walk drawing");
            for (int i = 0; i < Walk.Length; i++)
            {
                var pose = Walk[i];
                var bounds = VisibleBounds(GetStill(pose));
                if (Math.Abs(bounds.Bottom - AnchorY) > 3.5 || bounds.Height < 135)
                    throw new InvalidDataException("Unregistered walk drawing " + pose);
            }
            var allPoses = (Pose[])Enum.GetValues(typeof(Pose));
            foreach (var from in allPoses)
            foreach (var to in allPoses)
            {
                if (!UsesWalkDrawing(from, to)) continue;
                if (transitionKeys.Contains(Key(from, to))) throw new InvalidDataException("Unexpected gait morph " + Key(from, to));
                for (int frame = 0; frame <= 120; frame++)
                    if (At(from, to, frame / 120d) != GetStill(frame < 60 ? from : to))
                        throw new InvalidDataException("Gait must use a complete drawing: " + Key(from, to));
            }
        }

        public DrawingImage PatAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * PatCycle.Fps);
            if (frame >= PatFrames) frame = PatFrames - 1;
            patLastUsed = Now;
            return patStream.GetFrame(frame);
        }

        public DrawingImage PatLiveAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * PatCycle.Fps);
            if (frame >= PatFrames) frame = PatFrames - 1;
            patLastUsed = Now;
            return patStream.GetFrameLive(frame);
        }

        public DrawingImage ShyAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * ShyCycle.Fps);
            if (frame >= ShyFrames) frame = ShyFrames - 1;
            shyLastUsed = Now;
            return shyStream.GetFrame(frame);
        }

        public DrawingImage ShyLiveAt(double elapsed)
        {
            int frame = (int)Math.Floor(Math.Max(0, elapsed) * ShyCycle.Fps);
            if (frame >= ShyFrames) frame = ShyFrames - 1;
            shyLastUsed = Now;
            return shyStream.GetFrameLive(frame);
        }

        public DrawingImage WalkingAt(double cycles, double strength)
        {
            if (strength <= 0) return walkNeutral;
            EnsureWalkLoaded();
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
            var frames = GetRestSequence("entry-" + pose);
            int index = (int)(Math.Max(0, progress) * frames.Length);
            return index < frames.Length ? frames[index] : GetStill(pose);
        }

        // Turn while the knees are still bent. The walking pivot bends them again.
        internal DrawingImage PartyRiseAt(Pose pose, double progress)
        {
            if (progress < .64) return SeatEntryAt(pose,1-progress/.96);
            var pr = GetRestSequence("party-rise");
            if (progress < .76) return pr[1];
            return pr[0];
        }

        public DrawingImage UprightTurnAt(double progress)
        {
            double normalized = Math.Max(0, Math.Min(1, progress / .28));
            return CelAt(GetRestSequence("upright-turn"), normalized);
        }

        public DrawingImage At(Pose a, Pose b, double t)
        {
            if (UsesCompleteDrawing(a, b)) return GetStill(t < .5 ? a : b);
            int frame = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * Steps);
            if (a == b || frame == 0) return GetStill(a);
            if (frame == Steps) return GetStill(b);
            string k1 = Key(a, b);
            if (transitionKeys.Contains(k1)) return GetTransition(k1)[frame - 1];
            string k2 = Key(b, a);
            if (transitionKeys.Contains(k2)) return GetTransition(k2)[Steps - frame - 1];
            throw new InvalidDataException("Missing motion " + k1);
        }

        public DrawingImage StandingAt(double time, double blink)
        {
            standingLastUsed = Now;
            double phase = Math.Max(0, time) % StandingPeriod;
            int frame = (int)(phase * StandingFrames / StandingPeriod);
            DrawingImage body = null;
            if (frame == 0) body = stills[Pose.Idle];
            else
            {
                for (int i = 0; i < StandingCacheCap; i++)
                    if (standingCacheKeys[i] == frame && standingCacheImgs[i] != null) { body = standingCacheImgs[i]; break; }
                if (body == null)
                {
                    double ft = frame * StandingPeriod / StandingFrames;
                    double chest = StandingBreath(ft);
                    double hair = StandingBreath(ft - .30);
                    if (chest <= 0 && hair <= 0) body = stills[Pose.Idle];
                    else
                    {
                        EnsureStandingBuffers();
                        StandingBreathCropped(standingIdleCrop, standingInhaleCrop, standingScratch, standingTaps,
                            standingCropW, standingCropH, standingTapMinY, standingTapMaxY, chest, hair,
                            breathPixelBuf, breathPaintedBuf, true);
                        var bmp = BitmapSource.Create(standingCropW, standingCropH, 96 * IdleDensity, 96 * IdleDensity,
                            PixelFormats.Pbgra32, null, standingScratch, standingCropW * 4);
                        bmp.Freeze();
                        body = Drawing(bmp, new Rect(standingCropLeft / (double)IdleDensity, standingCropTop / (double)IdleDensity,
                            bmp.Width, bmp.Height));
                    }
                    standingCacheKeys[standingCacheCursor] = frame;
                    standingCacheImgs[standingCacheCursor] = body;
                    standingCacheCursor = (standingCacheCursor + 1) % StandingCacheCap;
                }
            }
            int eye = (int)Math.Round(blink * Steps);
            if (eye == 0) return body;
            int bk = (frame << 4) | eye;
            for (int i = 0; i < StandingCacheCap; i++)
                if (blinkCacheKeys[i] == bk && blinkCacheImgs[i] != null) return blinkCacheImgs[i];
            var eyes = At(Pose.Idle, Pose.IdleBlink, blink);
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
            var result = new DrawingImage(drawing);
            result.Freeze();
            blinkCacheKeys[blinkCacheCursor] = bk;
            blinkCacheImgs[blinkCacheCursor] = result;
            blinkCacheCursor = (blinkCacheCursor + 1) % StandingCacheCap;
            return result;
        }

        private void EnsureStandingBuffers()
        {
            if (standingScratch == null)
            {
                standingScratch = new byte[standingIdleCrop.Length];
                Buffer.BlockCopy(standingIdleCrop, 0, standingScratch, 0, standingIdleCrop.Length);
            }
            if (standingTaps == null)
                standingTaps = BuildStandingTaps(standingCropLeft, standingCropTop, standingCropW, standingCropH,
                    out standingTapMinY, out standingTapMaxY);
        }

        // Zero-WIC-allocation standing breathing + blinking for interactive desktop rendering.
        public DrawingImage StandingLiveAt(double time, double blink)
        {
            standingLastUsed = Now;
            double phase = Math.Max(0, time) % StandingPeriod;
            int frame = (int)(phase * StandingFrames / StandingPeriod);
            DrawingImage body;
            if (frame == 0)
            {
                body = stills[Pose.Idle];
            }
            else
            {
                double ft = frame * StandingPeriod / StandingFrames;
                double chest = StandingBreath(ft);
                double hair = StandingBreath(ft - .30);
                if (chest <= 0 && hair <= 0)
                {
                    body = stills[Pose.Idle];
                }
                else
                {
                    EnsureStandingBuffers();
                    if (standingLiveWb == null)
                    {
                        standingLiveWb = new WriteableBitmap(standingCropW, standingCropH, 96 * IdleDensity, 96 * IdleDensity,
                            PixelFormats.Pbgra32, null);
                        standingLiveWb.WritePixels(new Int32Rect(0, 0, standingCropW, standingCropH),
                            standingIdleCrop, standingCropW * 4, 0);
                        var group = new DrawingGroup();
                        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
                        using (var dc = group.Open())
                        {
                            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Width, Height));
                            dc.DrawImage(standingLiveWb, new Rect(
                                standingCropLeft / (double)IdleDensity, standingCropTop / (double)IdleDensity,
                                standingLiveWb.Width, standingLiveWb.Height));
                        }
                        standingLiveDrawing = new DrawingImage(group);
                        standingLiveFrame = -1;
                    }
                    if (standingLiveFrame != frame)
                    {
                        StandingBreathCropped(standingIdleCrop, standingInhaleCrop, standingScratch, standingTaps,
                            standingCropW, standingCropH, standingTapMinY, standingTapMaxY, chest, hair,
                            breathPixelBuf, breathPaintedBuf, false);
                        int stride = standingCropW * 4;
                        int dirtyH = standingTapMaxY - standingTapMinY + 1;
                        standingLiveWb.WritePixels(new Int32Rect(0, standingTapMinY, standingCropW, dirtyH),
                            standingScratch, stride, standingTapMinY * stride);
                        standingLiveFrame = frame;
                    }
                    body = standingLiveDrawing;
                }
            }
            int eye = (int)Math.Round(blink * Steps);
            if (eye == 0) return body;

            var eyes = At(Pose.Idle, Pose.IdleBlink, blink);
            if (standingBlinkLiveDrawing == null)
            {
                var canvas = new Rect(0, 0, Width, Height);
                standingBlinkEyeImg = new ImageDrawing(eyes, canvas);
                standingBlinkBodyImg = new ImageDrawing(body, canvas);
                var eyeGroup = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, Width, StandingEyeBoundary)) };
                eyeGroup.Children.Add(standingBlinkEyeImg);
                var bodyGroup = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, StandingEyeBoundary, Width, Height - StandingEyeBoundary)) };
                bodyGroup.Children.Add(standingBlinkBodyImg);
                var rootGroup = new DrawingGroup();
                rootGroup.Children.Add(eyeGroup);
                rootGroup.Children.Add(bodyGroup);
                standingBlinkLiveDrawing = new DrawingImage(rootGroup);
            }
            else
            {
                if (standingBlinkEyeImg.ImageSource != eyes) standingBlinkEyeImg.ImageSource = eyes;
                if (standingBlinkBodyImg.ImageSource != body) standingBlinkBodyImg.ImageSource = body;
            }
            return standingBlinkLiveDrawing;
        }

        public DrawingImage SeatedLiveAt(Pose pose, SeatedRest rest)
        {
            if (rest.Recline == 1)
                return GetSleep().AtLive(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow);
            if (pose != Pose.Lie && rest.Recline == 0)
                return GetSeatedIdle(pose).AtLive(rest.Gesture, rest.Accent, rest.AccentProgress, rest.BreathStrength);
            if (pose == Pose.Lie || rest.Recline >= 1) return GetStill(Pose.Lie);
            if (rest.Recline > 0)
            {
                int idx = (int)Math.Round(rest.Recline * 21);
                if (idx <= 0) return GetStill(pose);
                if (idx >= 21) return GetStill(Pose.Lie);
                return GetStreamedRestFrame("seat-recline-" + pose, idx - 1);
            }
            return RestingAt(pose, rest.Recline, rest.Gesture, rest.Accent, rest.AccentProgress);
        }

        public DrawingImage FloorSleepLiveAt(SeatedRest rest)
        {
            if (rest.Recline == 1)
                return GetSleep().AtLive(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow);
            int step = FloorStep(rest.Recline);
            if (step == 0) return stills[Pose.Idle];
            if (step >= floorClearance.Length - 1) return GetStill(Pose.Lie);
            return GetStreamedRestFrame("floor-redraw", step - 1);
        }

        public Rect SeatedBounds(Pose pose = Pose.Sit) { return seatedBounds[pose]; }

        public Rect RestingBounds(Pose pose) { return restBounds[pose]; }

        public DrawingImage SeatedAt(Pose pose, SeatedRest rest)
        {
            if (rest.Recline == 1)
                return GetSleep().At(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow);
            if (pose != Pose.Lie && rest.Recline == 0)
                return GetSeatedIdle(pose).At(rest.Gesture, rest.Accent, rest.AccentProgress, rest.BreathStrength);
            return RestingAt(pose, rest.Recline, rest.Gesture, rest.Accent, rest.AccentProgress);
        }

        public DrawingImage SeatBracingAt(Pose pose, SeatedRest rest, double progress)
        {
            double accentEnd = rest.Accent == SeatGesture.Kick ? Math.Min(1, (Math.Floor(rest.AccentProgress * 3) + 1) / 3) : 1;
            double accentProgress = rest.AccentProgress + (accentEnd - rest.AccentProgress) * progress;
            return GetSeatedIdle(pose).At(rest.Gesture, rest.Accent, accentProgress, rest.BreathStrength * (1 - progress));
        }

        private static DrawingImage CelAt(DrawingImage[] frames, double progress)
        {
            return frames[(int)Math.Round(progress * (frames.Length - 1))];
        }

        public DrawingImage RestingAt(Pose pose, double recline, double gesture,
            SeatGesture accent = SeatGesture.None, double accentProgress = 0)
        {
            if (pose == Pose.Lie || recline >= 1) return GetStill(Pose.Lie);
            if (recline > 0)
            {
                var sr = GetRestSequence("seat-recline-" + pose);
                int idx = (int)Math.Round(recline * 21);
                if (idx <= 0) return GetStill(pose);
                if (idx >= 21) return GetStill(Pose.Lie);
                return sr[idx - 1];
            }
            return GetSeatedIdle(pose).At(gesture, accent, accentProgress, 1);
        }

        public DrawingImage FloorSleepAt(SeatedRest rest)
        {
            return rest.Recline == 1 ? GetSleep().At(rest.SleepSeconds, rest.SleepBlend, rest.Tuck, rest.HairFollow)
                : FloorRestingAt(rest.Recline);
        }

        public DrawingImage FloorRestingAt(double progress)
        {
            int step = FloorStep(progress);
            if (step == 0) return stills[Pose.Idle];
            if (step >= floorClearance.Length - 1) return GetStill(Pose.Lie);
            return GetRestSequence("floor-redraw")[step - 1];
        }

        public Rect FloorClearanceAt(double progress) { return floorClearance[FloorStep(progress)]; }

        private int FloorStep(double progress) { return (int)Math.Round(progress * (floorClearance.Length - 1)); }

        public bool EvictIdle(double nowOverride = -1)
        {
            double now = nowOverride >= 0 ? nowOverride : Now;
            bool freed = false;
            const double streamTtl = 6.0;
            const double clipTtl = 15.0;
            const double stillTtl = 25.0;

            if (patStream != null && patStream.IsLoaded && now - patLastUsed >= streamTtl)
            { patStream.Release(); freed = true; }
            if (shyStream != null && shyStream.IsLoaded && now - shyLastUsed >= streamTtl)
            { shyStream.Release(); freed = true; }
            if (streamClips.Count > 0)
            {
                foreach (var key in streamClips.Keys.ToArray())
                {
                    var sc = streamClips[key];
                    double last;
                    if (sc.IsLoaded && (!streamClipsLastUsed.TryGetValue(key, out last) || now - last >= streamTtl))
                    { sc.Release(); freed = true; }
                }
            }
            if ((walking != null || walkIntro != null) && now - walkLastUsed >= clipTtl)
            { walking = null; walkIntro = null; freed = true; }
            if (sleep != null && now - sleepLastUsed >= clipTtl)
            { sleep = null; freed = true; }

            if (now - standingLastUsed >= clipTtl)
            {
                if (standingTaps != null || standingLiveWb != null)
                {
                    standingTaps = null; standingScratch = null;
                    standingLiveWb = null; standingLiveDrawing = null;
                    standingBlinkLiveDrawing = null; standingBlinkEyeImg = null; standingBlinkBodyImg = null;
                    standingLiveFrame = -1;
                    freed = true;
                }
                for (int i = 0; i < StandingCacheCap; i++)
                {
                    if (standingCacheImgs[i] != null) { standingCacheImgs[i] = null; standingCacheKeys[i] = -1; freed = true; }
                    if (blinkCacheImgs[i] != null) { blinkCacheImgs[i] = null; blinkCacheKeys[i] = -1; freed = true; }
                }
            }

            if (restSequences.Count > 0)
            {
                foreach (var key in restSequences.Keys.ToArray())
                {
                    double last;
                    if (!restSeqLastUsed.TryGetValue(key, out last) || now - last >= clipTtl)
                    { restSequences.Remove(key); restSeqLastUsed.Remove(key); freed = true; }
                }
            }
            if (seatedIdle.Count > 0)
            {
                foreach (var key in seatedIdle.Keys.ToArray())
                {
                    double last;
                    if (!seatedIdleLastUsed.TryGetValue(key, out last) || now - last >= clipTtl)
                    { seatedIdle.Remove(key); seatedIdleLastUsed.Remove(key); freed = true; }
                }
            }
            if (transitions.Count > 0)
            {
                foreach (var key in transitions.Keys.ToArray())
                {
                    double last;
                    if (!transitionsLastUsed.TryGetValue(key, out last) || now - last >= clipTtl)
                    { transitions.Remove(key); transitionsLastUsed.Remove(key); freed = true; }
                }
            }
            if (stills.Count > 1)
            {
                foreach (var key in stills.Keys.ToArray())
                {
                    if (key == Pose.Idle) continue;
                    double last;
                    if (!stillsLastUsed.TryGetValue(key, out last) || now - last >= stillTtl)
                    { stills.Remove(key); stillsLastUsed.Remove(key); freed = true; }
                }
            }

            if (freed && (nowOverride >= 0 || now - lastTrimTime >= 10.0))
            {
                lastTrimTime = now;
                TrimMemory();
            }
            else if (!freed && nowOverride < 0 && now - lastTrimTime >= 45.0 && GC.GetTotalMemory(false) > 8 * 1024 * 1024)
            {
                lastTrimTime = now;
                TrimMemory();
            }
            return freed;
        }

        internal void EvictAll(bool trim = true)
        {
            if (patStream != null) patStream.Release();
            if (shyStream != null) shyStream.Release();
            foreach (var sc in streamClips.Values) sc.Release();
            walking = null;
            walkIntro = null;
            if (sleep != null) { sleep.ReleaseTransient(); sleep = null; }
            standingTaps = null; standingScratch = null;
            standingLiveWb = null; standingLiveDrawing = null;
            standingBlinkLiveDrawing = null; standingBlinkEyeImg = null; standingBlinkBodyImg = null;
            standingLiveFrame = -1;
            restSequences.Clear(); restSeqLastUsed.Clear();
            seatedIdle.Clear(); seatedIdleLastUsed.Clear();
            transitions.Clear(); transitionsLastUsed.Clear();
            foreach (var key in stills.Keys.ToArray())
                if (key != Pose.Idle) stills.Remove(key);
            stillsLastUsed.Clear();
            for (int i = 0; i < StandingCacheCap; i++)
            {
                standingCacheImgs[i] = null; standingCacheKeys[i] = -1;
                blinkCacheImgs[i] = null; blinkCacheKeys[i] = -1;
            }
            if (trim) TrimMemory();
        }

        internal static void TrimMemory()
        {
            // Blocking two-pass GC with LOH compaction genuinely compacts LOH and runs native WIC/COM finalizers
            // (unlike blocking:false Background GC, which ignores LOH compaction in .NET 4.x).
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            try
            {
                uint count = GetProcessHeaps(0, null);
                if (count > 0 && count <= 64)
                {
                    var heaps = new IntPtr[count];
                    uint got = GetProcessHeaps(count, heaps);
                    for (uint i = 0; i < got; i++) HeapCompact(heaps[i], 0);
                }
                else HeapCompact(GetProcessHeap(), 0);
            }
            catch { }
            try { SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); }
            catch { }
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
            var entries = new List<KeyValuePair<string, byte[]>>();
            Action<string, byte[]> add = (name, data) => entries.Add(new KeyValuePair<string, byte[]>(name, data));

            foreach (var item in art)
            {
                if (item.Key == Pose.Idle) continue; // Pose.Idle comes from standing/base[0]
                bool keepExactCanvas = Array.IndexOf(SeatPoses, item.Key) >= 0;
                add("still/" + item.Key, MotionCodec.EncodeBitmaps(
                    new[] { item.Value.Image }, new[] { SpriteBounds(item.Value) }, !keepExactCanvas, false));
            }
            var walkFrames = WalkCycle.LoadFrames();
            add("stride", MotionCodec.EncodeBitmaps(
                walkFrames.Select(f => f.Image).ToArray(),
                walkFrames.Select(f => SpriteBounds(f)).ToArray(), true, true, 16));
            var patFrames = PatCycle.LoadFrames();
            add("pat", MotionCodec.EncodeBitmaps(
                patFrames.Select(f => f.Image).ToArray(),
                patFrames.Select(f => SpriteBounds(f)).ToArray(), true, true, 16));
            var shyFrames = ShyCycle.LoadFrames();
            add("shy", MotionCodec.EncodeBitmaps(
                shyFrames.Select(f => f.Image).ToArray(),
                shyFrames.Select(f => SpriteBounds(f)).ToArray(), true, true, 16));

            // Bake 2 crisp single-cel intro frames.
            var walk0Hi = Raster(walkFrames[0], IdleDensity);
            add("walk-intro", EncodeRawClip(new[] {
                EaseWalkHair(idlePixels, 1.0, IdleDensity),
                EaseWalkHair(walk0Hi, -1.0, IdleDensity)
            }, IdleDensity, true));
            foreach (var pose in IdleGestures)
                add("still/" + pose, EncodeRawClip(new[] { IdleGesture(idlePixels, pose, 1) }, IdleDensity, false));

            // Embed ONLY the cropped StandingIdle + StandingInhale pair (~0.14 MB instead of 13.32 MB baked standing/0..119!).
            Rect standingCrop = SpriteBounds(art[Pose.Idle]);
            byte[] inhalePixels;
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("StandingInhale.png"))
            {
                var inhale = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                inhalePixels = Raster(inhale, SpriteBounds(art[Pose.Idle]), IdleDensity);
            }
            standingCrop.Inflate(5, 0);
            int sLeft = Math.Max(0, (int)Math.Floor(standingCrop.Left * IdleDensity));
            int sRight = Math.Min(Width * IdleDensity, (int)Math.Ceiling(standingCrop.Right * IdleDensity));
            int sTop = Math.Max(0, (int)Math.Floor(standingCrop.Top * IdleDensity));
            int sBottom = Math.Min(Height * IdleDensity, (int)Math.Ceiling(standingCrop.Bottom * IdleDensity));
            int sW = sRight - sLeft, sH = sBottom - sTop;
            var idleCropFrame = CropRawFrame(idlePixels, IdleDensity, sLeft, sTop, sW, sH);
            var inhaleCropFrame = CropRawFrame(inhalePixels, IdleDensity, sLeft, sTop, sW, sH);
            var standingBaseFrames = new[] { idleCropFrame, inhaleCropFrame };
            add("standing/base", MotionCodec.EncodeBest(standingBaseFrames, standingBaseFrames, true, 96 * IdleDensity, 96 * IdleDensity, 2));

            // Load the refined party-rise cels so waking and floor sleep stay unchanged.
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("PartyRise.png"))
            {
                var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var rise1 = new CroppedBitmap(sheet, new Int32Rect(0, 0, 512, 512));
                var rise0 = new CroppedBitmap(sheet, new Int32Rect(512, 0, 512, 512));
                rise1.Freeze(); rise0.Freeze();
                double idleH = art[Pose.Idle].Height;
                var pr = new[] {
                    Art.MatchRestPalette(new Sprite(rise1, idleH, .5, 1), 1, -3, 11),
                    Art.MatchRestPalette(new Sprite(rise0, idleH, .5, 1), 1, -3, 11)
                };
                add("seated/party-rise", MotionCodec.EncodeBitmaps(
                    pr.Select(f => f.Image).ToArray(),
                    pr.Select(f => SpriteBounds(f)).ToArray(), true, false));
            }
            // Load the 13-frame V9 rigid-registered Stand-to-Lie (floor) sheet.
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FloorRedraw.png"))
            {
                var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                const int cw = 440, cellH = 480, cropH = 468;
                double[] floorCx = { 85.0, 86.0, 84.667, 85.0, 91.0, 95.0, 100.833, 104.667, 105.667, 105.833, 106.0, 106.333, 106.333 };
                var fImgs = new BitmapSource[floorCx.Length];
                var fRects = new Rect[floorCx.Length];
                for (int k = 0; k < floorCx.Length; k++)
                {
                    var crop = new CroppedBitmap(sheet, new Int32Rect((k % 5) * cw, (k / 5) * cellH, cw, cropH));
                    crop.Freeze();
                    var cel = new Sprite(crop, cropH / 3.0, .5, 1.0);
                    Rect bounds = SpriteBounds(cel);
                    bounds.Offset(floorCx[k] - AnchorX, 0.3);
                    fImgs[k] = cel.Image;
                    fRects[k] = bounds;
                }
                add("seated/floor-redraw", MotionCodec.EncodeBitmaps(fImgs, fRects, true, true, 4));
            }
            // Load the 60-frame V16 Seat-to-Lie sheet split into 3 independent 20-frame clips (Sit / SitFront / SitSide).
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("SeatRecline.png"))
            {
                var sheet = BitmapFrame.Create(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                const int cw = 480, ch = 560;
                var bounds = new Rect(22.0, 133.0 / 3.0, cw / 3.0, ch / 3.0);
                for (int pi = 0; pi < SeatPoses.Length; pi++)
                {
                    var imgs = new BitmapSource[20];
                    var rects = new Rect[20];
                    for (int k = 0; k < 20; k++)
                    {
                        int idx = pi * 20 + k;
                        var crop = new CroppedBitmap(sheet, new Int32Rect((idx % 10) * cw, (idx / 10) * ch, cw, ch));
                        crop.Freeze();
                        imgs[k] = crop;
                        rects[k] = bounds;
                    }
                    add("seated/seat-recline-" + SeatPoses[pi], MotionCodec.EncodeBitmaps(imgs, rects, true, true, 4));
                }
            }
            // Write only the runtime-needed seated clips (preserve exact canvas for SeatedIdleMotion donors).
            foreach (string clipName in SeatArtwork.ClipNames)
            {
                if (clipName == "idle-SitFront" || clipName == "Blink-Sit")
                {
                    Sprite donor = seated[clipName][2];
                    add("seated/" + clipName, MotionCodec.EncodeBitmaps(new[] { donor.Image }, new[] { SpriteBounds(donor) }, false, false));
                    continue;
                }
                bool tightCrop = clipName.StartsWith("entry-", StringComparison.Ordinal) || clipName == "upright-turn";
                bool allowTemporal = clipName == "Kick-SitSide" || clipName == "Blink-SitSide";
                var frames = seated[clipName];
                add("seated/" + clipName, MotionCodec.EncodeBitmaps(
                    frames.Select(f => f.Image).ToArray(),
                    frames.Select(f => SpriteBounds(f)).ToArray(), tightCrop, allowTemporal, frames.Length));
            }
            var made = new HashSet<string>();
            var transKeys = new List<string>();
            foreach (var pair in Pairs())
            {
                string key = Key(pair.Item1, pair.Item2);
                if (made.Contains(Key(pair.Item2, pair.Item1)) || !made.Add(key)) continue;
                transKeys.Add(key);
                if (Array.IndexOf(IdleGestures, pair.Item2) >= 0)
                {
                    var frames = new byte[Steps - 1][];
                    for (int i = 1; i < Steps; i++) frames[i - 1] = IdleGesture(idlePixels, pair.Item2, i / (double)Steps);
                    add("trans/" + key, EncodeRawClip(frames, IdleDensity, true));
                    continue;
                }
                var a = images[pair.Item1]; var b = images[pair.Item2];
                var forward = new PatchFlow(reduced[pair.Item1], reduced[pair.Item2], pair.Item1, pair.Item2);
                var backward = new PatchFlow(reduced[pair.Item2], reduced[pair.Item1], pair.Item2, pair.Item1);
                var wFrames = new byte[Steps - 1][];
                for (int i = 1; i < Steps; i++) wFrames[i - 1] = Warp(a, b, forward, backward, i / (double)Steps);
                add("trans/" + key, EncodeRawClip(wFrames, Density, true));
            }

            // Pack SleepTuck (16 cleaned frames, keyInterval=4 for fast forward & reverse streaming seek)
            // and Party (22 used cleaned cells).
            var tuckFrames = SleepMotion.BakeTuckFrames();
            add("sleep/tuck", MotionCodec.EncodeBest(tuckFrames, tuckFrames, true, 96, 96, 4));
            byte[] partyMeta;
            byte[] partyBlob = Celebration.BakePartyFrames(out partyMeta);
            add("party/meta", partyMeta);
            add("party/cels", partyBlob);

            // Manifest metadata (includes precomputed layout bounds so startup decodes ZERO heavy clips!)
            var entryMap = entries.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var walkBounds = idleCropFrame.Bounds;
            foreach (var r in MotionCodec.ReadHeaderBounds(entryMap["stride"])) walkBounds.Union(r);
            walkBounds.Union(new Rect(Width - walkBounds.Right, walkBounds.Top, walkBounds.Width, walkBounds.Height));

            var preSeatedBounds = new Rect[SeatPoses.Length];
            var preRestBounds = new Rect[SeatPoses.Length];
            for (int pi = 0; pi < SeatPoses.Length; pi++)
            {
                var pose = SeatPoses[pi];
                var sb = SpriteBounds(art[pose]);
                var sbOffset = sb; sbOffset.Offset(-AnchorX, -AnchorY);
                preSeatedBounds[pi] = sbOffset;

                var rb = sb;
                foreach (var r in MotionCodec.ReadHeaderBounds(entryMap["seated/seat-recline-" + pose])) rb.Union(r);
                rb.Union(SleepMotion.Canvas);
                // SeatedIdleMotion padded bounds (exact formula matching SeatedIdleMotion constructor)
                double sScale = sb.Width / art[pose].Image.PixelWidth;
                int sPadW = (pose == Pose.SitSide ? seated["Kick-SitSide"][0].Image.PixelWidth : art[pose].Image.PixelWidth) + 24;
                int sPadH = art[pose].Image.PixelHeight + 24;
                rb.Union(new Rect(sb.X - 12 * sScale, sb.Y - 12 * sScale, sPadW * sScale, sPadH * sScale));
                rb.Union(SleepMotion.SleepBounds);
                rb.Offset(-AnchorX, -AnchorY);
                preRestBounds[pi] = rb;
            }

            var floorRedrawBounds = MotionCodec.ReadHeaderBounds(entryMap["seated/floor-redraw"]);
            var preFloorClearance = new Rect[floorRedrawBounds.Length + 2];
            var fOcc = idleCropFrame.Bounds;
            for (int i = 0; i < preFloorClearance.Length; i++)
            {
                if (i == 0) fOcc.Union(idleCropFrame.Bounds);
                else if (i <= floorRedrawBounds.Length) fOcc.Union(floorRedrawBounds[i - 1]);
                else { fOcc.Union(SleepMotion.Canvas); fOcc.Union(SleepMotion.SleepBounds); }
                var cur = fOcc; cur.Offset(-AnchorX, -AnchorY);
                preFloorClearance[i] = cur;
            }

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                Action<Rect> writeRect = r => { bw.Write(r.X); bw.Write(r.Y); bw.Write(r.Width); bw.Write(r.Height); };
                bw.Write(sLeft); bw.Write(sTop); bw.Write(sW); bw.Write(sH);
                writeRect(walkBounds);
                for (int pi = 0; pi < SeatPoses.Length; pi++) { writeRect(preSeatedBounds[pi]); writeRect(preRestBounds[pi]); }
                bw.Write(preFloorClearance.Length);
                for (int i = 0; i < preFloorClearance.Length; i++) writeRect(preFloorClearance[i]);
                bw.Write(transKeys.Count);
                foreach (var tk in transKeys) bw.Write(tk);
                add("manifest", ms.ToArray());
            }

            MotionPack.Write(path, entries);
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

        private static MotionClipFrame CropRawFrame(byte[] pixels, int density, int left, int top, int cw, int ch)
        {
            int fullW = Width * density;
            var outPx = new byte[cw * ch * 4];
            for (int y = 0; y < ch; y++)
                Buffer.BlockCopy(pixels, ((top + y) * fullW + left) * 4, outPx, y * cw * 4, cw * 4);
            return new MotionClipFrame(outPx, cw, ch, new Rect(left / (double)density, top / (double)density, cw / (double)density, ch / (double)density));
        }

        private static byte[] EncodeRawClip(byte[][] fullFrames, int density, bool allowTemporal)
        {
            int n = fullFrames.Length;
            int width = Width * density, height = Height * density;
            var spatial = new MotionClipFrame[n];
            int uLeft = width, uTop = height, uRight = 0, uBottom = 0;
            for (int i = 0; i < n; i++)
            {
                byte[] pixels = fullFrames[i];
                int left = width, right = 0, top = height, bottom = 0;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        if (pixels[(y * width + x) * 4 + 3] <= 3) continue;
                        if (x < left) left = x; if (x + 1 > right) right = x + 1;
                        if (y < top) top = y; if (y + 1 > bottom) bottom = y + 1;
                    }
                if (right <= left || bottom <= top) throw new InvalidDataException("Empty raw frame");
                if (left < uLeft) uLeft = left; if (right > uRight) uRight = right;
                if (top < uTop) uTop = top; if (bottom > uBottom) uBottom = bottom;
                spatial[i] = CropRawFrame(pixels, density, left, top, right - left, bottom - top);
            }
            MotionClipFrame[] temporal = null;
            if (allowTemporal && n > 1)
            {
                temporal = new MotionClipFrame[n];
                for (int i = 0; i < n; i++)
                    temporal[i] = CropRawFrame(fullFrames[i], density, uLeft, uTop, uRight - uLeft, uBottom - uTop);
            }
            return MotionCodec.EncodeBest(spatial, temporal, true, 96 * density, 96 * density, n);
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

        public static MotionFrames Load()
        {
            var bank = new MotionFrames();
            for (int i = 0; i < StandingCacheCap; i++)
                bank.standingCacheKeys[i] = bank.blinkCacheKeys[i] = -1;
            bank.Pack = MotionPack.Open("Motions.pak");

            using (var ms = new MemoryStream(bank.Pack.Read("manifest"), false))
            using (var br = new BinaryReader(ms))
            {
                Func<Rect> readRect = () => new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                bank.standingCropLeft = br.ReadInt32();
                bank.standingCropTop = br.ReadInt32();
                bank.standingCropW = br.ReadInt32();
                bank.standingCropH = br.ReadInt32();
                bank.WalkingBounds = readRect();
                for (int pi = 0; pi < SeatPoses.Length; pi++)
                {
                    bank.seatedBounds[SeatPoses[pi]] = readRect();
                    bank.restBounds[SeatPoses[pi]] = readRect();
                }
                int fc = br.ReadInt32();
                bank.floorClearance = new Rect[fc];
                for (int i = 0; i < fc; i++) bank.floorClearance[i] = readRect();
                int tc = br.ReadInt32();
                for (int i = 0; i < tc; i++) bank.transitionKeys.Add(br.ReadString());
            }

            // Decode ONLY the tiny Standing Idle + Inhale base pair at startup (~0.8 MB total, ~15 ms!).
            // Every heavy clip (Walk, Pat, Shy, Seated, Sleep, Party, Transitions) loads strictly on demand and evicts when idle.
            int sCount;
            var sRaw = MotionCodec.DecodeAllRaw(bank.Pack.Read("standing/base"), out sCount);
            if (sCount != 2) throw new InvalidDataException("Invalid standing/base");
            bank.standingIdleCrop = sRaw[0].Pixels;
            bank.standingInhaleCrop = sRaw[1].Pixels;
            var idleBmp = BitmapSource.Create(sRaw[0].Width, sRaw[0].Height, 96 * IdleDensity, 96 * IdleDensity,
                PixelFormats.Pbgra32, null, sRaw[0].Pixels, sRaw[0].Width * 4);
            idleBmp.Freeze();
            bank.stills[Pose.Idle] = Drawing(idleBmp, sRaw[0].Bounds);
            bank.walkNeutral = bank.stills[Pose.Idle];

            bank.patStream = new MotionCodec.StreamingClip(bank.Pack, "pat");
            bank.shyStream = new MotionCodec.StreamingClip(bank.Pack, "shy");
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

        private static BreathTap[] BuildStandingTaps(int cropLeft, int cropTop, int cropW, int cropH,
            out int minY, out int maxY)
        {
            int yStart = Math.Max(cropTop, (int)StandingEyeBoundary * IdleDensity);
            int yEnd = Math.Min(cropTop + cropH, 125 * IdleDensity);
            int xStart = Math.Max(cropLeft, 46 * IdleDensity);
            int xEnd = Math.Min(cropLeft + cropW, 122 * IdleDensity);
            minY = cropH; maxY = 0;
            var list = new List<BreathTap>((yEnd - yStart) * (xEnd - xStart) / 2);
            for (int y = yStart; y < yEnd; y++)
            {
                double dy = y / (double)IdleDensity;
                double tip = Ease((dy - 56) / 25) * Ease((117 - dy) / 15);
                double jacketY = Ease((dy - StandingEyeBoundary) / 11) * Ease((125 - dy) / 14);
                double liftY = jacketY * (.85 + .55 * Ease((93 - dy) / 24));
                double paintY = .12 * Ease((dy - 61) / 9) * Ease((110 - dy) / 9);
                int by = y - cropTop;
                int dstRow = by * cropW;
                for (int x = xStart; x < xEnd; x++)
                {
                    double dx = x / (double)IdleDensity;
                    double lift = liftY * Ease((dx - 68) / 13) * Ease((114 - dx) / 10);
                    double leftTail = Ease((78 - dx) / 14) * tip;
                    double rightTail = Ease((dx - 103) / 10) * tip;
                    double hairX = (2.1 * leftTail - 1.8 * rightTail) * IdleDensity;
                    double hairY = (1.75 * leftTail + 1.34 * rightTail) * IdleDensity;
                    double chestY = lift * IdleDensity;
                    double paintBase = paintY * Ease((dx - 82) / 5) * Ease((105 - dx) / 4);
                    if (chestY == 0 && hairX == 0 && hairY == 0 && paintBase == 0) continue;
                    if (by < minY) minY = by;
                    if (by > maxY) maxY = by;
                    list.Add(new BreathTap {
                        Dst = (dstRow + (x - cropLeft)) * 4,
                        Bx = (short)(x - cropLeft), By = (short)by,
                        ChestY = (float)chestY, HairX = (float)hairX, HairY = (float)hairY, PaintBase = (float)paintBase
                    });
                }
            }
            if (minY > maxY) { minY = 0; maxY = cropH - 1; }
            return list.ToArray();
        }

        private static void StandingBreathCropped(byte[] idleCrop, byte[] inhaleCrop, byte[] frame, BreathTap[] taps,
            int cropW, int cropH, int minY, int maxY, double chest, double hair,
            double[] pixel, double[] painted, bool copyFull)
        {
            int stride = cropW * 4, maxL = cropW - 1, maxT = cropH - 1;
            if (copyFull)
                Buffer.BlockCopy(idleCrop, 0, frame, 0, idleCrop.Length);
            else
                Buffer.BlockCopy(idleCrop, minY * stride, frame, minY * stride, (maxY - minY + 1) * stride);
            for (int i = 0; i < taps.Length; i++)
            {
                BreathTap tap = taps[i];
                double sx = tap.Bx + hair * tap.HairX;
                double sy = tap.By + chest * tap.ChestY + hair * tap.HairY;
                int l = (int)Math.Floor(sx), t = (int)Math.Floor(sy);
                if (l >= 0 && t >= 0 && l < maxL && t < maxT)
                {
                    double u = sx - l, v = sy - t;
                    double w00 = (1 - u) * (1 - v), w10 = u * (1 - v), w01 = (1 - u) * v, w11 = u * v;
                    int idx = t * stride + (l << 2);
                    int idx1 = idx + stride;
                    double p0 = idleCrop[idx] * w00 + idleCrop[idx + 4] * w10 + idleCrop[idx1] * w01 + idleCrop[idx1 + 4] * w11;
                    double p1 = idleCrop[idx + 1] * w00 + idleCrop[idx + 5] * w10 + idleCrop[idx1 + 1] * w01 + idleCrop[idx1 + 5] * w11;
                    double p2 = idleCrop[idx + 2] * w00 + idleCrop[idx + 6] * w10 + idleCrop[idx1 + 2] * w01 + idleCrop[idx1 + 6] * w11;
                    double p3 = idleCrop[idx + 3] * w00 + idleCrop[idx + 7] * w10 + idleCrop[idx1 + 3] * w01 + idleCrop[idx1 + 7] * w11;
                    double paintMix = chest * tap.PaintBase;
                    if (paintMix > 0 && p3 > 245)
                    {
                        double q3 = inhaleCrop[idx + 3] * w00 + inhaleCrop[idx + 7] * w10 + inhaleCrop[idx1 + 3] * w01 + inhaleCrop[idx1 + 7] * w11;
                        if (q3 > 245)
                        {
                            double q0 = inhaleCrop[idx] * w00 + inhaleCrop[idx + 4] * w10 + inhaleCrop[idx1] * w01 + inhaleCrop[idx1 + 4] * w11;
                            double q1 = inhaleCrop[idx + 1] * w00 + inhaleCrop[idx + 5] * w10 + inhaleCrop[idx1 + 1] * w01 + inhaleCrop[idx1 + 5] * w11;
                            double q2 = inhaleCrop[idx + 2] * w00 + inhaleCrop[idx + 6] * w10 + inhaleCrop[idx1 + 2] * w01 + inhaleCrop[idx1 + 6] * w11;
                            p0 += (q0 - p0) * paintMix;
                            p1 += (q1 - p1) * paintMix;
                            p2 += (q2 - p2) * paintMix;
                        }
                    }
                    int at = tap.Dst;
                    frame[at] = (byte)Math.Round(p0);
                    frame[at + 1] = (byte)Math.Round(p1);
                    frame[at + 2] = (byte)Math.Round(p2);
                    frame[at + 3] = (byte)Math.Round(p3);
                }
                else
                {
                    SampleCropped(idleCrop, cropW, cropH, sx, sy, pixel);
                    double paintMix = chest * tap.PaintBase;
                    if (paintMix > 0 && pixel[3] > 245)
                    {
                        SampleCropped(inhaleCrop, cropW, cropH, sx, sy, painted);
                        if (painted[3] > 245)
                            for (int c = 0; c < 3; c++) pixel[c] += (painted[c] - pixel[c]) * paintMix;
                    }
                    int at = tap.Dst;
                    for (int c = 0; c < 4; c++) frame[at + c] = (byte)Math.Round(pixel[c]);
                }
            }
        }

        private static void SampleCropped(byte[] crop, int cw, int ch, double x, double y, double[] values)
        {
            int l = (int)Math.Floor(x), t = (int)Math.Floor(y);
            if (l < -1 || t < -1 || l >= cw || t >= ch) { Array.Clear(values, 0, 4); return; }
            double u = x - l, v = y - t;
            if (l >= 0 && t >= 0 && l < cw - 1 && t < ch - 1)
            {
                int stride = cw * 4, index = t * stride + 4 * l;
                for (int c = 0; c < 4; c++, index++) values[c] =
                    (crop[index] * (1 - u) + crop[index + 4] * u) * (1 - v) +
                    (crop[index + stride] * (1 - u) + crop[index + stride + 4] * u) * v;
                return;
            }
            for (int c = 0; c < 4; c++)
            {
                double p00 = (l >= 0 && t >= 0) ? crop[(t * cw + l) * 4 + c] : 0;
                double p10 = (l + 1 < cw && t >= 0) ? crop[(t * cw + l + 1) * 4 + c] : 0;
                double p01 = (l >= 0 && t + 1 < ch) ? crop[((t + 1) * cw + l) * 4 + c] : 0;
                double p11 = (l + 1 < cw && t + 1 < ch) ? crop[((t + 1) * cw + l + 1) * 4 + c] : 0;
                values[c] = (p00 * (1 - u) + p10 * u) * (1 - v) + (p01 * (1 - u) + p11 * u) * v;
            }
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
