using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
// One utterance. Start + paced Push is the isolated path; Listen owns a microphone.
// release receives only the first closed scroll, at most once. A null sink disables it.
// Callbacks run on the recognizer thread; enqueue quickly and recheck cancellation,
// Veto, target, authorization and prior action feedback before any actual dispatch.
// The accepted result always includes the first step. Never retry a released step.
internal sealed class Clauses : IDisposable {
    readonly FastSpeech.AudioPipe pipe=new FastSpeech.AudioPipe();
    readonly CancellationToken token;
    readonly Action<string> release;
    readonly Action<string,float> hint;
    readonly object gate=new object();
    readonly TaskCompletionSource<string> final=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    bool started,disposed;
    volatile bool veto;
    volatile string first;
    string observedHead;
    long releasedAt,finalAt;
    public bool Veto {get{return veto||token.IsCancellationRequested;}}
    public string First {get{return first;}}
    public bool Released {get{return first!=null;}}
    public long ReleasedAt {get{return Interlocked.Read(ref releasedAt);}}
    public long FinalAt {get{return Interlocked.Read(ref finalAt);}}
    public Task<string> Result {get{return final.Task;}}
    public bool IsFast {get;private set;}
    public double TailScore {get;private set;}
    public int TailQuietMs {get;private set;}


    public Clauses(CancellationToken token,Action<string> release,Action<string,float> hint=null){
        this.token=token;this.release=release;this.hint=hint;
    }

    static readonly string[] Scrolls={
        "向上滚动","向下滚动","往上滚动","往下滚动","向上翻页","向下翻页","往上翻页","往下翻页",
        "向上滚动一页","向下滚动一页","往上滚动一页","往下滚动一页","上翻一页","下翻一页",
        "往上翻","往下翻","上一页","下一页","继续往下","回到上面"
    };
    static readonly string[] Links={"然后再","然后","接着","再"};
    static readonly string[] Stops={"不要","别动","别滚了","暂停","停止","停","取消","等等","算了",
        "不对","错了","改成","改为","说错了","重新来","等一下","先别","先停一下"};
    static readonly Regex Separator=new Regex(String.Join("|",Links));
    static GrammarBuilder Phrase(){
        return new GrammarBuilder{Culture=new CultureInfo("zh-CN")};
    }
    static void AddGrammar(SpeechRecognitionEngine engine){
        var move=Phrase();move.Append(new Choices(Scrolls));
        var link=Phrase();link.Append(new Choices(Links));
        var more=Phrase();more.Append(link);more.Append(move);
        var intro=Phrase();intro.Append(new Choices("先","请先"));
        var head=Phrase();head.Append(intro,0,1);head.Append(move);
        var chain=Phrase();chain.Append(head);chain.Append(more,1,3);
        engine.LoadGrammar(new Grammar(chain));

        // A real negative path keeps the decoder from being forced into a positive chain.
        var stop=Phrase();stop.Append(new Choices(Stops));
        var correction=Phrase();correction.Append(head);correction.Append(more,0,3);
        correction.Append(link,0,1);correction.Append(stop);correction.Append(move,0,1);
        engine.LoadGrammar(new Grammar(correction));
        var before=Phrase();before.Append(stop);before.Append(chain);
        engine.LoadGrammar(new Grammar(before));
    }
    static string Compact(string text){
        return Regex.Replace(text??"",@"\s+","").TrimEnd('。','！','!','.');
    }
    static bool Negative(string text){
        return Command.Negative(text)||Stops.Any(s=>text.Contains(s));
    }
    static string LinkedHead(string text){
        Match link=Separator.Match(text);
        if(!link.Success)return null;
        string head=Regex.Replace(text.Substring(0,link.Index),@"^(请先|先)","");
        return Scrolls.Contains(head)?Command.Parse(head).Goal:null;
    }
    // Parse the entire observation. In particular, no bare direction, dangling
    // connector, arbitrary punctuation or unconsumed tail can complete a chain.
    static string[] Parse(string text){
        if(text.Length==0 || Negative(text))return null;
        string[] parts=Separator.Split(text);
        if(parts.Length>4)return null;
        if(parts.Length==1){
            try{return new[]{Command.Parse(text).Text};}catch(Halt){return null;}
        }
        parts[0]=Regex.Replace(parts[0],@"^(请先|先)","");
        for(int i=0;i<parts.Length;i++){
            if(!Scrolls.Contains(parts[i]))return null;
            Command c=Command.Parse(parts[i]);
            if(c.Direction==0)return null;
            parts[i]=c.Goal;
        }
        return parts;
    }
    static bool Equivalent(string[] a,string[] b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++){
            var l=Command.Parse(a[i]);var r=Command.Parse(b[i]);
            if(l.Goal!=r.Goal||l.Region!=r.Region||l.Literal!=r.Literal)return false;
        }
        return true;
    }
    void Reject(Exception error){
        lock(gate){
            if(Result.IsCompleted)return;
            veto=true;
            Interlocked.Exchange(ref finalAt,Stopwatch.GetTimestamp());
            if(token.IsCancellationRequested||disposed)final.TrySetCanceled();
            else final.TrySetException(error);
            ready.TrySetResult(false);
            pipe.End();
        }
    }
    void Partial(RecognitionResult r){
        lock(gate){
            if(Result.IsCompleted||disposed||Veto||r==null)return;
            try{
                string text=Compact(r.Text);
                if(Negative(text)){
                    if(r.Confidence>=.40f || Released)throw new Halt("分句包含取消、停止或纠正，已停止后续步骤。");
                    if(hint!=null)hint(null,0);
                    return;
                }
                // A later partial may retract the connector or revise the first
                // direction while the next clause itself is still incomplete.
                string head=LinkedHead(text);
                if(Released&&head!=First)throw new Halt("首句识别已改变，已停止后续步骤。");
                if(r.Confidence>=.55f&&head!=null){
                    if(observedHead!=null&&head!=observedHead)
                        throw new Halt("滚动方向有冲突，已停止后续步骤。");
                    observedHead=head;
                }
                if(hint!=null)hint(text,r.Confidence);
                if(Released||release==null||Veto||disposed||Result.IsCompleted)return;
                string[] parts=Parse(text);
                if(parts==null||parts.Length<2||!(r.Confidence>=.55f))return;
                token.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref releasedAt,Stopwatch.GetTimestamp());
                first=parts[0];
                release(first);
            }catch(Exception e){Reject(e);}
        }
    }
    void Complete(RecognizeCompletedEventArgs e){
        lock(gate){
            if(Result.IsCompleted)return;
            try{
                token.ThrowIfCancellationRequested();
                if(e.Error!=null)throw e.Error;
                Halt.Unless(!e.Cancelled&&!Veto&&!disposed,"语音识别已中止。");
                var r=e.Result;
                Halt.Unless(r!=null&&r.Confidence>=.55f,"未听清，已停止后续步骤。");
                string text=Compact(r.Text);
                string[] parts=Parse(text);
                Halt.Unless(parts!=null,"口令不完整或包含纠正，已停止后续步骤。");
                foreach(var a in r.Alternates){
                    string other=Compact(a.Text);
                    if(text==other)continue;
                    Halt.Unless(!Negative(other)||a.Confidence<.30f,"可能有取消或否定，已停止后续步骤。");
                    if(r.Confidence-a.Confidence<=.0025f)
                        Halt.Unless(Equivalent(parts,Parse(other)),"识别结果有歧义，已停止后续步骤。");
                }
                Halt.Unless(observedHead==null||(parts.Length>=2&&parts[0]==observedHead),
                            "终稿首步已改变或缺少后句，已停止后续步骤。");
                token.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref finalAt,Stopwatch.GetTimestamp());
                final.TrySetResult(String.Join("然后",parts));
                pipe.End();
            }catch(Exception err){Reject(err);}
        }
    }
    async Task Run(){
        try{
            using(token.Register(()=>Reject(new OperationCanceledException(token))))
            using(var engine=Voice.NewRecognizer()){
                if(Result.IsCompleted)return;
                AddGrammar(engine);
                engine.SpeechHypothesized+=(s,e)=>Partial(e.Result);
                engine.SpeechRecognitionRejected+=(s,e)=>Reject(new Halt("语音被拒绝，已停止后续步骤。"));
                engine.RecognizeCompleted+=(s,e)=>Complete(e);
                try{
                    engine.SetInputToAudioStream(pipe,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                    if(Result.IsCompleted)return;
                    engine.RecognizeAsync(RecognizeMode.Single);
                    ready.TrySetResult(true);
                    if(await Task.WhenAny(Result,Task.Delay(12000)).ConfigureAwait(false)!=Result)
                        Reject(new Halt("分句监听超时，已停止后续步骤。"));
                } finally {
                    pipe.End();
                    try{engine.RecognizeAsyncCancel();}catch{}
                    try{engine.SetInputToNull();}catch{}
                }
            }
        }catch(Exception e){Reject(e);}
        finally{ready.TrySetResult(false);}
    }
    public void Start(){
        token.ThrowIfCancellationRequested();
        lock(gate){
            if(disposed)throw new ObjectDisposedException("Clauses");
            if(started)throw new InvalidOperationException("每次监听需创建新的分句识别器。");
            started=true;
            Task.Run((Func<Task>)Run);
        }
        if(!ready.Task.Wait(6000,token))Reject(new Halt("分句识别启动超时。"));
        if(Result.IsCompleted)Result.GetAwaiter().GetResult();
    }
    // Signed 16-bit 16 kHz mono. Replay feeds real-time 160-byte frames followed
    // by silence, with no artificial oracle endpoint or access to the expected text.
    public void Push(byte[] pcm){
        if(pcm==null||pcm.Length==0||pcm.Length%160!=0)throw new InvalidDataException("Expected whole 5 ms frames");
        if(Result.IsCompleted)return;
        token.ThrowIfCancellationRequested();
        if(!started)throw new InvalidOperationException("先调用 Start。");
        try{pipe.WriteBlock((byte[])pcm.Clone());
        }
        catch(Exception e){Reject(e);throw;}
    }
    public async Task<string> Listen(Action ready){
        await Task.Run((Action)Start).ConfigureAwait(false);
        var mic=new Microphone(Push,Reject);
        using(token.Register(mic.RequestStop))try{
            token.ThrowIfCancellationRequested();
            mic.Start();
            token.ThrowIfCancellationRequested();
            if(ready!=null)ready();
            return await Result.ConfigureAwait(false);
        }catch(Exception e){Reject(e);throw;}
        finally{mic.RequestStop();}
    }
    public void Dispose(){
        lock(gate){
            if(disposed)return;
            disposed=true;
            if(!Result.IsCompleted)Reject(new OperationCanceledException());
            pipe.End();
        }
    }
}
}
