using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace IslaDesktop
{
    internal enum SeatGesture { None, Kick, Blink, Nod, Tilt }

    internal sealed class SeatedRest
    {
        public const double IdleSeconds = 30;
        public const double PreviewWait = 2.35;
        public double Recline { get; private set; }
        public double Gesture { get; private set; }
        public double SleepSeconds { get; private set; }
        public double SleepBlend { get; private set; }
        public double Tuck { get; private set; }
        public double HairFollow { get; private set; }
        private double nextTuck, tuckHold, wakeElapsed, wakeTuck, wakeBlend;
        private bool liftingHead;
        internal bool NeedsFineSleepStep
        {
            get
            {
                if (Recline != 1) return true;
                if (liftingHead || SleepBlend < 1 || (Tuck > 0 && Tuck < 1) || Math.Abs(HairFollow - Tuck) > 0.01) return true;
                double time = SleepSeconds - nextTuck;
                if (time >= -0.20 && time <= 0.74 + tuckHold + 0.88 + 0.20)
                {
                    // Stay fine-stepped right before tuck starts and right before lift starts.
                    if (time < 0.78 || time > 0.74 + tuckHold - 0.20) return true;
                }
                return false;
            }
        }
        public double BreathStrength { get; private set; }
        public SeatGesture Accent { get; private set; }
        public double AccentProgress { get; private set; }
        private const double CycleSeconds = 8.4;
        private readonly Random random;
        private double lastInput, lastFrame, velocity;
        private double nextAccent;
        private bool preview, movingDown;
        private double? previewStarted, nextBlink;

        public SeatedRest() : this(new Random()) { }

        internal SeatedRest(Random random) { this.random = random; }

        public void Reset(double now)
        {
            Recline = Gesture = velocity = 0;
            ClearSleep();
            BreathStrength = 1;
            lastInput = lastFrame = now;
            preview = movingDown = false;
            previewStarted = null;
            nextBlink = null;
            Accent = SeatGesture.None;
            AccentProgress = 0;
            ScheduleAccent(now);
        }

        private void ScheduleAccent(double now) { nextAccent = now + 3 + random.NextDouble() * 6; }

        public void Input(double now)
        {
            lastInput = now;
            preview = false;
            previewStarted = null;
        }

        public void Preview(double now)
        {
            Input(now);
            preview = true;
        }

        public void BeginFloorRest(double now)
        {
            Reset(now);
            previewStarted = now - PreviewWait;
        }

        public void Advance(double now, bool canRecline, bool sideView = false, bool floor = false)
        {
            AdvanceRest(now, canRecline, sideView, floor, false);
        }

        public void AdvanceProfile(double now, bool canRecline)
        {
            AdvanceRest(now, canRecline, true, false, true);
        }

        public void AdvanceQuarter(double now, bool canRecline)
        {
            AdvanceRest(now, canRecline, true, false, true, breathSeconds: 3.6);
        }

        public void AdvanceFront(double now, bool canRecline)
        {
            AdvanceRest(now, canRecline, true, false, true, true);
        }

        private void AdvanceRest(double now, bool canRecline, bool sideView, bool floor, bool profile, bool front = false,
            double breathSeconds = SeatedIdleMotion.BreathSeconds)
        {
            if (preview && Recline == 0 && !previewStarted.HasValue)
            {
                previewStarted = now;
                if (!sideView && !floor && (Gesture < .09 || Gesture >= .92)) Gesture = .20;
            }
            bool drowsy = (canRecline && now - lastInput >= IdleSeconds) ||
                (previewStarted.HasValue && now - previewStarted.Value >= PreviewWait);
            // Keep the elapsed time on ordinary frames, including high-refresh displays and paced sleep ticks (<=150ms).
            // A wake-up (drowsy == false) or stalled render (>150ms) always clamps to 1/30s for smooth recovery.
            double rawDt = now - lastFrame;
            double maxDt = (drowsy && Recline == 1 && !NeedsFineSleepStep && rawDt <= 0.15) ? 0.15 : (1d / 30);
            double dt = Math.Max(0, Math.Min(maxDt, rawDt));
            lastFrame = now;
            if (Recline == 0 && !floor)
            {
                if (sideView)
                {
                    Gesture = (Gesture + dt / (profile ? breathSeconds : 3.6)) % 1;
                    AdvanceAccent(now, dt, drowsy || preview, profile, front);
                    if (profile)
                    {
                        // Ease to the neutral seating drawing before starting
                        // the existing recline, even during a sleep preview.
                        BreathStrength = drowsy && Accent == SeatGesture.None
                            ? Math.Max(0, BreathStrength - dt / .28)
                            : Math.Min(1, BreathStrength + dt / .28);
                        if (drowsy && BreathStrength > 0) return;
                    }
                    if (Accent != SeatGesture.None || !drowsy) return;
                }
                else if (!drowsy || (Gesture >= .27 && Gesture < .52))
                {
                    Gesture = (Gesture + dt / (drowsy ? 3.5 : preview ? 4.5 : CycleSeconds)) % 1;
                    return;
                }
            }
            if (Recline == 1 && AdvanceSleep(dt, drowsy)) return;
            if (movingDown != drowsy)
            {
                // Change direction at the current exposure when input interrupts a fall.
                movingDown = drowsy;
                velocity = 0;
            }
            double remaining = drowsy ? 1 - Recline : Recline;
            if (remaining == 0) return;
            double acceleration = drowsy ? 3.8 : 4.8;
            double limit;
            if (drowsy)
            {
                // Natural anime weight curve: gentle ease-in, gravity-assisted arc, cushioned palm/elbow catch, and soft settle.
                double arc = Math.Sin(Math.PI * Math.Max(0, Math.Min(1, Recline)));
                if (floor)
                {
                    double elbowCatch = Math.Exp(-Math.Pow((Recline - .64) / .11, 2));
                    limit = .62 * (.58 + .42 * arc - .18 * elbowCatch);
                }
                else
                {
                    double settleCatch = Math.Exp(-Math.Pow((Recline - .72) / .13, 2));
                    limit = .76 * (.54 + .46 * arc - .10 * settleCatch);
                }
            }
            else
            {
                // Waking puts weight on the supporting arm before the body can lift faster.
                double weightOnHand = Math.Max(0, Math.Min(1, (.80 - Recline) / .48));
                weightOnHand *= weightOnHand * (3 - 2 * weightOnHand);
                limit = floor ? .70 + .22 * weightOnHand : .68 + .18 * weightOnHand;
            }
            double speed = Math.Min(limit, Math.Sqrt(2 * acceleration * remaining));
            velocity = Math.Min(speed, velocity + acceleration * dt);
            double travel = Math.Min(remaining, velocity * dt);
            Recline = travel == remaining ? (drowsy ? 1 : 0) : Recline + (drowsy ? travel : -travel);
            Gesture = 0;
            if (Recline == 0 || Recline == 1)
            {
                velocity = 0;
                if (Recline == 0)
                {
                    BreathStrength = 1;
                    nextBlink = null;
                    ScheduleAccent(now);
                }
            }
        }

        private void ClearSleep()
        {
            SleepSeconds = SleepBlend = Tuck = HairFollow = tipSpeed = wakeElapsed = 0;
            nextTuck = double.PositiveInfinity;
            liftingHead = false;
        }

        private static double EaseSleep(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t*t*(3 - 2*t);
        }

        private void ScheduleTuck()
        {
            // A quiet interval followed by a random wait, independent of the breath cycle.
            nextTuck = SleepSeconds + 6 - 17 * Math.Log(1 - random.NextDouble());
            tuckHold = 1.4 + 2.4 * random.NextDouble();
        }

        private double tipSpeed;
        private void FollowHead(double dt)
        {
            // Critically damped sliding contact. Preserve velocity across a wake interruption.
            const double rate = 16;
            double error = HairFollow-Tuck;
            double impulse = tipSpeed+rate*error;
            double decay = Math.Exp(-rate*dt);
            HairFollow = Tuck+(error+dt*impulse)*decay;
            tipSpeed = (tipSpeed-rate*dt*impulse)*decay;
        }

        private bool AdvanceSleep(double dt, bool drowsy)
        {
            if (!drowsy || liftingHead)
            {
                if (!liftingHead)
                {
                    liftingHead = true;
                    wakeElapsed = 0;
                    wakeTuck = Tuck;
                    wakeBlend = SleepBlend;
                }
                wakeElapsed += dt;
                double duration = .15 + .39 * wakeTuck;
                double remaining = 1 - EaseSleep(wakeElapsed / duration);
                Tuck = wakeTuck * remaining;
                FollowHead(dt);
                SleepBlend = wakeBlend * remaining;
                if (wakeElapsed < duration || HairFollow > .04) return true;
                ClearSleep();
                return false;
            }
            if (SleepSeconds == 0 && double.IsPositiveInfinity(nextTuck)) ScheduleTuck();
            SleepSeconds += dt;
            SleepBlend = EaseSleep(SleepSeconds / .55);
            double time = SleepSeconds - nextTuck;
            if (time >= 0)
            {
                const double lower = .74, lift = .88;
                Tuck = Math.Min(1,time/lower) * (1 - Math.Max(0,Math.Min(1,(time-lower-tuckHold)/lift)));
                if (time >= lower + tuckHold + lift) ScheduleTuck();
            }
            FollowHead(dt);
            return true;
        }

        private void AdvanceAccent(double now, double dt, bool finishing, bool profile, bool front)
        {
            if (front && !nextBlink.HasValue) ScheduleBlink(now);
            if (Accent == SeatGesture.None)
            {
                if (finishing) return;
                if (front && now >= nextBlink) Accent = SeatGesture.Blink;
                else if (!front && now >= nextAccent)
                    Accent = (SeatGesture)random.Next((int)SeatGesture.Kick, (int)SeatGesture.Tilt + 1);
                return;
            }
            double duration;
            switch (Accent)
            {
                case SeatGesture.Blink: duration = .21; break;
                case SeatGesture.Kick: duration = profile ? SeatedIdleMotion.KickSeconds : .98; break;
                case SeatGesture.Nod: duration = profile ? SeatedIdleMotion.NodSeconds : .69; break;
                default: duration = 1.08; break;
            }
            AccentProgress += dt / duration;
            if (AccentProgress < 1) return;
            if (front && Accent == SeatGesture.Blink) ScheduleBlink(now);
            else ScheduleAccent(now);
            Accent = SeatGesture.None;
            AccentProgress = 0;
        }

        private void ScheduleBlink(double now) { nextBlink = now + 3.8 + random.NextDouble() * 3.0; }
    }

    internal sealed class ActivityInput : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct InputDevice
        {
            public ushort Page, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InputHeader
        {
            public uint Type, Size;
            public IntPtr Device, Parameter;
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterRawInputDevices(InputDevice[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

        private static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(InputHeader));
        private readonly HwndSource source;
        private readonly Action<bool> onPress;
        private readonly InputCounter counter;
        private IntPtr buffer;

        public bool Registered { get; private set; }

        public ActivityInput(HwndSource source, Action<bool> onPress, InputCounter counter = null)
        {
            this.source = source;
            this.onPress = onPress;
            this.counter = counter;
            buffer = Marshal.AllocHGlobal(checked((int)HeaderSize + 24));
            source.AddHook(OnWindowMessage);
            Registered = Register(0x2100, source.Handle); // RIDEV_INPUTSINK | RIDEV_DEVNOTIFY
        }

        private static bool Register(uint flags, IntPtr target)
        {
            var devices = new[] {
                new InputDevice { Page = 1, Usage = 2, Flags = flags, Target = target },
                new InputDevice { Page = 1, Usage = 6, Flags = flags, Target = target }
            };
            return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(InputDevice)));
        }

        private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr parameter, IntPtr input, ref bool handled)
        {
            if (message == 0x00fe && counter != null) counter.ClearHeldKeys(); // WM_INPUT_DEVICE_CHANGE
            if (message != 0x00ff) return IntPtr.Zero; // WM_INPUT
            uint size = HeaderSize + 24;
            uint bytes = GetRawInputData(input, 0x10000003, buffer, ref size, HeaderSize);
            if (bytes == uint.MaxValue || bytes < HeaderSize + 6) return IntPtr.Zero;
            int type = Marshal.ReadInt32(buffer);
            int data = (int)HeaderSize;
            if (IsPress(type, Marshal.ReadInt16(buffer, data + (type == 0 ? 4 : 2))))
                onPress(type == 0);
            if (counter != null && counter.IsReady)
            {
                if (type == 0 && bytes >= HeaderSize + 24)
                    counter.Mouse((ushort)Marshal.ReadInt16(buffer, data + 4));
                else if (type == 1 && bytes >= HeaderSize + 16)
                    counter.Keyboard((ushort)Marshal.ReadInt16(buffer, data),
                        (ushort)Marshal.ReadInt16(buffer, data + 2), (ushort)Marshal.ReadInt16(buffer, data + 6));
            }
            return IntPtr.Zero;
        }

        internal static bool IsPress(int type, int flags)
        {
            const int mouseButtonDown = 0x0155, keyUp = 0x01;
            return (type == 0 && (flags & mouseButtonDown) != 0) || (type == 1 && (flags & keyUp) == 0);
        }

        public void Dispose()
        {
            if (buffer == IntPtr.Zero) return;
            if (Registered) Register(1, IntPtr.Zero); // RIDEV_REMOVE
            if (!source.IsDisposed) source.RemoveHook(OnWindowMessage);
            Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
            Registered = false;
        }
    }
}
