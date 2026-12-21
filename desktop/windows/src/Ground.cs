using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Wiggle {
// Isolated image-in / point-out worker. It has no capture, input or browser interface.
internal static class Ground {
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=24000000};
    static readonly Dictionary<string,List<Shape>> Cache=new Dictionary<string,List<Shape>>();
    static Model net;
    static OcrEngine engine;
    static string Clean(string s) {
        return Regex.Replace(s.Trim(),@"\s+"," ").TrimEnd('.','?','…',' ').Trim();
    }
    static bool Ellipsis(string s){
        return s.TrimEnd().EndsWith("...",StringComparison.Ordinal) || s.TrimEnd().EndsWith("…",StringComparison.Ordinal);
    }
    static Point Middle(Rectangle r){return new Point(r.Left+r.Width/2,r.Top+r.Height/2);}
    static byte[] Pixels(Bitmap b) {
        var data=new byte[b.Width*b.Height*4];
        var bits=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {
            if(bits.Stride==b.Width*4)Marshal.Copy(bits.Scan0,data,0,data.Length);
            else for(int y=0;y<b.Height;y++)
                Marshal.Copy(IntPtr.Add(bits.Scan0,bits.Stride*y),data,y*b.Width*4,b.Width*4);
        }finally{b.UnlockBits(bits);}
        return data;
    }
    static byte[] Gray(Bitmap b) {
        var data=Pixels(b);var lum=new byte[data.Length/4];
        for(int i=0,j=0;i<lum.Length;i++,j+=4)
            lum[i]=(byte)((data[j]+2*data[j+1]+data[j+2])>>2);
        return lum;
    }

    // Normalize an ink crop to a small area-weighted descriptor. Centering and
    // unit length remove foreground contrast; preserve the aspect as a feature.
    sealed class Shape {
        public double Aspect;
        public double[] V;
        public static Shape Read(byte[] p,int stride,Rectangle r,bool light,int cells) {
            int cols=Math.Min(96,Math.Max(8,cells*6)),rows=12;
            var v=new double[cols*rows];
            for(int y=0;y<r.Height;y++)for(int x=0;x<r.Width;x++){
                int val=p[(y+r.Top)*stride+x+r.Left];
                double a=(x+.5)*cols/r.Width-.5,b=(y+.5)*rows/r.Height-.5;
                int u=(int)Math.Floor(a),t=(int)Math.Floor(b);
                for(int yy=Math.Max(0,t);yy<=Math.Min(t+1,rows-1);yy++)
                    for(int xx=Math.Max(0,u);xx<=Math.Min(u+1,cols-1);xx++)
                        v[yy*cols+xx]+=(light?val:255-val)*(1-Math.Abs(a-xx))*(1-Math.Abs(b-yy));
            }
            double mean=v.Average(),norm=0;
            for(int i=0;i<v.Length;i++){v[i]-=mean;norm+=v[i]*v[i];}
            norm=Math.Sqrt(Math.Max(1,norm));
            for(int i=0;i<v.Length;i++)v[i]/=norm;
            return new Shape{Aspect=(double)r.Width/r.Height,V=v};
        }
        public double Score(List<Shape> tests) {
            double best=0;
            foreach(var t in tests){
                double mismatch=Math.Abs(Math.Log(t.Aspect/Aspect));
                if(mismatch>.38)continue;
                double dot=0;
                for(int k=0;k<V.Length;k++)dot+=V[k]*t.V[k];
                best=Math.Max(best,dot-.23*mismatch);
            }
            return best;
        }
    }
    static List<Shape> Templates(string label) {
        List<Shape> result;
        if(Cache.TryGetValue(label,out result))return result;
        result=new List<Shape>();
        using(var b=new Bitmap(46*label.Length+28,72,PixelFormat.Format32bppArgb))
        using(var format=StringFormat.GenericTypographic){
            bool digit=label.Length==1 && char.IsDigit(label[0]);
            foreach(string name in digit ? new[]{"Arial","Segoe UI"} : new[]{"Arial","Segoe UI","Times New Roman","Consolas"})
            foreach(FontStyle style in digit ? new[]{FontStyle.Regular,FontStyle.Bold} : new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic})
            foreach(int size in digit ? new[]{14,24,34} : new[]{13,16,24,34}){
                using(var g=Graphics.FromImage(b))
                using(var f=new Font(name,size,style,GraphicsUnit.Pixel)){
                    g.Clear(Color.White);
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(label,f,Brushes.Black,6f,4f,format);
                }
                var p=Gray(b);
                int x0=b.Width,y0=b.Height,x1=-1,y1=-1;
                for(int i=0;i<p.Length;i++)if(p[i]<162){
                    int x=i%b.Width,y=i/b.Width;
                    x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
                }
                if(x1>=x0 && y1>=y0)result.Add(Shape.Read(p,b.Width,
                    Rectangle.FromLTRB(x0,y0,x1+1,y1+1),false,label.Length));
            }
        }
        if(Cache.Count>=64)Cache.Clear();
        Cache[label]=result;return result;
    }

    // Local extrema support both polarities and gray placeholder text. Components
    // are computed on the unscaled input; borders and full background are excluded.
    static byte[] Contrast(byte[] p,int w,int h) {
        var mask=new byte[p.Length];
        for(int y=1;y<h-1;y++)for(int x=1;x<w-1;x++){
            int i=y*w+x,lo=p[i],hi=lo;
            if(x>=4 && y>=4 && x+4<w && y+4<h &&
               p[i-1]==lo && p[i+1]==lo && p[i-w]==lo && p[i+w]==lo &&
               p[i-4]==lo && p[i+4]==lo && p[i-4*w]==lo && p[i+4*w]==lo)continue;
            int d=Math.Min(4,Math.Min(x,w-1-x)),e=Math.Min(4,Math.Min(y,h-1-y));
            for(int j=1;j<=d;j++){
                lo=Math.Min(lo,Math.Min(p[i-j],p[i+j]));hi=Math.Max(hi,Math.Max(p[i-j],p[i+j]));
            }
            for(int j=1;j<=e;j++){
                lo=Math.Min(lo,Math.Min(p[i-j*w],p[i+j*w]));hi=Math.Max(hi,Math.Max(p[i-j*w],p[i+j*w]));
            }
            if(hi-lo>=18)mask[i]=(byte)(2*p[i]>hi+lo?2:1);
        }
        return mask;
    }
    static List<Rectangle> Components(byte[] mask,int[] q,int w,int h,bool light){
        int polarity=light?2:1;
        var boxes=new List<Rectangle>();
        for(int i=0;i<mask.Length;i++){
            if(mask[i]!=polarity)continue;
            q[0]=i;mask[i]=0;
            int count=1,l=w,t=h,r=0,b=0;
            for(int n=0;n<count;n++){
                int j=q[n],x=j%w,y=j/w;
                l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
                for(int a=j-w;a<=j+w;a+=w)for(int k=a-1;k<=a+1;k++){
                    if(mask[k]==polarity){mask[k]=0;q[count++]=k;}
                }
            }
            if(count>=3 && b-t<=105 && r-l<=250 && r-l<=Math.Max(36,9*(b-t)))
                boxes.Add(Rectangle.FromLTRB(l,t,r+1,b+1));
        }
        boxes.Sort((a,b)=>a.Left.CompareTo(b.Left));
        return boxes;
    }
    static IEnumerable<Rectangle> Words(List<Rectangle> boxes,string label){
        bool phrase=label.IndexOf(' ')>=0;
        for(int i=0;i<boxes.Count;i++){
            var word=boxes[i];
            // A single glyph can consist of stacked, disconnected strokes.
            if(label.Length==1){
                for(int j=i+1;j<boxes.Count && boxes[j].Left<word.Right;j++){
                    var second=boxes[j];
                    if(Math.Max(word.Width,second.Width)>2*Math.Min(word.Width,second.Width))continue;
                    int overlap=Math.Min(word.Right,second.Right)-second.Left;
                    if(overlap<Math.Min(word.Width,second.Width)*.72 || word.IntersectsWith(second))continue;
                    var pair=Rectangle.Union(word,second);
                    if(pair.Height>=4 && pair.Height<=106 && pair.Width<=120 && pair.Height<2*pair.Width &&
                       pair.Height-word.Height-second.Height<=pair.Width*.7)yield return pair;
                }
            }
            if(word.Height<5)continue;
            int mid=word.Top+word.Height/2;
            bool start=true;
            for(int j=i-1;j>=0 && boxes[j].Left>=word.Left-word.Height*2;j--){
                var other=boxes[j];
                if(other.Top<=mid && other.Bottom>mid && other.Height>=word.Height*.5 &&
                   other.Height<=word.Height*1.7 && word.Left-other.Right<=word.Height*.23){
                    start=false;break;
                }
            }
            if(!start)continue;
            for(int j=i+1;j<boxes.Count;j++){
                var other=boxes[j];
                if(other.Left-word.Right>word.Height*(phrase ? .80 : .31))break;
                if(other.Top>mid || other.Bottom<=mid || other.Height<word.Height*.42 ||
                   other.Height>word.Height*1.65)continue;
                var combined=Rectangle.Union(word,other);
                if(combined.Height>word.Height*1.5)continue;
                word=combined;
                if(word.Width>word.Height*(label.Length*1.6+1))break;
            }
            if(word.Width>=word.Height*label.Length*.16 && word.Width<=word.Height*label.Length*1.65)
                yield return word;
        }
    }
    // Keep only the most recent segmentation. The input must match at every
    // pixel to reuse boxes. On a new frame descriptors can still be reused if
    // the new segmentation independently proposes an identical unchanged crop.
    sealed class Layout {
        public int Width;
        public byte[] Gray;
        public List<Rectangle>[] Boxes;
        public Dictionary<Tuple<Rectangle,bool,int>,Shape> Shapes=new Dictionary<Tuple<Rectangle,bool,int>,Shape>();
        public bool SameCrop(Layout old,Rectangle r){
            if(old==null || old.Width!=Width || old.Gray.Length!=Gray.Length)return false;
            for(int y=r.Top;y<r.Bottom;y++){
                int end=y*Width+r.Right;
                for(int k=y*Width+r.Left;k<end;k++)if(Gray[k]!=old.Gray[k])return false;
            }
            return true;
        }
        public Shape Describe(Layout old,Rectangle r,bool light,int cells){
            var key=Tuple.Create(r,light,cells);
            Shape value;
            if(Shapes.TryGetValue(key,out value))return value;
            if(old==null || !old.Shapes.TryGetValue(key,out value) || !SameCrop(old,r))
                value=Shape.Read(Gray,Width,r,light,cells);
            if(Shapes.Count<2048)Shapes[key]=value;
            return value;
        }
    }
    static Layout last;
    static Layout Analyze(Bitmap b){
        var frame=new Layout{Width=b.Width,Gray=Gray(b)};
        if(frame.SameCrop(last,new Rectangle(Point.Empty,b.Size)))return last;
        var mask=Contrast(frame.Gray,b.Width,b.Height);var queue=new int[mask.Length];
        frame.Boxes=new[]{Components(mask,queue,b.Width,b.Height,false),Components(mask,queue,b.Width,b.Height,true)};
        return frame;
    }
    // Punctuation can be the only distinction between a label and another
    // occurrence of the same word. Tiny dots are below the component cutoff.
    static bool TrailingDots(byte[] gray,int stride,Rectangle word,bool light){
        if(word.IsEmpty || word.Left<0 || word.Top<0 || word.Bottom>gray.Length/stride || word.Right>stride)return false;
        int h=word.Height,top=Math.Max(0,word.Bottom-Math.Max(2,h/3));
        int bottom=Math.Min(gray.Length/stride,word.Bottom+Math.Max(1,h/6));
        int right=Math.Min(stride,word.Right+2*h);
        int count=0,run=0,lastEnd=word.Right;
        for(int x=word.Right;x<right;x++){
            int hi=0,lo=255;
            for(int y=top;y<bottom;y++){
                int v=gray[y*stride+x];hi=Math.Max(hi,v);lo=Math.Min(lo,v);
            }
            int above=gray[Math.Max(0,top-1)*stride+x];
            if((light ? hi-above : above-lo)>=24){
                if(run==0 && x-lastEnd>Math.Max(3,h/2))break;
                if(++run>Math.Max(2,h/3))break;
            }else if(run>0){
                if(++count==3)return true;
                lastEnd=x;run=0;
            }
        }
        return false;
    }
    static Point? Glyph(Bitmap b,string label,bool dots,Point? model,out bool agreed,out double best){
        bool digit=label.Length==1 && char.IsDigit(label[0]);
        var refs=Templates(label);
        var hit=Rectangle.Empty;double next=0;
        best=0;agreed=false;
        var prior=last;var frame=Analyze(b);last=frame;
        if(refs.Count==0)return null;
        double minAspect=refs.Min(t=>t.Aspect)*Math.Exp(-.38),maxAspect=refs.Max(t=>t.Aspect)*Math.Exp(.38);
        foreach(bool light in new[]{false,true}){
            var boxes=frame.Boxes[light?1:0];
            foreach(var word in Words(boxes,label)){
                // Reject impossible shapes before resampling their interiors.
                if(word.Width<word.Height*minAspect || word.Width>word.Height*maxAspect)continue;
                if(dots && !TrailingDots(frame.Gray,b.Width,word,light))continue;
                var shape=frame.Describe(prior,word,light,label.Length);
                double score=shape.Score(refs);
                if(score<.40)continue;
                if(digit && score>.65){
                    double competitor=0;
                    for(int d=0;d<10;d++)if(d.ToString()!=label)
                        competitor=Math.Max(competitor,shape.Score(Templates(d.ToString())));
                    if(competitor>=score-.012)continue;
                }
                if(score>best){
                    if(!word.IntersectsWith(hit))next=best;
                    hit=word;best=score;
                }else if(!word.IntersectsWith(hit))next=Math.Max(next,score);
            }
        }
        if(hit.IsEmpty || best-next<.035 || best<(digit ? .73 : label.Length<3 ? .69 : dots ? .48 : .57))return null;
        if(model.HasValue && Rectangle.Inflate(hit,hit.Height/3,hit.Height/3).Contains(model.Value)){
            agreed=true;return model.Value;
        }
        return Middle(hit);
    }
    static Point? Ocr(Bitmap original,string label,bool dots) {
        if(engine==null)engine=OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
                              ?? OcrEngine.TryCreateFromUserProfileLanguages();
        Halt.Unless(engine!=null,"No local OCR engine");
        foreach(int scale in new[]{1,2}){
            int w=original.Width*scale,h=original.Height*scale;
            if(Math.Max(w,h)>OcrEngine.MaxImageDimension)continue;
            using(var b=new Bitmap(original,w,h))
            using(var sw=SoftwareBitmap.CreateCopyFromBuffer(Pixels(b).AsBuffer(),BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore)){
                var page=engine.RecognizeAsync(sw).AsTask().GetAwaiter().GetResult();
                Point? found=null;
                foreach(var line in page.Lines){
                    var words=line.Words;
                    for(int i=0;i<words.Count;i++){
                        string s="";
                        for(int j=i;j<words.Count;j++){
                            s+=(i==j?"":" ")+words[j].Text;
                            string text=Clean(s);
                            if(text.Length>label.Length)break;
                            if(!string.Equals(text,label,StringComparison.OrdinalIgnoreCase))continue;
                            var a=words[i].BoundingRect;var z=words[j].BoundingRect;
                            var box=Rectangle.FromLTRB((int)(a.X/scale),(int)(a.Y/scale),
                                (int)Math.Ceiling((z.X+z.Width)/scale),(int)Math.Ceiling((a.Y+a.Height)/scale));
                            if(dots && !Ellipsis(s) && !TrailingDots(last.Gray,original.Width,box,false)
                                && !TrailingDots(last.Gray,original.Width,box,true))continue;
                            Halt.Unless(!found.HasValue,"Ambiguous OCR label");
                            found=new Point((int)((a.X+z.X+z.Width)/(2*scale)),(int)((a.Y+z.Y+z.Height)/(2*scale)));
                            break;
                        }
                    }
                }
                if(found.HasValue)return found;
            }
        }
        return null;
    }
    // Look for an isolated control caption, never a substring in a paragraph.
    public static Point? Caption(Bitmap b,string pattern) {
        lock(typeof(Ground)){
            if(engine==null)engine=OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
                ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null||Math.Max(b.Width,b.Height)>OcrEngine.MaxImageDimension)return null;
            using(var sw=SoftwareBitmap.CreateCopyFromBuffer(Pixels(b).AsBuffer(),BitmapPixelFormat.Bgra8,
                    b.Width,b.Height,BitmapAlphaMode.Ignore)){
                Point? found=null;
                var page=engine.RecognizeAsync(sw).AsTask().GetAwaiter().GetResult();
                foreach(var line in page.Lines){
                    if(line.Words.Count==0||!Regex.IsMatch(Clean(line.Text),pattern,RegexOptions.IgnoreCase))continue;
                    var a=line.Words[0].BoundingRect;
                    var z=line.Words[line.Words.Count-1].BoundingRect;
                    Halt.Unless(!found.HasValue,"发现多个可能的操作按钮。");
                    found=new Point((int)((a.X+z.X+z.Width)/2),(int)(a.Y+a.Height/2));
                }
                return found;
            }
        }
    }
    // Shared frame-only interface. Do not pass titles or evaluator state here.
    public static Point Locate(Bitmap view,string target,out string method){
        lock(typeof(Ground)){
            string label=Clean(target);
            Halt.Unless(label.Length>0&&label.Length<=64,"标签长度无效。");
            bool dots=Ellipsis(target),agreed;double best;
            Point? proposed=null;
            if(Regex.IsMatch(label,"^[0-9]$")){
                if(net==null)net=new Model();
                var shot=new Shot(view,new Rectangle(Point.Empty,view.Size),IntPtr.Zero,0);
                try{proposed=shot.ToDesktop(net.Infer(shot,Command.Parse(label),null,null).GetAwaiter().GetResult().At);}
                catch(Halt){}
            }
            Point? at=Glyph(view,label,dots,proposed,out agreed,out best);
            method=agreed?"model+glyph":"glyph";
            if(!at.HasValue){at=Ocr(view,label,dots);method="ocr";}
            Halt.Unless(at.HasValue&&new Rectangle(Point.Empty,view.Size).Contains(at.Value),"没有找到唯一可见标签。");
            return at.Value;
        }
    }
    public static void Forget(){lock(typeof(Ground)){last=null;Cache.Clear();}}
}
}
