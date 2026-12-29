// Offline replay. Compile alongside the app sources, with this class as
// the entry point. No capture, live window, microphone or input delivery.
using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;

namespace Wiggle {
internal static class PacedPolicyTests {
    static void Check(bool valid){if(!valid)throw new Exception("Invalid frame, action or guard");}
    static long Ns(long ticks){return 1000000000L*ticks/Stopwatch.Frequency;}
    static Shot Read(int i){
        using(var b=new Bitmap("frame"+i+".png")){
            return new Shot(b,new Rectangle(0,0,b.Width,b.Height),IntPtr.Zero,0);
        }
    }
    static void CheckPoint(ActionPoint p,int digit){
        int x=180+181*((digit-1)%3),y=382+111*(2-(digit-1)/3);
        if(Math.Abs(p.At.X-x)>84||Math.Abs(p.At.Y-y)>50)Console.WriteLine("Expected {0} {1} got {2} {3}",x,y,p.At.X,p.At.Y);
        Check(p.Direction==0&&Math.Abs(p.At.X-x)<=84&&Math.Abs(p.At.Y-y)<=50);
    }
    static int frame=-1,step=-1;
    [STAThread] public static int Main(string[] args){
        try{ Run(args); return 0; }
        catch(Exception e){
            Console.WriteLine("Error at {0} / {1}",frame,step);
            for(;e!=null;e=e.InnerException)Console.WriteLine("{0}: {1}",e.GetType().FullName,e.Message);
            return 1;
        }
    }
    static void Run(string[] args){
        Check(!Environment.UserInteractive&&Process.GetCurrentProcess().SessionId==0);
        Check(InferenceScheduling.PreferLowLatency());
        var samples=new List<string>();
        samples.Add("frame,idx,step,digit,start,end,freq,flow_ns,model_ns,guarded_x,guarded_y,parse_ns,publish_ns");
        int count=int.Parse(args[0]),delay=int.Parse(args[1]);
        var frames=new Shot[6];var copies=new Shot[6];
        for(int i=0;i<6;i++){
            frames[i]=Read(i);copies[i]=Read(i);
            Check(frames[i].Identical(copies[i]));
        }
        using(var flow=new Flow(CancellationToken.None)){
            long at=0;Draft last=null;
            for(int i=-1;i<count;i++){
                int f=(i+5)%6; frame=f;
                flow.Next(null);
                frames[f]=Read(f);
                flow.Push(frames[f],Flow.Now);
                if(last!=null){
                    bool refused=false;
                    try{flow.Validate(last);}catch(Halt){refused=true;}
                    Check(refused);
                }
                if(i==0)at=Flow.Now+Stopwatch.Frequency*delay/1000;
                for(int j=0;j<=9;j++){
                    step=j; long publish=0;
                    if(j>0 && (j&1)==0){
                        // Obtain a new observation. A replayed timestamp on the old
                        // object is deliberately ignored by the frame publisher.
                        copies[f]=Read(f);
                        long t=Flow.Now;
                        flow.Push(copies[f],t);
                        publish=Ns(Flow.Now-t);
                        Check(Object.ReferenceEquals(flow.Latest(),frames[f]));
                    }
                    int digit=j==0?6:j;
                    string text="点击"+digit+"键";
                    if(i>=0&&delay>0){
                        int pause=(int)((at-Flow.Now)*1000/Stopwatch.Frequency);
                        if(pause>0)Thread.Sleep(pause);
                        at+=delay*Stopwatch.Frequency/1000;
                    }
                    long before=Flow.Now;
                    var cmd=Command.Read(EnglishCommand.Canonical(text))[0];
                    long start=Flow.Now;
                    var draft=flow.Decide(cmd);
                    flow.Validate(draft);
                    long end=Flow.Now;
                    Check(Object.ReferenceEquals(draft.Image,frames[f]));
                    CheckPoint(draft.Plan,digit);
                    last=draft;
                    if(i>=0)samples.Add(String.Join(",",f,i,j,digit,start,end,Stopwatch.Frequency,
                        Ns(end-start),Ns(draft.End-draft.Start),draft.Plan.At.X,draft.Plan.At.Y,Ns(start-before),publish));
                }
            }
            Check(flow.Identical==4*(count+1));
        }
        File.WriteAllLines(args[2],samples);
        Console.WriteLine("PASS {0} guarded proposals, 0 wrong, revoked obsolete drafts",count*10);
    }
}
}
