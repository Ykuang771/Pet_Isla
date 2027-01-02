using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        public const double Duration = 5.65;
        public const double Reach=.24, Return=5.46;
        internal const double Pop = 2.52;
        readonly BitmapSource[] rawCels = new BitmapSource[38];
        readonly int[] rawTop = new int[38], rawBot = new int[38];
        readonly double[] rawAnkleX = new double[38];
        readonly DrawingImage[] cels = new DrawingImage[38];
        readonly Brush[] colors = { Brushes.Gold, Brushes.Coral, Brushes.HotPink, Brushes.Turquoise,
            Brushes.MediumPurple, Brushes.White, Brushes.DeepSkyBlue };
        readonly Pen[,] ink = new Pen[7,17];
        DrawingImage lastFrame;
        int lastStep = -1;
        bool lastLeft;
        // Hold the pull under tension, lower the popper cleanly with foot-locked X, and bridge via 36 -> 37 into Standing Idle.
        static readonly double[] starts = {Reach,.46,.69,.93,1.16,1.38,1.60,1.82,2.06,2.37,Pop,2.65,2.86,3.18,3.54,3.88,4.10,4.32,4.54,4.78,5.02,5.24};
        static readonly int[] order = {13,1,14,2,15,3,4,16,5,17,6,18,19,7,20,8,24,25,33,34,36,37};

        public Celebration()
        {
            for (int i = 0; i < colors.Length; i++)
                for (int w = 0; w <= 16; w++)
                {
                    ink[i, w] = new Pen(colors[i], w * .1);
                    ink[i, w].Freeze();
                }
        }

        internal static byte[] BakePartyFrames(out byte[] metaBytes)
        {
            var rawPx = new byte[38][];
            var heights = new int[38];
            var top = new int[38];
            var bot = new int[38];
            var ankle = new double[38];

            Action<string, int> loadSheet = (name, offset) =>
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var sheet = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Bgra32, null, 0);
                    if (sheet.PixelWidth != 1536 || sheet.PixelHeight != 1024) throw new InvalidOperationException(name);
                    for (int i = 0; i < 12; i++)
                    {
                        if (Array.IndexOf(order, i + offset) < 0) continue;
                        bool closing = offset == 24;
                        int bottom = closing ? 486 : (i < 6 ? 470 : 469);
                        var pixels = new byte[256 * bottom * 4];
                        sheet.CopyPixels(new Int32Rect(i % 6 * 256, i / 6 * 512, 256, bottom), pixels, 1024, 0);
                        const int low = 30;
                        for (int j = 3; j < pixels.Length; j += 4)
                            pixels[j] = (byte)Math.Max(0, Math.Min(255, (pixels[j] - low) * 255 / (241 - low)));
                        MotionFrames.RemoveDetachedPixels(pixels, 256);
                        Art.ApplyRestPalettePixels(pixels, false, 1, -3);
                        CalibratePartyPixels(pixels);
                        for (int p = 0; p < pixels.Length; p += 4)
                            if (pixels[p + 3] == 0) pixels[p] = pixels[p + 1] = pixels[p + 2] = 0;
                        int minY = bottom, maxY = 0;
                        for (int py = 0; py < bottom; py++)
                            for (int px = 0; px < 256; px++)
                                if (pixels[(py * 256 + px) * 4 + 3] >= 32)
                                {
                                    if (py < minY) minY = py;
                                    if (py > maxY) maxY = py;
                                }
                        rawPx[i + offset] = pixels;
                        heights[i + offset] = bottom;
                        top[i + offset] = minY;
                        bot[i + offset] = maxY;
                        ankle[i + offset] = MeasureFootX(pixels, 256, minY, maxY);
                    }
                }
            };

            loadSheet("Party.png", 0);
            loadSheet("PartyBetween.png", 12);
            loadSheet("PartyReturn.png", 24);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PartyBridge.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var sheet = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Bgra32, null, 0);
                const int bottom = 486;
                for (int i = 0; i < 2; i++)
                {
                    var pixels = new byte[256 * bottom * 4];
                    sheet.CopyPixels(new Int32Rect(i * 256, 0, 256, bottom), pixels, 1024, 0);
                    MotionFrames.RemoveDetachedPixels(pixels, 256);
                    for (int p = 0; p < pixels.Length; p += 4)
                        if (pixels[p + 3] == 0) pixels[p] = pixels[p + 1] = pixels[p + 2] = 0;
                    int minY = bottom, maxY = 0;
                    for (int py = 0; py < bottom; py++)
                        for (int px = 0; px < 256; px++)
                            if (pixels[(py * 256 + px) * 4 + 3] >= 32)
                            {
                                if (py < minY) minY = py;
                                if (py > maxY) maxY = py;
                            }
                    rawPx[36 + i] = pixels;
                    heights[36 + i] = bottom;
                    top[36 + i] = minY;
                    bot[36 + i] = maxY;
                    ankle[36 + i] = MeasureFootX(pixels, 256, minY, maxY);
                }
            }

            var frames = new MotionClipFrame[order.Length];
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(order.Length);
                for (int k = 0; k < order.Length; k++)
                {
                    int slot = order[k];
                    bw.Write(slot);
                    bw.Write(top[slot]);
                    bw.Write(bot[slot]);
                    bw.Write(ankle[slot]);
                    frames[k] = new MotionClipFrame(rawPx[slot], 256, heights[slot], new Rect(0, 0, 256, heights[slot]));
                }
                metaBytes = ms.ToArray();
            }
            return MotionCodec.EncodeBest(frames, null, false, 96, 96, order.Length);
        }

        private void LoadFromPack(MotionPack pack)
        {
            var meta = pack.Read("party/meta");
            int count;
            var raw = MotionCodec.DecodeAllRaw(pack.Read("party/cels"), out count);
            using (var ms = new MemoryStream(meta, false))
            using (var br = new BinaryReader(ms))
            {
                int n = br.ReadInt32();
                if (n != count) throw new InvalidDataException("Party cel metadata mismatch");
                for (int k = 0; k < n; k++)
                {
                    int slot = br.ReadInt32();
                    rawTop[slot] = br.ReadInt32();
                    rawBot[slot] = br.ReadInt32();
                    rawAnkleX[slot] = br.ReadDouble();
                    var f = raw[k];
                    var bmp = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Bgra32, null, f.Pixels, f.Width * 4);
                    bmp.Freeze();
                    rawCels[slot] = bmp;
                }
            }
        }
        static void CalibratePartyPixels(byte[] pixels)
        {
            for (int p = 0; p < pixels.Length; p += 4)
            {
                if (pixels[p + 3] < 16) continue;
                double b = pixels[p], g = pixels[p + 1], r = pixels[p + 2];
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                double sat = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                bool hair = b > r + 3 && lum > 140 && lum < 245 && sat > 5 && sat < 55;
                if (hair)
                {
                    r = Math.Min(248, r + 4.5);
                    g = Math.Min(248, g + 8.0);
                    b = Math.Min(252, b + 8.5);
                }
                else if (lum > 165 && sat < 26 && b >= r - 8)
                {
                    r = Math.Min(246, r + 15.0);
                    g = Math.Min(246, g + 19.0);
                    b = Math.Min(249, b + 16.5);
                }
                else if (r > g + 6 && g > b + 4 && lum > 140 && sat < 85)
                {
                    r = Math.Min(255, r + 5.5);
                    g = Math.Min(255, g + 10.0);
                    b = Math.Min(255, b + 7.5);
                }
                pixels[p] = (byte)Math.Round(b);
                pixels[p + 1] = (byte)Math.Round(g);
                pixels[p + 2] = (byte)Math.Round(r);
            }
        }
        static double MeasureFootX(byte[] pixels, int width, int minY, int maxY)
        {
            int footTop = minY + (int)Math.Round(0.88 * (maxY - minY));
            double sum = 0, mass = 0;
            for (int py = footTop; py <= maxY; py++)
                for (int px = 0; px < width; px++)
                {
                    int a = pixels[(py * width + px) * 4 + 3];
                    if (a >= 128) { sum += px * a; mass += a; }
                }
            return mass > 0 ? sum / mass : width * .5;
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
            if (registered) return;
            LoadFromPack(bank.Pack);
            // Measure exact visible bounds and ankle midpoint of the live Standing Idle
            // so celebration frames match StandingAt(0,0) with 0 size or position jump.
            var idle=(ImageDrawing)((DrawingGroup)bank.StandingAt(0,0).Drawing).Children[1];
            var source=(BitmapSource)idle.ImageSource;
            int stride=source.PixelWidth*4;
            var legs=new byte[stride*source.PixelHeight];
            source.CopyPixels(legs,stride,0);
            const int density=MotionFrames.IdleDensity;
            const int width=MotionFrames.Width*density, height=MotionFrames.Height*density;
            int left=(int)Math.Round(idle.Rect.X*density), top=(int)Math.Round(idle.Rect.Y*density);
            int idleMinY=source.PixelHeight, idleMaxY=0;
            for(int py=0;py<source.PixelHeight;py++)
                for(int px=0;px<source.PixelWidth;px++)
                    if(legs[py*stride+px*4+3]>=32)
                    {
                        if(py<idleMinY) idleMinY=py;
                        if(py>idleMaxY) idleMaxY=py;
                    }
            double idleTop=idle.Rect.Y+(double)idleMinY/density;
            double idleBot=idle.Rect.Y+(double)idleMaxY/density;
            double idleHeight=Math.Max(100.0,idleBot-idleTop);
            double idleAnkleX = idle.Rect.X + MeasureFootX(legs, source.PixelWidth, idleMinY, idleMaxY) / density;
            int blendStartY = (int)Math.Round((idleBot - 18.0) * density);

            for(int slot=0;slot<rawCels.Length;slot++)
            {
                if(rawCels[slot]==null) continue;
                double celH=Math.Max(100.0,rawBot[slot]-rawTop[slot]);
                double scale=idleHeight/celH;
                double x=idleAnkleX-rawAnkleX[slot]*scale;
                double y=idleBot-rawBot[slot]*scale;
                var visual=new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
                using(var dc=visual.RenderOpen())
                    dc.DrawImage(rawCels[slot],new Rect(x,y,rawCels[slot].PixelWidth*scale,rawCels[slot].PixelHeight*scale));
                var target=new RenderTargetBitmap(width,height,96*density,96*density,PixelFormats.Pbgra32);
                target.Render(visual);
                var data=new byte[width*height*4];
                target.CopyPixels(data,width*4,0);
                for(int py=Math.Max(0,blendStartY);py<height;py++)
                {
                    double mix=Math.Min(1,(py-blendStartY)/(3.5*density));
                    for(int px=0;px<width;px++)
                    {
                        int dst=(py*width+px)*4;
                        int src=(py-top)*stride+(px-left)*4;
                        bool inside=px>=left && px<left+source.PixelWidth && py>=top && py<top+source.PixelHeight;
                        for(int k=0;k<4;k++)
                            data[dst+k]=(byte)Math.Round(data[dst+k]*(1-mix)+(inside?legs[src+k]:0)*mix);
                    }
                }
                var b=BitmapSource.Create(width,height,96*density,96*density,PixelFormats.Pbgra32,null,data,width*4);
                b.Freeze();
                cels[slot]=MotionFrames.Drawing(b,new Rect(0,0,MotionFrames.Width,MotionFrames.Height));
                rawCels[slot]=null;
            }
            registered=true;
        }

        internal void Release()
        {
            Array.Clear(rawCels, 0, rawCels.Length);
            Array.Clear(cels, 0, cels.Length);
            lastFrame = null;
            lastStep = -1;
            registered = false;
        }

        public DrawingImage At(MotionFrames bank,double time,decimal count,bool left)
        {
            if(time<Reach || time>=Return) return bank.StandingAt(0,0);
            if(!registered) Register(bank);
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
