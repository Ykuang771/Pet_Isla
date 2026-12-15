using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class SleepMotion
    {
        const int W = 627, H = 288;
        const double Scale = .205;
        static readonly Rect Canvas = new Rect(26.4, 174.4 - 282 * Scale, W * Scale, H * Scale);
        public readonly Rect Bounds = new Rect(Canvas.X, Canvas.Y-2, Canvas.Width, Canvas.Height+2);
        public readonly DrawingImage Rest;
        private readonly BitmapSource[] ends = new BitmapSource[8];
        private readonly BitmapSource tailLayer;

        // Lower contour of the draped lock, sampled at five-pixel intervals from x=380.
        static readonly int[] Contact = {115,111,108,104,101,97,93,88,85,83,81,80,79,
            79,78,79,79,80,81,83,85,86,86,86,85,84,83};
        static double Edge(int x)
        {
            if (x<=380) return 115+(380-x)*.38;
            if (x>=510) return 83;
            int n=(x-380)/5;
            return Contact[n]+(Contact[n+1]-Contact[n])*(x%5)*.2;
        }
        private readonly BitmapSource[] baseLayer = new BitmapSource[8], shoulder = new BitmapSource[8], curl = new BitmapSource[8];

        static BitmapSource Layer(byte[] pixels)
        {
            var result = BitmapSource.Create(W,H,96,96,PixelFormats.Pbgra32,null,pixels,W*4);
            result.Freeze();
            return result;
        }

        static double Clamp(double x) { return Math.Min(1, Math.Max(0,x)); }

        // Two exposures per drawing, then the same sleeping cel as the floor route.
        public static DrawingImage[] Settle()
        {
            var frames = new DrawingImage[5];
            int[] bottom = {375,372,776,775,1165};
            int[] left = {36,657,48,654,42};
            int[] right = {590,1202,595,1207,595};
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepSettle.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var sheet = new FormatConvertedBitmap(png.Frames[0],PixelFormats.Pbgra32,null,0);
                for (int i=0; i<frames.Length; i++)
                {
                    int width = right[i]-left[i]+16;
                    const int height = 326;
                    var data = new byte[width*height*4];
                    sheet.CopyPixels(new Int32Rect(left[i]-8,bottom[i]-height+5,width,height),data,width*4,0);
                    MotionFrames.RemoveDetachedPixels(data,width);
                    for(int p=0; p<data.Length; p+=4)
                        if(data[p+3]<24) Array.Clear(data,p,4);
                    var bitmap = BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,data,width*4);
                    bitmap.Freeze();
                    double unit = (116+i*1.45)/(width-16);
                    frames[i] = MotionFrames.Drawing(bitmap,new Rect(34-i*.94-8*unit,
                        175.0-(height-5)*unit,width*unit,height*unit));
                }
            }
            return frames;
        }

        public SleepMotion()
        {
            BitmapSource sheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepTuck.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                sheet = new FormatConvertedBitmap(png.Frames[0],PixelFormats.Pbgra32,null,0);
            }
            BitmapSource hairSheet;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SleepHair.png"))
            {
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                hairSheet = new FormatConvertedBitmap(png.Frames[0],PixelFormats.Pbgra32,null,0);
            }
            // Register on the supporting sleeve. Keep the legs and shoes on a single held cel.
            int[] top = {0,2,316,316,631,631,944,945};
            int[] hairline = {77,85,108,122,124,129,140,151};
            // Expose the fabric under the moving tip from the unobstructed skirt in cel 3.
            var skirt = new byte[W*H*4];
            var tail = new byte[skirt.Length];
            hairSheet.CopyPixels(new Int32Rect(W,top[3],W,H),skirt,W*4,0);
            hairSheet.CopyPixels(new Int32Rect(W,top[5],W,H),tail,W*4,0);
            MotionFrames.RemoveDetachedPixels(tail,W);
            MotionFrames.RemoveDetachedPixels(skirt,W);
            byte[] held = null;
            for (int i=0; i<8; i++)
            {
                var src = new byte[W*H*4];
                sheet.CopyPixels(new Int32Rect(i%2*W,top[i],W,H),src,W*4,0);
                MotionFrames.RemoveDetachedPixels(src,W);
                for(int p=0; p<src.Length; p+=4)
                    if(src[p+3]<24) Array.Clear(src,p,4);
                if (i==0) held = (byte[])src.Clone();
                var ground = new byte[src.Length];
                var arm = new byte[src.Length];
                var lockOfHair = new byte[src.Length];
                for (int y=0; y<H; y++)
                for (int x=0; x<W; x++)
                {
                    int p = (y*W+x)*4;
                    double fixedPart = Clamp((x-350-.09*(y-150))/26);
                    // Overlap the back and the loose curl with the stationary foreground.
                    double back = Math.Min(Math.Min(x-232,456-x), 172-y);
                    double hair = Math.Min(68-x, hairline[i]+69-y);
                    // Keep the shoulder, hem and leg independent from the sliding lock.
                    double clear = Clamp((x-358)/34.0)*Clamp((85+Math.Max(0,420-x)*.58-y)/5.0)*Clamp((490-x)/10.0);
                    double cloth = Clamp((x-415)/10.0)*Clamp((490-x)/18.0)*Clamp((y-75)/4.0)*Clamp((107-y)/9.0);
                    double lockMask = Clamp((x-311)/55.0)*Clamp((Edge(x)+1-y)/2)*Clamp((513-x)/6.0);
                    double low = Math.Min(91-x,y-172);
                    double cut = Math.Max(low,Math.Max(back,hair));
                    if(i==0 && tail[p+3]<32) Array.Clear(tail,p,4);
                    for(int k=p; k<p+4; k++)
                    {
                        byte v = (byte)Math.Round(src[k]*(1-fixedPart)+held[k]*fixedPart);
                        if(i==0) tail[k]=(byte)(tail[k]*lockMask);
                        double below = 1-clear;
                        double under = v*below*(1-cloth)+skirt[k]*cloth;
                        if (low>0) ground[k]=(byte)(v*Clamp(low/19));
                        if (back>0) arm[k]=(byte)(under*Clamp(back/23));
                        if (hair>0) lockOfHair[k]=(byte)(v*Clamp(hair/23));
                        src[k]=(byte)(under*Clamp((34-cut)/10));
                    }
                    if(src[p+3]<10) Array.Clear(src,p,4);
                }
                if(i==0) tailLayer=Layer(tail);
                ends[i]=Layer(ground);
                baseLayer[i]=Layer(src);
                shoulder[i]=Layer(arm);
                curl[i]=Layer(lockOfHair);
            }
            Rest = At(0,0,0,0);
        }

        public DrawingImage At(double seconds, double strength, double tuck, double follow)
        {
            // Only change drawings for the roll into the arms. No facial deformation.
            int i = (int)Math.Round(7*Clamp(tuck));
            if (i==0 && follow<.04 && strength==0 && Rest!=null) return Rest;
            double phase = seconds * (2*Math.PI/4.85);
            var back = Canvas;
            back.Offset(0,-strength*.66*(1-Math.Cos(phase)));
            var hair = Canvas;
            hair.Offset(strength*.52*Math.Sin(phase-.58),-strength*.43*(1-Math.Cos(phase-.58)));
            var floorHair = Canvas;
            floorHair.Offset(-1.35*follow,0);
            // The tie travels toward the head. Slide the lock along the back, keeping
            // its underside in contact even at the turn, with only slight tip clearance.
            var tail = back;
            tail.Offset(-3.6*follow, Scale*(6+3*follow-3*(tuck-follow)));
            var drawing = new DrawingGroup();
            using(var dc=drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,MotionFrames.Width,MotionFrames.Height));
                dc.DrawImage(baseLayer[i],Canvas);
                dc.DrawImage(shoulder[i],back);
                dc.DrawImage(tailLayer,tail);
                dc.DrawImage(ends[i],floorHair);
                dc.DrawImage(curl[i],hair);
            }
            drawing.Freeze();
            var result=new DrawingImage(drawing);
            result.Freeze();
            return result;
        }
    }
}
