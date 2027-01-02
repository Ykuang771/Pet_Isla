using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("1.0.49.0")]

namespace IslaDesktop
{
    internal enum Activity { Idle, Drag, SettleSeat, Sit, RiseSeat, TurnUpright, FloorRest, Jump, Approach, Climb, Dance, Pat, Shy, Food }

    internal sealed partial class IslaWindow : Window
    {
        private const string PetName = "艾拉桌宠";
        private readonly MotionFrames motion;
        private bool HasSeat { get { return activity == Activity.Sit || activity == Activity.SettleSeat; } }
        private readonly DesktopSurfaces surfaces = new DesktopSurfaces();
        private readonly Planner planner;
        private readonly Image character = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        private readonly IdleStage idleStage = new IdleStage();
        private readonly Canvas canvas = new Canvas { ClipToBounds = true };
        private readonly ToolTip caption = new ToolTip { Placement = PlacementMode.Top };
        private enum ClickZone { None, Head, Chest }
        private static readonly string[] ShyLines = {
            "欸、那个……请不要突然戳那里……",
            "唔……那里不行……",
            "这、这样我会很困扰的……"
        };
        private ClickZone pendingClickZone;
        private int lastShyLine = -1;
        private readonly DispatcherTimer pendingPat = new DispatcherTimer {
            Interval = TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime)
        };
        private UsagePanel usagePanel;
        private bool initialTrimDone;
        private bool lastPressWasClick, doublePress;
        private readonly Forms.NotifyIcon tray;
        private readonly DispatcherTimer scheduler = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly VoiceClips voice = new VoiceClips();
        private readonly SeatedRest seatedRest = new SeatedRest();
        private readonly Random seatRandom = new Random();
        private ActivityInput activityInput;
        private InputCounter inputCounter;
        private readonly Milestones milestones = new Milestones();
        private readonly Celebration celebration = new Celebration();
        private decimal partyCount;
        private double partyStart;
        private bool previewParty;
        private InputCountBadge inputBadge;
        private DrawingImage badgeFeetFrame;
        private double badgeFeetCenter;
        private double hoverSince = double.NaN;
        private double hoverEnded = double.NaN;
        private IntPtr windowHandle;
        private PlannerWindow plans;
        private Activity activity;
        private bool enterWalk, leaveWalk;
        private double recoveryTurnStart;
        private double since, nextPerchCheck, captionUntil, walkDistance, lastTravel, lastDragFrame, walkRecoveryStrength, dragFacingAccum;
        private const double WalkSpeed = 68;
        private const double DragWalkSpeedCap = 96;
        private const double SeatGatherSeconds = .10;
        private const double SeatEntrySeconds = .50;
        private const double SeatLoweringSeconds = .26;
        private const double PartyBrace = .16, PartyRise = .82, PartyTurn = .14;
        internal const double PartyLead = PartyBrace + PartyRise + PartyTurn;
        internal const double PartyEnd = PartyLead + Celebration.Duration + SeatRiseSeconds + StandingTurnPhase * UprightTurnSeconds;
        private const double SeatRiseSeconds = .42;
        private const double UprightTurnSeconds = .27;
        private const double StandingTurnPhase = .28;
        private double drawnWalkPhase, drawnWalkStrength, seatWalkPhase, seatWalkStrength;
        private DrawingImage seatStartFrame;
        private bool mirrorFrontSeat;
        private double seatEntryProgress, riseFrom;
        private bool riseLeft, riseWaking;
        private bool turnLeft;
        private DrawingImage riseStartFrame;
        private Action afterUpright;
        private Point root, press, pressRoot, lastCursor, dragTarget, seatOrigin, seatTarget;
        private Point floorOrigin;
        private Rect dragArea, floorArea, dragHoverBounds = Rect.Empty;
        private bool captured, isDrag, facingLeft, rendering, usingFastRender;
        private readonly DispatcherTimer pacedRender = new DispatcherTimer(DispatcherPriority.Render);
        private int pacedIntervalMs;
        private TimeSpan? lastRendering;
        private double drawnCharX = double.NaN, drawnCharY = double.NaN;
        private double nextLayerCheck;
        private IntPtr perch;
        private double perchOffset;
        private JumpArc jump, climbFall;
        private ScreenSurface jumpTarget;
        private Point jumpLanding, jumpOrigin;
        private Pose jumpStartPose = Pose.Idle;
        private Pose seatPose = Pose.Sit;
        private double standingInput, floorShift;
        private bool floorPreviewRequested, floorFacingLeft;
        private Pose drawnPose = Pose.Idle, reactionStart = Pose.Idle;
        private Point approachStart, climbStart;
        private double approachDuration, climbTop;
        private bool servingTea, taskbarPerch;
        private Rect? inputToolbarTaskbar;
        private bool inputMenuOpen;
        private IdlePerformance? previewPerformance;
        private readonly bool interactive;
        private double displayScale;
        private Rect fittedArea = Rect.Empty;

        private double SizeScale { get { return planner.Data.SizePercent / 100.0; } }

        public IslaWindow(MotionFrames motion, Planner planner, bool interactive)
        {
            this.motion = motion;
            this.planner = planner;
            this.interactive = interactive;
            Title = PetName;
            ApplySize(SizeScale);
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = planner.Data.AlwaysOnTop;
            Content = canvas;
            canvas.Children.Add(idleStage);
            canvas.Children.Add(character);
            caption.PlacementTarget = character;
            LocationChanged += delegate { if (usagePanel != null) usagePanel.IsOpen = false; };
            pendingPat.Tick += delegate
            {
                var zone = pendingClickZone;
                pendingClickZone = ClickZone.None;
                pendingPat.Stop();
                if (zone == ClickZone.Chest) Shy();
                else if (zone == ClickZone.Head)
                {
                    if (HasSeat || IsGettingUp || activity == Activity.FloorRest) Say("嗯……谢谢。", "pat");
                    else Pat();
                }
            };
            RenderOptions.SetBitmapScalingMode(character, BitmapScalingMode.HighQuality);
            PreviewMouseLeftButtonDown += PointerDown;
            PreviewMouseMove += delegate { if (captured) UpdatePointer(); };
            PreviewMouseLeftButtonUp += PointerUp;
            LostMouseCapture += delegate
            {
                if (!captured || Mouse.Captured == this) return;
                if (Mouse.LeftButton == MouseButtonState.Released)
                {
                    UpdatePointer();
                    EndPointer(isDrag);
                }
                else EndPointer(false);
            };

            var version = typeof(IslaWindow).Assembly.GetName().Version.ToString(3);
            tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Text = PetName + " " + version };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) ToggleVisibility(); };
            tray.MouseUp += delegate(object sender, Forms.MouseEventArgs e) {
                if (e.Button == Forms.MouseButtons.Right) OpenPetMenu();
            };
            PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                if (!captured) { e.Handled=true; OpenPetMenu(); }
            };
            tray.BalloonTipClicked += delegate { ShowPlanner(); };
            planner.Alert += Alarm;
            SourceInitialized += delegate
            {
                windowHandle = new WindowInteropHelper(this).Handle;
                if (interactive)
                {
                    inputCounter = new InputCounter();
                    activityInput = new ActivityInput(HwndSource.FromHwnd(windowHandle), RecordInput, inputCounter);
                    inputBadge = new InputCountBadge(this);
                    inputBadge.MenuRequested += OpenInputMenu;
                    inputCounter.Update();
                    milestones.Observe(inputCounter.Total);
                }
            };
            Loaded += delegate
            {
                var source = PresentationSource.FromVisual(this);
                if (source != null)
                {
                    var matrix = source.CompositionTarget.TransformToDevice;
                    surfaces.ScaleX = matrix.M11;
                    surfaces.ScaleY = matrix.M22;
                }
                if (planner.Data.X.HasValue && planner.Data.Y.HasValue && Forms.Screen.AllScreens.Any(screen =>
                    screen.WorkingArea.Contains((int)(planner.Data.X.Value * surfaces.ScaleX), (int)(planner.Data.Y.Value * surfaces.ScaleY) - 1)))
                    Place(Clamp(new Point(planner.Data.X.Value, planner.Data.Y.Value)));
                else Place(DefaultPosition());
                SetRendering(interactive && IsVisible);
            };
            IsVisibleChanged += delegate
            {
                SetRendering(IsVisible && interactive);
                if (IsVisible)
                {
                    RecordInput();
                    nextPerchCheck = 0;
                }
                else
                {
                    caption.IsOpen = false;
                    pendingClickZone = ClickZone.None;
                    pendingPat.Stop();
                    if (usagePanel != null) usagePanel.IsOpen = false;
                    HideInputBadge();
                    if (interactive)
                    {
                        character.Source = motion.At(Pose.Idle, Pose.Idle, 0);
                        motion.EvictAll(true);
                    }
                }
            };
            scheduler.Tick += delegate
            {
                if (Topmost && IsVisible) DesktopSurfaces.CheckTaskbarOrder(windowHandle);
                surfaces.ObserveForeground();
                fittedArea = Rect.Empty;
                planner.Tick(DateTime.UtcNow);
                if (inputCounter != null) { inputCounter.Update(); milestones.Observe(inputCounter.Total); }
                if (plans != null) plans.UpdateClock();
                if (!initialTrimDone && clock.Elapsed.TotalSeconds >= 3.0)
                {
                    initialTrimDone = true;
                    MotionFrames.TrimMemory();
                    if (interactive) UsagePanel.WarmUpQuotasAsync();
                }
                else motion.EvictIdle();
            };
            Closed += delegate
            {
                SetRendering(false); scheduler.Stop();
                pendingPat.Stop();
                if (usagePanel != null) usagePanel.Stop();
                if (activityInput != null) activityInput.Dispose();
                if (inputCounter != null) inputCounter.Dispose();
                planner.Alert -= Alarm;
                if (plans != null) plans.Close();
                voice.Dispose();
                tray.Dispose(); if (menu != null) menu.Close();
            };
            Place(DefaultPosition());
            Draw(Pose.Idle, 0, 0);
            pacedRender.Tick += delegate { StepVisualFrame(clock.Elapsed.TotalSeconds); };
            if (interactive) { tray.Visible = true; scheduler.Start(); }
        }

        private bool NeedsFastRender()
        {
            if (captured || leaveWalk || partyCount != 0 || badgeParty || previewParty || previewPerformance.HasValue)
                return true;
            switch (activity)
            {
                case Activity.Drag:
                case Activity.Jump:
                case Activity.Climb:
                case Activity.Approach:
                case Activity.SettleSeat:
                case Activity.RiseSeat:
                case Activity.TurnUpright:
                case Activity.Dance:
                case Activity.Food:
                    return true;
                case Activity.FloorRest:
                case Activity.Sit:
                    return seatedRest.Recline > 0 && seatedRest.Recline < 1;
            }
            if (inputBadge != null && inputBadge.IsVisible && !double.IsNaN(hoverEnded)) return true;
            return false;
        }

        private int DesiredPacedMs()
        {
            if (activity == Activity.Pat || activity == Activity.Shy) return 30;
            if ((activity == Activity.FloorRest || activity == Activity.Sit) && seatedRest.Recline == 1)
            {
                if (seatedRest.NeedsFineSleepStep || !double.IsNaN(hoverSince) || (inputBadge != null && inputBadge.IsVisible)) return 32;
                return 80;
            }
            if (activity == Activity.Sit)
            {
                if (seatPose == Pose.Sit || seatedRest.Accent != SeatGesture.None) return 16;
                return 30;
            }
            double standingTime = clock.Elapsed.TotalSeconds - since - .20;
            if (standingTime >= 0)
            {
                double cycle = standingTime % 24;
                double blink = cycle - (cycle < 6 ? 3.2 : cycle < 14 ? 10.6 : cycle < 19 ? 16.9 : 21.7);
                if (blink >= -.04 && blink < .22) return 16;
            }
            return 32;
        }

        private void SetRendering(bool enabled)
        {
            if (enabled == rendering) return;
            rendering = enabled;
            lastRendering = null;
            if (!enabled)
            {
                if (usingFastRender) { CompositionTarget.Rendering -= RenderFrame; usingFastRender = false; }
                pacedRender.Stop();
                return;
            }
            UpdateRenderPacing();
        }

        private void UpdateRenderPacing()
        {
            if (!rendering) return;
            if (NeedsFastRender())
            {
                if (pacedRender.IsEnabled) pacedRender.Stop();
                if (!usingFastRender)
                {
                    lastRendering = null;
                    CompositionTarget.Rendering += RenderFrame;
                    usingFastRender = true;
                }
                return;
            }
            if (usingFastRender)
            {
                CompositionTarget.Rendering -= RenderFrame;
                usingFastRender = false;
            }
            int ms = DesiredPacedMs();
            if (pacedIntervalMs != ms)
            {
                pacedIntervalMs = ms;
                pacedRender.Interval = TimeSpan.FromMilliseconds(ms);
            }
            if (!pacedRender.IsEnabled) pacedRender.Start();
        }

        private void RenderFrame(object sender, EventArgs e)
        {
            var timestamp = ((RenderingEventArgs)e).RenderingTime;
            if (lastRendering == timestamp) return;
            lastRendering = timestamp;
            StepVisualFrame(clock.Elapsed.TotalSeconds);
        }

        private void StepVisualFrame(double nowSeconds)
        {
            if (Topmost && nowSeconds >= nextLayerCheck)
            {
                nextLayerCheck = nowSeconds + .25;
                DesktopSurfaces.CheckTaskbarOrder(windowHandle);
            }
            if (captured)
            {
                UpdatePointer();
                if (activity == Activity.Drag) AdvanceDrag(nowSeconds);
            }
            Tick();
            var cursor = Forms.Cursor.Position;
            bool hovered = captured && isDrag && !dragHoverBounds.IsEmpty
                ? DragHoverContains(new Point(cursor.X / surfaces.ScaleX, cursor.Y / surfaces.ScaleY))
                : DesktopSurfaces.IsWindowAtPoint(windowHandle, cursor);
            bool overToolbar = !captured && inputBadge != null && inputBadge.IsVisible &&
                DesktopSurfaces.IsWindowAtPoint(inputBadge.Handle, cursor);
            if (inputBadge != null) UpdateInputBadge(hovered, nowSeconds, overToolbar || inputMenuOpen);
            UpdateRenderPacing();
        }

        private void HideInputBadge()
        {
            hoverSince = hoverEnded = double.NaN;
            if (inputMenuOpen) menu.Close();
            if (inputBadge != null && inputBadge.IsVisible) inputBadge.Hide();
        }

        private bool badgeParty;
        private double badgeBeat;
        private void StartBadgeParty(decimal target, bool seated, bool preview, double now)
        {
            if(inputBadge==null)return;
            if(!inputBadge.IsVisible)
            {
                double feet;
                var bounds=InputBadgeCharacterBounds(out feet);
                inputBadge.Place(preview ? inputCounter.Total : inputCounter.BeforeMilestone(target),bounds,feet,
                    surfaces.WorkingArea(root),false,inputToolbarTaskbar);
            }
            if(!inputBadge.IsVisible)return;
            badgeBeat=now+(seated?PartyLead:0);
            inputBadge.BeginParty(preview ? inputCounter.Total.GetValueOrDefault() : target);
            badgeParty=true;
        }

        private void UpdateInputBadge(bool hovered, double now, bool usingToolbar = false)
        {
            if (badgeParty)
            {
                if(partyCount!=0 && inputBadge.IsVisible)
                {
                    inputBadge.AnimateParty(now-badgeBeat);
                    if(inputToolbarTaskbar.HasValue) DesktopSurfaces.KeepAboveTaskbar(inputBadge.Handle,perch);
                    return;
                }
                inputBadge.EndParty(inputCounter.Total);
                badgeParty=false;
                hoverEnded=double.NaN;
            }
            if (usingToolbar)
            {
                hoverEnded = double.NaN;
                inputBadge.SetOpacity(1);
                return;
            }

            if (!hovered)
            {
                hoverSince = double.NaN;
                if (!inputBadge.IsVisible) return;
                if (double.IsNaN(hoverEnded)) hoverEnded = now;
                double opacity = InputCountBadge.OpacityAfterExit(now - hoverEnded);
                // Keep the last visible position and digits through the hold and fade.
                if (opacity > 0) inputBadge.SetOpacity(opacity);
                else HideInputBadge();
                return;
            }

            hoverEnded = double.NaN;
            if (double.IsNaN(hoverSince)) hoverSince = now;
            if (!inputBadge.IsVisible && now - hoverSince < .18) return;
            double feetCenter;
            Rect bounds = InputBadgeCharacterBounds(out feetCenter);
            inputBadge.Place(inputCounter.Total, bounds, feetCenter, surfaces.WorkingArea(root), captured && isDrag,
                inputToolbarTaskbar);
            if (inputToolbarTaskbar.HasValue && inputBadge.IsVisible)
                DesktopSurfaces.KeepAboveTaskbar(inputBadge.Handle, perch);
        }

        internal void VerifyInputBadgeHover(InputCountBadge badge, InputCounter counter)
        {
            inputBadge = badge;
            inputCounter = counter;
            var originalRoot = root;
            var frame = (Border)badge.Content;
            try
            {
                captured = true;
                UpdateInputBadge(true, 8);
                if (!badge.IsVisible || frame.Opacity != 1)
                    throw new InvalidDataException("Capturing a click must not hide the hovered badge");
                captured = false;
                UpdateInputBadge(true, 8.1);
                captured = true;
                UpdateInputBadge(true, 8.2);
                captured = false;
                UpdateInputBadge(true, 8.3);
                if (!badge.IsVisible || frame.Opacity != 1)
                    throw new InvalidDataException("Repeated clicks must not restart hover");
                var position = new Point(badge.Left, badge.Top);
                var originalText = badge.DisplayedNumber;
                counter.Mouse(1);
                badge.BeginParty(800000);
                foreach(double beat in new[]{0,1.2,2.3,2.52,2.63,3.7,5.5})
                {
                    badge.AnimateParty(beat);
                    badge.UpdateLayout();
                    if(new Point(badge.Left,badge.Top)!=position || !badge.IsVisible || badge.IsActive)
                        throw new InvalidDataException("Celebration moved or activated the counter");
                }
                for (int i=0;i<23;i++)
                {
                    counter.Keyboard(30,0,65);
                    counter.Keyboard(30,1,65);
                    badge.AnimateParty(5.5+i*.02);
                }
                badge.EndParty(counter.Total);
                originalText=800023m.ToString("N0",System.Globalization.CultureInfo.CurrentCulture);
                if (badge.DisplayedNumber!=originalText) throw new InvalidDataException("Lost typing during celebration");
                UpdateInputBadge(false, 10);
                UpdateInputBadge(false, 10.95, true);
                UpdateInputBadge(false, 12, true);
                if (!badge.IsVisible || frame.Opacity != 1 || new Point(badge.Left, badge.Top) != position)
                    throw new InvalidDataException("Toolbar hover must keep position and prevent fade");
                badge.MenuRequested += OpenInputMenu;
                try
                {
                    badge.MenuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (!inputMenuOpen || menu == null || !menu.IsVisible || new Rect(menu.Left,menu.Top,menu.Width,menu.Height).IntersectsWith(new Rect(Left,Top,Width,Height)))
                        throw new InvalidDataException("Toolbar button must open the existing pet menu");
                    var buttonMenu = new Rect(menu.Left, menu.Top, menu.Width, menu.Height);
                    menu.Close();
                    if (inputMenuOpen) throw new InvalidDataException("Closing the pet menu must release the toolbar");

                    OpenPetMenu();
                    if (!inputMenuOpen || menu == null || !menu.IsVisible ||
                        Math.Abs(menu.Left - buttonMenu.Left) > 1 || Math.Abs(menu.Top - buttonMenu.Top) > 1)
                        throw new InvalidDataException("Right-clicking Isla must align the menu with the toolbar menu button");
                    menu.Close();

                    badge.Hide();
                    OpenPetMenu();
                    if (!inputMenuOpen || menu == null || !menu.IsVisible || !badge.IsVisible ||
                        Math.Abs(menu.Left - buttonMenu.Left) > 1 || Math.Abs(menu.Top - buttonMenu.Top) > 1)
                        throw new InvalidDataException("Right-clicking Isla before the badge appears must still align with the toolbar menu button");
                    menu.Close();

                    var savedCounter = inputCounter;
                    try
                    {
                        badge.Hide();
                        inputCounter = null;
                        OpenPetMenu();
                        if (!inputMenuOpen || menu == null || !menu.IsVisible ||
                            Math.Abs(menu.Top - buttonMenu.Top) > 1.5)
                            throw new InvalidDataException("Right-clicking Isla without counter data must still match the toolbar button height");
                        menu.Close();
                    }
                    finally
                    {
                        inputCounter = savedCounter;
                        EnsureInputBadgeReady();
                    }
                }
                finally { badge.MenuRequested -= OpenInputMenu; }
                UpdateInputBadge(false, 20);
                // The character can move while the last visible badge is being held.
                Place(root + new Vector(-95, -50));
                UpdateInputBadge(false, 21);
                if (!badge.IsVisible || frame.Opacity != 1 ||
                    new Point(badge.Left, badge.Top) != position || badge.DisplayedNumber != originalText)
                    throw new InvalidDataException("Badge changed during the one-second hold");
                UpdateInputBadge(false, 21.11);
                if (!badge.IsVisible || Math.Abs(frame.Opacity - .5) > .001 ||
                    new Point(badge.Left, badge.Top) != position || badge.DisplayedNumber != originalText)
                    throw new InvalidDataException("Badge moved or resized during fade");
                UpdateInputBadge(false, 21.23);
                if (badge.IsVisible) throw new InvalidDataException("Badge did not hide after fading");
                VerifyBadgeDuringDrag(badge);
            }
            finally
            {
                captured = false;
                HideInputBadge();
                inputBadge = null;
                inputCounter = null;
                Place(originalRoot);
            }
        }

        private void VerifyBadgeDuringDrag(InputCountBadge badge)
        {
            var area = surfaces.WorkingArea(root);
            StartReaction(Activity.Idle);
            Place(new Point(area.Left + area.Width * .60, area.Top + area.Height * .60));
            Draw(Pose.Idle, 0, 0);
            double feet;
            var sprite = InputBadgeCharacterBounds(out feet);
            var grip = new Point(sprite.Left + sprite.Width / 2, sprite.Top + sprite.Height / 2);
            BeginDrag(grip, true);
            Point? offset = null;
            double phase = 0;
            foreach (var dx in new[] { -150, -185, -225, -125, -85, -35 })
            {
                var pointer = grip + new Vector(dx, 0);
                MoveDrag(pointer);
                // Window motion is still pending when this check runs.
                if (!DragHoverContains(pointer) || DragHoverContains(pointer + new Vector(0, -1000)))
                    throw new InvalidDataException("Drag hover must stay with the grabbed artwork");
                AdvanceDrag(clock.Elapsed.TotalSeconds, true);
                DrawWalk(phase, .15, 0);
                UpdateInputBadge(true, 20 + phase);
                if (!offset.HasValue) UpdateInputBadge(true, 20.20);
                var current = new Point(badge.Left - root.X, badge.Top - root.Y);
                if (!badge.IsVisible || (offset.HasValue && (current - offset.Value).Length > 1))
                    throw new InvalidDataException("Badge must follow the same anchor in either walking direction");
                offset = current;
                phase += .23;
            }
            EndPointer(false);
        }

        internal Rect InputBadgeCharacterBounds(out double feetCenter)
        {
            var window = new Rect(Left, Top, Width, Height);
            feetCenter = root.X;
            if (activity == Activity.Drag)
            {
                var walk = motion.WalkingBounds;
                var clearance = new Rect(Left + walk.Left * displayScale, Top + walk.Top * displayScale,
                    walk.Width * displayScale, walk.Height * displayScale);
                clearance.Intersect(window);
                return clearance.IsEmpty ? window : clearance;
            }
            var frame = character.Source as DrawingImage;
            if (frame == null || idleStage.Visibility == Visibility.Visible) return window;

            // Standing blinks, head-pat, and shy blush keep the standing feet fixed.
            if (activity == Activity.Idle || activity == Activity.Pat || activity == Activity.Shy || partyCount != 0)
                frame = motion.At(Pose.Idle, Pose.Idle, 0);
            Rect bounds = MotionFrames.VisibleBounds(frame);
            if (badgeFeetFrame != frame)
            {
                badgeFeetFrame = frame;
                badgeFeetCenter = InputCountBadge.FeetCenter(frame, bounds);
            }
            var mirror = character.RenderTransform as ScaleTransform;
            bool mirrored = mirror != null && mirror.ScaleX < 0;
            double x = mirrored ? MotionFrames.Width - bounds.Right : bounds.Left;
            double feet = mirrored ? MotionFrames.Width - badgeFeetCenter : badgeFeetCenter;
            double characterLeft = Left + Canvas.GetLeft(character);
            var sprite = new Rect(characterLeft + x * displayScale,
                Top + Canvas.GetTop(character) + bounds.Top * displayScale,
                bounds.Width * displayScale, bounds.Height * displayScale);
            sprite.Intersect(window);
            if (sprite.IsEmpty) return window;
            feetCenter = Limit(characterLeft + feet * displayScale, sprite.Left, sprite.Right);
            return sprite;
        }

        private void ApplySize(double scale)
        {
            displayScale = scale;
            Width = character.Width = MotionFrames.Width * scale;
            Height = character.Height = MotionFrames.Height * scale;
            idleStage.Width = Width;
            idleStage.Height = Height;
        }

        private void SetSize(int percent)
        {
            planner.Data.SizePercent = percent;
            ApplySize(SizeScale);
            Place(HasSeat || IsGettingUp || activity == Activity.FloorRest ? root : Clamp(root));
            if (activity == Activity.FloorRest) SetFloorShift();
            SavePosition();
            nextPerchCheck = 0;
        }

        private Point DefaultPosition()
        {
            var area = SystemParameters.WorkArea;
            return new Point(area.Right - 105, area.Bottom - InputCountBadge.StandingClearance);
        }

        private void GoHome()
        {
            WhenUpright(delegate { Place(DefaultPosition()); StartReaction(Activity.Idle); SavePosition(); });
        }

        private void SavePosition()
        {
            var position = activity == Activity.FloorRest ? floorOrigin : root;
            planner.Data.X = position.X; planner.Data.Y = position.Y;
            planner.Save();
        }

        private void Place(Point point)
        {
            root = point;
            var left = point.X - MotionFrames.AnchorX * displayScale;
            var top = point.Y - MotionFrames.AnchorY * displayScale;
            left = Math.Round(left * surfaces.ScaleX) / surfaces.ScaleX;
            top = Math.Round(top * surfaces.ScaleY) / surfaces.ScaleY;
            if (Left != left) Left = left;
            if (Top != top) Top = top;
        }

        private Point Clamp(Point point)
        {
            return Clamp(point, surfaces.WorkingArea(point));
        }

        private Point Clamp(Point point, Rect area)
        {
            return new Point(Limit(point.X, area.Left + 52 * SizeScale, area.Right - 52 * SizeScale),
                Limit(point.Y, area.Top + 160 * SizeScale, area.Bottom - InputCountBadge.StandingClearance));
        }

        private static double Limit(double value, double min, double max) { return Math.Max(min, Math.Min(value, Math.Max(min, max))); }

        private Point CursorPoint()
        {
            var cursor = Forms.Cursor.Position;
            return new Point(cursor.X / surfaces.ScaleX, cursor.Y / surfaces.ScaleY);
        }

        private void PointerDown(object sender, MouseButtonEventArgs e)
        {
            caption.IsOpen = false;
            if (idleStage.Visibility == Visibility.Visible) StartReaction(Activity.Idle);
            bool onCharacter = DesktopSurfaces.IsWindowAtPoint(windowHandle, Forms.Cursor.Position);
            if (!Mouse.Capture(this, CaptureMode.Element)) return;
            doublePress = lastPressWasClick && e.ClickCount == 2;
            lastPressWasClick = false;
            if (doublePress) { pendingClickZone = ClickZone.None; pendingPat.Stop(); }
            BeginDrag(CursorPoint(), onCharacter);
            UpdateRenderPacing();
            e.Handled = true;
        }

        private void BeginDrag(Point point, bool onCharacter = false)
        {
            captured = true;
            isDrag = false;
            dragFacingAccum = 0;
            lastCursor = press = point;
            dragTarget = pressRoot = root;
            lastDragFrame = clock.Elapsed.TotalSeconds;
            dragArea = surfaces.WorkingArea(point);
            double feet;
            dragHoverBounds = onCharacter ? InputBadgeCharacterBounds(out feet) : Rect.Empty;
        }

        private bool DragHoverContains(Point cursor)
        {
            // Project the grabbed artwork to the drag target, ahead of easing and the native compositor.
            return dragHoverBounds.Contains(cursor - (dragTarget - pressRoot));
        }

        private void UpdatePointer()
        {
            if (captured) MoveDrag(CursorPoint());
        }

        private void MoveDrag(Point cursor)
        {
            if (cursor == lastCursor) return;
            var change = cursor - press;
            if (!isDrag && change.Length < 4) return;
            bool starting = !isDrag;
            isDrag = true;
            var delta = cursor - lastCursor;
            if (starting)
            {
                if (Math.Abs(change.X) >= 2) facingLeft = change.X < 0;
                dragFacingAccum = 0;
            }
            else if (Math.Abs(delta.X) > 0)
            {
                // Require ~5px intentional horizontal movement before flipping direction,
                // preventing 1px mouse tremor from flipping Isla back and forth during slow drags.
                if ((delta.X < 0) != (dragFacingAccum < 0)) dragFacingAccum = delta.X;
                else dragFacingAccum += delta.X;
                if (Math.Abs(dragFacingAccum) >= 5)
                {
                    facingLeft = dragFacingAccum < 0;
                    dragFacingAccum = 0;
                }
            }
            if (!dragArea.Contains(cursor)) dragArea = surfaces.WorkingArea(cursor);
            dragTarget = Clamp(pressRoot + change, dragArea);
            lastCursor = cursor;
            if (!starting) return;

            bool fromRest = HasSeat || IsGettingUp || activity == Activity.FloorRest;
            afterUpright = null;
            walkDistance = 0;
            lastDragFrame = clock.Elapsed.TotalSeconds;
            lastTravel = lastDragFrame - .016;
            bool turn = activity == Activity.Idle && !leaveWalk;
            StartReaction(Activity.Drag);
            enterWalk = turn;
            drawnWalkStrength = 0;
            if (fromRest) DrawWalk(0, 0, 0);
        }

        private void AdvanceDrag(double now, bool snap = false)
        {
            double elapsed = Limit(now - lastDragFrame, 0, .04);
            lastDragFrame = now;
            var delta = dragTarget - root;
            var placed = snap || delta.Length < .25 ? dragTarget :
                root + delta * (1 - Math.Exp(-elapsed / .018));
            double distance = (placed - root).Length;
            if (distance > 0)
            {
                // Never reset walkDistance mid-drag on slow pauses; advance monotonically with travel.
                walkDistance += Math.Min(distance / SizeScale, Math.Min(elapsed, 1.0 / 30) * DragWalkSpeedCap);
                lastTravel = now;
                Place(placed);
            }
        }

        private ClickZone ClassifyClickZone(Point localPos)
        {
            double lx = localPos.X / displayScale;
            double ly = localPos.Y / displayScale;
            if (HasSeat || IsGettingUp || activity == Activity.FloorRest)
                return ly < 70 ? ClickZone.Head : ClickZone.None;
            if (ly < 58) return ClickZone.Head;
            if (ly < 84 && lx >= 75 && lx <= 112) return ClickZone.Chest;
            return ClickZone.None;
        }

        private void PointerUp(object sender, MouseButtonEventArgs e)
        {
            if (!captured) return;
            UpdatePointer();
            var zone = ClassifyClickZone(e.GetPosition(character));
            bool showUsage = !isDrag && doublePress;
            lastPressWasClick = !isDrag && !doublePress;
            EndPointer(true, showUsage ? ClickZone.None : zone);
            Mouse.Capture(null);
            if (showUsage)
            {
                if (usagePanel == null) usagePanel = new UsagePanel(canvas);
                usagePanel.ShowBeside(new Rect(Left, Top, Width, Height), surfaces.WorkingArea(root));
            }
            e.Handled = true;
        }

        internal void VerifyDrag()
        {
            var area = surfaces.WorkingArea(DefaultPosition());
            var start = new Point(area.Right - 108, area.Bottom - 12);
            Place(start);
            BeginDrag(start);
            var target = start + new Vector(-155, -96);
            MoveDrag(target);
            AdvanceDrag(clock.Elapsed.TotalSeconds, true);
            if (!isDrag || activity != Activity.Drag || !facingLeft || root != target ||
                Math.Abs(Left - (target.X - MotionFrames.AnchorX * SizeScale)) > 1 ||
                Math.Abs(Top - (target.Y - MotionFrames.AnchorY * SizeScale)) > 1)
                throw new InvalidDataException("Drag out of the bottom-right corner");
            DrawWalk(.22, .15, 0);
            if (character.Source != motion.WalkingAt(.22, 1) ||
                ((ScaleTransform)character.RenderTransform).ScaleX != -1)
                throw new InvalidDataException("Left walk did not use the articulated drawing");
            var reversed = target + new Vector(61, 18);
            MoveDrag(reversed);
            AdvanceDrag(clock.Elapsed.TotalSeconds, true);
            if (facingLeft || root != reversed) throw new InvalidDataException("Drag reversal");
            DrawWalk(.22, .15, 0);
            if (character.Source != motion.WalkingAt(.22, 1) ||
                ((ScaleTransform)character.RenderTransform).ScaleX != 1)
                throw new InvalidDataException("Right walk did not use the articulated drawing");
            captured = false;
        }

        internal void VerifyJumpSize()
        {
            var screen = surfaces.ScreenBounds().First();
            var seat = SeatFootprint(Pose.Sit, false);
            var landing = new Point(screen.Left + screen.Width / 2, screen.Top - seat.Top + 1);
            var origin = landing + new Vector(-140, 210);
            ApplySize(SizeScale * .8);
            Place(origin);
            BeginJump(new ScreenSurface(new IntPtr(1), new Rect(landing.X - 125, landing.Y, 250, 200)), landing, Pose.Sit);
            Place(new Point(jump.At(jump.ApexTime).X, screen.Top + 1));
            Draw(Pose.Air, 0, 0);
            var air = MotionFrames.VisibleBounds(motion.At(Pose.Air, Pose.Air, 1));
            if (root.Y + (air.Top - MotionFrames.AnchorY) * SizeScale >= screen.Top ||
                displayScale != SizeScale || Math.Abs(Width - MotionFrames.Width * SizeScale) > 1 ||
                Math.Abs(Height - MotionFrames.Height * SizeScale) > 1)
                throw new InvalidDataException("Off-screen flight must retain the selected size: " +
                    root + ", air top " + air.Top + ", screen top " + screen.Top + ", scale " + displayScale + ", " + Width + "x" + Height);
            LandOn(jumpTarget, landing.X);
            TickSeat(clock.Elapsed.TotalSeconds);
            if (root != landing || displayScale != SizeScale ||
                Math.Abs(Width - MotionFrames.Width * SizeScale) > 1 || Math.Abs(Height - MotionFrames.Height * SizeScale) > 1)
                throw new InvalidDataException("Full-size landing at the screen edge");
        }

        private void EndPointer(bool click, ClickZone zone = ClickZone.None)
        {
            if (!captured) return;
            captured = false;
            if (isDrag) FinishDrag(click);
            else if (click)
            {
                RecordInput();
                if (zone != ClickZone.None)
                {
                    pendingClickZone = zone;
                    pendingPat.Stop();
                    pendingPat.Start();
                }
            }
        }

        private void FinishDrag(bool drop)
        {
            isDrag = false;
            if (drop && SettleDrop(surfaces.Snapshot(), surfaces.ScreenBounds().ToArray())) return;

            double strength = drawnWalkStrength;
            bool turn = activity == Activity.Drag;
            // Reverse a partial turn if the pointer is released during the first few frames.
            double turnStart = enterWalk ? .25 * (1 - Smooth((clock.Elapsed.TotalSeconds - since) / .056)) : 0;
            Place(dragTarget);
            StartReaction(Activity.Idle);
            walkRecoveryStrength = strength;
            leaveWalk = turn;
            recoveryTurnStart = turnStart;
            SavePosition();
        }

        private bool SettleDrop(SurfaceStack stack, Rect[] screens)
        {
            var shownDirection = character.RenderTransform as ScaleTransform;
            bool shownLeft = shownDirection == null ? facingLeft : shownDirection.ScaleX < 0;
            var intended = pressRoot + (lastCursor - press);
            foreach (var pose in SeatOptions())
            {
                var target = SillGeometry.NearestDrop(stack, intended, lastCursor, SeatFootprint(pose, shownLeft, true), screens);
                if (target == null) continue;
                facingLeft = shownLeft;
                BeginSeat(target.Item1, target.Item2, pose);
                return true;
            }
            return false;
        }

        private IEnumerable<Pose> SeatOptions()
        {
            var choices = (Pose[])MotionFrames.SeatPoses.Clone();
            for (int remaining = choices.Length; remaining > 0; remaining--)
            {
                int index = seatRandom.Next(remaining);
                yield return choices[index];
                choices[index] = choices[remaining - 1];
            }
        }

        internal void VerifyDropAndPerformance()
        {
            StartReaction(Activity.Idle);
            var screen = surfaces.ScreenBounds().First();
            double x = screen.Left + screen.Width / 2;
            double y = screen.Top + 250;
            var window = new ScreenSurface(new IntPtr(51), new Rect(x - 135, y, 270, 170));
            Place(new Point(x - 85, y + 60));
            BeginDrag(root - new Vector(0, 105));
            MoveDrag(new Point(x, y));
            if (!SettleDrop(new SurfaceStack(new[] { window }), new[] { screen }) ||
                activity != Activity.SettleSeat || seatTarget != new Point(x, y))
                throw new InvalidDataException("Window drop with a head grab");
            since = clock.Elapsed.TotalSeconds - .10;
            Tick();
            if (root.X <= seatOrigin.X || root.X >= seatTarget.X || activity != Activity.SettleSeat)
                throw new InvalidDataException("Drag drop must animate to the window edge");
            captured = isDrag = false;
            StartReaction(Activity.Idle);
            var bar = new ScreenSurface(new IntPtr(52), new Rect(screen.Left, screen.Bottom - 48, screen.Width, 48), true, true);
            Place(new Point(x - 85, screen.Bottom - 165));
            BeginDrag(root - new Vector(0, 105));
            MoveDrag(new Point(x, screen.Bottom - 2));
            if (!SettleDrop(new SurfaceStack(new[] { bar }), new[] { screen }) ||
                activity != Activity.SettleSeat || perch != bar.Handle ||
                seatTarget.Y != bar.Frame.Top)
                throw new InvalidDataException("Taskbar drop at the bottom of the pixel area");
            captured = isDrag = false;

            foreach (var pose in MotionFrames.SeatPoses)
            {
                BeginJump(bar, new Point(x, bar.Frame.Top), pose);
                LandOn(bar, x);
                perch = IntPtr.Zero;
                Tick();
                var expected = motion.At(pose, pose, 0);
                if (root.Y != bar.Frame.Top || character.Source != expected)
                    throw new InvalidDataException("Perch starts with the chosen resting drawing");
                since -= .30;
                Tick();
                if (root.Y != bar.Frame.Top || character.Source != expected)
                    throw new InvalidDataException("Perch must not play a second landing after arrival");
                bool left = facingLeft;
                seatedRest.Preview(clock.Elapsed.TotalSeconds);
                RecordInput();
                if (seatPose != pose || facingLeft != left)
                    throw new InvalidDataException("Preview and wake input must keep the current seat angle");
            }

            StartReaction(Activity.Idle);
            DrawStandingIdle(.20);
            var standingNeutral = character.Source;
            DrawStandingIdle(1.60);
            if (standingNeutral != motion.FloorRestingAt(0) || character.Source == standingNeutral ||
                Canvas.GetTop(character) != 0)
                throw new InvalidDataException("Standing breathing must leave the floor anchor fixed");
            DrawStandingIdle(3.48);
            if (character.Source != motion.StandingAt(3.28, 1))
                throw new InvalidDataException("Standing breathing and blinking must play together");
            DrawStandingIdle(19);
            if (idleStage.Visibility != Visibility.Collapsed)
                throw new InvalidDataException("Standing idle must not start a stage performance");
            DrawStandingIdle(4.17);
            if (character.Source != standingNeutral)
                throw new InvalidDataException("Standing breath must return to the floor rest entry frame");

            double patBaseScale = displayScale;
            double patIdleFeet;
            var patIdleBounds = InputBadgeCharacterBounds(out patIdleFeet);
            Pat();
            if (activity != Activity.Pat)
                throw new InvalidDataException("Standing head-pat must enter Activity.Pat");
            foreach (double sample in new[] { 0.0, 0.8, 1.8, PatCycle.Duration - 0.02 })
            {
                since = clock.Elapsed.TotalSeconds - sample;
                Tick();
                double patFeet;
                var patBounds = InputBadgeCharacterBounds(out patFeet);
                if (activity != Activity.Pat || character.Source != motion.PatAt(sample) ||
                    Math.Abs(displayScale - patBaseScale) > 1e-6 ||
                    Math.Abs(patBounds.Top - patIdleBounds.Top) > 1 || Math.Abs(patBounds.Bottom - patIdleBounds.Bottom) > 1)
                    throw new InvalidDataException("Standing pat must play 28fps sequence with zero scale or badge shift at " + sample);
            }
            if (motion.PatAt(1.2) == standingNeutral || motion.PatAt(1.2) == motion.At(Pose.Pat, Pose.Pat, 0))
                throw new InvalidDataException("Standing pat must use the dedicated multi-frame pat sequence");
            Pat();
            if (activity != Activity.Pat || clock.Elapsed.TotalSeconds - since < PatCycle.Duration - 0.5)
                throw new InvalidDataException("Repeated head clicks during pat must not abruptly restart mid-bow");
            since = clock.Elapsed.TotalSeconds - (PatCycle.Duration + 0.02);
            Tick();
            if (activity != Activity.Idle || character.Source != standingNeutral || Math.Abs(displayScale - patBaseScale) > 1e-6)
                throw new InvalidDataException("Standing pat must return cleanly to standing idle");

            if (ClassifyClickZone(new Point(92 * displayScale, 42 * displayScale)) != ClickZone.Head ||
                ClassifyClickZone(new Point(92 * displayScale, 70 * displayScale)) != ClickZone.Chest ||
                ClassifyClickZone(new Point(60 * displayScale, 70 * displayScale)) != ClickZone.None ||
                ClassifyClickZone(new Point(92 * displayScale, 110 * displayScale)) != ClickZone.None)
                throw new InvalidDataException("Standing click hit zones must separate head, torso chest, ponytail, and skirt");
            Shy();
            if (activity != Activity.Shy)
                throw new InvalidDataException("Standing chest click must enter Activity.Shy");
            foreach (double sample in new[] { 0.0, 0.8, 2.0, ShyCycle.Duration - 0.02 })
            {
                since = clock.Elapsed.TotalSeconds - sample;
                Tick();
                double shyFeet;
                var shyBounds = InputBadgeCharacterBounds(out shyFeet);
                if (activity != Activity.Shy || character.Source != motion.ShyAt(sample) ||
                    Math.Abs(displayScale - patBaseScale) > 1e-6 ||
                    Math.Abs(shyBounds.Top - patIdleBounds.Top) > 1 || Math.Abs(shyBounds.Bottom - patIdleBounds.Bottom) > 1)
                    throw new InvalidDataException("Standing shy must play 28fps sequence with zero scale or badge shift at " + sample);
            }
            if (motion.ShyAt(1.0) == standingNeutral || motion.ShyAt(1.0) == motion.PatAt(1.0))
                throw new InvalidDataException("Standing shy must use its dedicated multi-frame shy blush sequence");
            Shy();
            if (activity != Activity.Shy || clock.Elapsed.TotalSeconds - since < ShyCycle.Duration - 0.5)
                throw new InvalidDataException("Repeated chest clicks during shy must not abruptly restart mid-animation");
            since = clock.Elapsed.TotalSeconds - (ShyCycle.Duration + 0.02);
            Tick();
            if (activity != Activity.Idle || character.Source != standingNeutral || Math.Abs(displayScale - patBaseScale) > 1e-6)
                throw new InvalidDataException("Standing shy must return cleanly to standing idle");

            foreach (IdlePerformance scene in Enum.GetValues(typeof(IdlePerformance)))
            {
                PreviewPerformance(scene);
                DrawStandingIdle(3);
                if (idleStage.Visibility != Visibility.Visible || Canvas.GetTop(character) >= 0)
                    throw new InvalidDataException("Idle scene does not rise");
                DrawStandingIdle(10);
                DrawStandingIdle(.25);
                if (idleStage.Visibility != Visibility.Collapsed || Canvas.GetTop(character) != 0)
                    throw new InvalidDataException("Idle scene does not clear and land");
            }
        }

        private void StartReaction(Activity next)
        {
            partyCount = 0;
            reactionStart = drawnPose;
            activity = next;
            floorPreviewRequested = false;
            enterWalk = leaveWalk = false;
            walkRecoveryStrength = 0;
            idleStage.Clear();
            previewPerformance = null;
            since = clock.Elapsed.TotalSeconds;
            if (next == Activity.Sit) seatedRest.Reset(since);
            else if (next != Activity.RiseSeat)
            {
                perch = IntPtr.Zero;
                SetTaskbarPerch(false);
            }
            if (next == Activity.Idle) standingInput = since;
            UpdateRenderPacing();
        }

        private void RecordInput(bool mouse = false)
        {
            standingInput = clock.Elapsed.TotalSeconds;
            floorPreviewRequested = false;
            seatedRest.Input(standingInput);
            if (mouse && Topmost) nextLayerCheck = 0;
            if (mouse && taskbarPerch) nextPerchCheck = 0;
            if (activity == Activity.FloorRest || (activity == Activity.Sit && seatedRest.Recline > 0))
            {
                if (rendering && !usingFastRender && pacedIntervalMs > 16)
                {
                    pacedIntervalMs = 16;
                    pacedRender.Interval = TimeSpan.FromMilliseconds(16);
                }
            }
        }

        private bool IsGettingUp { get { return activity == Activity.RiseSeat || activity == Activity.TurnUpright; } }

        private void WhenUpright(Action next)
        {
            if (!HasSeat && !IsGettingUp && activity != Activity.FloorRest)
            {
                next();
                return;
            }
            afterUpright = next;
            seatedRest.Input(clock.Elapsed.TotalSeconds);
            if (!HasSeat) return;

            var mirror = character.RenderTransform as ScaleTransform;
            riseLeft = mirror == null ? facingLeft : mirror.ScaleX < 0;
            riseFrom = activity == Activity.Sit ? 1 : seatEntryProgress;
            riseWaking = activity == Activity.Sit && seatedRest.Recline > 0;
            riseStartFrame = character.Source as DrawingImage;
            StartReaction(Activity.RiseSeat);
        }

        private void FinishUpright()
        {
            var next = afterUpright;
            afterUpright = null;
            StartReaction(Activity.Idle);
            if (next != null) next();
        }

        private void BeginUprightTurn(bool left)
        {
            turnLeft = left;
            StartReaction(Activity.TurnUpright);
        }

        private void UpdateTopmost() { Topmost = planner.Data.AlwaysOnTop || taskbarPerch; }

        private void SetTaskbarPerch(bool value, Rect? taskbarFrame = null)
        {
            inputToolbarTaskbar = value ? taskbarFrame : null;
            if (taskbarPerch != value)
            {
                taskbarPerch = value;
                UpdateTopmost();
            }
            if (value) DesktopSurfaces.KeepAboveTaskbar(windowHandle, perch);
        }

        private Rect SeatFootprint(Pose pose, bool left, bool mirrorFront = false)
        {
            return SillGeometry.SeatFootprint(motion.RestingBounds(pose), SizeScale, left && (pose != Pose.SitFront || mirrorFront));
        }

        private double? JumpSill(SurfaceStack stack, ScreenSurface surface, double x, Rect[] screens, Pose pose)
        {
            var left = stack.NearestExposed(surface, x, SeatFootprint(pose, true), screens, double.NegativeInfinity, root.X - .001);
            var right = stack.NearestExposed(surface, x, SeatFootprint(pose, false), screens, root.X, double.PositiveInfinity);
            if (!right.HasValue || (left.HasValue && Math.Abs(left.Value - x) < Math.Abs(right.Value - x)))
                return left;
            return right;
        }

        private void SitNearby()
        {
            var stack = surfaces.Snapshot();
            var screens = surfaces.ScreenBounds().ToArray();
            var windows = stack.Windows.Where(surface => surface.Handle != perch && surface.CanLand && !surface.IsTaskbar).ToArray();
            if (windows.Length == 0) { Caption("当前没有可落座的应用窗口。"); return; }
            foreach (var pose in SeatOptions())
            {
                var target = windows.Select(surface =>
                    {
                        double? x = JumpSill(stack, surface, root.X, screens, pose);
                        if (x.HasValue && Math.Abs(x.Value - root.X) < 35 && Math.Abs(surface.Frame.Top - root.Y) < 35)
                            x = JumpSill(stack, surface, root.X + (facingLeft ? -65 : 65), screens, pose) ?? x;
                        return x.HasValue ? Tuple.Create(surface, new Point(x.Value, surface.Frame.Top)) : null;
                    }).Where(candidate => candidate != null).OrderBy(candidate => (candidate.Item2 - root).LengthSquared).FirstOrDefault();
                if (target == null) continue;
                WhenUpright(() => BeginJump(target.Item1, target.Item2, pose));
                return;
            }
            Caption("窗沿被挡住，或艾拉坐下后会超出屏幕。");
        }

        private void BeginJump(ScreenSurface surface, Point target, Pose pose)
        {
            seatPose = pose;
            mirrorFrontSeat = false;
            facingLeft = target.X < root.X;
            jumpOrigin = root;
            jumpLanding = target;
            jumpTarget = surface;
            jump = SillGeometry.WindowJump(root, target, SizeScale);
            jumpStartPose = activity == Activity.Sit ? drawnPose : Pose.Idle;
            nextPerchCheck = 0;
            StartReaction(Activity.Jump);
        }

        private void LandOn(ScreenSurface surface, double x)
        {
            perch = surface.Handle;
            SetTaskbarPerch(surface.IsTaskbar, surface.Frame);
            perchOffset = x - surface.Frame.Left;
            Place(new Point(surface.Frame.Left + perchOffset, surface.SeatY));
            nextPerchCheck = 0;
            StartReaction(Activity.Sit);
        }

        private void PlaceLooseSeat()
        {
            var screen = surfaces.ScreenBounds().OrderBy(area =>
                (root - new Point(Limit(root.X, area.Left, area.Right), Limit(root.Y, area.Top, area.Bottom))).LengthSquared).First();
            var bounds = SeatFootprint(seatPose, facingLeft, mirrorFrontSeat);
            Place(new Point(Limit(root.X, screen.Left - bounds.Left, screen.Right - bounds.Right),
                Limit(root.Y, screen.Top - bounds.Top, screen.Bottom - bounds.Bottom)));
        }

        private void TickSeat(double time)
        {
            AdvanceSeatRest(time);
            Draw(seatPose, Pose.Lie, seatedRest.Recline, 0, 0,
                interactive ? motion.SeatedLiveAt(seatPose, seatedRest) : motion.SeatedAt(seatPose, seatedRest),
                seatPose == Pose.SitFront ? (bool?)mirrorFrontSeat : null);
        }

        private void AdvanceSeatRest(double time)
        {
            bool front = seatPose == Pose.SitFront;
            bool canRecline = activity == Activity.Sit && activityInput != null && activityInput.Registered;
            if (front) seatedRest.AdvanceFront(time, canRecline);
            else if (seatPose == Pose.SitSide) seatedRest.AdvanceProfile(time, canRecline);
            else seatedRest.AdvanceQuarter(time, canRecline);
        }

        private void BeginFloorRest()
        {
            if (!IsVisible) Show();
            if (activity == Activity.FloorRest) { seatedRest.Input(clock.Elapsed.TotalSeconds); return; }
            if (activity != Activity.Idle) return;
            if (character.Source != motion.FloorRestingAt(0))
            {
                floorPreviewRequested = true;
                return;
            }
            floorOrigin = root;
            floorFacingLeft = facingLeft;
            StartReaction(Activity.FloorRest);
            SetFloorShift();
            seatedRest.BeginFloorRest(since);
        }

        private void SetFloorShift()
        {
            var bounds = SillGeometry.SeatFootprint(motion.FloorRestBounds, displayScale, floorFacingLeft);
            floorArea = surfaces.WorkingArea(floorOrigin);
            floorShift = Limit(floorOrigin.X, floorArea.Left - bounds.Left, floorArea.Right - bounds.Right) - floorOrigin.X;
        }

        private void PreviewSeatedRest()
        {
            if (!IsVisible) Show();
            if (IsGettingUp || activity == Activity.FloorRest)
            {
                WhenUpright(PreviewSeatedRest);
                return;
            }
            if (!HasSeat)
            {
                seatPose = SeatOptions().First();
                mirrorFrontSeat = false;
            }
            if (activity == Activity.SettleSeat) Place(seatTarget);
            if (activity != Activity.Sit) StartReaction(Activity.Sit);
            nextPerchCheck = 0;
            double now = clock.Elapsed.TotalSeconds;
            CheckPerch(now, false);
            if (perch == IntPtr.Zero) PlaceLooseSeat();
            seatedRest.Preview(now);
        }

        private void BeginSeat(ScreenSurface surface, Point target, Pose pose)
        {
            seatPose = pose;
            seatOrigin = root;
            seatTarget = target;
            seatEntryProgress = 0;
            mirrorFrontSeat = pose == Pose.SitFront && facingLeft;
            seatStartFrame = character.Source as DrawingImage;
            seatWalkPhase = drawnWalkPhase;
            seatWalkStrength = drawnPose == Pose.Contact ? drawnWalkStrength : 0;
            StartReaction(Activity.SettleSeat);
            perch = surface.Handle;
            SetTaskbarPerch(surface.IsTaskbar, surface.Frame);
            perchOffset = target.X - surface.Frame.Left;
        }

        private void CheckPerch(double time, bool riseOnLost = true)
        {
            if (perch == IntPtr.Zero || time < nextPerchCheck) return;
            nextPerchCheck = time + .09;
            var stack = surfaces.Snapshot();
            var surface = stack.Find(perch);
            var screens = surfaces.ScreenBounds().ToArray();
            if (surface != null && surface.IsTaskbar)
                surface = SillGeometry.BottomTaskbarSeat(surface, screens);
            var x = surface == null ? null : stack.NearestExposed(surface, surface.Frame.Left + perchOffset,
                SeatFootprint(seatPose, facingLeft, mirrorFrontSeat), screens, double.NegativeInfinity, double.PositiveInfinity);
            if (!x.HasValue)
            {
                if (riseOnLost) WhenUpright(delegate { Place(Clamp(root)); SavePosition(); });
                else
                {
                    perch = IntPtr.Zero;
                    SetTaskbarPerch(false);
                }
                return;
            }
            SetTaskbarPerch(surface.IsTaskbar, surface.Frame);
            perchOffset = x.Value - surface.Frame.Left;
            Place(new Point(x.Value, surface.SeatY));
        }

        private void ClimbWall()
        {
            var area = surfaces.WorkingArea(root);
            double left = area.Left + 2, right = area.Right - 2;
            var wallFrom = new List<Point> { new Point(left, area.Top + 158), new Point(right, area.Top + 158) };
            foreach (var surface in surfaces.Snapshot().Windows.Where(window => window.CanLand && !window.IsTaskbar))
            {
                if (root.Y + 14 < surface.Frame.Top + 240 || root.Y > surface.Frame.Bottom + 6) continue;
                if (surface.Frame.Left > left + 80) wallFrom.Add(new Point(surface.Frame.Left, Math.Max(area.Top + 158, surface.Frame.Top + 125)));
                if (surface.Frame.Right < right - 80) wallFrom.Add(new Point(surface.Frame.Right, Math.Max(area.Top + 158, surface.Frame.Top + 125)));
            }
            var wall = wallFrom.Where(p => root.Y - p.Y >= 56 && p.X >= left && p.X <= right)
                .OrderBy(p => Math.Abs(p.X - root.X)).FirstOrDefault();
            if (wall == new Point()) { Caption("这里没有足够高的可攀爬边缘。"); return; }
            bool wallOnLeft = wall.X < root.X;
            var start = Clamp(new Point(root.X, root.Y));
            climbStart = new Point(wall.X, start.Y);
            climbTop = Math.Max(wall.Y, start.Y - 145);
            approachStart = start;
            approachDuration = Math.Abs(climbStart.X - start.X) / (WalkSpeed * SizeScale);
            climbFall = null;
            facingLeft = wallOnLeft;
            StartReaction(Activity.Approach);
        }

        internal void VerifyParty(string folder)
        {
            string path = System.IO.Path.Combine(folder,"counter","party","stats.json");
            var seed = new SavedStats();
            seed.Total.Keyboard = 9989;
            seed.Total.Left = 9;
            StatsStore.Save(path,seed);
            using (var counter = new InputCounter(path))
            {
                inputCounter = counter;
                try
                {
                    counter.Update();
                    milestones.Observe(counter.Total);
                    counter.Keyboard(30,0,65);
                    counter.Keyboard(30,0,65);
                    if (TickParty(0)) throw new InvalidDataException("Early celebration");
                    counter.Mouse(1);
                    if (counter.BeforeMilestone(10000)!=9999 || !TickParty(1) || partyCount!=10000 || !TickParty(2.95))
                        throw new InvalidDataException("Missing party at combined count");
                    if (TickParty(7.1) || TickParty(8)) throw new InvalidDataException("Repeated party");
                    previewParty=true;
                    if (!TickParty(9) || partyCount!=20000 || counter.Total!=10000 || TickParty(16))
                        throw new InvalidDataException("Preview changed statistics");
                }
                finally { inputCounter=null; standingInput=clock.Elapsed.TotalSeconds; }
            }
        }

        private bool TickParty(double now)
        {
            bool seated = activity == Activity.Sit;
            if (!seated && activity != Activity.Idle) return false;
            if (partyCount == 0)
            {
                if (captured || inputCounter == null || previewPerformance.HasValue || leaveWalk ||
                    (seated && (seatedRest.Recline > 0 || seatedRest.Accent != SeatGesture.None))) return false;
                var total = inputCounter.Total;
                decimal target = milestones.Take(total);
                bool preview = target==0 && previewParty;
                if (preview) target = milestones.Preview(total);
                if (target == 0) return false;
                StartBadgeParty(target,seated,preview,now);
                partyCount=target;
                previewParty = false;
                partyStart = now;
            }
            if (seated)
            {
                CheckPerch(now);
                if (activity != Activity.Sit) return false;
            }
            bool left = seated && seatPose == Pose.SitFront ? mirrorFrontSeat : facingLeft;
            // Continue the current breathing/blink phase until the first gesture.
            if (!seated && (now-partyStart < Celebration.Reach || now-partyStart >= Celebration.Return))
            {
                if (now-partyStart < Celebration.Duration)
                {
                    DrawStandingIdle(now-since);
                    return true;
                }
            }
            var frame = PartyFrame(motion, celebration, seated ? seatPose : Pose.Idle, now-partyStart, partyCount,left,seatedRest);
            if (frame == null)
            {
                partyCount = 0;
                celebration.Release();
                MotionFrames.TrimMemory();
                standingInput = now;
                if (seated) seatedRest.Reset(now);
                return false;
            }
            Draw(Pose.Idle,Pose.Idle,1,0,0,frame,left);
            return true;
        }

        internal static DrawingImage PartyFrame(MotionFrames bank, Celebration party, Pose pose, double t, decimal count, bool left, SeatedRest rest)
        {
            if (pose != Pose.Idle)
            {
                if (t >= PartyEnd) return null;
                if (t < PartyBrace) return bank.SeatBracingAt(pose,rest,Smooth(t/PartyBrace));
                if (t < PartyLead) return bank.PartyRiseAt(pose,(t-PartyBrace)/(PartyLead-PartyBrace));
                if (t >= PartyLead+Celebration.Duration)
                    return bank.PartyRiseAt(pose,(PartyEnd-t)/(PartyEnd-PartyLead-Celebration.Duration));
                t -= PartyLead;
            }
            return t >= Celebration.Duration ? null : party.At(bank,t,count,left);
        }

        private void Tick()
        {
            double time = clock.Elapsed.TotalSeconds, t = time - since;
            if (caption.IsOpen && time >= captionUntil) caption.IsOpen = false;
            if (TickParty(time)) return;
            switch (activity)
            {
                case Activity.Drag:
                    DrawWalk(walkDistance / WalkCycle.CycleDistance, t, time - lastTravel);
                    break;
                case Activity.SettleSeat:
                    TickSeatEntry(time, t);
                    break;
                case Activity.Sit:
                    CheckPerch(time);
                    if (activity == Activity.Sit) TickSeat(time);
                    break;
                case Activity.RiseSeat:
                    TickSeatRise(time, t);
                    break;
                case Activity.TurnUpright:
                    TickUprightTurn(t);
                    break;
                case Activity.FloorRest:
                    seatedRest.Advance(time, false, false, true);
                    double progress = seatedRest.Recline;
                    var floorFrame = interactive ? motion.FloorSleepLiveAt(seatedRest) : motion.FloorSleepAt(seatedRest);
                    // Keep the room made by earlier cels so a narrowing pose
                    // cannot pull the window back before the next wider cel.
                    var footprint = SillGeometry.SeatFootprint(motion.FloorClearanceAt(progress), displayScale, floorFacingLeft);
                    double preferredX = floorOrigin.X + floorShift * Smooth((progress - .40) / .46);
                    double pixelMargin = .5 / surfaces.ScaleX;
                    double visibleX = Limit(preferredX, floorArea.Left - footprint.Left + pixelMargin,
                        floorArea.Right - footprint.Right - pixelMargin);
                    var floorPosition = new Point(visibleX, floorOrigin.Y);
                    if (root != floorPosition) Place(floorPosition);
                    Draw(Pose.Idle, Pose.Lie, progress, 0, 0, floorFrame, floorFacingLeft);
                    if (progress == 0 && (t > .09 || afterUpright != null)) FinishUpright();
                    break;
                case Activity.Jump:
                    TickJump(t);
                    break;
                case Activity.Approach:
                    if (t >= approachDuration) { Place(climbStart); StartReaction(Activity.Climb); break; }
                    Place(new Point(approachStart.X + (climbStart.X - approachStart.X) * t / approachDuration, approachStart.Y));
                    DrawWalk(t * WalkSpeed / WalkCycle.CycleDistance, t, 0);
                    break;
                case Activity.Climb:
                    TickClimb(t);
                    break;
                case Activity.Dance:
                    if (t >= 3.6) { StartReaction(Activity.Idle); break; }
                    if (t < .22) Draw(reactionStart, Pose.Dance, Smooth(t / .22), 0, 0);
                    else Draw(Pose.Dance, Pose.DanceFar, .5 - .5 * Math.Cos((t - .22) * Math.PI / .45),
                        Math.Sin(t * Math.PI / .45) * 4, -2 * Math.Abs(Math.Sin(t * Math.PI / .45)));
                    break;
                case Activity.Pat:
                    if (t >= PatCycle.Duration) { StartReaction(Activity.Idle); Draw(Pose.Idle, 0, 0); }
                    else Draw(Pose.Idle, Pose.Idle, 1, 0, 0, interactive ? motion.PatLiveAt(t) : motion.PatAt(t));
                    break;
                case Activity.Shy:
                    if (t >= ShyCycle.Duration) { StartReaction(Activity.Idle); Draw(Pose.Idle, 0, 0); }
                    else Draw(Pose.Idle, Pose.Idle, 1, 0, 0, interactive ? motion.ShyLiveAt(t) : motion.ShyAt(t));
                    break;
                case Activity.Food:
                    if (t >= 2.4) StartReaction(Activity.Idle);
                    else if (!servingTea) Draw(reactionStart, Pose.Biscuit, Smooth(t / .24), 0, 0);
                    else if (t < .30) Draw(reactionStart, Pose.Tea, Smooth(t / .30), 0, 0);
                    else if (t < 1.65) Draw(Pose.Tea, Pose.Sip, Smooth((t - .30) / .28), 0, 0);
                    else Draw(Pose.Sip, Pose.Tea, Smooth((t - 1.65) / .28), 0, 0);
                    break;
                default:
                    bool idleLongEnough = activityInput != null && activityInput.Registered &&
                        !previewPerformance.HasValue && time - standingInput >= SeatedRest.IdleSeconds;
                    if ((floorPreviewRequested || idleLongEnough) && !captured && idleStage.Visibility != Visibility.Visible &&
                        character.Source == motion.FloorRestingAt(0))
                        BeginFloorRest();
                    else DrawStandingIdle(t);
                    break;
            }
        }

        private void TickSeatEntry(double time, double elapsed)
        {
            if (taskbarPerch) DesktopSurfaces.KeepAboveTaskbar(windowHandle, perch);
            double gather = seatWalkStrength > 0 ? SeatGatherSeconds : .035;
            Place(seatOrigin + (seatTarget - seatOrigin) * Smooth(elapsed / (gather + SeatLoweringSeconds)));
            if (elapsed < gather)
            {
                double turn = StandingTurnPhase * (1 - Smooth(elapsed / gather));
                Draw(Pose.Contact, Pose.Contact, 1, 0, 0, motion.UprightTurnAt(turn));
                return;
            }
            seatEntryProgress = Limit((elapsed - gather) / (SeatEntrySeconds - SeatGatherSeconds), 0, 1);
            Draw(seatPose, seatPose, 1, 0, 0, motion.SeatEntryAt(seatPose, seatEntryProgress));
            if (seatEntryProgress < 1) return;

            seatStartFrame = null;
            nextPerchCheck = 0;
            StartReaction(Activity.Sit);
            CheckPerch(time);
            SavePosition();
        }

        private void TickSeatRise(double time, double elapsed)
        {
            if (taskbarPerch) DesktopSurfaces.KeepAboveTaskbar(windowHandle, perch);
            if (riseWaking)
            {
                AdvanceSeatRest(time);
                var awakeFrame = interactive ? motion.SeatedLiveAt(seatPose, seatedRest) : motion.SeatedAt(seatPose, seatedRest);
                Draw(seatPose, Pose.Lie, seatedRest.Recline, 0, 0, awakeFrame, riseLeft);
                if (seatedRest.Recline == 0)
                {
                    riseWaking = false;
                    riseStartFrame = motion.SeatedAt(seatPose, seatedRest);
                    since = time;
                }
                return;
            }

            double brace = riseFrom == 1 ? .11 : .033;
            if (elapsed < brace)
            {
                var first = riseFrom == 1 && elapsed >= .018
                    ? motion.SeatBracingAt(seatPose, seatedRest, Smooth((elapsed - .018) / (brace - .018)))
                    : riseStartFrame;
                Draw(seatPose, seatPose, 1, 0, 0, first, riseLeft);
                return;
            }

            double remaining = riseFrom - (elapsed - brace) / SeatRiseSeconds;
            if (remaining > 0)
            {
                Draw(seatPose, seatPose, 1, 0, 0, motion.SeatEntryAt(seatPose, remaining), riseLeft);
                return;
            }

            Draw(Pose.Contact, Pose.Contact, 1, 0, 0, motion.UprightTurnAt(0), riseLeft);
            drawnWalkPhase = drawnWalkStrength = 0;
            riseStartFrame = null;
            BeginUprightTurn(riseLeft);
        }

        private void TickUprightTurn(double elapsed)
        {
            double duration = StandingTurnPhase * UprightTurnSeconds;
            if (elapsed < duration)
            {
                double phase = StandingTurnPhase * Smooth(elapsed / duration);
                var drawing = elapsed < .012 ? character.Source as DrawingImage : motion.UprightTurnAt(phase);
                Draw(Pose.Contact, Pose.Contact, 1, 0, 0, drawing, turnLeft);
                return;
            }
            facingLeft = turnLeft;
            Draw(Pose.Idle, 0, 0);
            FinishUpright();
        }

        private void DrawWalk(double cycles, double time, double stoppedFor)
        {
            drawnWalkPhase = cycles;
            drawnWalkStrength = WalkStrength(time, stoppedFor);
            Draw(Pose.Contact, Pose.Contact, 1, 0, 0, motion.WalkingAt(cycles, drawnWalkStrength));
        }

        private static double WalkStrength(double time, double stoppedFor)
        {
            // Keep walk active cleanly during slow drags instead of decaying back to standing on micro-pauses.
            return Smooth(time / .08);
        }

        private void DrawStandingIdle(double time)
        {
            if (leaveWalk && time < .14 && walkRecoveryStrength > 0)
            {
                // Finish the current half-step smoothly into the nearest legs-together Passing pose (0.0 or 0.5)
                // before settling into standing-idle-v9.
                double startCycles = walkDistance / WalkCycle.CycleDistance;
                double frac = startCycles - Math.Floor(startCycles);
                double targetFrac = frac <= .5 ? .5 : 1.0;
                double remaining = targetFrac - frac;
                if (remaining > .38) remaining = 0;
                double u = Smooth(time / .14);
                var walk = motion.WalkingAt(startCycles + remaining * u, walkRecoveryStrength * (1 - u));
                Draw(Pose.Contact, Pose.Contact, 1, 0, 0, walk);
                return;
            }
            leaveWalk = false;
            if (time < .20)
            {
                Draw(Pose.Idle, 0, 0);
                return;
            }
            double standingTime = time - .20;
            if (previewPerformance.HasValue)
            {
                var scene = previewPerformance.Value;
                if (standingTime < IdleStage.Duration(scene)) DrawPerformance(scene, standingTime);
                else StartReaction(Activity.Idle);
                return;
            }
            double cycle = standingTime % 24;
            double blink = cycle - (cycle < 6 ? 3.2 : cycle < 14 ? 10.6 : cycle < 19 ? 16.9 : 21.7);
            double eyes = blink >= 0 && blink < .18 ? Gesture(blink, .065, .025, .09) : 0;
            Draw(Pose.Idle, Pose.Idle, 1, 0, 0, interactive ? motion.StandingLiveAt(standingTime, eyes) : motion.StandingAt(standingTime, eyes));
        }

        private void PreviewParty()
        {
            if (!IsVisible) Show();
            RecordInput();
            if (partyCount == 0) { previewParty = true; UpdateRenderPacing(); }
        }

        private void PreviewPerformance(IdlePerformance scene)
        {
            WhenUpright(delegate
            {
                Place(Clamp(root));
                StartReaction(Activity.Idle);
                previewPerformance = scene;
                UpdateRenderPacing();
            });
        }

        private void DrawPerformance(IdlePerformance scene, double time)
        {
            idleStage.Show(scene, time, facingLeft);
            double lift = Gesture(time, 1.4, IdleStage.Duration(scene) - 3.25, 1.85);
            double y = -13 * lift + lift * Math.Sin(time * 3.1) * 1.3;
            double x = Math.Sin(time * 1.45) * 2.5 * lift;
            if (scene == IdlePerformance.Tea)
            {
                if (time < 1.9) Draw(Pose.Idle, Pose.IdleLook, Gesture(time, .55, .30, 1.05), x, y);
                else if (time < 3.15) Draw(Pose.Idle, Pose.Tea, Smooth((time - 1.9) / 1.25), x, y);
                else if (time < 5.65) Draw(Pose.Tea, Pose.Sip, Gesture(time - 3.15, .65, .85, 1.0), x, y);
                else Draw(Pose.Tea, Pose.Idle, Smooth((time - 5.65) / 1.55), x, y);
            }
            else
            {
                if (time < 2.25) Draw(Pose.Idle, Pose.IdleLook, Gesture(time, 1.05, .55, .65), x, y);
                else if (time < 4.65) Draw(Pose.Idle, Pose.Pat, Gesture(time - 2.25, .72, .68, 1), x, y);
                else Draw(Pose.Idle, Pose.IdleLook, Gesture(time - 4.65, .45, .30, .65), x, y);
            }
        }

        private static double Gesture(double time, double start, double hold, double release)
        {
            if (time < start) return Smooth(time / start);
            return 1 - Smooth((time - start - hold) / release);
        }

        private static double Smooth(double t)
        {
            t = Limit(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private void TickJump(double time)
        {
            double preparation = jumpTarget == null ? 0 : .23;
            const double landing = .17;
            if (jumpTarget != null && clock.Elapsed.TotalSeconds >= nextPerchCheck)
            {
                nextPerchCheck = clock.Elapsed.TotalSeconds + .09;
                if (FindLanding() == null)
                {
                    if (time < preparation) { StartReaction(Activity.Idle); Caption("落点被遮挡了。"); }
                    else
                    {
                        var safe = Clamp(jumpOrigin);
                        facingLeft = safe.X < root.X;
                        jump = new JumpArc(root, safe, 8);
                        jumpTarget = null;
                        StartReaction(Activity.Jump);
                    }
                    return;
                }
            }
            if (time < .13 && preparation > 0) { Draw(jumpStartPose, Pose.Crouch, Smooth(time / .13), 0, 0); return; }
            if (time < preparation) { Draw(Pose.Crouch, Pose.PushOff, Smooth((time - .13) / .10), 0, 0); return; }
            double moving = time - preparation;
            Place(jump.At(moving));
            if (moving < jump.Duration)
            {
                var descending = jump.Duration - jump.ApexTime;
                var riseEnd = jump.ApexTime * .49;
                var descendEnd = jump.ApexTime + descending * .71;
                if (jumpTarget == null) Draw(Pose.Air, Pose.Descend, Smooth(moving / (jump.Duration * .8)), 0, 0);
                else if (moving < riseEnd) Draw(Pose.PushOff, Pose.Rise, Smooth(moving / riseEnd), 0, 0);
                else if (moving < jump.ApexTime) Draw(Pose.Rise, Pose.Air, Smooth((moving - riseEnd) / (jump.ApexTime - riseEnd)), 0, 0);
                else if (moving < descendEnd) Draw(Pose.Air, Pose.Descend, Smooth((moving - jump.ApexTime) / (descendEnd - jump.ApexTime)), 0, 0);
                else Draw(Pose.Descend, Pose.Land, Smooth((moving - descendEnd) / (jump.Duration - descendEnd)), 0, 0);
                return;
            }
            var target = FindLanding();
            if (target != null) { LandOn(target, jumpLanding.X); return; }
            if (moving < jump.Duration + landing) { Draw(Pose.Descend, Pose.Land, Smooth((moving - jump.Duration) / landing), 0, 0); return; }
            Place(Clamp(root)); StartReaction(Activity.Idle);
        }

        private ScreenSurface FindLanding()
        {
            if (jumpTarget == null) return null;
            var stack = surfaces.Snapshot();
            var target = stack.Find(jumpTarget.Handle);
            return target != null && Math.Abs(target.Frame.Top - jumpLanding.Y) <= 12 &&
                stack.NearestExposed(target, jumpLanding.X, SeatFootprint(seatPose, facingLeft), surfaces.ScreenBounds(),
                    jumpLanding.X, jumpLanding.X) == jumpLanding.X ? target : null;
        }

        private void TickClimb(double time)
        {
            double length = climbStart.Y - climbTop, duration = length / 98.0;
            if (time < duration)
            {
                double steps = time / .32;
                double phase = steps - Math.Floor(steps);
                double lift = (Math.Floor(steps) + phase * phase * (3 - 2 * phase)) * .32 * 98;
                Place(new Point(climbStart.X, climbStart.Y - Math.Min(length, lift)));
                bool near = ((int)steps % 2) == 0;
                Draw(near ? Pose.Climb : Pose.ClimbFar, near ? Pose.ClimbFar : Pose.Climb, Smooth(phase), 0, 0);
                return;
            }
            var peak = new Point(climbStart.X, climbTop);
            if (time < duration + .7) { Place(peak); Draw(Pose.ClimbFar, 0, 0); return; }
            if (climbFall == null)
            {
                var down = Clamp(new Point(climbStart.X + (facingLeft ? 54 : -54), climbStart.Y));
                climbFall = new JumpArc(peak, down, 14);
            }
            double fall = time - duration - .7;
            Place(climbFall.At(fall));
            if (fall < climbFall.Duration)
            {
                if (fall < climbFall.ApexTime) Draw(Pose.ClimbFar, Pose.Air, Smooth(fall / climbFall.ApexTime), 0, 0);
                else Draw(Pose.Air, Pose.Descend, Smooth((fall - climbFall.ApexTime) / (climbFall.Duration - climbFall.ApexTime)), 0, 0);
            }
            else { StartReaction(Activity.Idle); SavePosition(); }
        }

        private void Draw(Pose pose, double x, double y)
        {
            Draw(pose, pose, 1, x, y);
        }

        private void Draw(Pose first, Pose next, double progress, double x, double y, DrawingImage alternate = null, bool? mirrorLeft = null)
        {
            if (!motion.Connects(first, next)) first = Pose.Idle;
            var frame = alternate ?? motion.At(first, next, progress);
            if (character.Source != frame) character.Source = frame;
            if (activity == Activity.Jump || HasSeat || IsGettingUp || activity == Activity.Drag)
            {
                if (displayScale != SizeScale)
                {
                    ApplySize(SizeScale);
                    Place(root);
                }
            }
            else if (activity != Activity.FloorRest) FitOnScreen(
                ((activity == Activity.Idle && idleStage.Visibility != Visibility.Visible) || activity == Activity.Pat || activity == Activity.Shy)
                ? motion.At(Pose.Idle, Pose.Idle, 0) : frame);
            drawnPose = progress < .5 ? first : next;
            var mirror = character.RenderTransform as ScaleTransform;
            double scale = (mirrorLeft ?? facingLeft) ? -1 : 1;
            if (mirror == null || mirror.ScaleX != scale)
            {
                character.RenderTransformOrigin = new Point(.5, .5);
                character.RenderTransform = new ScaleTransform(scale, 1);
            }
            double cx = x * displayScale, cy = y * displayScale;
            if (drawnCharX != cx) { drawnCharX = cx; Canvas.SetLeft(character, cx); }
            if (drawnCharY != cy) { drawnCharY = cy; Canvas.SetTop(character, cy); }
        }

        private void FitOnScreen(DrawingImage frame)
        {
            if (!fittedArea.Contains(root)) fittedArea = surfaces.WorkingArea(root);
            var bounds = MotionFrames.VisibleBounds(frame);
            double above = Math.Max(1, MotionFrames.AnchorY - bounds.Top);
            double below = Math.Max(1, bounds.Bottom - MotionFrames.AnchorY);
            double safeScale = Math.Min((root.Y - fittedArea.Top - 3) / above, (fittedArea.Bottom - root.Y - 3) / below);
            double effective = Math.Min(SizeScale, Math.Max(.40, safeScale));
            if (Math.Abs(displayScale - effective) < .008) return;
            ApplySize(effective);
            Place(root);
        }

        private void Pat()
        {
            if (HasSeat || IsGettingUp || activity == Activity.FloorRest || activity == Activity.Pat) RecordInput();
            else StartReaction(Activity.Pat);
            Say("嗯……谢谢。", "pat");
        }

        private void Shy()
        {
            if (HasSeat || IsGettingUp || activity == Activity.FloorRest || activity == Activity.Shy) RecordInput();
            else StartReaction(Activity.Shy);
            int idx = seatRandom.Next(ShyLines.Length);
            if (idx == lastShyLine && ShyLines.Length > 1) idx = (idx + 1) % ShyLines.Length;
            lastShyLine = idx;
            Say(ShyLines[idx], "touch");
        }

        private void Feed(bool tea, string chinese)
        {
            WhenUpright(delegate { servingTea = tea; StartReaction(Activity.Food); Say(chinese, tea ? "tea" : "biscuit"); });
        }

        private void Caption(string text)
        {
            if (!IsVisible) return;
            caption.Content = text;
            caption.IsOpen = true;
            captionUntil = clock.Elapsed.TotalSeconds + 3;
        }

        private void Say(string chinese, string cue)
        {
            Caption(chinese);
            if (interactive && planner.Data.Voice) voice.Play(cue);
        }

        private void Alarm(string text)
        {
            tray.ShowBalloonTip(5500, "艾拉提醒", text, Forms.ToolTipIcon.Info);
            System.Media.SystemSounds.Asterisk.Play();
            Say(text, text.Contains("专注结束，休息一下吧。") ? "focus" : "alarm");
        }

        private void ToggleVoice()
        {
            planner.Data.Voice = !planner.Data.Voice;
            if (!planner.Data.Voice) voice.Stop();
            planner.Save();
        }

        private void OpenVoiceFolder()
        {
            try { voice.OpenFolder(); }
            catch (IOException) { Caption("语音目录暂不可用。"); }
            catch (UnauthorizedAccessException) { Caption("语音目录暂不可用。"); }
            catch (System.ComponentModel.Win32Exception) { Caption("未能打开语音目录。"); }
        }

        private void ToggleVisibility()
        {
            if (IsVisible) Hide();
            else Show();
        }

        private void ShowPlanner()
        {
            if (plans != null) { plans.Activate(); return; }
            plans = new PlannerWindow(planner);
            plans.Closed += delegate { plans = null; };
            plans.Show();
        }
    }

    internal static class LoginStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "IslaDesktop";
        private static string Command { get { return "\"" + typeof(Program).Assembly.Location + "\""; } }

        internal static bool Enabled
        {
            get
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static void Set(bool enabled)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(Name, Command, Microsoft.Win32.RegistryValueKind.String);
                else if (Enabled) key.DeleteValue(Name, false);
            }
            if (Enabled != enabled) throw new IOException("请检查 Windows 启动应用设置。");
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--self-test") return SelfTest(args[1]);
            if (args.Length == 1 && (args[0] == "--enable-startup" || args[0] == "--disable-startup"))
            {
                try { LoginStartup.Set(args[0] == "--enable-startup"); return 0; }
                catch (Exception) { return 1; }
            }
#if BAKE
            if (args.Length == 2 && args[0] == "--bake-motion")
            {
                try { MotionFrames.Bake(args[1]); return 0; }
                catch (Exception error) { File.WriteAllText(args[1] + ".error.txt", error.ToString()); return 1; }
            }
#endif
            bool first;
            using (var mutex = new Mutex(true, @"Local\IslaDesktop-v1", out first))
            {
                if (!first) return 0;
                try
                {
                    // Transparent layered pet windows (WS_EX_LAYERED / AllowsTransparency) read pixels back to CPU anyway;
                    // software rendering avoids loading ~140 MB of D3D9 shader compiler DLLs and ~45 GPU worker threads
                    // while keeping identical HighQuality WPF rendering at <0.2 ms/frame.
                    RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                    var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslaDesktop", "planner.json");
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    return app.Run(new IslaWindow(MotionFrames.Load(), new Planner(settings), true));
                }
                catch (Exception error)
                {
                    MessageBox.Show(error.Message, "艾拉桌宠无法启动");
                    return 1;
                }
            }
        }

        private static int SelfTest(string report)
        {
            string testRoot = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)), "isla-test-" + Guid.NewGuid().ToString("N"));
            string settings = Path.Combine(testRoot, "planner.json");
            try
            {
                var motion = MotionFrames.Load();
                int frames = motion.Validate();
                var intermediate = motion.At(Pose.Idle, Pose.IdleBlink, .5);
                if (intermediate == null || intermediate == motion.At(Pose.Idle, Pose.IdleBlink, 0) ||
                    intermediate != motion.At(Pose.IdleBlink, Pose.Idle, .5))
                    throw new InvalidDataException("Idle gesture intermediate frame");
                var bitmap = (BitmapSource)((ImageDrawing)((DrawingGroup)intermediate.Drawing).Children[1]).ImageSource;
                if (bitmap.DpiX != 96 * MotionFrames.IdleDensity || intermediate.Width != MotionFrames.Width || intermediate.Height != MotionFrames.Height)
                    throw new InvalidDataException("High-density bitmap or anchor bounds");
                ValidateVisibility(motion.SeatedBounds());
                ValidateDrop(motion.SeatedBounds());
                ValidateRest(motion);
                var start = new Point(140, 420); var target = new Point(470, 325);
                var arc = new JumpArc(start, target, 62);
                if (arc.At(0) != start || arc.At(arc.Duration) != target || Math.Abs(arc.At(arc.Duration * .5).X - 305) > .1 ||
                    Math.Abs(arc.At(arc.ApexTime).Y - 263) > .1 || arc.At(arc.ApexTime - .025).Y <= 263 ||
                    arc.At(arc.ApexTime + .025).Y <= 263) throw new InvalidDataException("Jump trajectory");
                if (new Planner(settings).Data.SizePercent != Planner.DefaultSizePercent)
                    throw new InvalidDataException("Default pet size");
                Directory.CreateDirectory(testRoot);
                File.WriteAllText(settings, "{\"SizePercent\":115,\"RestPose\":\"Lie\"}");
                var planner = new Planner(settings);
                if (planner.Data.SizePercent != Planner.DefaultSizePercent)
                    throw new InvalidDataException("Legacy preferences migration");
                planner.Data.SizePercent = 145;
                planner.Data.Tasks.Add(new Todo { Text = "桌宠测试", Done = true });
                var now = DateTime.UtcNow;
                var localNow = now.ToLocalTime();
                if (planner.StartFocus(0, now) || !planner.StartFocus(25, now) ||
                    planner.AddAlarm("闹钟测试", "25:70", localNow) ||
                    !planner.AddAlarm("闹钟测试", localNow.AddMinutes(10).ToString("HH:mm"), localNow)) throw new InvalidDataException("Planner input");
                var restored = new Planner(settings);
                if (restored.Data.Tasks.Count != 1 || !restored.Data.Tasks[0].Done || restored.Data.Alarms.Count != 1 ||
                    !restored.Data.FocusEndsUtc.HasValue || restored.Data.SizePercent != 145)
                    throw new InvalidDataException("Planner persistence");
                int alerts = 0;
                restored.Alert += delegate(string message) { if (message.Contains("闹钟测试") && message.Contains("专注结束")) alerts++; };
                restored.Tick(now.AddHours(2)); restored.Tick(now.AddHours(2));
                if (alerts != 1 || restored.Data.Alarms.Count != 0 || restored.Data.FocusEndsUtc.HasValue) throw new InvalidDataException("Planner expiry");
                var pet = new IslaWindow(motion, restored, false);
                var petHandle = new WindowInteropHelper(pet).EnsureHandle();
                if (petHandle == IntPtr.Zero) throw new InvalidDataException("Native pet window");
                using (var input = new ActivityInput(HwndSource.FromHwnd(petHandle), delegate { }))
                    if (!input.Registered) throw new InvalidDataException("Background mouse and keyboard activity registration");
                VerifyTaskbarLayer();
                var partyTest = new Celebration();
                if (partyTest.At(motion,0,10000,false)!=motion.StandingAt(0,0) ||
                    partyTest.At(motion,5.99,10000,false)!=motion.StandingAt(0,0))
                    throw new InvalidDataException("Celebration must join the original idle cel");
                var gates = new Milestones();
                if (gates.Take(null)!=0 || gates.Take(19999)!=0 || gates.Preview(19999)!=20000 ||
                    gates.Take(20001)!=20000 || gates.Take(20001)!=0 || gates.Take(30000)!=30000 ||
                    gates.Take(30000)!=0 || new Milestones().Take(30000)!=0)
                    throw new InvalidDataException("Milestone baseline, crossing and duplicate suppression");
                VerifyInputCounter(testRoot, pet);
                pet.VerifyDrag();
                pet.VerifyJumpSize();
                pet.VerifyDropAndPerformance();
                var panel = new PlannerWindow(restored);
                if (new WindowInteropHelper(panel).EnsureHandle() == IntPtr.Zero) throw new InvalidDataException("Planner window");
                panel.Close(); pet.Close();
                if (Environment.GetEnvironmentVariable("ISLA_TEST_RENDER") == "1") WriteArtPreview(motion, report + ".png");
                File.WriteAllText(Path.Combine(testRoot, "touch-01.wav"), "fixture");
                File.WriteAllText(Path.Combine(testRoot, "touch-02.mp3"), "fixture");
                File.WriteAllText(Path.Combine(testRoot, "touch.txt"), "fixture");
                if (VoiceClips.Find(testRoot, "touch").Length != 2 || VoiceClips.Find(testRoot, "pat").Length != 0)
                    throw new InvalidDataException("Local recording routing");
                File.WriteAllText(report, "PASS: drag and direction reversal; " + frames + " registered motion frames; 10k celebration, preview and restart baseline; walk counterstep, fixed limb lengths, joint ranges and cycle continuity; standing breathing, blinking and manual idle scenes; sleeping tuck, return and interrupted wake; reversible seated motion and input filtering; independent live input totals, repeat filtering, persistence, toolbar placement below Isla and on the taskbar, function menu, bidirectional drag tracking, click-independent hover and stable fade; window and taskbar drops; native taskbar Z-order and occlusion; full-size edge landing; off-screen flight; voice routing; jump arc; native controls; planner persistence.");
                return 0;
            }
            catch (Exception error) { File.WriteAllText(report, error.ToString()); return 1; }
            finally
            {
                if (Directory.Exists(testRoot))
                {
                    foreach (var item in new[] { "planner.json", "planner.json.tmp", "planner.json.bak", "touch-01.wav", "touch-02.mp3", "touch.txt" })
                    {
                        var file = Path.Combine(testRoot, item);
                        if (File.Exists(file)) File.Delete(file);
                    }
                    Directory.Delete(testRoot);
                }
            }
        }

        private static void ValidateRest(MotionFrames motion)
        {
            if (!ActivityInput.IsPress(0, 1) || !ActivityInput.IsPress(0, 0x100) || !ActivityInput.IsPress(1, 2) ||
                ActivityInput.IsPress(0, 0) || ActivityInput.IsPress(0, 2) || ActivityInput.IsPress(0, 0x400) ||
                ActivityInput.IsPress(1, 1))
                throw new InvalidDataException("Detect key and button presses only");
            foreach (var pose in new[] { Pose.Sit, Pose.SitFront, Pose.SitSide })
            {
                if (motion.RestingAt(pose, 0, 1) != motion.At(pose, pose, 0) ||
                    motion.RestingAt(pose, 1, 1) != motion.At(Pose.Lie, Pose.Lie, 0) ||
                    motion.RestingAt(pose, 0, .5) == motion.At(pose, pose, 0) ||
                    motion.RestingAt(pose, .5, 1) == motion.At(Pose.Lie, Pose.Lie, 0))
                    throw new InvalidDataException("Seated animation endpoints and intermediate cels for " + pose);
            }
            var rest = new SeatedRest();
            rest.Reset(0);
            rest.Advance(4.5, true);
            rest.Advance(5, true);
            if (rest.Gesture <= 0 || rest.Gesture >= 1 || rest.Recline != 0)
                throw new InvalidDataException("Sitting gesture");
            rest.Input(24);
            rest.Advance(53.99, true);
            if (rest.Recline != 0) throw new InvalidDataException("Input did not postpone reclining");
            for (int i = 0; i <= 32; i++) rest.Advance(54 + i / 60d, true);
            double halfway = rest.Recline;
            if (halfway <= .2 || halfway >= .9) throw new InvalidDataException("Reclining timeline");
            rest.Input(54.54);
            rest.Advance(54.55, true);
            if (rest.Recline > halfway || halfway - rest.Recline > .03)
                throw new InvalidDataException("Reversing from the current drawing");
            for (int i = 1; i <= 150; i++)
            {
                double before = rest.Recline;
                rest.Advance(54.55 + i / 60d, true);
                if (rest.Recline > before) throw new InvalidDataException("Waking must move toward the seated pose");
            }
            if (rest.Recline != 0) throw new InvalidDataException("Return to the same seated pose");
            for (int i = 0; i <= 300; i++) rest.Advance(84.54 + i / 60d, true);
            if (rest.Recline != 1) throw new InvalidDataException("Recline completes");
            rest.Input(89.55);
            for (int i = 0; i <= 150; i++) rest.Advance(89.55 + i / 60d, true);
            if (rest.Recline != 0) throw new InvalidDataException("Wake from a settled lie");

            rest.Reset(0);
            rest.Preview(0);
            for (int i = 0; i <= 38; i++) rest.Advance(i / 60d, false);
            if (rest.Gesture <= 0 || rest.Gesture >= 1 || rest.Recline != 0)
                throw new InvalidDataException("Preview plays a seated gesture");
            for (int i = 39; i <= 300; i++) rest.Advance(i / 60d, false);
            if (rest.Recline != 1) throw new InvalidDataException("Preview bypasses the normal idle wait");
            rest.Input(5);
            for (int i = 301; i <= 450; i++) rest.Advance(i / 60d, false);
            if (rest.Recline != 0) throw new InvalidDataException("Input exits a sleep preview");

            if (motion.FloorRestingAt(0) != motion.At(Pose.Idle, Pose.Idle, 0) ||
                motion.FloorRestingAt(.4) == motion.FloorRestingAt(1) ||
                motion.FloorRestingAt(1) != motion.At(Pose.Lie, Pose.Lie, 0) ||
                motion.FloorRestBounds.Bottom > 2)
                throw new InvalidDataException("Floor sleep has a standing start, grounded frames, and a distinct endpoint");
            int floorFrames = 19;
            Rect occupied = motion.FloorClearanceAt(0);
            for (int frame = 1; frame < floorFrames; frame++)
            {
                double phase = frame / (double)(floorFrames - 1);
                Rect clearance = motion.FloorClearanceAt(phase);
                Rect visible = MotionFrames.VisibleBounds(motion.FloorRestingAt(phase));
                visible.Offset(-MotionFrames.AnchorX, -MotionFrames.AnchorY);
                Rect checkedBounds = clearance;
                checkedBounds.Inflate(1e-6, 1e-6);
                if (!checkedBounds.Contains(occupied) || !checkedBounds.Contains(visible))
                    throw new InvalidDataException("Floor sleep must keep the space already cleared at the screen edge");
                occupied = clearance;
            }
            rest.BeginFloorRest(0);
            for (int i = 1; i <= 160; i++) rest.Advance(i / 60d, false, false, true);
            if (rest.Recline != 1) throw new InvalidDataException("Standing sleep completes");
            rest.Input(3);
            for (int i = 181; i <= 300; i++) rest.Advance(i / 60d, false, false, true);
            if (rest.Recline != 0) throw new InvalidDataException("Standing sleep wakes back to standing");

            // Exercise the same public timeline used by all four sleeping routes.
            foreach (bool onFloor in new[]{false, true})
            {
                var sleep = new SeatedRest(new Random(27));
                if (onFloor) sleep.BeginFloorRest(0);
                else { sleep.Reset(0); sleep.Preview(0); }
                bool lowered=false, recovered=false;
                double priorTuck=0;
                for(int i=1;i<=60*160;i++)
                {
                    double now=i/60d;
                    if (onFloor) sleep.Advance(now,false,false,true);
                    else sleep.AdvanceFront(now,false);
                    if(Math.Abs(sleep.Tuck-priorTuck)>.06)
                        throw new InvalidDataException("Sleep tuck continuity");
                    priorTuck=sleep.Tuck;
                    if(sleep.Tuck==1)
                    {
                        var f=onFloor ? motion.FloorSleepAt(sleep) : motion.SeatedAt(Pose.SitFront,sleep);
                        if(sleep.Recline!=1 || f==null) throw new InvalidDataException("Sleep tuck drawing");
                        lowered=true;
                        if(recovered)
                        {
                            sleep.Input(now);
                            for(int j=1;j<=150;j++)
                            {
                                if(onFloor) sleep.Advance(now+j/60d,false,false,true);
                                else sleep.AdvanceFront(now+j/60d,false);
                                if(sleep.Tuck>priorTuck || (sleep.Recline<1 && sleep.Tuck>0))
                                    throw new InvalidDataException("Head must lift before wake");
                                priorTuck=sleep.Tuck;
                            }
                            break;
                        }
                    }
                    if(lowered && sleep.Tuck==0 && sleep.Recline==1) recovered=true;
                }
                if(!recovered || sleep.Tuck!=0 || sleep.Recline!=0)
                    throw new InvalidDataException("Sleep gesture must relax and allow wake");
            }
            var observed = new HashSet<SeatGesture>();
            rest = new SeatedRest(new Random(471));
            rest.Reset(0);
            SeatGesture last = SeatGesture.None;
            double finished = 0;
            for (int tick = 0; tick < 12000; tick++)
            {
                double now = tick / 60d;
                rest.Advance(now, false, true);
                if (rest.Accent == last) continue;
                if (rest.Accent == SeatGesture.None) finished = now;
                else
                {
                    if (now - finished < 3 || now - finished > 9.02 || last != SeatGesture.None)
                        throw new InvalidDataException("Seated gestures are spaced and may not overlap");
                    observed.Add(rest.Accent);
                }
                last = rest.Accent;
            }
            if (observed.Count != 4) throw new InvalidDataException("Every seated gesture can occur");
            foreach (var pose in new[] { Pose.Sit, Pose.SitSide })
                foreach (var accent in observed)
                    if (motion.RestingAt(pose, 0, .5, accent, .5) == motion.RestingAt(pose, 0, .5))
                        throw new InvalidDataException("Missing gesture drawing for " + pose + " " + accent);

            const double breathingPhase = .37;
            var breathing = motion.RestingAt(Pose.SitSide, 0, breathingPhase);
            for (int beat = 0; beat < 3; beat++)
            {
                if (motion.RestingAt(Pose.SitSide, 0, breathingPhase, SeatGesture.Kick, beat / 3d) != breathing ||
                    motion.RestingAt(Pose.SitSide, 0, breathingPhase, SeatGesture.Kick, (beat + .5) / 3) == breathing)
                    throw new InvalidDataException("A profile kick must leave and return to the same breathing phase");
            }

            rest = new SeatedRest(new Random(118));
            rest.Reset(0);
            observed.Clear();
            last = SeatGesture.None;
            int blinks = 0;
            for (int tick = 0; tick < 3600; tick++)
            {
                rest.AdvanceFront(tick / 60d, false);
                if (rest.Accent == SeatGesture.Blink && last != SeatGesture.Blink) blinks++;
                observed.Add(rest.Accent);
                last = rest.Accent;
            }
            var frontBreathing = motion.RestingAt(Pose.SitFront, 0, breathingPhase);
            if (blinks < 7 || !observed.SetEquals(new[] { SeatGesture.None, SeatGesture.Blink }) ||
                motion.RestingAt(Pose.SitFront, 0, breathingPhase, SeatGesture.Blink, .4) == frontBreathing ||
                motion.RestingAt(Pose.SitFront, 0, breathingPhase, SeatGesture.Kick, .5) != frontBreathing ||
                motion.RestingAt(Pose.SitFront, 0, breathingPhase, SeatGesture.Nod, .5) != frontBreathing)
                throw new InvalidDataException("Front sitting idle must use only breathing and blinking");
        }

        private static void VerifyInputCounter(string testRoot, IslaWindow pet)
        {
            GlyphTypeface glyph;
            var face = new Typeface(InputCountBadge.CounterFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!face.TryGetGlyphTypeface(out glyph) || glyph.FontUri.Scheme != "pack" ||
                !glyph.FontUri.ToString().EndsWith("/fonts/dmserifdisplay-regular.ttf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Counter font must load from the application resources");
            string folder = Path.Combine(testRoot, "counter");
            string path = Path.Combine(folder, "stats.json");
            try
            {
                pet.VerifyParty(testRoot);
                var seed = new SavedStats();
                seed.Total.Keyboard = 795500;
                seed.Total.Left = 4;
                StatsStore.Save(path, seed);
                using (var counter = new InputCounter(path))
                {
                    counter.Update();
                    if (!counter.IsReady || counter.Total != 795504) throw new InvalidDataException("Local counter seed");
                    counter.Keyboard(30, 0, 65);
                    counter.Keyboard(30, 0, 65);
                    counter.Keyboard(30, 1, 65);
                    counter.Keyboard(30, 0, 65);
                    counter.Mouse(0x0145);
                    if (counter.Total != 795510 || StatsStore.Load(path).Total.Keyboard != 795500)
                        throw new InvalidDataException("Display must update before local disk persistence");
                    counter.Mouse(1);
                    if (counter.Total != 795511) throw new InvalidDataException("Local mouse input must count immediately");
                }
                using (var reopened = new InputCounter(path))
                {
                    reopened.Update();
                    if (reopened.Total != 795511) throw new InvalidDataException("Local counters must persist across restarts");
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }

            var countSize = new Size(110, 24);
            var area = new Rect(0, 0, 800, 600);
            var standing = new Rect(300, 100, 120, 200);
            if (InputCountBadge.FindPosition(standing, 382, area, countSize) != new Point(327, 304))
                throw new InvalidDataException("Input badge should prefer the space below the character");
            var atBottom = new Rect(260, 400, 150, 190);
            if (InputCountBadge.FindPosition(atBottom, 335, area, countSize, Dock.Left) != new Point(146, 428) ||
                InputCountBadge.FindPosition(atBottom, 335, area, countSize, Dock.Right) != new Point(414, 428))
                throw new InvalidDataException("Input badge should keep its original side while there is space");
            var taskbar = new Rect(0, 550, 800, 50);
            if (InputCountBadge.FindTaskbarPosition(new Rect(630, 480, 110, 80), taskbar, countSize) != new Point(516, 563) ||
                InputCountBadge.FindTaskbarPosition(new Rect(40, 480, 110, 80), taskbar, countSize) != new Point(154, 563))
                throw new InvalidDataException("Taskbar toolbar must be centered vertically beside the character on either side");
            if (InputCountBadge.OpacityAfterExit(1) != 1 ||
                Math.Abs(InputCountBadge.OpacityAfterExit(1.11) - .5) > .001 ||
                InputCountBadge.OpacityAfterExit(1.23) != 0)
                throw new InvalidDataException("Input badge fade timing");
            foreach (var bounds in new[] { new Rect(0, 0, 200, 250), new Rect(600, 350, 200, 250), new Rect(30, 200, 740, 250) })
            {
                Point? position = InputCountBadge.FindPosition(bounds, bounds.Left + bounds.Width / 2, area, countSize);
                if (!position.HasValue) throw new InvalidDataException("Input badge missing");
                var badge = new Rect(position.Value, countSize);
                if (!area.Contains(badge) || badge.IntersectsWith(bounds)) throw new InvalidDataException("Input badge overlap");
            }
            var badgeWindow = new InputCountBadge(pet);
            try
            {
                pet.Show();
                double feetCenter;
                Rect actualBounds = pet.InputBadgeCharacterBounds(out feetCenter);
                badgeWindow.Place(795511, actualBounds, feetCenter, SystemParameters.WorkArea);
                badgeWindow.UpdateLayout();
                if (badgeWindow.DisplayedNumber != 795511.ToString("N0"))
                    throw new InvalidDataException("Input toolbar must show only the numeric count");
                if (!badgeWindow.IsVisible || badgeWindow.IsActive ||
                    Math.Abs(badgeWindow.Left + badgeWindow.ActualWidth / 2 - feetCenter) > 1 ||
                    Math.Abs(badgeWindow.Top - actualBounds.Bottom - 4) > 1 ||
                    actualBounds.IntersectsWith(new Rect(badgeWindow.Left, badgeWindow.Top, badgeWindow.ActualWidth, badgeWindow.ActualHeight)))
                    throw new InvalidDataException(string.Format("Native input badge display: pet {0}, feet {1}, badge ({2}, {3}, {4}, {5}), visible {6}, active {7}, work area {8}", actualBounds, feetCenter, badgeWindow.Left, badgeWindow.Top, badgeWindow.ActualWidth, badgeWindow.ActualHeight, badgeWindow.IsVisible, badgeWindow.IsActive, SystemParameters.WorkArea));
                var seed = new SavedStats();
                seed.Total.Keyboard = 799999;
                StatsStore.Save(path, seed);
                using (var counter = new InputCounter(path))
                {
                    counter.Update();
                    pet.VerifyInputBadgeHover(badgeWindow, counter);
                }
            }
            finally
            {
                badgeWindow.Close();
                pet.Hide();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        private static void VerifyTaskbarLayer()
        {
            var pet = LayerProbe();
            var bar = LayerProbe();
            try
            {
                pet.Topmost = true;
                pet.Show();
                bar.Show();
                var petHandle = new WindowInteropHelper(pet).Handle;
                var barHandle = new WindowInteropHelper(bar).Handle;
                bar.Topmost = true;
                if (!DesktopSurfaces.IsAbove(barHandle, petHandle)) throw new InvalidDataException("Taskbar layer fixture");
                DesktopSurfaces.KeepAboveTaskbar(petHandle, barHandle);
                if (!DesktopSurfaces.IsAbove(petHandle, barHandle) || pet.IsActive)
                    throw new InvalidDataException("Taskbar raises above a perched pet without moving keyboard focus");
            }
            finally { bar.Close(); pet.Close(); }
        }

        private static Window LayerProbe()
        {
            return new Window { Left = -30000, Top = -30000, Width = 2, Height = 2,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                ShowActivated = false, ShowInTaskbar = false, Background = Brushes.Transparent };
        }

        private static void ValidateVisibility(Rect bounds)
        {
            var screen = new Rect(0, 0, 1640, 980);
            var screens = new[] { screen };
            var seat = SillGeometry.SeatFootprint(bounds, 1.15, false);
            var back = new ScreenSurface(new IntPtr(2), new Rect(80, 290, 600, 400));
            var cover = new ScreenSurface(new IntPtr(1), new Rect(70, 200, 700, 220));
            var z = new SurfaceStack(new[] { cover, back });
            if (z.NearestExposed(back, 470, seat, screens, 0, 1200).HasValue ||
                z.NearestExposed(cover, 470, seat, screens, 0, 1200) != 470)
                throw new InvalidDataException("Covered rear sill or front window rejected");
            var partial = new ScreenSurface(new IntPtr(4), new Rect(90, 214, 250, 100));
            var far = new ScreenSurface(new IntPtr(5), new Rect(400, 500, 280, 100), false);
            z = new SurfaceStack(new[] { far, partial, back });
            double? exposed = z.NearestExposed(back, 200, seat, screens, 0, 1200);
            if (exposed != partial.Frame.Right - seat.Left || z.NearestExposed(back, 550, seat, screens, 0, 1200) != 550)
                throw new InvalidDataException("Partial sill after subtracting blockers");

            double top = -seat.Top + 1;
            var high = new ScreenSurface(new IntPtr(6), new Rect(72, top, 1535, 820));
            var clippedHead = new ScreenSurface(new IntPtr(7), new Rect(72, top - 2, 1535, 820));
            var clippedFeet = new ScreenSurface(new IntPtr(8), new Rect(72, screen.Bottom - seat.Bottom + 1, 600, 200));
            z = new SurfaceStack(new[] { high, clippedHead, clippedFeet });
            if (z.NearestExposed(high, 1010, seat, screens, 0, screen.Right) != 1010 ||
                z.NearestExposed(clippedHead, 1010, seat, screens, 0, screen.Right).HasValue ||
                z.NearestExposed(clippedFeet, 500, seat, screens, 0, screen.Right).HasValue)
                throw new InvalidDataException("A seated figure must fit at the selected size");

            var leftScreen = new Rect(-1200, -100, 1200, 800);
            var edge = new ScreenSurface(new IntPtr(9), new Rect(-1280, 300, 400, 200));
            z = new SurfaceStack(new[] { edge });
            var mirrored = SillGeometry.SeatFootprint(bounds, 1.15, true);
            if (z.NearestExposed(edge, -1280, mirrored, new[] { leftScreen, screen },
                double.NegativeInfinity, double.PositiveInfinity) != leftScreen.Left - mirrored.Left)
                throw new InvalidDataException("Full-size mirror at a monitor edge");

            var destination = new Point(1010, top);
            var arc = SillGeometry.WindowJump(new Point(110, 350), destination, 1.15);
            if (Math.Abs(arc.At(arc.ApexTime).Y - (top - 46 * 1.15)) > .001 ||
                arc.At(arc.Duration) != destination || 900 / arc.Duration > 1250.001)
                throw new InvalidDataException("Low jump arc and bounded horizontal speed");
        }

        private static void ValidateDrop(Rect bounds)
        {
            var screen = new Rect(0, 0, 1640, 980);
            var screens = new[] { screen };
            var seat = SillGeometry.SeatFootprint(bounds, 1.15, false);
            var window = new ScreenSurface(new IntPtr(1), new Rect(200, 280, 600, 480));
            var bar = new ScreenSurface(new IntPtr(2), new Rect(0, 932, 1640, 48), true, true);
            var stack = new SurfaceStack(new[] { bar, window });
            var hit = SillGeometry.NearestDrop(stack, new Point(186, 295), seat, screens);
            if (hit == null || hit.Item1.Handle != window.Handle || hit.Item2 != new Point(200, 280))
                throw new InvalidDataException("Drag should acquire a nearby exposed window edge");
            hit = SillGeometry.NearestDrop(stack, new Point(500, 949), seat, screens);
            if (hit == null || !hit.Item1.IsTaskbar || hit.Item2.Y != bar.Frame.Top)
                throw new InvalidDataException("Drag must use the actual taskbar edge");
            var shallow = new ScreenSurface(bar.Handle, new Rect(0, 956, 1640, 24), true, true);
            hit = SillGeometry.NearestDrop(new SurfaceStack(new[] { shallow }), new Point(500, 978), seat, screens);
            if (hit == null || hit.Item2.Y != shallow.Frame.Top || hit.Item2.Y + seat.Bottom <= screen.Bottom)
                throw new InvalidDataException("Shallow taskbar must allow feet below the screen");
            var hidden = new ScreenSurface(bar.Handle, new Rect(0, 978, 1640, 48), true, true);
            if (SillGeometry.NearestDrop(new SurfaceStack(new[] { hidden }), new Point(500, 974), seat, screens) != null ||
                SillGeometry.NearestDrop(stack, new Point(500, 360), seat, screens) != null)
                throw new InvalidDataException("A hidden bar or distant edge must not catch a drag");
        }

        private static void WriteArtPreview(MotionFrames motion, string path)
        {
            const int tile = 172, columns = 6, rows = 4;
            var visual = new DrawingVisual();
            var ground = new Pen(Brushes.Silver, 1);
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, tile * columns, tile * rows));
                var examples = new[] { Tuple.Create(Pose.Contact, Pose.Recoil), Tuple.Create(Pose.Crouch, Pose.PushOff),
                    Tuple.Create(Pose.Descend, Pose.Land), Tuple.Create(Pose.Dance, Pose.DanceFar) };
                for (int row = 0; row < examples.Length; row++)
                for (int column = 0; column < columns; column++)
                {
                    var frame = motion.At(examples[row].Item1, examples[row].Item2, column / (double)(columns - 1));
                    double x = column * tile + tile / 2.0;
                    double y = row * tile + 128;
                    drawing.DrawLine(ground, new Point(x - 55, y), new Point(x + 55, y));
                    drawing.DrawImage(frame, new Rect(x - MotionFrames.AnchorX * .7, y - MotionFrames.AnchorY * .7, MotionFrames.Width * .7, MotionFrames.Height * .7));
                }
            }
            var target = new RenderTargetBitmap(tile * columns, tile * rows, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
    }
}
