using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Wiggle {
// Pixel-only proposals. A point is a hypothesis, never proof that a field
// took focus. The caller must still check the fresh frame before typing.
internal static class FindField {
    sealed class Candidate {
        public Rectangle Box;
        public Point At;
        public double Score;
        public bool Document;
    }
    struct Edge {
        public int L,R,Y;
        public Edge(int l,int r,int y){L=l;R=r;Y=y;}
    }
    sealed class ImagePlane {
        public readonly int W,H;
        public readonly byte[] Bgra,Gray;
        public ImagePlane(Bitmap input){
            W=input.Width;H=input.Height;
            Bgra=new byte[W*H*4];Gray=new byte[W*H];
            var bits=input.LockBits(new Rectangle(Point.Empty,input.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{
                for(int y=0;y<H;y++)Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),Bgra,y*W*4,W*4);
            }finally{input.UnlockBits(bits);}
            for(int i=0,j=0;i<Gray.Length;i++,j+=4)
                Gray[i]=(byte)((Bgra[j]+2*Bgra[j+1]+Bgra[j+2])>>2);
        }
        int Chroma(int i){
            int k=4*i,b=Bgra[k],g=Bgra[k+1],r=Bgra[k+2];
            return Math.Max(Math.Abs(r-g),Math.Max(Math.Abs(g-b),Math.Abs(b-r)));
        }
        // Horizontal boundaries are transitions, including the two sides of
        // a one-pixel outline. Do not assume white panels or a fixed UI scale.
        List<Edge> Edges(bool documents){
            var rows=new List<Edge>();
            if(documents)rows.Add(new Edge(0,W,0));
            for(int y=1;y<H;y++){
                int start=-1,last=-1;
                for(int x=0,i=y*W;x<W;x++,i++){
                    if(Math.Abs(Gray[i]-Gray[i-W])<8)continue;
                    if(start<0 || x-last>2){
                        if(start>=0 && last-start>=20)rows.Add(new Edge(start,last+1,y));
                        start=x;
                    }
                    last=x;
                }
                if(start>=0 && last-start>=20)rows.Add(new Edge(start,last+1,y));
                if(rows.Count>3500)return new List<Edge>();
            }
            if(documents)rows.Add(new Edge(0,W,H));
            return rows;
        }
        // Recover the straight vertical flanks even when the corners are round.
        int Flank(int approx,int top,int bottom,bool left,int radius,out double support){
            support=0;int best=approx;
            int margin=Math.Max(2,(bottom-top)/4);
            int step=Math.Max(1,(bottom-top)/30);
            for(int x=Math.Max(1,approx-radius);x<=Math.Min(W-1,approx+radius);x++){
                int count=0,n=0;
                for(int y=top+margin;y<bottom-margin;y+=step){
                    int j=y*W+x;n++;
                    if(Math.Abs(Gray[j]-Gray[j-1])>=8)count++;
                }
                double score=(double)count/Math.Max(1,n)-.008*Math.Abs(approx-x);
                if(score>support){best=x;support=score;}
            }
            if(support<.50 && (left ? approx<=1 : approx>=W-1)){
                best=left?0:W;support=.50;
            }
            return best;
        }
        public List<Candidate> Propose(string role){
            bool edit=role=="edit";
            var rows=Edges(edit);
            var boxes=new List<Candidate>();
            var seen=new HashSet<Rectangle>();
            int examined=0;
            for(int i=0;i<rows.Count;i++){
                Edge a=rows[i];
                if(a.R-a.L<24)continue;
                for(int j=i+1;j<rows.Count;j++){
                    Edge b=rows[j];
                    int h=b.Y-a.Y;
                    if(h<14)continue;
                    if(h>112 && (!edit || a.R-a.L<W/5))break;
                    int margin=Math.Min(32,Math.Max(5,h/2));
                    if(Math.Abs(a.L-b.L)>margin || Math.Abs(a.R-b.R)>margin)continue;
                    bool doc=edit && h>=90 && a.R-a.L>=Math.Max(130,W/5);
                    if(!doc && (h>112 || (a.R-a.L)<h*(role=="number" ? .95 : 1.60)))continue;
                    if((a.Y==0 || b.Y==H) && !doc)continue;
                    // A virtual boundary is meaningful only when another side
                    // was actually drawn. Never propose the viewport by itself.
                    if(a.Y==0 && b.Y==H)continue;
                    if(++examined>1800)return new List<Candidate>();
                    double sl,sr;
                    int left=Flank((a.L+b.L)/2,a.Y,b.Y,true,margin,out sl);
                    int right=Flank((a.R+b.R)/2,a.Y,b.Y,false,margin,out sr);
                    if(sl<.46 || sr<.46 || right-left<24)continue;
                    if(!doc && (left==0 || right==W) && sl+sr<1.37)continue;
                    var rect=Rectangle.FromLTRB(left,a.Y,right,b.Y);
                    if(!seen.Add(rect))continue;
                    var c=Inspect(rect,role,doc,sl+sr);
                    if(c!=null)boxes.Add(c);
                }
            }
            return boxes;
        }

        // Use an interior background estimate independent of foreground polarity.
        Candidate Inspect(Rectangle box,string role,bool doc,double walls){
            int w=box.Width,h=box.Height;
            int inset=Math.Max(2,Math.Min(6,h/9));
            Rectangle r=Rectangle.Inflate(box,-inset,-inset);
            if(r.Width<12 || r.Height<9)return null;
            var samples=new int[35];int n=0,colored=0;
            for(int iy=1;iy<=5;iy++)for(int ix=1;ix<=7;ix++){
                int p=(r.Top+iy*r.Height/6)*W+r.Left+ix*r.Width/8;
                samples[n++]=Gray[p];if(Chroma(p)>50)colored++;
            }
            if(colored>19)return null;
            Array.Sort(samples);
            int bg=samples[17],noise=samples[21]-samples[13];
            if(noise>27)return null;
            int threshold=Math.Max(13,Math.Min(38,noise*2+9));
            int first=r.Width,last=-1,ink=0,vivid=0,contrast=0;
            int bands=0,blankRows=0,run=0,maxRun=0;
            var columns=new int[r.Width];
            int step=doc?Math.Max(1,r.Height/220):1;
            for(int y=r.Top;y<r.Bottom;y+=step){
                int row=0;
                for(int x=0,k=y*W+r.Left;x<r.Width;x++,k++){
                    int delta=Math.Abs(Gray[k]-bg);
                    if(delta<threshold)continue;
                    row++;columns[x]++;contrast+=delta;
                    if(Chroma(k)>95)vivid++;
                    first=Math.Min(first,x);last=Math.Max(last,x);
                }
                if(row>r.Width*.70)return null; // a row separator inside a larger panel
                ink+=row;
                if(row==0){blankRows++;run=0;}
                else {if(run==0)bands++;run+=step;maxRun=Math.Max(maxRun,run);}
            }
            double density=(double)ink*step/(r.Width*r.Height);
            if(density>(doc ? .13 : .31) || vivid>Math.Max(5,ink*.53))return null;
            int span=last-first+1;
            bool empty=ink<3;
            int leftSpace=first,rightSpace=r.Width-last-1;
            bool centered=!empty && Math.Abs(leftSpace-rightSpace)<Math.Max(4,r.Width*.14) && span<r.Width*.81;
            bool aligned=!empty && Math.Min(leftSpace,rightSpace)<Math.Max(Math.Min(40,h)*.70,w*.18);
            bool muted=!empty && contrast/Math.Max(1,ink)<Math.Max(42,Math.Max(bg,255-bg)*.58);
            bool caret=false;
            for(int x=0;x<columns.Length;x++){
                int len=columns[x]*step;
                if(len<Math.Max(9,doc?10:h*.39) || len>(doc?54:h*.89))continue;
                if(x>1 && x+2<columns.Length && columns[x-2]==0 && columns[x+2]==0 &&
                   (Math.Abs(x-first)<=2 || Math.Abs(x-last)<=2)){caret=true;break;}
            }
            double aspect=(double)w/h;
            double score=walls;
            if(doc){
                if(!empty && (bands>24 || maxRun>65 || blankRows*step<r.Height*.30))return null;
                if(empty && (walls<1.55 || w<W/3 || h<H/5))return null;
                if(!empty && centered && bands<3 && !caret)return null;
                score+=Math.Min(1.5,3.0*w*h/(W*H))+(caret?2.4:0)+(empty ? .45 : aligned ? .60 : 0);
            }else{
                if(maxRun>h*.90 || bands>4)return null;
                if(centered && (!caret || span>3))return null;
                if(!empty && span<h*.45 && !caret && role!="number")return null;
                if(aspect<2.2 && role!="number")return null;
                if(!empty && !aligned && !caret && aspect<4.5)return null;
                score+=Math.Min(1.20,aspect*.18);
                if(empty)score+=.30;
                if(aligned)score+=.70;
                if(muted && aligned)score+=.45;
                if(caret)score+=1.45;
                if(role=="number")score+=aspect<6 ? .90 : -.45;
                if(role=="search" && aspect<3.1)score-=.9;
                if(role=="search" && aspect>=4 && aspect<=16)score+=.45;
                if(role=="edit" && aspect>5)score+=.25;
            }
            // Prefer a quiet patch that is well away from clear icons, spinners,
            // menu arrows, resize grips and other controls at either end.
            var point=Quiet(r,bg,threshold,doc);
            if(!point.HasValue)return null;
            return new Candidate{Box=box,At=point.Value,Score=score,Document=doc};
        }
        Point? Quiet(Rectangle r,int bg,int threshold,bool doc){
            Point? result=null;double best=double.MaxValue;
            int radius=Math.Max(2,Math.Min(6,r.Height/7));
            int dx=Math.Max(1,r.Width/32),dy=Math.Max(1,r.Height/18);
            for(int y=r.Top+r.Height*(doc?14:39)/100;y<=r.Top+r.Height*(doc?74:61)/100;y+=dy){
                if(y-radius<r.Top || y+radius>=r.Bottom)continue;
                for(int x=r.Left+r.Width/4;x<=r.Left+r.Width*3/4;x+=dx){
                    if(x-radius<r.Left || x+radius>=r.Right)continue;
                    int busy=0;
                    for(int u=y-radius;u<=y+radius;u++)for(int v=x-radius;v<=x+radius;v++)
                        if(Math.Abs(Gray[u*W+v]-bg)>=threshold)busy++;
                    if(busy>Math.Max(2,radius))continue;
                    double cost=busy+Math.Abs((double)(x-r.Left)/r.Width-.5)+Math.Abs((double)(y-r.Top)/r.Height-.5);
                    if(cost<best){best=cost;result=new Point(x,y);}
                }
            }
            return result;
        }
    }

    // When several plausible inputs compete, use only local OCR. Geometry
    // remains mandatory, and OCR alone never creates a click proposal.
    static readonly Regex Search=new Regex(@"\b(search|find|filter|query|buscar|rechercher|suche|cerca|pesquisar|поиск|بحث)\b|搜索|查找|检索|搜尋|検索|筛选|篩選|검색",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Number=new Regex(@"^[-+]?\d+(?:[.,]\d+)?%?$|\b(number|quantity|amount|count|price|total|qty|size|cantidad|nombre|anzahl|количество|عدد)\b|数量|數量|金额|金額|价格|價格|数値|수량",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Write=new Regex(@"\b(write|type|enter|text|message|comment|notes|title|name|texte|nombre|escribir|текст|رسالة)\b|输入|輸入|键入|內容|内容|备注|标题|本文|入力|입력",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool tried;
    static OcrEngine reader;
    static void Resolve(ImagePlane p,string role,List<Candidate> ranked){
        if(p.W>OcrEngine.MaxImageDimension || p.H>OcrEngine.MaxImageDimension)return;
        try{
            if(!tried){tried=true;reader=OcrEngine.TryCreateFromUserProfileLanguages();}
            if(reader==null)return;
            var cues=role=="search"?Search:role=="number"?Number:Write;
            using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(p.Bgra.AsBuffer(),BitmapPixelFormat.Bgra8,p.W,p.H,BitmapAlphaMode.Ignore)){
                var page=reader.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();
                foreach(var candidate in ranked){
                    var r=candidate.Box;
                    double bonus=0;
                    foreach(var line in page.Lines)foreach(var word in line.Words){
                        if(!cues.IsMatch(word.Text))continue;
                        var bounds=word.BoundingRect;
                        int x=(int)(bounds.X+bounds.Width*.5),y=(int)(bounds.Y+bounds.Height*.5);
                        if(r.Contains(x,y))bonus=Math.Max(bonus,3);
                        else if(!candidate.Document && y>=r.Top && y<r.Bottom &&
                            Math.Min(Math.Abs(x-r.Left),Math.Abs(x-r.Right))<r.Height*3)bonus=Math.Max(bonus,2);
                        else if(x>=r.Left && x<r.Right && y<r.Top && r.Top-y<bounds.Height*1.8)bonus=Math.Max(bonus,1.5);
                    }
                    candidate.Score+=bonus;
                }
            }
        }catch(Exception){ /* No language pack or runtime. Preserve image-only ranks. */ }
    }
    public static Point[] Rank(Bitmap input,string role){
        if(input==null || (role!="search" && role!="edit" && role!="number"))return new Point[0];
        if(input.Width<32 || input.Height<16 || (long)input.Width*input.Height>8000000)return new Point[0];
        var plane=new ImagePlane(input);
        var ranked=new List<Candidate>();
        foreach(var c in plane.Propose(role).OrderByDescending(t=>t.Score)){
            if(ranked.Any(k=>{
                var overlap=Rectangle.Intersect(c.Box,k.Box);
                return overlap.Width*overlap.Height>.72*Math.Min(c.Box.Width*c.Box.Height,k.Box.Width*k.Box.Height);
            }))continue;
            ranked.Add(c);if(ranked.Count==16)break;
        }
        if(ranked.Count==0)return new Point[0];
        if(ranked.Count>1 && ranked[0].Score-ranked[1].Score<1.15)Resolve(plane,role,ranked);
        return ranked.Where(c=>c.Score>=3.05).OrderByDescending(c=>c.Score).Take(5).Select(c=>c.At).ToArray();
    }
}
}
