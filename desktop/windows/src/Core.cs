using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Wiggle {
internal sealed class Halt : Exception {
    public Halt(string message):base(message){}
    public static void Unless(bool condition,string message){ if(!condition)throw new Halt(message); }
}

internal sealed class Target {
    public readonly IntPtr Handle;
    public readonly uint PID, Thread;
    public readonly string Name;
    public Target(IntPtr handle,string name) {
        Handle=handle;Name=name;
        uint p; Thread=Win.GetWindowThreadProcessId(handle,out p); PID=p;
    }
    public override string ToString(){ return Name; }
    public void Check() {
        uint pid;
        Halt.Unless(Handle!=IntPtr.Zero && Win.IsWindowVisible(Handle) && Win.IsWindowEnabled(Handle) &&
            Win.GetWindowThreadProcessId(Handle,out pid)==Thread && pid==PID && pid!=0 &&
            PID!=(uint)Process.GetCurrentProcess().Id && !Win.IsIconic(Handle),
            "目标已关闭、最小化或不可操作。请重新选择。");
    }
    public Rectangle Bounds() {
        Check();
        Win.RECT r; Point pt=new Point();
        Halt.Unless(Win.GetClientRect(Handle,out r) && Win.ClientToScreen(Handle,ref pt),"无法读取窗口位置。");
        var rect=new Rectangle(pt.X,pt.Y,r.right,r.bottom);
        Halt.Unless(rect.Width>=110 && rect.Height>=65 && (long)rect.Width*rect.Height<=20000000 &&
            Win.ScreenBounds().Contains(rect),"请把窗口完整移入屏幕，并适当调整大小。");
        return rect;
    }
    public bool Owns(IntPtr child){
        uint pid; Win.GetWindowThreadProcessId(child,out pid);
        return child!=IntPtr.Zero && Win.GetAncestor(child,2)==Handle && pid==PID;
    }
}

internal static class Win {
    [StructLayout(LayoutKind.Sequential)] public struct RECT {public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)] struct LAST {public uint size,time;}
    [StructLayout(LayoutKind.Explicit,Size=40)] struct INPUT {
        [FieldOffset(0)]public uint kind;
        [FieldOffset(8)]public int x;
        [FieldOffset(12)]public int y;
        [FieldOffset(16)]public int data;
        [FieldOffset(20)]public uint flags;
        [FieldOffset(10)]public ushort scan;
        [FieldOffset(12)]public uint keyFlags;
    }
    delegate bool Callback(IntPtr hwnd,IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback cb,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder b,int n);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder b,int n);
    [DllImport("user32.dll")]public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]public static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]public static extern IntPtr GetAncestor(IntPtr h,int flags);
    [DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]public static extern bool GetClientRect(IntPtr hwnd,out RECT r);
    [DllImport("user32.dll")]public static extern bool ClientToScreen(IntPtr hwnd,ref Point p);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr hwnd,ref Point p);
    [DllImport("user32.dll")]public static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")]static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LAST info);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern uint SendInput(uint count,INPUT[] input,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")]public static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]public static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,int attr,out int value,int length);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr w,uint flag);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr w,out RECT bounds);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int DwmBounds(IntPtr window,int attr,out RECT value,int length);
    public static void CheckClear(Target t, Rectangle region){
        int cap=512;
        for(IntPtr w=GetWindow(t.Handle,3);w!=IntPtr.Zero;w=GetWindow(w,3)){
            Halt.Unless(--cap>0,"窗口层次变化，请重试。");
            if(!IsWindowVisible(w)||IsIconic(w))continue;
            int cloaked;
            if(DwmGetWindowAttribute(w,14,out cloaked,4)==0 && cloaked!=0)continue;
            RECT r;
            Halt.Unless(DwmBounds(w,9,out r,16)==0 || GetWindowRect(w,out r),"无法验证窗口遮挡。");
            if(r.right<=r.left||r.bottom<=r.top)continue;
            Halt.Unless(!region.IntersectsWith(Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom)),"窗口被遮挡。请先移开悬浮窗或通知。");
        }
    }
    public static List<Target> ListTargets(){
        var result=new List<Target>();int own=Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr h,IntPtr unused){
            uint p;GetWindowThreadProcessId(h,out p);
            if(p==own || p==0 || !IsWindowVisible(h) || !IsWindowEnabled(h) || IsIconic(h))return true;
            int cloaked; if(DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0)return true;
            var b=new StringBuilder(256);GetClassName(h,b,256);
            if(new[]{"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd"}.Contains(b.ToString()))return true;
            if(GetWindowText(h,b,256)>0) result.Add(new Target(h,b.ToString()));
            return true;
        },IntPtr.Zero);
        return result;
    }
    public static Rectangle ScreenBounds(){return new Rectangle(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79));}
    public static uint InputTime(){
        var info=new LAST{size=8};
        Halt.Unless(GetLastInputInfo(ref info),"无法检测接管。");
        return info.time;
    }
    public static bool Held(){return new[]{1,2,4,5,6,16,17,18,27,32,91,92}.Any(k=>GetAsyncKeyState(k)<0);}
    public static void CheckPoint(Target t,Point p) {
        Halt.Unless(t.Owns(WindowFromPoint(p)),"落点被遮挡或已超出目标窗口。");
    }
    static IntPtr XY(Point p){return new IntPtr((p.X&65535)|((p.Y&65535)<<16));}
    static void Message(IntPtr h,uint msg,IntPtr w,Point pt){
        IntPtr res;
        Halt.Unless(SendMessageTimeout(h,msg,w,XY(pt),0x23,200,out res)!=IntPtr.Zero,"应用没有响应或权限不同，已停止。");
    }
    public static void WindowMessage(Target target,IntPtr child,Point p,int direction,Action check,bool lineScroll=false){
        var client=p;
        Halt.Unless(target.Owns(child) && ScreenToClient(child,ref client),"控件已经变化。");
        check();
        if(direction!=0 && lineScroll) Message(child,0x115,new IntPtr(direction>0?1:0),Point.Empty);
        else if(direction!=0) Message(child,0x020A,new IntPtr(-120*direction*65536),p);
        else {
            Message(child,0x0201,new IntPtr(1),client);
            // Release only the button that received this press.
            Halt.Unless(target.Owns(child),"按下后控件已关闭，结果未知。");
            Message(child,0x0202,IntPtr.Zero,client);
        }
    }
    public static void Dispatch(Target target,Point p,int direction,bool physical,Action check,int route=0) {
        IntPtr child=WindowFromPoint(p);
        Halt.Unless(target.Owns(child),"落点不在选定窗口。");
        if(!physical){
            WindowMessage(target,route==2 && direction!=0?target.Handle:child,p,direction,check,route!=0);
            return;
        }
        var bounds=ScreenBounds();
        var move=new INPUT{flags=0xC001,x=(int)((p.X-bounds.X+0.5)*65536/bounds.Width),y=(int)((p.Y-bounds.Y+0.5)*65536/bounds.Height)};
        var events=direction==0 ? new[]{move,new INPUT{flags=2},new INPUT{flags=4}} :
            new[]{move,new INPUT{flags=0x0800,data=-120*direction}};
        check();
        uint n=SendInput((uint)events.Length,events,40);
        if(n==2 && events.Length==3)SendInput(1,new[]{new INPUT{flags=4}},40);
        Halt.Unless(n==events.Length,"系统未接收完整的鼠标输入，请检查目标窗口。");
    }
}

internal sealed class Shot {
    // A clock tick can cover two captures. A late publisher cannot turn an
    // older observation into fresh evidence by changing its arrival time.
    static long sequence;
    internal static long Watermark {get{return Interlocked.Read(ref sequence);}}
    internal readonly long Acquisition=Interlocked.Increment(ref sequence);
    internal readonly long Acquired=Stopwatch.GetTimestamp();
    public const int W=1440,H=900;
    // A published shot never exposes a writable alias to its pixels.
    readonly byte[] Data=new byte[W*H*4];
    public readonly Rectangle Source,Content;
    public readonly IntPtr Window;
    public readonly uint Owner;
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sw_resize(IntPtr src,int width,int height,int stride,[Out] byte[] output,UIntPtr size,int w,int h);
    public Shot(Bitmap source,Rectangle rect,IntPtr h,uint pid) {
        Window=h;Owner=pid;Source=rect;
        double factor=Math.Min((double)W/rect.Width,(double)H/rect.Height);
        int w=(int)Math.Round(rect.Width*factor),b=(int)Math.Round(rect.Height*factor);
        Content=new Rectangle((W-w)/2,(H-b)/2,w,b);
        var fmt=source.PixelFormat==PixelFormat.Format32bppRgb?PixelFormat.Format32bppRgb:PixelFormat.Format32bppArgb;
        var bits=source.LockBits(new Rectangle(Point.Empty,source.Size),ImageLockMode.ReadOnly,fmt);
        try {
            Halt.Unless(sw_resize(bits.Scan0,source.Width,source.Height,bits.Stride,Data,(UIntPtr)Data.Length,w,b)==0,"不支持的画面尺寸。");
        }finally{source.UnlockBits(bits);}
    }
    public System.Windows.Media.Imaging.BitmapSource Preview(){
        return System.Windows.Media.Imaging.BitmapSource.Create(W,H,96,96,
            System.Windows.Media.PixelFormats.Bgra32,null,Data,W*4);
    }
    public byte[] CopyPixels(){return (byte[])Data.Clone();}
    public int Detect(Model.Region[] found){
        return Model.sw_regions(Data,(UIntPtr)Data.Length,found,found.Length);
    }
    public int Predict(IntPtr model,uint[] codes,out Model.Answer answer){
        return Model.sw_step(model,Data,(UIntPtr)Data.Length,codes,(UIntPtr)codes.Length,out answer);
    }
    public static Shot Capture(Target t,Rectangle r) {
        using(var b=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(b))g.CopyFromScreen(r.Location,Point.Empty,r.Size);
            var shot=new Shot(b,r,t.Handle,t.PID);
            Halt.Unless(shot.HasDetail(),"画面为空白或不可读取，未发送输入。");
            return shot;
        }
    }
    public bool HasDetail(){
        var histogram=new int[256];
        int count=0;
        for(int y=Content.Top+4;y<Content.Bottom-4;y+=4)
            for(int x=Content.Left+4;x<Content.Right-4;x+=4) {
                int i=(y*W+x)*4;
                histogram[(Data[i]+2*Data[i+1]+Data[i+2])/4]++;count++;
            }
        int tail=Math.Max(20,count/2000),low=0,high=255,a=0,b=0;
        while(low<255 && (a+=histogram[low])<tail)low++;
        while(high>0 && (b+=histogram[high])<tail)high--;
        return high-low>=18;
    }
    public Point ToDesktop(Point p) {
        Halt.Unless(Content.Contains(p),"落点在补白区，已停止。");
        return new Point(Source.Left+(int)((p.X-Content.Left+0.5)*Source.Width/Content.Width),Source.Top+(int)((p.Y-Content.Top+0.5)*Source.Height/Content.Height));
    }
    [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int memcmp(byte[] a,byte[] b,UIntPtr count);
    public bool SameSource(Shot other){
        return other!=null && Window==other.Window && Owner==other.Owner &&
            Source==other.Source && Content==other.Content;
    }
    // Equality is exact for the normalized BGRA image. Never hash a subsample
    // to decide whether to reuse a confirmed action.
    public bool Identical(Shot other){
        return SameSource(other) && memcmp(Data,other.Data,(UIntPtr)Data.Length)==0;
    }
    // Ignore peripheral animations and isolated blinks during scroll bursts.
    // A change is feedback only, never evidence of scroll direction or success.
    public int ScrollDelta(Shot next,Point at) {
        Halt.Unless(SameSource(next)&&Content.Contains(at),"目标已变化，停止滚动。");
        int left=Math.Max(Content.Left,at.X-Content.Width/4);
        int right=Math.Min(Content.Right,at.X+Content.Width/4);
        int top=Math.Max(Content.Top,at.Y-Content.Height/3);
        int bottom=Math.Min(Content.Bottom,at.Y+Content.Height/3);
        int first=bottom,last=top,count=0;
        for(int y=top;y<bottom;y+=4){
            int row=0;
            for(int x=left;x<right;x+=4){
                int i=(y*W+x)*4;
                if(Math.Abs(Data[i]-next.Data[i])+Math.Abs(Data[i+1]-next.Data[i+1])+Math.Abs(Data[i+2]-next.Data[i+2])>48)row++;
            }
            if(row>=2){first=Math.Min(first,y);last=y;count+=row;}
        }
        return last-first>=Math.Min(40,Content.Height/4)?count:0;
    }
    // Sparse whole-frame change signal. It is never proof of task success.
    public int Changed(Shot next){
        if(next==null||Window!=next.Window||Owner!=next.Owner||Source!=next.Source)return int.MaxValue;
        int diff=0;
        for(int y=Content.Top;y<Content.Bottom;y+=4)
            for(int x=Content.Left;x<Content.Right;x+=4){
                int i=(y*W+x)*4;
                if(Math.Abs(Data[i]-next.Data[i])+Math.Abs(Data[i+1]-next.Data[i+1])+Math.Abs(Data[i+2]-next.Data[i+2])>48)diff++;
            }
        return diff;
    }
    public bool SameArea(Shot next,Point p) {
        if(!SameSource(next)||!Content.Contains(p)||Changed(next)>32)return false;
        for(int y=Math.Max(0,p.Y-22);y<Math.Min(H,p.Y+23);y++)
            for(int x=Math.Max(0,p.X-35);x<Math.Min(W,p.X+36);x++){
                int i=(y*W+x)*4;
                if(Data[i]!=next.Data[i] || Data[i+1]!=next.Data[i+1] || Data[i+2]!=next.Data[i+2])return false;
            }
        return true;
    }
}

internal sealed class Command {
    public string Text,Goal,Literal;
    public int Query=-1,Direction,Region;
    static readonly string[] names={"文件","编辑","视图","帮助"};
    public static readonly string[] Digits={"零","一","二","三","四","五","六","七","八","九"};
    public static readonly string[] Numbers=Enumerable.Range(1,49).Select(Chinese).ToArray();
    static string Chinese(int i){return i<10?Digits[i]:(i<20?"":Digits[i/10])+"十"+(i%10==0?"":Digits[i%10]);}
    public static bool Negative(string value){return Regex.IsMatch(value,"不|勿|没|别|停|取消|等等|算了|不要|等一下|稍等|放弃|先等");}
    // Only exact, successfully parsed single model commands. Never cache
    // a literal, an OCR label, a rejection, a region or an action.
    static readonly Dictionary<string,Command> recent=new Dictionary<string,Command>(StringComparer.Ordinal);
    Command Copy(){return (Command)MemberwiseClone();}
    public static Command[] Read(string input) {
        // Cache keys are ordinal and unmodified, including prefixes and suffixes.
        // Only entries that already passed every parse and veto can be present.
        Command known;
        if(input!=null && input.Length<=32)
            lock(recent)if(recent.TryGetValue(input,out known))return new[]{known.Copy()};
        Halt.Unless(input!=null && input.Length<=140 && !Negative(input),"识别到否定或停止，未执行。");
        var parts=Regex.Split(input.Trim(),@"(?:[，,；;]\s*)?(?:然后|接着)|[，,；;]");
        Halt.Unless(parts.Length>=1 && parts.Length<=4,"每次最多 4 步。");
        var list=parts.Select(Parse).ToArray();
        Halt.Unless(list.Length==1||list.All(x=>x.Direction!=0),"多步只支持滚动。点击需单独预览确认。");
        if(list.Length==1 && list[0].Goal!=null && list[0].Literal==null && input.Length<=32){
            lock(recent){
                if(recent.Count>=32)recent.Clear();
                recent[input]=list[0].Copy();
            }
        }
        return list;
    }
    public static Command Parse(string t){
        var s=Regex.Replace(t.Trim(),@"\s+","").TrimEnd('。','！','!','.');
        s=Regex.Replace(s,@"^(?:请帮我|请|帮我|麻烦)?","");
        var c=new Command{Text=s};
        var page=Regex.Match(s,@"^(?:回到|返回|退回|翻到|跳到|转到|进入|打开|显示|切到|切换到|前往|去)?([上下])一?页$");
        if(page.Success)s=page.Groups[1].Value+"一页";
        if(new[]{"上一页","下一页","回到上面","继续往下"}.Contains(s) || Regex.IsMatch(s,@"^(?:向|往)?[上下](?:翻|滚|滚动|翻页)(?:一下|一页|页面)?$")){
            c.Direction=Regex.Match(s,"[上下]").Value=="下"?1:-1;c.Goal=c.Direction==1?"向下滚动":"向上滚动";return c;
        }
        var match=Regex.Match(s,@"^(?:点击|点一下|按下|按|点|选择)?(?:数字)?([0-9零一二三四五六七八九])(?:键|按钮)?$");
        if(match.Success){
            string n=match.Groups[1].Value;
            int num=Array.IndexOf(Digits,n);c.Query=num>=0?num:int.Parse(n);
            c.Goal="点击"+c.Query+"键";return c;
        }
        match=Regex.Match(s,@"^(?:点|点击|选择|点一下)?(?:编号|第)([0-9]{1,2}|[零一二三四五六七八九十]{1,3})(?:号|个)?$");
        if(match.Success){
            string key=match.Groups[1].Value;int id;
            c.Region=int.TryParse(key,out id)?id:Array.IndexOf(Numbers,key)+1;
            Halt.Unless(c.Region>=1 && c.Region<=49,"编号应在 1 至 49 之间。");return c;
        }
        for(int i=0;i<names.Length;i++) if(Regex.IsMatch(s,"^(?:展开|打开|点击|点开)"+names[i]+"菜单$")){
            c.Query=10+i;c.Goal="展开"+names[i]+"菜单";return c;
        }
        if(s.StartsWith("点击文字") && s.Length>4 && s.Length<=24){
            c.Literal=s.Substring(4);return c;
        }
        throw new Halt("没有匹配指令。试试「向下滚动」「点击6键」「点击文字设置」或「点击编号3」。");
    }
}

internal sealed class ActionPoint {
    public Point At;
    public int Direction;
    public string Method;
    public double Milliseconds;
}

internal sealed class Model : IDisposable {
    [StructLayout(LayoutKind.Sequential)] public struct Region{public int x,y,w,h,color;}
    [StructLayout(LayoutKind.Sequential)] internal struct Answer {
        public int intent,number,query,x,y,direction,tiles,delta;
        public float probability,score;
    }
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sw_create();
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]static extern void sw_destroy(IntPtr model);
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]internal static extern int sw_step(IntPtr m,byte[] p,UIntPtr n,uint[] goal,UIntPtr count,out Answer answer);
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]internal static extern int sw_regions(byte[] p,UIntPtr size,[Out] Region[] result,int cap);
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern ulong sw_snapshot(IntPtr engine);
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sw_retarget(IntPtr engine,ulong ticket,uint[] codes,UIntPtr length,out Answer result);
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sw_prepare_recent(IntPtr engine,ulong ticket);
    IntPtr ptr=sw_create();
    Shot published;
    ulong ticket;
    // Called only by the serial prediction worker, between commands.
    internal bool HasSnapshot(Shot image){
        lock(this)return ptr!=IntPtr.Zero && ticket!=0 && ReferenceEquals(published,image);
    }
    public bool PrepareOne(Shot image){
        lock(this){
            return ptr!=IntPtr.Zero && ticket!=0 && ReferenceEquals(published,image)
                && sw_prepare_recent(ptr,ticket)==1;
        }
    }
    int Predict(Shot image,uint[] codes,out Answer a){
        if(published!=null&&!published.SameSource(image)){
            sw_destroy(ptr);
            ptr=IntPtr.Zero;published=null;ticket=0;
            ptr=sw_create();
            Halt.Unless(ptr!=IntPtr.Zero,"视觉模型不可用。");
        }
        if(ticket!=0 && ReferenceEquals(image,published)){
            int rc=sw_retarget(ptr,ticket,codes,(UIntPtr)codes.Length,out a);
            if(rc==0)return rc;
            published=null;ticket=0;
            return rc;
        }
        published=null;ticket=0;
        int status=image.Predict(ptr,codes,out a);
        if(status==0){
            ticket=sw_snapshot(ptr);
            published=image;
        }
        return status;
    }
    public Model(){ Halt.Unless(ptr!=IntPtr.Zero,"视觉模型不可用。"); }
    public void Dispose(){
        // Finish an in-flight prediction before joining its native workers.
        lock(this){if(ptr!=IntPtr.Zero){sw_destroy(ptr);ptr=IntPtr.Zero;ticket=0;published=null;}}
    }
    [DllImport("SkyVision.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sw_digit_supported(IntPtr model,int query);
    public static Region[] Regions(Shot image){
        Region[] found=new Region[128];
        int n=image.Detect(found);
        Halt.Unless(n>=0,"无法定位区域。");return found.Take(Math.Min(n,49)).Where(r=>r.w>0 && r.h>0 && image.Content.Contains(Center(r))).ToArray();
    }
    public static Point Center(Region r){return new Point(r.x+r.w/2,r.y+r.h/2);}
    // A single Chinese character may be segmented into radicals. Only consider
    // one such split, require the rest of the line to match and verify its pixels.
    static bool SplitMatches(string text,string observed){
        if(text.Length<2||text.Length>8||observed.Length!=text.Length+1||!Regex.IsMatch(text,@"^[\u4e00-\u9fff]+$"))return false;
        for(int i=0;i<text.Length;i++)
            if(text.Remove(i,1)==observed.Remove(i,2))return true;
        return false;
    }
    static double[] Ink(byte[] data,int stride,int left,int top,int w,int h,int cells){
        if(w<8||h<8||w>900||h>140)return null;
        var levels=new int[w*h];
        int lo=255,hi=0,edges=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int p=(y+top)*stride+(x+left)*4;
            int b=(data[p]+data[p+1]*2+data[p+2])/4;
            levels[y*w+x]=b;lo=Math.Min(lo,b);hi=Math.Max(hi,b);
            if(y==0||x==0||x==w-1||y==h-1)edges+=b;
        }
        if(hi-lo<56)return null;
        bool dark=edges>(w+h-2)*(hi+lo);
        int l=w,t=h,r=-1,d=-1;
        for(int i=0;i<levels.Length;i++){
            if((levels[i]*2<hi+lo)!=dark)continue;
            l=Math.Min(l,i%w);r=Math.Max(r,i%w);t=Math.Min(t,i/w);d=Math.Max(d,i/w);
        }
        if(r-l<6||d-t<6)return null;
        var result=new double[16*16*cells];
        for(int y=t;y<=d;y++)for(int x=l;x<=r;x++){
            double ink=(double)(dark?hi-levels[y*w+x]:levels[y*w+x]-lo)/(hi-lo);
            int a=(x-l)*16*cells/(r-l+1),b=(y-t)*16/(d-t+1);
            result[b*16*cells+a]+=ink;
        }
        double mean=result.Average(),len=Math.Sqrt(result.Sum(v=>(v-mean)*(v-mean)));
        if(len<.01)return null;
        for(int k=0;k<result.Length;k++)result[k]=(result[k]-mean)/len;
        return result;
    }
    static bool ConfirmGlyph(byte[] px,int width,int height,string text,int x,int y,int right,int bottom) {
        int left=Math.Max(0,x-4),top=Math.Max(0,y-4),w=Math.Min(width,right+4)-left,h=Math.Min(height,bottom+4)-top;
        if(h<16 || Math.Abs((double)w/h/text.Length-1)>.4)return false;
        var refInk=Ink(px,4*width,left,top,w,h,text.Length);
        if(refInk==null)return false;
        using(var template=new Bitmap(74*text.Length+32,96,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(template))using(var font=new Font("Microsoft YaHei",Math.Min(68,Math.Max(18,bottom-y+2)),GraphicsUnit.Pixel)){
                g.Clear(Color.White);g.DrawString(text,font,Brushes.Black,1,1);
            }
            var bytes=new byte[template.Width*template.Height*4];
            var bits=template.LockBits(new Rectangle(0,0,template.Width,template.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{Marshal.Copy(bits.Scan0,bytes,0,bytes.Length);}finally{template.UnlockBits(bits);}
            var test=Ink(bytes,template.Width*4,0,0,template.Width,template.Height,text.Length);
            if(test==null)return false;
            double score=refInk.Zip(test,(a,b)=>a*b).Sum();
            return score>.76;
        }
    }
    static async Task<Point> Text(Shot image,string text) {
        var engine=OcrEngine.TryCreateFromUserProfileLanguages();
        Halt.Unless(engine!=null,"系统未提供离线文字识别。");
        Point? candidate=null;bool fragment=false;
        byte[] original=image.CopyPixels();
        foreach(int width in new[]{1440,960,2160}){
        int height=width*Shot.H/Shot.W;
        double factor=(double)Shot.W/width;
        if(width>OcrEngine.MaxImageDimension)continue;
        byte[] pixels=original;
        if(width!=Shot.W){
            pixels=new byte[width*height*4];
            var pin=GCHandle.Alloc(original,GCHandleType.Pinned);
            try {
                using(var full=new Bitmap(Shot.W,Shot.H,Shot.W*4,PixelFormat.Format32bppArgb,pin.AddrOfPinnedObject()))
                using(var resampled=new Bitmap(width,height,PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(resampled)){
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(full,new Rectangle(0,0,width,height),0,0,Shot.W,Shot.H,GraphicsUnit.Pixel);
                    }
                    var locked=resampled.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try{Marshal.Copy(locked.Scan0,pixels,0,pixels.Length);}finally{resampled.UnlockBits(locked);}
                }
            } finally{pin.Free();}
        }
        var candidates=new List<Point>();
        using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(),BitmapPixelFormat.Bgra8,width,height,BitmapAlphaMode.Ignore)){
            var page=await engine.RecognizeAsync(bitmap);
            foreach(var line in page.Lines){
                var words=line.Words;
                string observed=Regex.Replace(line.Text,@"\s+","");
                if(words.Count>0 && SplitMatches(text,observed)){
                    int left=(int)words.Min(k=>k.BoundingRect.X),top=(int)words.Min(k=>k.BoundingRect.Y);
                    int right=(int)words.Max(k=>k.BoundingRect.X+k.BoundingRect.Width),bottom=(int)words.Max(k=>k.BoundingRect.Y+k.BoundingRect.Height);
                    if(ConfirmGlyph(pixels,width,height,text,left,top,right,bottom)){
                        candidates.Add(new Point((int)((left+right)*factor/2),(int)((top+bottom)*factor/2)));
                        continue;
                    }
                }
                for(int i=0;i<words.Count;i++){
                    string label="";
                    for(int j=i;j<words.Count;j++){
                        label+=Regex.Replace(words[j].Text,@"\s+","");
                        if(label.Length>text.Length)break;
                        if(string.Equals(label,text,StringComparison.OrdinalIgnoreCase)) {
                            var a=words[i].BoundingRect;var b=words[j].BoundingRect;
                            // Reject fragments of a longer label, including adjacent CJK words.
                            if(i>0 && !Regex.IsMatch(words[i-1].Text,"^[·．•]$") && a.X-words[i-1].BoundingRect.X-words[i-1].BoundingRect.Width<a.Height*.75){fragment=true;break;}
                            if(j+1<words.Count && words[j+1].BoundingRect.X-b.X-b.Width<b.Height*.75){fragment=true;break;}
                            candidates.Add(new Point((int)((a.X+b.X+b.Width)*factor/2),(int)((a.Y+b.Y+b.Height)*factor/2)));break;
                        }
                    }
                }
            }
        }
        Halt.Unless(candidates.Count<2,"画面上有多个同名目标，请改用编号。");
        if(candidates.Count==1){
            if(candidate.HasValue){
                var other=candidate.Value;
                Halt.Unless(Math.Abs(other.X-candidates[0].X)<=12 && Math.Abs(other.Y-candidates[0].Y)<=10,"不同尺度找到多个落点，改用编号。");
            }else candidate=candidates[0];
        }
        }
        Halt.Unless(!fragment,"可能为较长文字的一部分或有多个候选，改用编号。");
        if(candidate.HasValue)return candidate.Value;
        throw new Halt("找不到唯一的文字目标。可改用「读取编号」。");
    }
    public static Point ScrollPoint(Rectangle bounds){return new Point(bounds.Left+bounds.Width*3/4,bounds.Top+bounds.Height/2);}
    public async Task<ActionPoint> Infer(Shot image,Command c,Shot prior,Region[] boxes,bool visualScroll=false) {
        var time=Stopwatch.StartNew();
        var result=new ActionPoint{Direction=c.Direction};
        if(c.Region>0) {
            Halt.Unless(prior!=null && boxes!=null && c.Region<=boxes.Length,"请先读取目标窗口的编号。");
            result.At=Center(boxes[c.Region-1]);result.Method="视觉编号";
            Halt.Unless(prior.SameArea(image,result.At),"编号位置已经变化，请重新读取。");
        } else if(c.Direction!=0 && !visualScroll) {
            result.At=ScrollPoint(image.Content);
            result.Method="滚动直达";
        } else if (c.Literal!=null) {
            result.At=await Text(image,c.Literal);result.Method="系统离线文字定位";
        } else {
            Answer a=new Answer();uint[] codes=new uint[c.Goal.Length];
            for(int i=0;i<codes.Length;i++)codes[i]=c.Goal[i];
            lock(this) {
                Halt.Unless(ptr!=IntPtr.Zero && Predict(image,codes,out a)==0,"模型运行失败。");
                // Check the same cached frame under the engine lock.
                if(c.Query>=0 && c.Query<10)
                    Halt.Unless(a.intent==c.Query && a.query==c.Query && sw_digit_supported(ptr,c.Query)==1,
                        "无法确认数字按键，请手动选点。");
            }
            Halt.Unless(a.probability>=0.50 && a.query==c.Query && a.direction==c.Direction,"模型没有确认目标或方向，已停止。");
            result.At=c.Direction==0?new Point(a.x,a.y):
                new Point(image.Content.Left+a.x*image.Content.Width/Shot.W,image.Content.Top+a.y*image.Content.Height/Shot.H);
            result.Method="SkyWiggle";

        }
        result.Milliseconds=time.Elapsed.TotalMilliseconds;
        return result;
    }
}
}
