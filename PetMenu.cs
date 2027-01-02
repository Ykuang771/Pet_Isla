using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace IslaDesktop
{
    internal sealed partial class IslaWindow
    {
        private PetMenu menu;

        private void OpenPetMenu()
        {
            if (menu != null) { menu.Close(); return; }
            if (!IsVisible) { OpenInputMenu(Forms.Cursor.Position); return; }
            EnsureInputBadgeReady();
            OpenInputMenu(ResolvePetMenuAnchor());
        }

        private void EnsureInputBadgeReady()
        {
            if (inputBadge == null || badgeParty || inputCounter == null || !inputCounter.Total.HasValue) return;
            if (!inputBadge.IsVisible || !double.IsNaN(hoverEnded))
            {
                hoverEnded = double.NaN;
                double feetCenter;
                Rect bounds = InputBadgeCharacterBounds(out feetCenter);
                inputBadge.Place(inputCounter.Total, bounds, feetCenter, surfaces.WorkingArea(root), false, inputToolbarTaskbar);
                if (inputToolbarTaskbar.HasValue && inputBadge.IsVisible)
                    DesktopSurfaces.KeepAboveTaskbar(inputBadge.Handle, perch);
            }
        }

        private System.Drawing.Point ResolvePetMenuAnchor()
        {
            if (inputBadge != null)
            {
                var badgeAnchor = inputBadge.MenuAnchor();
                if (badgeAnchor.HasValue) return badgeAnchor.Value;
            }
            double feetCenter;
            Rect bounds = InputBadgeCharacterBounds(out feetCenter);
            Point? expected = InputCountBadge.ExpectedMenuAnchor(
                bounds, feetCenter, surfaces.WorkingArea(root), inputToolbarTaskbar, surfaces.ScaleY,
                inputBadge == null ? (Size?)null : inputBadge.MeasureSize(inputToolbarTaskbar));
            if (expected.HasValue)
                return new System.Drawing.Point(
                    (int)Math.Round(expected.Value.X * surfaces.ScaleX),
                    (int)Math.Round(expected.Value.Y * surfaces.ScaleY));
            return new System.Drawing.Point(
                (int)Math.Round((Left + Width) * surfaces.ScaleX),
                (int)Math.Round((Top + Height) * surfaces.ScaleY));
        }

        private void OpenInputMenu(System.Drawing.Point anchor)
        {
            if (menu != null) { menu.Close(); return; }
            var cursor = new Point(anchor.X / surfaces.ScaleX, anchor.Y / surfaces.ScaleY);
            Rect work = surfaces.WorkingArea(IsVisible ? root : cursor);
            Rect avoid = IsVisible ? new Rect(Left,Top,Width,Height) : new Rect(cursor,new Size(1,1));
            if (inputBadge != null && inputBadge.IsVisible)
            {
                inputBadge.SetOpacity(1);
                avoid.Union(new Rect(inputBadge.Left,inputBadge.Top,inputBadge.ActualWidth,inputBadge.ActualHeight));
            }
            var panel = new PetMenu(this, surfaces.ForegroundTitle());
            menu = panel;
            inputMenuOpen = true;
            panel.Closed += delegate { inputMenuOpen = false; menu = null; };
            panel.Open(work,avoid,cursor);
        }

        private sealed class PetMenu : Window
        {
            readonly IslaWindow pet;
            readonly string foreground;
            readonly StackPanel content = new StackPanel();
            readonly Border card;
            readonly ScrollViewer scroll;
            static readonly Brush Ink = ColorBrush("#423939"), Muted = ColorBrush("#796E6C"),
                Accent = ColorBrush("#B75239"), Warm = ColorBrush("#F9ECE4"), Paper = ColorBrush("#FFFBF6"),
                Line = ColorBrush("#EDE2DA");
            static Brush ColorBrush(string value)
            {
                var b = (SolidColorBrush)new BrushConverter().ConvertFromString(value);
                b.Freeze(); return b;
            }
            enum Page { Home, Food, Play, Settings, Scale }
            Page page;
            const string BackIcon = "M14,5 L7,12 14,19";
            const string Arrow = "M9,5 L16,12 9,19";
            const string Pin = "M8,3 H16 L15,10 19,15 H5 L9,10 Z M12,15 V22";
            const string Heart = "M12,20 C-5,9 6,-1 12,7 C18,-1 29,9 12,20 Z";
            const string Cup = "M3,7 H17 V13 Q17,19 10,19 Q3,19 3,13 Z M17,8 C24,7 23,15 17,14 M7,2 V4 M12,2 V4";
            const string Music = "M9,17 V5 L20,3 V15 M9,17 C9,12 2,14 2,18 C2,22 9,21 9,17 M20,15 C20,10 13,12 13,16 C13,20 20,19 20,15";
            const string Star = "M10,3 Q11,12 19,12 Q11,13 10,21 Q9,13 1,12 Q9,11 10,3 Z M19,2 V8 M16,5 H22";
            const string ClockIcon = "M12,2 A10,10 0 1 1 11.99,2 M12,6 V12 L16,14";
            const string HomeIcon = "M3,11 L12,3 21,11 M5,10 V20 H10 V14 H14 V20 H19 V10";
            const string WindowIcon = "M3,4 H21 V19 H3 Z M3,9 H21 M6,6.5 H7";
            const string Power = "M12,2 V11 M6,5 A9,9 0 1 0 18,5";
            const string Moon = "M19,15 A9,9 0 0 1 9,3 A9,9 0 1 0 19,15 Z";
            public PetMenu(IslaWindow owner,string foreground)
            {
                pet=owner; this.foreground=foreground;
                Title="艾拉 · 菜单";
                WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=Brushes.Transparent;
                ShowInTaskbar=false; Topmost=true; ResizeMode=ResizeMode.NoResize;
                WindowStartupLocation=WindowStartupLocation.Manual;
                FontFamily=new FontFamily("Microsoft YaHei UI, Microsoft YaHei");
                UseLayoutRounding=true;
                TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
                scroll=new ScrollViewer { Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
                card=new Border { Background=Paper,CornerRadius=new CornerRadius(18),Margin=new Thickness(12),
                    BorderBrush=ColorBrush("#E6D7CC"),BorderThickness=new Thickness(1),Padding=new Thickness(11),
                    Effect=new DropShadowEffect { BlurRadius=15, ShadowDepth=3,Opacity=.2 },Child=scroll };
                Content=card;
                Deactivated+=delegate { if(IsVisible) Close(); };
                PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                    if(e.Key==Key.Escape) { e.Handled=true; Close(); }
                    else if(e.Key==Key.Back && page!=Page.Home) { e.Handled=true; Navigate(ParentPage()); }
                };
                KeyboardNavigation.SetTabNavigation(content,KeyboardNavigationMode.Cycle);
                Navigate(Page.Home);
            }
            internal void Open(Rect work, Rect avoid, Point anchor)
            {
                Width=Math.Min(280,work.Width); Height=Math.Min(372,work.Height);
                double gap=2, right=avoid.Right+gap, left=avoid.Left-Width-gap;
                double x=(right+Width<=work.Right && (left<work.Left || anchor.X>=avoid.Left+avoid.Width/2)) ? right : left;
                double y=anchor.Y-Height+12;
                if(x<work.Left || x+Width>work.Right)
                {
                    x=anchor.X-Width/2;
                    double up=avoid.Top-work.Top-gap,down=work.Bottom-avoid.Bottom-gap;
                    Height=Math.Min(Height,Math.Max(1,Math.Max(up,down)));
                    y=up>=down ? avoid.Top-Height-gap : avoid.Bottom+gap;
                }
                Left=Math.Max(work.Left,Math.Min(x,work.Right-Width));
                Top=Math.Max(work.Top,Math.Min(y,work.Bottom-Height));
                Show(); Activate();
            }
            static TextBlock Label(string value,double size,Brush tone,bool bold=false)
            {
                return new TextBlock { Text=value,FontSize=size,Foreground=tone,TextTrimming=TextTrimming.CharacterEllipsis,
                    VerticalAlignment=VerticalAlignment.Center,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal };
            }
            static Viewbox Glyph(string path,Brush color,double size)
            {
                var canvas=new Canvas { Width=24,Height=24 };
                canvas.Children.Add(new System.Windows.Shapes.Path { Data=Geometry.Parse(path),Stroke=color,StrokeThickness=1.7,StrokeLineJoin=PenLineJoin.Round,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round });
                return new Viewbox { Width=size,Height=size,Child=canvas,VerticalAlignment=VerticalAlignment.Center };
            }
            static Button Control(string name,UIElement inner,Action click,Brush fill=null)
            {
                var border=new FrameworkElementFactory(typeof(Border));
                border.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
                border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
                var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
                presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
                border.AppendChild(presenter);
                var button=new Button { Content=inner,Template=new ControlTemplate(typeof(Button)){VisualTree=border},
                    Background=fill??Brushes.Transparent,Cursor=Cursors.Hand };
                AutomationProperties.SetName(button,name);
                button.MouseEnter+=delegate {button.Background=ColorBrush("#F3E1D4");};
                button.MouseLeave+=delegate {button.Background=fill??Brushes.Transparent;};
                button.Click+=delegate {click();};
                return button;
            }
            static void DockItem(DockPanel host,UIElement child,Dock side)
            {
                DockPanel.SetDock(child,side); host.Children.Add(child);
            }
            void Run(Action action) { Close(); action(); }
            void Row(string icon,string title,Action action,bool next=false,string hint=null,bool? toggle=null,bool enabled=true)
            {
                var body=new DockPanel { Margin=new Thickness(10,0,10,0) };
                var glyph=Glyph(icon,Muted,18); glyph.Margin=new Thickness(0,0,12,0); DockItem(body,glyph,Dock.Left);
                if(next) DockItem(body,Glyph(Arrow,Muted,13),Dock.Right);
                if(hint!=null) { var t=Label(hint,12,Muted);t.Margin=new Thickness(4,0,7,0);DockItem(body,t,Dock.Right); }
                if(toggle.HasValue)
                {
                    var knob=new Border { Width=14,Height=14,CornerRadius=new CornerRadius(7),Background=Brushes.White,Margin=new Thickness(2),
                        HorizontalAlignment=toggle.Value?HorizontalAlignment.Right:HorizontalAlignment.Left };
                    DockItem(body,new Border { Width=31,Height=18,Background=toggle.Value?Accent:ColorBrush("#CFC4BE"),
                        Child=knob,CornerRadius=new CornerRadius(10),VerticalAlignment=VerticalAlignment.Center },Dock.Right);
                }
                body.Children.Add(Label(title,14,Ink));
                var b=Control(title,body,delegate {if(next||toggle.HasValue)action();else Run(action);});
                b.Height=36; b.IsEnabled=enabled;b.Opacity=enabled?1:.5;
                if(toggle.HasValue)AutomationProperties.SetItemStatus(b,toggle.Value?"已开启":"已关闭");
                content.Children.Add(b);
            }
            void Rule() { content.Children.Add(new Border {Height=1,Background=Line,Margin=new Thickness(9,6,9,6)}); }
            Page ParentPage(){return page==Page.Scale?Page.Settings:Page.Home;}
            void Header(string title)
            {
                var row=new DockPanel {Height=44,Margin=new Thickness(4,0,3,5)};
                var close=Control("关闭",Glyph("M6,6 L18,18 M6,18 L18,6",Muted,17),Close);
                close.Width=close.Height=28;DockItem(row,close,Dock.Right);
                if(page==Page.Home || page==Page.Food)
                {
                    var portrait=new ImageBrush(pet.motion.At(Pose.Idle,Pose.Idle,0)) {
                        ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(60,14,60,60),Stretch=Stretch.UniformToFill };
                    DockItem(row,new Border { Width=40,Height=40,CornerRadius=new CornerRadius(20),Background=Warm,
                        Child=new Ellipse {Fill=portrait}, Margin=new Thickness(0,0,10,0) },Dock.Left);
                    var labels=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                    labels.Children.Add(Label("艾拉",16,Ink,true));
                    var status=Label(string.IsNullOrWhiteSpace(foreground)?"桌面伙伴":"当前窗口 · "+foreground,11.5,Muted);
                    status.ToolTip="当前窗口 · "+foreground; labels.Children.Add(status);
                    row.Children.Add(labels);
                }
                else
                {
                    var back=Control("返回",Glyph(BackIcon,Ink,18),delegate {Navigate(ParentPage());});
                    back.Width=back.Height=30;back.Margin=new Thickness(0,0,6,0); DockItem(row,back,Dock.Left);
                    row.Children.Add(Label(title,15,Ink,true));
                }
                content.Children.Add(row);
            }
            void Quick(Panel host,string icon,string title,Action action)
            {
                var box=new StackPanel {HorizontalAlignment=HorizontalAlignment.Center};
                box.Children.Add(Glyph(icon,Accent,21));
                var text=Label(title,12.5,Ink);text.Margin=new Thickness(0,4,0,0);box.Children.Add(text);
                var b=Control(title,box,action,Warm);b.Margin=new Thickness(3,0,3,0);host.Children.Add(b);
            }
            void Navigate(Page target)
            {
                page=target;content.Children.Clear();scroll.ScrollToTop();
                if(page==Page.Home || page==Page.Food)
                {
                    Header(null);
                    var grid=new UniformGrid { Rows=1,Columns=3,Height=62,Margin=new Thickness(0,5,0,7) };
                    if(page==Page.Food)
                    {
                        Quick(grid,BackIcon,"返回",delegate { Navigate(Page.Home); });
                        Quick(grid,Cup,"热茶",delegate {Run(delegate {pet.Feed(true,"谢谢。茶的温度刚刚好。");});});
                        Quick(grid,"M21,13 A9,9 0 1 1 11,3 Q10,8 15,8 Q15,13 21,13 Z M7,11 H8 M12,16 H13","饼干",delegate {Run(delegate {pet.Feed(false,"谢谢。饼干很好吃。");});});
                    }
                    else
                    {
                    Quick(grid,Heart,"摸摸头",delegate {Run(pet.Pat);});
                    Quick(grid,Cup,"投喂",delegate {Navigate(Page.Food);});
                    Quick(grid,Music,"跳舞",delegate {Run(delegate {pet.WhenUpright(()=>pet.StartReaction(Activity.Dance));});});
                    }
                    content.Children.Add(grid);
                    Row(WindowIcon,pet.HasSeat?"换个窗边坐":"坐到窗边",pet.SitNearby);
                    Row(Star,"动作与演出",delegate {Navigate(Page.Play);},true);
                    Row(ClockIcon,"日程与专注",pet.ShowPlanner,false,pet.planner.Data.FocusEndsUtc.HasValue?pet.planner.FocusText(DateTime.UtcNow).Replace("专注剩余 ",""):"闹钟 · 待办");
                    Rule();
                    Row("M3,7 H8 M13,7 H21 M3,17 H13 M18,17 H21 M8,7 A2.5,2.5 0 1 1 8,7.01 M13,17 A2.5,2.5 0 1 1 13,17.01","桌宠设置",delegate {Navigate(Page.Settings);},true);
                    Row("M2,12 Q12,-2 22,12 Q12,26 2,12 Z M9,12 A3,3 0 1 1 9,12.01",pet.IsVisible?"隐藏艾拉":"显示艾拉",pet.ToggleVisibility);
                }
                else if(page==Page.Play)
                {
                    Header("动作与演出");
                    Row("M4,21 V3 M18,21 V3 M4,7 H18 M4,12 H18 M4,17 H18","爬墙",delegate {pet.WhenUpright(pet.ClimbWall);});
                    Row(Heart,"害羞脸红",delegate {pet.WhenUpright(pet.Shy);},false,"预览");
                    Row(Cup,"浮空茶室",delegate {pet.PreviewPerformance(IdlePerformance.Tea);});
                    Row("M2,10 L22,2 15,22 10,14 Z M10,14 L22,2","纸翼捎信",delegate {pet.PreviewPerformance(IdlePerformance.Letter);});
                    Rule();
                    Row(Star,"万次礼炮",delegate {if(!pet.IsVisible)pet.Show();pet.RecordInput();if(pet.partyCount==0)pet.previewParty=true;},false,"预览");
                    Row(Moon,"坐着入睡",pet.PreviewSeatedRest,false,"预览");
                    Row(Moon,"站着入睡",pet.BeginFloorRest,false,"预览",null,pet.activity==Activity.Idle||pet.activity==Activity.FloorRest);
                }
                else if(page==Page.Scale)
                {
                    Header("角色大小");
                    foreach(int value in Planner.SizePresets)
                    {
                        int percent=value;
                        Row("M4,10 V4 H10 M14,4 H20 V10 M4,14 V20 H10 M14,20 H20 V14",percent+"%",delegate {pet.SetSize(percent);},false,percent==pet.planner.Data.SizePercent?"当前":null);
                    }
                }
                else
                {
                    Header("桌宠设置");
                    Row("M4,10 V4 H10 M14,4 H20 V10 M4,14 V20 H10 M14,20 H20 V14","角色大小",delegate {Navigate(Page.Scale);},true,pet.planner.Data.SizePercent+"%");
                    Row(Pin,"始终置顶",delegate {pet.planner.Data.AlwaysOnTop=!pet.planner.Data.AlwaysOnTop;pet.UpdateTopmost();pet.planner.Save();Navigate(page);},false,null,pet.planner.Data.AlwaysOnTop);
                    bool active=false,available=true;
                    try {active=LoginStartup.Enabled;}catch(Exception){available=false;}
                    Row(Power,"开机自启",delegate {try {LoginStartup.Set(!active);}catch(Exception error){MessageBox.Show(error.Message,"无法更改开机自启");}if(IsVisible)Navigate(page);},false,null,active,available);
                    Row(Music,"播放语音",delegate {pet.ToggleVoice();Navigate(page);},false,null,pet.planner.Data.Voice);
                    Row("M2,6 H9 L11,8 H22 V20 H2 Z","语音文件夹",pet.OpenVoiceFolder);
                    Row(HomeIcon,"回到主屏",pet.GoHome);
                    Row("M10,4 H4 V20 H10 M9,12 H22 M17,7 L22,12 17,17","退出桌宠",pet.Close);
                }
            }
        }
    }
}
