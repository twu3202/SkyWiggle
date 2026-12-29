// Noninteractive Windows only. Replay synthetic pixels and measure an
// acknowledged state transition in controls owned by this test process.
// This never calls the desktop input dispatcher or claims user-visible timing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Forms = System.Windows.Forms;

namespace Wiggle {
internal static class ReceiptTests {
    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern IntPtr CreateWindowExW(int ex,string cls,string label,uint style,
        int x,int y,int w,int h,IntPtr parent,IntPtr id,IntPtr instance,IntPtr data);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", ExactSpelling=true)]
    static extern IntPtr SendMessageW(IntPtr hwnd,uint message,IntPtr w,IntPtr l);

    static void Check(bool condition){
        if(!condition)throw new InvalidOperationException("Unexpected offline state");
    }
    static long Ns(long ticks){return ticks*1000000000L/Stopwatch.Frequency;}
    static Rectangle Bounds(int k){
        int x=180+181*((k-1)%3),y=382+111*(2-(k-1)/3);
        return new Rectangle(x-84,y-50,169,101);
    }
    static Shot Read(int frame){
        using(var b=new Bitmap("frame"+frame+".png")){
            return new Shot(b,new Rectangle(Point.Empty,b.Size),IntPtr.Zero,0);
        }
    }

    [STAThread] public static int Main(string[] args){
        try{Run(args);return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }

    static void Run(string[] args){
        var self=Process.GetCurrentProcess();
        Check(!Environment.UserInteractive&&self.SessionId==0);
        int count=int.Parse(args[0]),period=int.Parse(args[1]);
        Check(count>0&&count<=1000&&period>=50&&period<=250);
        Check(InferenceScheduling.PreferLowLatency());
        var rows=new List<string>();
        rows.Add("step,digit,frame,start,freq,parse_ns,decide_ns,commit_and_read_ns,total_ns,observed");
        using(var parent=new Forms.Form())
        using(var flow=new Flow(CancellationToken.None)){
            parent.ShowInTaskbar=false;
            parent.ClientSize=new Size(1440,900);
            var handles=new IntPtr[10];
            for(int k=1;k<=9;k++){
                Rectangle box=Bounds(k);
                handles[k]=CreateWindowExW(0,"BUTTON",k.ToString(),0x40000003,
                    box.X,box.Y,box.Width,box.Height,parent.Handle,(IntPtr)k,IntPtr.Zero,IntPtr.Zero);
                uint owner;
                Check(handles[k]!=IntPtr.Zero&&!IsWindowVisible(handles[k]));
                Check(GetWindowThreadProcessId(handles[k],out owner)!=0&&owner==self.Id);
            }
            long next=0;
            int calls=0;
            var state=new int[10];
            for(int i=-10;i<count;i++){
                int index=i<0?5:(i/10)%6;
                int digit=i<0?1+(i+10)%9:1+(i+2*(i/10))%9;
                string text=i%2==0?"click "+digit:"点击"+digit+"键";
                if(i==0)next=Flow.Now+Stopwatch.Frequency*period/1000;
                var image=Read(index);
                flow.Push(image,Flow.Now);
                if(i>=0){
                    int remaining=(int)((next-Flow.Now)*1000/Stopwatch.Frequency);
                    if(remaining>0)Thread.Sleep(remaining);
                    next+=Stopwatch.Frequency*period/1000;
                }
                long start=Flow.Now;
                var cmd=Command.Read(EnglishCommand.Canonical(text))[0];
                long parsed=Flow.Now;
                var plan=flow.Decide(cmd);
                flow.Validate(plan);
                long predicted=Flow.Now;
                int hit=0;
                for(int k=1;k<=9;k++)if(Bounds(k).Contains(plan.Plan.At)){
                    Check(hit==0);
                    hit=k;
                }
                Check(hit==digit&&plan.Plan.Direction==0);
                flow.Commit(plan,plan.Image,null);
                // BM_CLICK toggles a hidden auto-checkbox. BM_GETCHECK
                // reads its real native state. No global mouse/keyboard event.
                SendMessageW(handles[hit],0x00F5,IntPtr.Zero,IntPtr.Zero);
                int observed=(int)SendMessageW(handles[hit],0x00F0,IntPtr.Zero,IntPtr.Zero);
                long received=Flow.Now;
                state[hit]^=1;
                Check(observed==state[hit]);
                ++calls;
                if(i>=0)rows.Add(String.Join(",",i,digit,index,start,Stopwatch.Frequency,
                    Ns(parsed-start),Ns(predicted-parsed),Ns(received-predicted),Ns(received-start),observed));
                bool denied=false;
                try{flow.Commit(plan,plan.Image,null);}catch(Halt){denied=true;}
                Check(denied);
            }
            Check(calls==count+10);
        }
        File.WriteAllLines(args[2],rows);
        Console.WriteLine("PASS {0} measured receipts, duplicate commits rejected",count);
    }
}
}
