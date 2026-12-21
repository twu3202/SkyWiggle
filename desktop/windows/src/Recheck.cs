using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
// Optional second model. Only the caller owning the live ASR generation can
// consume a result. This worker never calls the UI, the planner or an actuator.
internal sealed class Proof : IDisposable {
    // Distinct decoder, shared acoustic weights. This speed option does
    // not provide independent evidence for systematic acoustic errors.
    internal static Online Open(bool rapid){
        var root=AppDomain.CurrentDomain.BaseDirectory;
        return rapid?new Online(Path.Combine(root,"asr"),1,Lexicon.Bias+"别\n不\n",1.5f):
            new Online(Path.Combine(root,"large"),3);
    }
    public sealed class Reply {
        public int Generation;
        public string Text;
        public long At,Requested,Started;
        public bool Agreed;
    }
    readonly object sync=new object();
    readonly Online engine;
    readonly CancellationTokenSource stop;
    readonly float[] samples=new float[16000*16];
    int total,requested,cut,lastGeneration;
    long requestedAt;
    string hypothesis;
    static readonly float[] pad=new float[5120];
    bool closed;
    internal volatile DraftEvidence Risk;
    Reply reply;
    public bool Failed{get;private set;}
    public Proof(Online model,CancellationToken token){
        engine=model;
        stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        Task.Factory.StartNew(Run,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    public Reply Push(float[] block,int generation,bool paused,string draft){
        lock(sync){
            if(closed||Failed)return null;
            if(total+80>samples.Length)return null;
            Array.Copy(block,0,samples,total,80);total+=80;
            if(lastGeneration!=generation){
                lastGeneration=generation;requested=0;reply=null;
            }
            if(draft!=null)hypothesis=draft;
            if(paused&&requested==0){
                requested=generation;requestedAt=Stopwatch.GetTimestamp();cut=total;hypothesis=draft;Monitor.Pulse(sync);
            }
            else if(total%1600==0)Monitor.Pulse(sync);
            return reply;
        }
    }
    public Reply Poll(int generation,string draft){
        lock(sync){
            if(generation!=lastGeneration)return null;
            if(draft!=null)hypothesis=draft;
            return reply;
        }
    }
    void Run(){
        // Spare sees only real samples. Once the main lane has been
        // padded, a continuation can resume without replaying its whole prefix.
        Online.Lane stream=null,spare=null;int spareRead=0;
        try{
            var token=stop.Token;
            var buffer=new float[5120];
            int read=0,finished=0;
            while(true){
                int n,request;long requestedStamp;
                lock(sync){
                    while(!closed&&!token.IsCancellationRequested&&
                        (finished!=0&&finished==lastGeneration||
                         (requested==0&&total-read<1600)))Monitor.Wait(sync,120);
                    if(closed||token.IsCancellationRequested)break;
                    if(finished!=0){
                        stream=spare;read=spareRead;spare=null;spareRead=0;finished=0;
                    }
                    request=requested;requestedStamp=requestedAt;
                    int limit=request!=0?cut:total;
                    n=Math.Min(limit-read,buffer.Length);
                    if(n>0)Array.Copy(samples,read,buffer,0,n);
                    read+=n;
                    if(read<limit)request=0;
                }
                if(stream==null)stream=new Online.Lane(engine);
                if(n>0){stream.Feed(buffer,n);stream.Pump(token);}
                if(request==0){
                    // Work on this copy only while caught up and no flush
                    // is waiting. A late reply can never replace a new revision.
                    int extra=0;
                    lock(sync){
                        if(!closed&&requested==0&&total-read<1600){
                            extra=Math.Min(buffer.Length,read-spareRead);
                            if(extra>0){Array.Copy(samples,spareRead,buffer,0,extra);spareRead+=extra;}
                        }
                    }
                    if(extra>0){
                        if(spare==null)spare=new Online.Lane(engine);
                        spare.Feed(buffer,extra);spare.Pump(token);
                    }
                    continue;
                }
                // Complete exactly one new chunk before testing agreement.
                // Unknown, stale or disagreeing hypotheses must decode the rest.
                long started=Stopwatch.GetTimestamp();
                int before=stream.Decodes;
                stream.Feed(pad,pad.Length);stream.Pump(token);
                bool agree;
                lock(sync)agree=!closed&&request==lastGeneration&&stream.Decodes>before&&
                    !String.IsNullOrWhiteSpace(hypothesis)&&stream.Text==hypothesis;
                var text=agree?stream.Text:stream.Finish(token,5120);
                // Remember a veto even when the live lane has resumed and
                // the superseded reply must never replace the new draft.
                var risk=Risk;
                if(risk!=null)risk.Candidate(text);
                long stamp=Stopwatch.GetTimestamp();
                stream.Dispose();stream=null;
                lock(sync){
                    if(!closed&&request==lastGeneration)reply=new Reply{Generation=request,Text=text,At=stamp,Requested=requestedStamp,Started=started,Agreed=agree};
                    finished=request;
                }
            }
        }catch(OperationCanceledException){}
        catch(Exception){lock(sync)Failed=true;}
        finally{
            if(stream!=null)stream.Dispose();if(spare!=null)spare.Dispose();
            lock(sync){closed=true;Array.Clear(samples,0,samples.Length);stop.Dispose();}
        }
    }
    public void Dispose(){
        lock(sync){
            if(!closed){closed=true;stop.Cancel();Monitor.PulseAll(sync);}
        }
    }
    // If a rescoring pass loses a possible veto, retain the more cautious text.
    static readonly Regex negative=new Regex(@"不|(?<!分)别|请勿|停|取消|算了|等一|稍等|撤销|说错");
    public static string Choose(string draft,string revision){
        if(String.IsNullOrWhiteSpace(revision)||revision.Length>140||
            (negative.IsMatch(draft)&&!negative.IsMatch(revision)))return draft;
        if(revision.Length<draft.Length*0.62&&!negative.IsMatch(revision))return draft;
        return revision;
    }
}
}
