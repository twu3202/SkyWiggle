using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Wiggle {
// One authorized sequence. A failed check permanently ends this instance.
// Only Switch requests the foreground, once, for an explicitly listed HWND.
internal sealed class DesktopActions {
    [StructLayout(LayoutKind.Sequential)]
    struct Gui {
        public int cbSize;
        public uint flags;
        public IntPtr active,focus,capture,menu,move,caret;
        public Win.RECT caretRect;
    }
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui state);
    [DllImport("user32.dll")]static extern bool IsWindowUnicode(IntPtr h);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetStyle(IntPtr h,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder b,int size);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref Point p);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr Send(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp,uint flags,uint ms,out IntPtr result);
    [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int memcmp(IntPtr a,IntPtr b,UIntPtr length);

    readonly object gate=new object();
    readonly Target[] windows;
    readonly long[] born;
    readonly bool[] modified;
    readonly Rectangle[] bounds;
    readonly IntPtr panel;
    readonly uint input;
    readonly CancellationToken token;
    IntPtr expectedFocus;
    Bitmap last;
    bool stopped,allowText;
    int active=-1,sent,characters;
    volatile bool pending;
    public int Active {get{return Volatile.Read(ref active);}}
    public int Sent {get{return Volatile.Read(ref sent);}}
    public bool InFlight {get{return pending;}}
    public string Receipt(){
        return "已派发 "+Sent+" 步，含 "+Volatile.Read(ref characters)+" 个字符。"+
            (pending?"末步可能部分完成，请先核对。":"请以目标应用显示为准。");
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd,StringBuilder title,int size);
    public static void VerifyTitle(Target t,bool edited=false){
        t.Check();
        var b=new StringBuilder(514);
        int count=GetWindowText(t.Handle,b,b.Capacity);
        var actual=b.ToString();
        Halt.Unless(count>0 && count<b.Capacity-1 && (actual==t.Name ||
            (edited && (actual=="*"+t.Name || actual==t.Name+"*"))),
            "窗口标题已改变或无法核实，请刷新后重新授权。");
    }
    static long Born(Target t){
        t.Check();
        Halt.Unless(Win.GetAncestor(t.Handle,2)==t.Handle,"只支持已选的顶层窗口。");
        using(var p=Process.GetProcessById((int)t.PID))return p.StartTime.ToFileTimeUtc();
    }
    public DesktopActions(Target[] permitted,IntPtr panel,CancellationToken token){
        this.panel=panel;this.token=token;
        token.ThrowIfCancellationRequested();
        input=Win.InputTime();
        uint owner;
        using(var self=Process.GetCurrentProcess())
            Halt.Unless(panel!=IntPtr.Zero && Win.GetWindowThreadProcessId(panel,out owner)!=0 &&
                owner==(uint)self.Id,"控制面板身份不符。");
        Halt.Unless(permitted!=null && permitted.Length!=0,"请先选择允许的窗口。");
        windows=(Target[])permitted.Clone();
        modified=new bool[windows.Length];born=new long[windows.Length];bounds=new Rectangle[windows.Length];
        var fg=Win.GetForegroundWindow();
        for(int i=0;i<windows.Length;i++){
            var t=windows[i];
            Halt.Unless(t!=null && t.Handle!=panel,"窗口授权无效。");
            for(int j=0;j<i;j++)Halt.Unless(windows[j].Handle!=t.Handle,"不能重复授权同一窗口。");
            born[i]=Born(t);bounds[i]=t.Bounds();
            if(fg==t.Handle)active=i;
        }
        Halt.Unless(fg==panel || active>=0,"请保持控制面板或已选窗口在前台。");
        if(active>=0)expectedFocus=State(IntPtr.Zero).focus;
        Check();
    }
    Target Current {
        get{Halt.Unless(active>=0,"请先切换到已授权窗口。");return windows[active];}
    }
    void Human(){
        token.ThrowIfCancellationRequested();
        Halt.Unless(!Win.Held() && Win.InputTime()==input,"检测到手动输入，已停止。");
    }
    void Identity(int i){
        VerifyTitle(windows[i],modified[i]);
        Halt.Unless(Born(windows[i])==born[i] && windows[i].Bounds()==bounds[i],
            "已选窗口身份、位置或大小改变。");
    }
    void Front(){
        Human();
        Halt.Unless(Win.GetForegroundWindow()==(active<0?panel:Current.Handle),"前台窗口已改变。");
    }
    Gui State(IntPtr allowedCapture){
        var t=Current;
        var g=new Gui{cbSize=Marshal.SizeOf(typeof(Gui))};
        Halt.Unless(GetGUIThreadInfo(t.Thread,ref g) && g.active==t.Handle &&
            (g.flags&0x1e)==0 && g.menu==IntPtr.Zero && g.move==IntPtr.Zero &&
            (g.capture==IntPtr.Zero || g.capture==allowedCapture) &&
            (g.focus==IntPtr.Zero || t.Owns(g.focus)),"窗口正在操作菜单、捕获鼠标或切换焦点。");
        return g;
    }
    void Guard(){
        Halt.Unless(!stopped,"本轮已停止。");
        Front();
        for(int i=0;i<windows.Length;i++)Identity(i);
        if(active>=0)Halt.Unless(State(IntPtr.Zero).focus==expectedFocus,"输入焦点已改变。");
        Front();
    }
    void Visible(Rectangle area){
        Guard();
        Win.CheckClear(Current,area);
        foreach(int x in new[]{1,2,3})foreach(int y in new[]{1,2,3})
            Win.CheckPoint(Current,new Point(area.Left+area.Width*x/4,area.Top+area.Height*y/4));
        Front();
    }
    void Run(Action operation){
        lock(gate){
            try{Guard();operation();}
            catch{stopped=true;last=null;throw;}
        }
    }
    public void Check(){Run(delegate{});}
    void Budget(){
        Halt.Unless(sent<12,"每轮最多 12 步。");
        last=null;
    }
    void Complete(){Interlocked.Increment(ref sent);pending=false;}
    public void Switch(int i){
        Run(delegate{
            Halt.Unless(i>=0 && i<windows.Length,"窗口未获授权。");
            Budget();
            if(active!=i){
                IntPtr source=active<0?panel:Current.Handle,destination=windows[i].Handle;
                Guard();
                pending=true;
                Halt.Unless(Win.SetForegroundWindow(destination),"系统拒绝切换前台，请手动选择窗口后重试。");
                var wait=Stopwatch.StartNew();
                for(;;){
                    Human();
                    IntPtr now=Win.GetForegroundWindow();
                    if(now==destination)break;
                    Halt.Unless(now==source && wait.ElapsedMilliseconds<200,"切换期间焦点改变或超时。");
                    token.WaitHandle.WaitOne(5);
                }
                active=i;
                allowText=false;
                expectedFocus=State(IntPtr.Zero).focus;
                Guard();
            }
            Complete();
        });
    }

    Bitmap Read(Rectangle area){
        Visible(area);
        var result=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
        try{
            using(var g=Graphics.FromImage(result))
                g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
            Visible(area);
            return result;
        }catch{result.Dispose();throw;}
    }
    public Bitmap Capture(){
        Bitmap result=null;
        Run(delegate{
            Halt.Unless(active>=0,"请先切换到已授权窗口。");
            last=result=Read(bounds[active]);
        });
        return result;
    }
    static void Compare(Bitmap a,Bitmap b){
        Halt.Unless(a.Size==b.Size && a.PixelFormat==PixelFormat.Format32bppRgb,"画面尺寸或格式已改变。");
        var rect=new Rectangle(Point.Empty,b.Size);
        var aa=a.LockBits(rect,ImageLockMode.ReadOnly,a.PixelFormat);
        try{
            var bb=b.LockBits(rect,ImageLockMode.ReadOnly,b.PixelFormat);
            try{
                int row=checked(aa.Width*4);
                Halt.Unless(aa.Stride==row && bb.Stride==row &&
                    memcmp(aa.Scan0,bb.Scan0,(UIntPtr)checked(row*aa.Height))==0,
                    "操作前画面已变化，请重新预览。");
                int low=255,high=0;
                for(int y=0;y<aa.Height;y+=4)for(int x=0;x<aa.Width;x+=4){
                    int p=Marshal.ReadInt32(bb.Scan0,y*row+x*4);
                    int value=((p&255)+2*((p>>8)&255)+((p>>16)&255))/4;
                    low=Math.Min(low,value);high=Math.Max(high,value);
                    if(high-low>=18)return;
                }
                throw new Halt("窗口内容空白或无法读取。");
            }finally{b.UnlockBits(bb);}
        }finally{a.UnlockBits(aa);}
    }
    static IntPtr Message(IntPtr h,uint msg,int w=0,int l=0){
        IntPtr result;
        Halt.Unless(Send(h,msg,new IntPtr(w),new IntPtr(l),0x23,120,out result)!=IntPtr.Zero,
            "应用拒绝消息、没有响应或权限不同，已停止。");
        return result;
    }
    static string RawClass(IntPtr h){
        var name=new StringBuilder(256);
        Halt.Unless(GetClassName(h,name,name.Capacity)>0,"无法确认控件类型。");
        return name.ToString().ToUpperInvariant();
    }
    static string ClassName(IntPtr h){
        var value=RawClass(h);
        if(value.StartsWith("WINDOWSFORMS10.") && value.Contains(".APP."))
            return value.Split('.')[1];
        return value;
    }
    static bool Edit(string kind){
        return kind=="EDIT" || kind=="RICHEDIT20W" || kind=="RICHEDIT50W" || kind=="RICHEDITD2DPT";
    }
    int Child(IntPtr h,string kind,bool menu=false){
        uint pid;
        var t=Current;
        Halt.Unless(h!=IntPtr.Zero && h!=t.Handle && t.Owns(h) &&
            Win.GetWindowThreadProcessId(h,out pid)==t.Thread && pid==t.PID &&
            Win.IsWindowVisible(h) && Win.IsWindowEnabled(h) && ClassName(h)==kind,
            "目标控件已改变或不属于活动窗口。");
        int style=GetStyle(h,-16);
        Halt.Unless((style&0x40000000)!=0,"只支持可见的子控件。");
        if(menu){
            Halt.Unless(MenuStrip(h),"仅支持客户区顶部的 WinForms 菜单条，不会用普通按钮代替。");
        }else if(Edit(kind)){
            Halt.Unless(IsWindowUnicode(h) && (style&(0x20|0x800|0x2000))==0 &&
                Message(h,0xd2)==IntPtr.Zero,"密码框、只读或受限文本框不支持输入。");
        }else Halt.Unless(kind=="BUTTON","仅支持原生按钮或文本框。");
        return style;
    }
    int Hit(IntPtr child,Point screen){
        Win.RECT r;
        var p=screen;
        Halt.Unless(Win.WindowFromPoint(screen)==child && ScreenToClient(child,ref p) &&
            Win.GetClientRect(child,out r) && p.X>=0 && p.Y>=0 && p.X<r.right && p.Y<r.bottom &&
            p.X<=32767 && p.Y<=32767,"落点已变化或不在子控件客户区。");
        return p.X|(p.Y<<16);
    }
    void CancelCapture(IntPtr child){
        // Never complete a click after cancellation. Clear only the original
        // control's own captured press, never a new foreground application's.
        var t=windows[active];
        var g=new Gui{cbSize=Marshal.SizeOf(typeof(Gui))};
        uint pid;IntPtr result;
        if(t.Owns(child) && Win.GetWindowThreadProcessId(child,out pid)==t.Thread && pid==t.PID &&
           GetGUIThreadInfo(t.Thread,ref g) && g.capture==child)
            Send(child,0x001f,IntPtr.Zero,IntPtr.Zero,0x23,60,out result); // WM_CANCELMODE
    }
    void Press(IntPtr h,string kind,int style,Point p,int packed,bool menu){
        var t=Current;
        VerifyTitle(t,modified[active]);
        Front();
        pending=true;
        try{
            Message(h,0x201,1,packed);
            Front();Identity(active);
            var focus=State(h).focus;
            Halt.Unless(focus==expectedFocus || focus==h,"按下后输入焦点意外改变。");
            int after=Child(h,kind,menu);
            // A focused push button can become its dialog's default button.
            Halt.Unless((after==style || (kind=="BUTTON" && (style&15)<=1 && (after^style)==1))
                && Hit(h,p)==packed,"按下后控件改变。");
            if(!menu)Win.CheckClear(t,bounds[active]);
            Halt.Unless(State(h).focus==focus && Hit(h,p)==packed,"松开前控件改变。");
            Front();
            Message(h,0x202,0,packed);
            Complete();
        }finally{if(pending)CancelCapture(h);}
    }
    public void Click(Bitmap snapshot,int x,int y,bool fieldOnly=false,bool checkbox=false){
        Run(delegate{
            Halt.Unless(snapshot!=null && ReferenceEquals(snapshot,last),"请使用当前窗口最新采集的图片。");
            Budget();
            var t=Current;var area=bounds[active];
            Halt.Unless(x>=4 && y>=4 && x<area.Width-4 && y<area.Height-4,"落点越界或靠近窗口边缘。");
            var p=new Point(area.X+x,area.Y+y);
            var h=Win.WindowFromPoint(p);
            Win.CheckPoint(t,p);
            string kind=ClassName(h);
            Halt.Unless(fieldOnly?Edit(kind):kind=="BUTTON","落点与已授权的控件类型不符。");
            int style=Child(h,kind),packed=Hit(h,p);
            int subtype=style&15;
            Halt.Unless(fieldOnly || (checkbox?(subtype==2 || subtype==3):subtype<=1),
                "不支持该按钮类型或选项状态。");
            using(var current=Read(area))Compare(snapshot,current);
            Visible(area);
            Halt.Unless(Child(h,kind)==style && Hit(h,p)==packed,"按钮状态或位置已改变。");
            Press(h,kind,style,p,packed,false);
            Front();
            var next=State(IntPtr.Zero).focus;
            Halt.Unless(next==expectedFocus || next==h,"点击后焦点意外改变。");
            allowText=Edit(kind) && next==h;
            Halt.Unless(!Edit(kind) || allowText,"点击未使目标文本框获得焦点。");
            expectedFocus=next;
            Guard();
        });
    }

    static int Caret(IntPtr h){
        long pos=Message(h,0xb0).ToInt64(); // EM_GETSEL without any cross-process pointers
        Halt.Unless((pos&0xffffffffL)!=0xffffffffL && (pos&65535)==((pos>>16)&65535),"检测到选区或无法验证插入点。");
        return (int)(pos&65535);
    }
    delegate bool VisitChild(IntPtr child,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,VisitChild callback,IntPtr data);
    IntPtr spokenEdit;
    int spokenStyle;
    Rectangle spokenBounds;
    void VerifySpokenEdit(bool initial){
        Halt.Unless(windows.Length==1&&active==0&&sent==1&&characters==0&&!pending&&!allowText,
            "语音输入仅允许一次授权和一个窗口。");
        var h=expectedFocus;
        Halt.Unless(h!=IntPtr.Zero&&State(IntPtr.Zero).focus==h&&Win.GetAncestor(h,1)==Current.Handle,
            "请先让测试窗口的原生输入框获得焦点。");
        var children=new System.Collections.Generic.List<IntPtr>();
        EnumChildWindows(Current.Handle,delegate(IntPtr child,IntPtr unused){
            children.Add(child);return children.Count<=128;
        },IntPtr.Zero);
        Halt.Unless(children.Count<=128&&children.Contains(h),"无法核实目标控件。");
        foreach(var child in children)
            Halt.Unless(child==h||!Edit(ClassName(child)),"测试窗口只能有一个输入框。");
        int style=Child(h,"EDIT");
        Win.RECT r;
        Halt.Unless((style&0x18)==0&&Caret(h)==0&&Message(h,0x0e)==IntPtr.Zero,
            "只允许空白且不自动转换大小写的原生 EDIT。");
        Halt.Unless(GetWindowRect(h,out r),"无法核实输入框边界。");
        var rect=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
        Halt.Unless(bounds[0].Contains(rect)&&rect.Width>0&&rect.Height>0,"输入框未完整显示。");
        if(initial){spokenEdit=h;spokenStyle=style;spokenBounds=rect;}
        Halt.Unless(h==spokenEdit&&style==spokenStyle&&rect==spokenBounds,"输入框发生变化。");
        Guard();
    }
    internal void ArmBlankEdit(){
        Run(delegate{
            Halt.Unless(spokenEdit==IntPtr.Zero,"本轮已经授权。");
            VerifySpokenEdit(true);
            Visible(bounds[0]);
        });
    }
    internal void WriteBlankEdit(Bitmap frame,int x,int y,string text,Action recheck){
        Run(delegate{
            Halt.Unless(spokenEdit!=IntPtr.Zero&&frame!=null&&ReferenceEquals(frame,last),"需要新的单次授权和画面。");
            Halt.Unless(!String.IsNullOrWhiteSpace(text)&&text.Length<=32,"仅允许 1 至 32 字的短文本。");
            foreach(char c in text)Halt.Unless(c>='一'&&c<='鿿'||c>='a'&&c<='z'||c>='A'&&c<='Z'||
                c>='0'&&c<='9'||c==' ',"仅支持汉字、英文字母、数字和空格。");
            var area=bounds[0];
            Halt.Unless(x>=4&&x<area.Width-4&&y>=4&&y<area.Height-4,"输入位置越界。");
            var point=new Point(area.X+x,area.Y+y);
            VerifySpokenEdit(false);
            int packed=Hit(spokenEdit,point);
            using(var current=Read(area))Compare(frame,current);
            Visible(area);
            VerifySpokenEdit(false);
            Halt.Unless(Hit(spokenEdit,point)==packed,"视觉位置与当前焦点不一致。");
            // No click. The existing per-character guards and receipts still
            // apply, with an extra empty-field check at the Type boundary.
            allowText=true;
            try{TypeGuarded(text,recheck);}
            finally{allowText=false;stopped=true;}
        });
    }
    public void Type(string text){TypeGuarded(text,null);}
    void TypeGuarded(string text,Action recheck){
        Run(delegate{
            Budget();
            Halt.Unless(!String.IsNullOrEmpty(text) && text.Length<=128,"只支持 1 至 128 字的单行短文本。");
            foreach(char c in text){
                var group=Char.GetUnicodeCategory(c);
                Halt.Unless(!Char.IsControl(c) && !Char.IsSurrogate(c) && group!=UnicodeCategory.Format &&
                    group!=UnicodeCategory.LineSeparator && group!=UnicodeCategory.ParagraphSeparator &&
                    group!=UnicodeCategory.OtherNotAssigned && group!=UnicodeCategory.PrivateUse,
                    "不支持控制符、换行、组合代理项或不可见格式指令。");
            }
            Halt.Unless(allowText,"请先点击目标文本框，避免写入其他控件。");
            IntPtr h=State(IntPtr.Zero).focus;
            Halt.Unless(h!=IntPtr.Zero && h==expectedFocus,"请先让已授权文本框获得焦点。");
            string kind=ClassName(h);
            Halt.Unless(Edit(kind),"只支持原生 Unicode Edit 或 RichEdit 文本框。");
            int style=Child(h,kind),pos=Caret(h);
            long length=Message(h,0x0e).ToInt64(),limit=Message(h,0xd5).ToInt64();
            if(spokenEdit!=IntPtr.Zero)Halt.Unless(h==spokenEdit&&kind=="EDIT"&&style==spokenStyle&&pos==0&&length==0,
                "语音输入前文本框已变化。");
            Halt.Unless(length>=pos && length+text.Length<=Math.Min(65534L,limit),"文本过长或文本框容量不足。");
            var elapsed=Stopwatch.StartNew();
            foreach(char c in text){
                Guard();
                Halt.Unless(elapsed.ElapsedMilliseconds<5000 && Caret(h)==pos &&
                    Message(h,0x0e).ToInt64()==length && Child(h,kind)==style,
                    "文本框、内容、插入点改变或输入超时。");
                Visible(bounds[active]);
                Halt.Unless(Child(h,kind)==style && State(IntPtr.Zero).focus==h,
                    "字符发送前输入目标已变化。");
                if(recheck!=null)recheck();
                Guard();
                Front();
                pending=true;
                Message(h,0x102,c,1);
                modified[active]=true;
                Interlocked.Increment(ref characters);
                Guard();
                pos++;length++;
                Halt.Unless(Child(h,kind)==style && Caret(h)==pos &&
                    Message(h,0x0e).ToInt64()==length,"无法确认字符输入，已停止。");
            }
            allowText=false;
            Complete();
        });
    }

    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint relation);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Win.RECT rect);
    // WinForms does not give its custom strips unique HWND classes. Keep
    // this narrow visual route separate from ordinary clicks. Only the user
    // preview can identify the intended menu label. Never follow a popup.
    bool MenuStrip(IntPtr h){
        Win.RECT box;
        if(!RawClass(h).StartsWith("WINDOWSFORMS10.WINDOW.8.APP.",StringComparison.Ordinal) ||
            !GetWindowRect(h,out box))return false;
        var rect=Rectangle.FromLTRB(box.left,box.top,box.right,box.bottom);
        var area=bounds[active];
        return area.Contains(rect) && rect.Top-area.Top<=8 && rect.Width>=area.Width*3/4 &&
               rect.Height>=12 && rect.Height<=Math.Min(80,area.Height/4) && rect.Width>=rect.Height*4;
    }
    bool Popup(Point point){
        var t=Current;
        int limit=128;
        for(IntPtr w=GetWindow(t.Handle,3);w!=IntPtr.Zero;w=GetWindow(w,3)){
            Halt.Unless(--limit>0,"窗口层次变化，无法核实菜单。");
            uint pid;
            if(!Win.IsWindowVisible(w) || Win.GetWindowThreadProcessId(w,out pid)!=t.Thread ||
                pid!=t.PID || (GetStyle(w,-16)&int.MinValue)==0)continue;
            Win.RECT box;
            if(!GetWindowRect(w,out box) || !RawClass(w).StartsWith("WINDOWSFORMS10.WINDOW.",StringComparison.Ordinal))
                continue;
            var r=Rectangle.FromLTRB(box.left,box.top,box.right,box.bottom);
            r.Inflate(64,80);
            if(r.Contains(point))return true;
        }
        return false;
    }
    public void OpenMenu(Bitmap snapshot,int x,int y){
        Run(delegate{
            Halt.Unless(snapshot!=null && ReferenceEquals(snapshot,last),"请使用当前窗口最新采集的图片。");
            Budget();
            var t=Current;var area=bounds[active];
            Halt.Unless(x>=4 && y>=4 && x<area.Width-4 && y<area.Height-4,
                "只允许客户区菜单，系统菜单和窗口边框不可操作。");
            var p=new Point(area.X+x,area.Y+y);
            Win.CheckPoint(t,p);
            var h=Win.WindowFromPoint(p);
            string kind=ClassName(h);
            int style=Child(h,kind,true),packed=Hit(h,p);
            Halt.Unless(!Popup(p),"请先关闭已有弹出窗口。");
            using(var current=Read(area))Compare(snapshot,current);
            Visible(area);
            Halt.Unless(Child(h,kind,true)==style && Hit(h,p)==packed,"菜单位置或状态已改变。");
            Press(h,kind,style,p,packed,true);
            stopped=true;
            var wait=Stopwatch.StartNew();
            do{
                Front();Identity(active);
                if(Popup(p)){Front();return;}
                token.WaitHandle.WaitOne(8);
            }while(wait.ElapsedMilliseconds<240);
            throw new Halt("已发送一次菜单点击，未确认弹出窗口。请核对，不会重试。");
        });
    }
}
}
