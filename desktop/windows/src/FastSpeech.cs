using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Speech.AudioFormat;
namespace Wiggle {
// High-confidence short-command lane. Audio is the only input to the endpoint
// classifier. Full recognition remains available and conflicting evidence vetoes.
internal sealed class FastSpeech : IDisposable {
    internal sealed class AudioPipe : Stream {
        readonly object gate=new object();
        readonly Queue<byte[]> blocks=new Queue<byte[]>();
        int pos,remaining,total;bool done;
        public void WriteBlock(byte[] data){
            lock(gate){
                if(done)return;
                if(remaining>32000*8)throw new Halt("识别器未及时读取，已停止。");
                blocks.Enqueue(data);remaining+=data.Length;Monitor.PulseAll(gate);
            }
        }
        public void End(){lock(gate){done=true;blocks.Clear();remaining=0;Monitor.PulseAll(gate);}}
        public override int Read(byte[] dst,int offset,int count){
            lock(gate){
                while(!done&&remaining<count)Monitor.Wait(gate);
                if(done)return 0;
                int left=count;
                while(left>0){
                    byte[] b=blocks.Peek();
                    int n=Math.Min(b.Length-pos,left);
                    Buffer.BlockCopy(b,pos,dst,offset,n);
                    pos+=n;offset+=n;left-=n;remaining-=n;
                    if(pos==b.Length){blocks.Dequeue();pos=0;}
                }
                total+=count;return count;
            }
        }
        public override bool CanRead{get{return true;}}
        public override bool CanSeek{get{return false;}}
        public override bool CanWrite{get{return false;}}
        // SAPI probes Length even for a live stream. The turn has a 9.5 s hard timeout.
        public override long Length{get{return 16*32000;}}
        public override long Position{get{lock(gate)return total;}set{if(value!=Position)throw new NotSupportedException();}}
        public override void Flush(){}
        public override long Seek(long v,SeekOrigin o){if((o==SeekOrigin.Current&&v==0)||(o==SeekOrigin.Begin&&v==Position))return Position;throw new NotSupportedException();}
        public override void SetLength(long v){throw new NotSupportedException();}
        public override void Write(byte[] b,int i,int n){throw new NotSupportedException();}
    }
    readonly object sync=new object();
    readonly CancellationTokenSource stop;
    readonly CancellationToken token;
    readonly AudioPipe buffer=new AudioPipe();
    readonly KeywordStream keywords;
    readonly Acoustics tracker=new Acoustics();
    readonly Action<string,float> hint;
    readonly bool allowFast;
    readonly TaskCompletionSource<string> command=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly ManualResetEventSlim started=new ManualResetEventSlim();
    Task recognizer;
    bool closed,veto;
    int sameAsr;
    string last,fullHint,acousticGoal;
    int sentHints;
    public int Hints {get{return sentHints;}}
    public bool Fast {get; private set;}
    public long Decision,FirstHint;
    public double Score,Distance,Progress;
    public int Quiet;
    public Task<string> Result {get{return command.Task;}}
    static string Intent(string text){
        if(text==null)return null;
        try{var x=Command.Read(text)[0];return x.Goal??x.Text;}
        catch(Halt){return null;}
    }
    public FastSpeech(Keyword model,Action<string,float> sink,CancellationToken cancel,bool allow){
        stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        token=stop.Token;hint=sink;keywords=model.Start();allowFast=allow;
    }
    public void Start(){
        var format=new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono);
        token.Register(()=>{buffer.End();command.TrySetCanceled();started.Set();});
        recognizer=Task.Run(async delegate{
            try{
                var final=await Voice.Recognize(token,()=>started.Set(),buffer,Partial,format,Negative).ConfigureAwait(false);
                lock(sync)if(!closed&&!command.Task.IsCompleted){
                    if(veto)throw new Halt("听到取消或否定，已停止。");
                    Decision=Flow.Now;
                    command.TrySetResult(final);
                }
            }catch(Exception e){lock(sync)if(!closed)command.TrySetException(e);}
            finally{started.Set();}
        });
        if(!started.Wait(6000,token))throw new Halt("语音引擎启动超时。");
        if(command.Task.IsCompleted)command.Task.GetAwaiter().GetResult();
    }
    void Negative(){lock(sync){if(!closed&&!command.Task.IsCompleted){veto=true;Notify(null,0);}}}
    void Partial(string text,float conf){
        lock(sync){
            if(closed||command.Task.IsCompleted||veto)return;
            string goal=Intent(text);
            if(goal!=null&&conf>=.64f){
                sameAsr=fullHint==goal?sameAsr+1:1;
                fullHint=goal;
            }else if(text==null){fullHint=null;sameAsr=0;}
            if(last==null || goal==null||goal!=Intent(last))Notify(text,conf);
        }
    }
    void Notify(string text,float conf){
        if(text==null&&last==null)return;
        if(text!=null&&FirstHint==0)FirstHint=Flow.Now;
        sentHints++;last=text;hint(text,conf);
    }
    public void Push(byte[] data){
        if(data.Length==0||data.Length%160!=0)throw new InvalidDataException("Expected whole 5ms frames");
        token.ThrowIfCancellationRequested();
        if(command.Task.IsCompleted)return;
        buffer.WriteBlock(data);
        for(int offset=0;offset<data.Length;offset+=160){
            var r=keywords.Push(data,offset,160);
            double[] x=tracker.Push(data,offset);
            lock(sync){
                if(closed||command.Task.IsCompleted||veto)return;
                if(r.Veto){veto=true;acousticGoal=null;Notify(null,0);return;}
                if(tracker.Quiet==0)acousticGoal=null;
                if(r.Text!=null&&r.Confidence>=.42&&r.Distance<=.067){
                    if(last!=r.Text)Notify(r.Text,(float)r.Confidence);
                }else if(last!=null && r.Rejected)Notify(null,0);
                if(x==null||!r.Complete||r.Text==null||r.Distance>.04||r.Confidence<.48)continue;
                Score=EndpointWeights.Score(x);Quiet=tracker.Quiet;Progress=r.Progress;Distance=r.Distance;
                // The high-confidence acoustic match supplies a second, independent
                // condition. Only this lane uses the lower latency operating point.
                if(Score<.55||Quiet<10||tracker.TailQuiet<10)continue;
                acousticGoal=Intent(r.Text);
                if(!allowFast)continue;
                if(fullHint!=null&&sameAsr>=2&&fullHint!=Intent(r.Text))continue;
                if(last!=r.Text)Notify(r.Text,(float)r.Confidence);
                Fast=true;Decision=Flow.Now;command.TrySetResult(r.Text);
                return;
            }
        }
    }
    // The live UI may auto-scroll only if the independent Windows recognizer
    // and the acoustic classifier agree. A lone fast guess can still preview.
    public bool CanRoll(string text){
        lock(sync){
            if(text==null||closed||veto||acousticGoal==null||token.IsCancellationRequested)return false;
            var parsed=Command.Read(text);
            return parsed.Length==1&&parsed[0].Direction!=0&&parsed[0].Goal==acousticGoal&&
                   (!Fast||fullHint==acousticGoal);
        }
    }
    public void Dispose(){
        lock(sync){if(closed)return;closed=true;}
        buffer.End();
        stop.Cancel();
        if(recognizer!=null)recognizer.ContinueWith(delegate(Task t){started.Dispose();stop.Dispose();},TaskScheduler.Default);
        else {started.Dispose();stop.Dispose();}
    }
    static readonly Lazy<Keyword> model=new Lazy<Keyword>(()=>Keyword.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Commands.bin")));
    public static async Task<Tuple<string,bool>> Listen(CancellationToken token,Action ready,Action<string,float> hint,bool allow){
        var lane=new FastSpeech(model.Value,hint,token,allow);
        var input=new Microphone(lane.Push,e=>lane.command.TrySetException(e));
        using(token.Register(input.RequestStop))try{
            lane.Start();
            token.ThrowIfCancellationRequested();
            input.Start();
            token.ThrowIfCancellationRequested();ready();
            string text=await lane.Result.ConfigureAwait(false);
            return Tuple.Create(text,lane.CanRoll(text));
        }finally{
            // Stop admitting PCM and invalidate callbacks before returning.
            // The WinMM pump owns all buffers and closes them on its own thread.
            input.RequestStop();
            lane.Dispose();
        }
    }
}
}
