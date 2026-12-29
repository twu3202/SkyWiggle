// Compile with the desktop sources as a console entry point. Uses synthetic
// fixtures only. Commit checks the publisher state and never sends OS input.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
internal static class SnapshotSafetyTests {
    static void Must(bool ok){if(!ok)throw new Exception("Snapshot safety regression");}
    static void Reject(Action f){try{f();}catch(Halt){return;}throw new Exception("Expected veto");}
    static Shot Read(string path){
        using(var b=new Bitmap(path))return new Shot(b,new Rectangle(0,0,b.Width,b.Height),IntPtr.Zero,0);
    }
    [STAThread] public static void Main(){
        Must(!Environment.UserInteractive&&Process.GetCurrentProcess().SessionId==0);
        var a=Read("frame0.png");var copy=Read("frame0.png");var b=Read("frame1.png");
        Must(a.Identical(copy)&&!a.Identical(b));
        var alias=a.CopyPixels();
        alias[0]^=255;
        Must(a.Identical(copy));
        var unsafeCopy=Command.Read("点击6键")[0];unsafeCopy.Query=1;unsafeCopy.Goal="点击1键";
        var six=Command.Read("点击6键")[0];
        Must(six.Goal=="点击6键"&&six.Query==6);
        foreach(string text in new[]{"别点击6键","点击6键，等等","不要点击6键","click 6 instead","stop click 6","click 6 cancel"})
            Reject(()=>Command.Read(EnglishCommand.Canonical(text)));
        // Same timestamp, changed pixels, old image arriving late, then A-B-A.
        using(var f=new Flow(CancellationToken.None)){
            var common=Flow.Now;
            var left=Read("frame0.png"); var late=Read("frame0.png");
            var right=Read("frame1.png"); var back=Read("frame0.png");
            f.Push(left,common);
            var first=f.Decide(six);
            f.Push(right,common);
            Reject(()=>f.Validate(first));
            f.Push(late,Flow.Now);
            Must(Object.ReferenceEquals(f.Latest(),right));
            f.Push(back,common);
            Must(Object.ReferenceEquals(f.Latest(),back));
            Reject(()=>f.Commit(first,left,null));
            f.Validate(f.Decide(six));
        }
        // An earlier capture cannot renew the lifetime of its own ticket.
        using(var f=new Flow(CancellationToken.None)){
            var old=Read("frame0.png");
            f.Push(old,Flow.Now-Stopwatch.Frequency);
            var expired=f.Decide(six);
            f.Push(old,Flow.Now);
            Reject(()=>f.Commit(expired,old,null));
        }
        // A live turn rejects even an identical image acquired before start,
        // with or without an idle lease, and stale compositor timestamps.
        long beforeStart=Flow.Now-Stopwatch.Frequency;
        var beforeLive=Read("frame0.png");
        using(var active=new Flow(CancellationToken.None,live:true)){
            Reject(()=>{using(var other=new Flow(CancellationToken.None,live:true)){}});
            active.Push(beforeLive,Flow.Now);
            var next=Read("frame0.png");
            active.Push(next,beforeStart);
            Must(active.Frames==0);
            active.Push(Read("frame0.png"),Flow.Now);
            Must(active.Frames==1);
        }
        using(var freshTurn=new Flow(CancellationToken.None,beforeLive,null,null,true)){
            freshTurn.Push(beforeLive,Flow.Now);
            Must(!freshTurn.Reused&&freshTurn.Frames==0);
        }
        // Approvals must be bound to an exact, current observation only once.
        var target=new ActionPoint{At=new Point(540,492)};
        var original=Read("frame0.png");
        foreach(var stale in new[]{original,Read("frame0.png")}){
            using(var f=new Flow(CancellationToken.None)){
                var replay=new Preview(stale,six,target,false);
                f.Push(original,Flow.Now); // same object, then older but identical pixels
                Reject(()=>f.Bind(replay,six,false));
            }
        }
        var preview=new Preview(original,six,target,false);
        using(var f=new Flow(CancellationToken.None)){
            var fresh=Read("frame0.png");
            f.Push(fresh,Flow.Now);
            Reject(()=>f.Commit(null,fresh,null));
            Reject(()=>Preview.Consume(preview,fresh,six,target,false));
            var bound=f.Bind(preview,six,false);
            Reject(()=>Preview.Consume(preview,fresh,six,target,false));
            Reject(()=>Preview.Consume(preview,original,six,bound.Plan,false));
            Preview.Consume(preview,fresh,six,bound.Plan,false);
            Reject(()=>Preview.Consume(preview,fresh,six,bound.Plan,false));
            Reject(()=>f.Commit(bound,a,null));
            f.Commit(bound,fresh,null);
            Reject(()=>f.Commit(bound,fresh,null));
            Reject(()=>f.Bind(preview,six,false));
            // A failed rebind must never move a spent approval back to ready.
            Reject(()=>preview.Reuse(fresh,six,false));
            Reject(()=>Preview.Consume(preview,fresh,six,bound.Plan,false));
        }
        using(var f=new Flow(CancellationToken.None)){
            var old=Read("frame0.png");var now=Read("frame0.png");
            f.Push(old,Flow.Now-Stopwatch.Frequency);
            var stale=f.Decide(six);
            f.Push(now,Flow.Now);
            Reject(()=>f.Commit(stale,old,null)); // identical new bytes cannot renew a decision
        }
        using(var cache=new VisionCache()){
            Shot first=Read("frame0.png");Draft old;
            using(var one=new Flow(CancellationToken.None,null,null,cache)){
                Must(!one.Reused);
                one.Push(first,Flow.Now);
                old=one.Decide(six);
                one.Preserve(first);
            }
            var next=Read("frame0.png");
            using(var two=new Flow(CancellationToken.None,first,null,cache)){
                Must(two.Reused);
                two.Push(first,Flow.Now);
                Must(two.Frames==0);
                two.Push(next,Flow.Now);
                Reject(()=>two.Commit(old,first,null));
                var current=two.Decide(six);
                Must(Object.ReferenceEquals(current.Image,next));
                two.Validate(current);
                two.Preserve(next);
                cache.Clear(); // revoke a pending return to the idle cache
            }
            using(var third=new Flow(CancellationToken.None,next,null,cache))Must(!third.Reused);
        }
        using(var cache=new VisionCache(15)){
            var once=Read("frame0.png");
            using(var f=new Flow(CancellationToken.None,null,null,cache)){
                f.Push(once,Flow.Now);f.Decide(six);f.Preserve(once);
            }
            Thread.Sleep(50);
            using(var f=new Flow(CancellationToken.None,once,null,cache))Must(!f.Reused);
        }
        using(var cancel=new CancellationTokenSource())
        using(var f=new Flow(cancel.Token)){
            f.Push(a,Flow.Now);
            var first=f.Decide(six);
            f.Push(copy,Flow.Now);
            f.Validate(first);
            f.Push(b,Flow.Now);
            Reject(()=>f.Validate(first));
            Reject(()=>f.Commit(first,a,null));
            var second=f.Decide(six);
            Must(Object.ReferenceEquals(second.Image,b));
            f.Next(null);
            Reject(()=>f.Validate(second));
            for(int j=0;j<40;++j){
                var before=Read((j&1)==0?"frame0.png":"frame1.png");
                var after=Read((j&1)==0?"frame1.png":"frame0.png");
                f.Push(before,Flow.Now);
                var pending=Task.Run(()=>f.Decide(six));
                f.Push(after,Flow.Now);
                Must(pending.Wait(3000));
                var d=pending.Result;
                if(Object.ReferenceEquals(d.Image,after))f.Validate(d);
                else Reject(()=>f.Validate(d));
                var current=f.Decide(six);
                Must(Object.ReferenceEquals(current.Image,after));
                f.Validate(current);
            }
            var last=f.Decide(six);
            cancel.Cancel();
            try{f.Commit(last,last.Image,null);throw new Exception("Expected cancellation");}
            catch(OperationCanceledException){}
        }
        Console.WriteLine("PASS equal ticks, A-B-A, expired/late frames, exact copies, vetoes, 40 races and cancellation");
    }
}
}
