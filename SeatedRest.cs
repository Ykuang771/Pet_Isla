using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace IslaDesktop
{
    internal sealed class SeatedRest
    {
        public const double IdleSeconds = 30;
        public const double PreviewWait = 2.35;
        public double Recline { get; private set; }
        public double Gesture { get; private set; }
        public bool AtNeutral { get { return Gesture < .09 || Gesture >= .92; } }
        public bool IsPreviewing { get { return preview; } }
        private const double CycleSeconds = 8.4;
        private double lastInput, lastFrame, velocity;
        private bool preview;
        private double? previewStarted;

        public void Reset(double now)
        {
            Recline = Gesture = velocity = 0;
            lastInput = lastFrame = now;
            preview = false;
            previewStarted = null;
        }

        public void Input(double now)
        {
            lastInput = now;
            preview = false;
            previewStarted = null;
        }

        public void Preview(double now, bool fromManualLie = false)
        {
            Input(now);
            preview = true;
            if (fromManualLie)
            {
                Recline = Gesture = 1;
                velocity = 0;
            }
        }

        public void BeginFloorRest(double now)
        {
            Reset(now);
            previewStarted = now - PreviewWait;
        }

        public void Advance(double now, bool canRecline, bool settle = false, bool floor = false)
        {
            // A delayed render tick should extend the exposure, not skip several poses.
            double dt = Math.Max(0, Math.Min(.025, now - lastFrame));
            lastFrame = now;
            if (preview && Recline == 0 && !previewStarted.HasValue)
            {
                previewStarted = now;
                if (AtNeutral && !floor) Gesture = .20;
            }
            bool drowsy = (canRecline && now - lastInput >= IdleSeconds) ||
                (previewStarted.HasValue && now - previewStarted.Value >= PreviewWait);
            if (Recline == 0 && !floor)
            {
                if (drowsy || settle)
                {
                    // Close the current gesture along its nearest end before the body
                    // changes pose. Leave the planted hips at the same seat point.
                    if (!AtNeutral)
                    {
                        Gesture = Gesture < .48 ? Math.Max(0, Gesture - dt * .9) : Math.Min(1, Gesture + dt * .9);
                        return;
                    }
                    Gesture = 0;
                }
                else
                {
                    Gesture = (Gesture + dt / (preview ? 4.5 : CycleSeconds)) % 1;
                }
            }
            // Give the drawn cels regular exposures. Ramp through a reversal so an
            // input in the middle starts from the cel that is already on screen.
            double requestedSpeed = drowsy ? .78 : -.91;
            double limit = 20 * dt;
            velocity += Math.Max(-limit, Math.Min(limit, requestedSpeed - velocity));
            Recline = Math.Max(0, Math.Min(1, Recline + velocity * dt));
            if (Recline == 0 || Recline == 1) velocity = 0;
            if (Recline > 0) Gesture = 0;
        }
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
        private IntPtr buffer;

        public bool Registered { get; private set; }

        public ActivityInput(HwndSource source, Action<bool> onPress)
        {
            this.source = source;
            this.onPress = onPress;
            buffer = Marshal.AllocHGlobal(checked((int)HeaderSize + 24));
            source.AddHook(OnWindowMessage);
            Registered = Register(0x100, source.Handle); // RIDEV_INPUTSINK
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
            if (message != 0x00ff) return IntPtr.Zero; // WM_INPUT
            uint size = HeaderSize + 24;
            uint bytes = GetRawInputData(input, 0x10000003, buffer, ref size, HeaderSize);
            if (bytes == uint.MaxValue || bytes < HeaderSize + 6) return IntPtr.Zero;
            int type = Marshal.ReadInt32(buffer);
            int data = (int)HeaderSize;
            // Keyboard make and mouse button-down flags only. Never read the key or pointer data.
            if (IsPress(type, Marshal.ReadInt16(buffer, data + (type == 0 ? 4 : 2))))
                onPress(type == 0);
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
