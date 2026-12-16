using System;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    // The first loaded total is a baseline, including when the stats file was temporarily busy.
    internal sealed class Milestones
    {
        internal const decimal Step = 10000m;
        decimal? next;
        public void Observe(decimal? total)
        {
            if (!next.HasValue && total.HasValue)
                next = (decimal.Truncate(total.Value/Step)+1)*Step;
        }
        public decimal Take(decimal? total)
        {
            Observe(total);
            if (!total.HasValue || !next.HasValue || total.Value < next.Value) return 0;
            decimal value = next.Value;
            next += Step;
            return value;
        }
        public decimal Preview(decimal? total)
        {
            Observe(total);
            return next ?? Step;
        }
    }

    internal sealed class Celebration
    {
        public const double Duration = 6.0;
        public const double Reach=.24, Return=5.60;
        internal const double Pop = 2.52;
        readonly DrawingImage[] cels = new DrawingImage[36];
        readonly Brush[] colors = { Brushes.Gold, Brushes.Coral, Brushes.HotPink, Brushes.Turquoise,
            Brushes.MediumPurple, Brushes.White, Brushes.DeepSkyBlue };
        readonly Pen[,] ink = new Pen[7,17];
        DrawingImage lastFrame;
        int lastStep = -1;
        bool lastLeft;
        // Hold the pull under tension, then let the recoil and the paper settle.
        static readonly double[] starts = {Reach,.46,.69,.93,1.16,1.38,1.60,1.82,2.06,2.37,Pop,2.65,2.86,3.18,3.54,3.88,4.10,4.26,4.36,4.44,4.53,4.69,4.88,5.01,5.10,5.19,5.30,5.43};
        static readonly int[] order = {13,1,14,2,15,3,4,16,5,17,6,18,19,7,20,8,24,25,26,31,28,29,30,31,32,33,34,35};

        public Celebration()
        {
            Load("Party.png",0);
            Load("PartyBetween.png",12);
            Load("PartyReturn.png",24);
            for (int i=0;i<colors.Length;i++)
                for (int w=0;w<=16;w++)
                {
                    ink[i,w]=new Pen(colors[i],w*.1);
                    ink[i,w].Freeze();
                }
        }
        void Load(string name,int offset)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                var png=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var sheet=new FormatConvertedBitmap(png.Frames[0],PixelFormats.Bgra32,null,0);
                if(sheet.PixelWidth!=1536 || sheet.PixelHeight!=1024) throw new InvalidOperationException(name);
                for(int i=0;i<12;i++)
                {
                    if(Array.IndexOf(order,i+offset)<0) continue;
                    bool closing=offset==24;
                    int bottom=closing?486:(i<6?470:469);
                    var pixels=new byte[256*bottom*4];
                    sheet.CopyPixels(new Int32Rect(i%6*256,i/6*512,256,bottom),pixels,1024,0);
                    // Each sheet has a different residual matte. Keep the antialiased contour.
                    const int low=30;
                    for(int j=3;j<pixels.Length;j+=4)
                        pixels[j]=(byte)Math.Max(0,Math.Min(255,(pixels[j]-low)*255/(241-low)));
                    MotionFrames.RemoveDetachedPixels(pixels,256);
                    var bitmap=BitmapSource.Create(256,bottom,96,96,PixelFormats.Bgra32,null,pixels,1024);
                    bitmap.Freeze();
                    // Align the skirt hem at y=111 and centre the hips above the idle boots.
                    double scale=closing?.343:.356;
                    // The recoil drawings lean back over planted feet. Register the
                    // ankle midpoint to the standing midpoint at x=89.33.
                    int ankle=closing?405:390;
                    int lo=100,hi=225;
                    while(lo<hi && pixels[ankle*1024+lo*4+3]<128) lo++;
                    while(hi>lo && pixels[ankle*1024+hi*4+3]<128) hi--;
                    double x=89.33-(lo+hi+1)*.5*scale;
                    cels[i+offset]=MotionFrames.Drawing(bitmap,new Rect(x,111-(closing?288:bottom-192)*scale,256*scale,bottom*scale));
                }
            }
        }

        void Streamers(DrawingContext dc,double t)
        {
            if(t>1.42) return;
            for(int j=0;j<5;j++)
            {
                double v=t-.018*j;
                if(v<=0)continue;
                var path=new StreamGeometry();
                using(var ctx=path.Open())
                {
                    for(int k=0;k<=20;k++)
                    {
                        // The trailing end leaves the cone later and the ribbon curls as it slows.
                        double u=Math.Max(0,v-(.008+.0015*(j%3))*k);
                        double travel=1-Math.Exp(-4*u);
                        double x=114+(j*15-10)*travel+Math.Sin(k*(.53+.07*j)+u*5)*travel*2.2
                            +v*(5*Math.Sin(4*u+j)+3*(j-2));
                        double y=52-(43-4*j)*travel+(45+11*((j*3)%5))*u*u+Math.Cos(k*(.53+.07*j)+u*5)*travel*2;
                        var pt=new Point(x,y);
                        if(k==0)ctx.BeginFigure(pt,false,false); else ctx.LineTo(pt,true,true);
                    }
                }
                dc.PushOpacity(Math.Min(1,(1.42-t)*3));
                dc.DrawGeometry(null,ink[j,14],path);
                dc.Pop();
            }
        }

        bool registered;
        internal void Register(MotionFrames bank)
        {
            // Composite once on the native idle grid. Keep the drawn knee bend
            // during recoil. Join at the straight ankles above the original boots.
            var idle=(ImageDrawing)((DrawingGroup)bank.StandingAt(0,0).Drawing).Children[1];
            var source=(BitmapSource)idle.ImageSource;
            int stride=source.PixelWidth*4;
            var legs=new byte[stride*source.PixelHeight];
            source.CopyPixels(legs,stride,0);
            const int density=MotionFrames.IdleDensity;
            const int width=MotionFrames.Width*density, height=MotionFrames.Height*density;
            int left=(int)Math.Round(idle.Rect.X*density), top=(int)Math.Round(idle.Rect.Y*density);
            // The partly hidden cuff is used both entering and leaving the pose.
            for(int slot=0;slot<cels.Length;slot++)
            {
                if(cels[slot]==null) continue;
                var visual=new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
                using(var dc=visual.RenderOpen()) dc.DrawDrawing(cels[slot].Drawing);
                var target=new RenderTargetBitmap(width,height,96*density,96*density,PixelFormats.Pbgra32);
                target.Render(visual);
                var data=new byte[width*height*4];
                target.CopyPixels(data,width*4,0);
                for(int y=150*density;y<height;y++)
                {
                    double mix=Math.Min(1,(y-150*density)/(3.0*density));
                    for(int x=0;x<width;x++)
                    {
                        int dst=(y*width+x)*4;
                        int src=(y-top)*stride+(x-left)*4;
                        bool inside=x>=left && x<left+source.PixelWidth && y<top+source.PixelHeight;
                        for(int k=0;k<4;k++)
                            data[dst+k]=(byte)Math.Round(data[dst+k]*(1-mix)+(inside?legs[src+k]:0)*mix);
                    }
                }
                var b=BitmapSource.Create(width,height,96*density,96*density,PixelFormats.Pbgra32,null,data,width*4);
                b.Freeze();
                cels[slot]=MotionFrames.Drawing(b,new Rect(0,0,MotionFrames.Width,MotionFrames.Height));
            }
            registered=true;
        }

        public DrawingImage At(MotionFrames bank,double time,decimal count,bool left)
        {
            if(!registered) Register(bank);
            if(time<Reach || time>=Return) return bank.StandingAt(0,0);
            int index=0;
            while(index+1<starts.Length && starts[index+1]<=time) index++;
            var cel=cels[order[index]];
            double t=time-Pop;
            if(t<0) return cel;
            // On high refresh monitors duplicate callbacks can share one immutable exposure.
            int step = (int)(t*90);
            if(lastFrame!=null && step==lastStep && lastLeft==left) return lastFrame;
            lastStep=step;
            lastLeft=left;
            var group=new DrawingGroup();
            using(var d=group.Open())
            {
                Streamers(d,t);
                // The cone rim is at (216,111) in the recoil cel. Horizontal drag and
                // gravity give scraps different arcs while keeping them off the face.
                if(t<.19)
                {
                    double r=11*(1-t/.19);
                    d.DrawEllipse(Brushes.LightGoldenrodYellow,null,new Point(116,52),r,r);
                }
                for(int j=0;j<76;j++)
                {
                    double u=t-(j%11)*.012;
                    if(u<0)continue;
                    double speed=80+(j*31%86);
                    double vx=(j*47%241)-144;
                    double x=114+vx*(1-Math.Exp(-1.85*u))/1.85+Math.Min(6,4*u)*Math.Sin(4*u+j);
                    double y=52-speed*(1-Math.Exp(-2.4*u))/2.4+
                        (38+j%31)*(u-(1-Math.Exp(-1.3*u))/1.3);
                    if(y<3 || y>171 || x<3 || x>179)continue;
                    double a=j+u*(3+j%7), w=(.35+Math.Abs(Math.Cos(a)))*1.1;
                    double fade=Math.Min(1,Math.Min((171-y)/23,(Return-time)*3));
                    double dx=Math.Sin(a)*2.2*fade,dy=Math.Cos(a)*2.2*fade;
                    var pen=ink[j%colors.Length,(int)Math.Round(w*fade*10)];
                    d.DrawLine(pen,new Point(x-dx,y-dy),new Point(x+dx,y+dy));
                }
                d.DrawDrawing(cel.Drawing);
            }
            group.Freeze();
            var result=new DrawingImage(group);
            result.Freeze();
            return lastFrame=result;
        }
    }
}
