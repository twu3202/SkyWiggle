// Offline command-bar lifecycle replay. New flow, token, and independently
// acquired image for each instruction. No OS input or screen capture.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;

namespace Wiggle {
internal static class SeparateTurnsTests {
    static void Check(bool ok){if(!ok)throw new InvalidOperationException("Turn isolation");}
    static long Ns(long ticks){return ticks*1000000000L/Stopwatch.Frequency;}
    [STAThread] public static int Main(string[] args){
        try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void Run(string[] args){
        Check(!Environment.UserInteractive&&Process.GetCurrentProcess().SessionId==0);
        Check(InferenceScheduling.PreferLowLatency());
        int count=int.Parse(args[0]),period=int.Parse(args[1]);
        Check(count>0&&count<=1000&&period>=50&&period<=500);
        var rows=new List<string>();
        rows.Add("i,frame,digit,start,freq,setup_ns,proposal_ns,through_dispose_ns,reused");
        Shot prior=null;Draft previous=null;
        using(var cache=new VisionCache()){
            long next=0;
            for(int i=-10;i<count;i++){
                int index=i<0?5:(i/10)%6;
                int digit=1+(i+18)%9;
                string command=i%2==0?"click "+digit:"点击"+digit+"键";
                if(i==0)next=Flow.Now+Stopwatch.Frequency*period/1000;
                Shot frame;
                using(var b=new Bitmap("frame"+index+".png"))
                    frame=new Shot(b,new Rectangle(Point.Empty,b.Size),IntPtr.Zero,0);
                if(i>=0){
                    int remaining=(int)((next-Flow.Now)*1000/Stopwatch.Frequency);
                    if(remaining>0)Thread.Sleep(remaining);
                    next+=Stopwatch.Frequency*period/1000;
                }
                long start=Flow.Now,parsed,end;
                bool reused;
                using(var cancel=new CancellationTokenSource()){
                    var cmd=Command.Read(EnglishCommand.Canonical(command))[0];
                    using(var flow=new Flow(cancel.Token,prior,null,cache)){
                        reused=flow.Reused;
                        parsed=Flow.Now;
                        flow.Push(frame,Flow.Now);
                        var d=flow.Decide(cmd);
                        flow.Validate(d);
                        end=Flow.Now;
                        Check(Object.ReferenceEquals(d.Image,frame));
                        if(previous!=null){
                            bool denied=false;
                            try{flow.Validate(previous);}catch(Halt){denied=true;}
                            Check(denied);
                        }
                        int x=180+181*((digit-1)%3),y=382+111*(2-(digit-1)/3);
                        Check(d.Plan.Direction==0&&Math.Abs(d.Plan.At.X-x)<=84&&Math.Abs(d.Plan.At.Y-y)<=50);
                        previous=d;prior=frame;
                        flow.Preserve(prior);
                        cancel.Cancel();
                    }
                }
                long done=Flow.Now;
                if(i>=0)rows.Add(String.Join(",",i,index,digit,start,Stopwatch.Frequency,
                    Ns(parsed-start),Ns(end-start),Ns(done-start),reused?1:0));
            }
        }
        File.WriteAllLines(args[2],rows);
        Console.WriteLine("PASS {0} independent observations and turns",count);
    }
}
}
