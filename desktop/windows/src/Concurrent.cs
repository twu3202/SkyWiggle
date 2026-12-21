using System;
using System.Diagnostics;
using System.Threading;
using System.Text.RegularExpressions;
namespace Wiggle {
// A speculative tail is audio-local. It must never be treated as permission to
// dispatch. Keep one unpadded lane live so a later syllable can invalidate it.
internal sealed class StreamTurn : IDisposable {
    const int Rate=16000, Hop=80, Max=Rate*16;
    readonly Online model;
    readonly Proof proof;
    public long ReviewAt,ReviewRequested,ReviewStarted,ReviewReady;
    public bool Agreement;
    readonly Evidence check;
    public Evidence Check{get{return check;}}
    bool hard,soft;
    internal DictationEnd DictationEnd;
    DraftEvidence risk;
    internal DraftEvidence DraftRisk {
        get{return risk;}
        set{risk=value;if(proof!=null)proof.Risk=value;}
    }
    public bool EarlyPath,IncompleteCorrection;
    public readonly Endpoint Boundary=new Endpoint();
    public const bool Baseline=false;
    public readonly bool Fused,Learned;
    public int ActionState, PolicyCalls,PolicyRetracts,PreparedCount;
    public bool WatchEdits;
    // A low-energy vowel may still contain a voiced tail. Require two
    // near-floor observations for an actual provisional write.
    public bool PadReady{get{return WatchEdits&&gate.Quiet>=10&&gate.TailQuiet>=10;}}
    public double RetractScore;
    public string LatestGpu{get{return check==null?"":check.Latest;}}
    public bool Preparing{get{return Ready&&(!Learned||ActionState!=2&&!HardVeto);}}
    int scoredAt=-1000;
    string scoredText,scoredGpu;
    bool scoredReview;
    void Decide(string text,bool reviewed){
        if(!Learned||!Ready)return;
        if(scoredText==text&&scoredGpu==LatestGpu&&scoredReview==reviewed&&FramesMs-scoredAt<10)return;
        scoredText=text;scoredGpu=LatestGpu;scoredReview=reviewed;scoredAt=FramesMs;
        int prior=ActionState;
        ActionState=ActionDecision.Predict(Draft,text,LatestGpu,Silence,reviewed,out RetractScore);
        PolicyCalls++;
        if(ActionState==2&&prior!=2)PolicyRetracts++;
    }
    public bool CpuHard{get{return hard;}}
    public bool CpuVeto{get{return hard||soft;}}
    public bool HardVeto{get{return hard||(check!=null&&check.Veto);}}
    public bool Veto{get{return HardVeto||soft||(check!=null&&check.Uncertain);}}
    public string GpuStatus{get{return check==null?"CPU":check.Status;}}
    public bool HaveGpu{get{return check==null||check.Ready;}}
    public bool Awaiting{get{return !HaveGpu&&check!=null&&!check.Failed;}}
    public double TailScore;
    public int Delayed;
    public long FirstCandidate;
    public int Retracted;
    void Notice(string s){
        if(String.IsNullOrEmpty(s))return;
        hard|=StopIntent.Hard(s);
        if(DraftRisk!=null)DraftRisk.Candidate(s);
    }
    public string ReviewRaw="",PrefixText="";
    // One extra greedy decoding of the observed first second, with no
    // transcript feedback. A prefix can veto but cannot authorize a command.
    void CheckPrefix(){
        var prefix=new float[Rate];
        try{
            Array.Copy(history,prefix,Rate);
            using(var lane=new Online.Lane(model)){
                lane.Feed(prefix,Rate);lane.Pump(token);PrefixText=lane.Finish(token);
            }
            Notice(PrefixText);
        }finally{Array.Clear(prefix,0,prefix.Length);}
    }
    public bool Protect;
    // Only for an already authorized write on the capture worker. Newly
    // arrived samples and GPU replies may cancel, never create a proposal.
    public void BeforeCharacter(byte[] pcm,int offset){
        token.ThrowIfCancellationRequested();
        if(pcm!=null){
            quiet.Push(pcm,offset);
            if(quiet.SilenceMs==0)Backlog=true;
        }
        if(check!=null)check.Poll();
        Halt.Unless(!Backlog&&CanRelease&&Settled(Protect),"检测到续说、撤销或校对变化，已停止。");
    }
    public bool Settled(bool grace){
        // Measure the acknowledgement window in captured audio, never
        // thread scheduling delay. Continue processing every block.
        return !grace||(OfferAt!=0&&FramesMs-OfferFrame>=550);
    }
    public bool CanRelease {
        get{return (!Learned||ActionState==1&&!Boundary.Held)&&!IncompleteCorrection && ReviewAt>0 && HaveGpu && !ProofFailed && !Veto && !Backlog && Withdrawn==0 &&
            !String.IsNullOrWhiteSpace(ReviewRaw) && Reviewed==ReviewRaw &&
            !StopIntent.Hard(Partial);}
    }
    public static bool Denied(string s){return StopIntent.Denied(s);}
    public string Reviewed="";
    public bool ProofFailed{get{return proof!=null&&proof.Failed;}}
    readonly Online.Lane live;
    Online.Lane shadow;
    readonly CancellationToken token;
    readonly Action<string,bool> update;
    readonly Quiet quiet=new Quiet();
    readonly Acoustics gate=new Acoustics();
    readonly float[] history=new float[Max];
    readonly float[] chunk=new float[5120];
    readonly bool speculative,overlapTail;
    int read,sent,attemptAt=-10000;
    string preview="";
    bool pending,stale;
    public long FirstPartial,FirstTail,DraftAt,CommitAt,LastChange;
    public int EndFrame,Probes,Revoked;
    public double LastCost,GateScore;
    public string Draft="",Result="";
    public long OfferAt;
    public int OfferFrame;
    public string Offer="";
    public int Withdrawn;
    public bool Backlog;
    public bool Done{get{return CommitAt>0;}}
    public bool Ready{get{return pending && Draft.Length!=0;}}
    public int FramesMs{get{return read/16;}}
    public int Silence{get{return quiet.SilenceMs;}}
    public int Decodes{get{return live.Decodes;}}
    public string Partial{get{return live.Text;}}
    public int Revision{get;private set;}
    public static long Now{get{return Stopwatch.GetTimestamp();}}
    public static double Ms(long d){return d*1000.0/Stopwatch.Frequency;}
    public StreamTurn(Online engine,CancellationToken cancel,Action<string,bool> sink=null,bool speculate=true,Online reviewer=null,bool reviewAtDraft=false,bool gpu=false,bool editable=false){
        if(gpu)check=new Evidence(!editable,editable);
        overlapTail=reviewAtDraft;
        Fused=reviewAtDraft&&!editable;
        Learned=Fused&&!Baseline;
        token=cancel;model=engine;update=sink;speculative=speculate;
        live=new Online.Lane(model);
        try{
            if(speculative)shadow=new Online.Lane(model);
            if(reviewer!=null)proof=new Proof(reviewer,token);
        }catch{live.Dispose();if(shadow!=null)shadow.Dispose();throw;}
    }
    void Show(string s,bool tail){
        if(s==preview&&!tail&&!stale)return;
        preview=s;stale=false;
        if(update!=null)update(s,tail);
    }
    void CatchUp(bool drain){
        if(shadow==null)shadow=new Online.Lane(model);
        do{
            int n=Math.Min(read-sent,chunk.Length);
            if(n<=0)break;
            Array.Copy(history,sent,chunk,0,n);sent+=n;
            shadow.Feed(chunk,n);shadow.Pump(token);
        }while(drain);
    }
    void OfferIfReady(){
        if(!Ready||OfferAt!=0)return;
        // A low energy proposal is not a sentence boundary. Withhold until
        // the independent near-silence detector AND learned gate agree.
        bool agreement=gate.Quiet>=10 && gate.TailQuiet>=10 && GateScore>=.80;
        bool shortcut=SpeechTail.Fast(history,read,quiet.SilenceMs,gate.TailQuiet);
        if(Learned){
            var p=proof==null?null:proof.Poll(Revision,Draft);
            bool reviewed=p!=null&&p.Generation==Revision&&!String.IsNullOrWhiteSpace(p.Text);
            string text=reviewed?p.Text:Draft;
            if(reviewed)Notice(text);
            Decide(text,reviewed);
            bool agree=reviewed&&text==Draft;
            if(!Boundary.Adaptive(history,read,text,Silence,gate.TailQuiet,gate.Quiet,
              GateScore,shortcut,HardVeto,reviewed&&ActionState==1,agree,WatchEdits))return;
            TailScore=Boundary.Prosody;
        }else if(Fused){
            if(!Boundary.Candidate(history,read,Draft,quiet.SilenceMs,gate.TailQuiet,gate.Quiet,
                   GateScore,shortcut,HardVeto))return;
            TailScore=Boundary.Prosody;
        }else if(!agreement&&!shortcut&&quiet.SilenceMs<260)return;
        // A bare preposition + target or a dangling verb is a poor place
        // to stop. Keep showing the raw text and listen for its argument.
        if(quiet.SilenceMs<500&&Regex.IsMatch(Draft,
            @"(?:的|和|然后|接着|再把|帮我|麻烦|先别|不要|请勿|写入|输入|键入|查找|搜索|点击|选择|填入|打开|展开|切换到)$|^(请|请帮我|帮我)?(在|给|到).{0,12}(窗口|窗口里|窗口中|两边|页面|输入框|文本框|搜索框)(都|分别)?$"))
            return;
        if(FirstCandidate==0)FirstCandidate=Now;
        // If a stop sounds like an internal pause, keep preparing but
        // give the next syllable a chance to revoke both ASR candidates.
        if(!Fused&&!shortcut&&quiet.SilenceMs<260){
            TailScore=Prosody.Score(history,read);
            if(TailScore<Prosody.Threshold && quiet.SilenceMs<75){Delayed++;return;}
        }
        EarlyPath=Learned?(Boundary.Path=="continuous"||Boundary.Path=="terminal"):Fused?(Boundary.Path=="prosody"||Boundary.Path=="voice"):shortcut;Notice(Draft);Offer=Draft;OfferFrame=FramesMs;OfferAt=Now;
        Show(Offer,true);
    }
    void Flush(){
        long t=Now;
        CatchUp(true);
        Draft=shadow.Finish(token,WatchEdits?5120:Learned?7680:10240);shadow.Dispose();shadow=null;
        sent=0;pending=true;Probes++;attemptAt=FramesMs;Revision++;
        DraftAt=Now;EndFrame=FramesMs;LastCost=Ms(DraftAt-t);
        if(FirstTail==0)FirstTail=DraftAt;
        Notice(Draft);
        if(Learned){PreparedCount++;Decide(Draft,false);}
        Show(Draft,false);
    }
    // No transcript, no endpoint label and no future PCM are passed here.
    public void Push(byte[] pcm,int offset){
        if(Done)throw new InvalidOperationException("已完成听写。");
        token.ThrowIfCancellationRequested();
        if(read>=Max)throw new Halt("听写过长，请分句。");
        quiet.Push(pcm,offset);
        if(Learned)Boundary.Observe(pcm,offset,FramesMs+5,Silence);
        double[] features=gate.Push(pcm,offset);
        if(features!=null)GateScore=EndpointWeights.Score(features);
        if(quiet.SilenceMs==0){
            if(DictationEnd!=null)DictationEnd.Resume();
            GateScore=0;
            if(pending){
                if(Fused)Boundary.Resume();
                ActionState=0;scoredText=null;scoredAt=-1000;
                soft=false;EarlyPath=false;IncompleteCorrection=false;
                if(FirstCandidate!=0){Retracted++;FirstCandidate=0;}
                if(OfferAt!=0){Withdrawn++;OfferAt=0;Offer="";}
                ReviewAt=ReviewRequested=ReviewStarted=ReviewReady=0;Reviewed=ReviewRaw="";Agreement=false;pending=false;stale=true;Revoked++;Revision++;Draft="";DraftAt=0;
                Show(live.Text,false);
            }
        }
        for(int i=0;i<80;i++){
            int j=offset+i*2;
            history[read+i]=chunk[i]=unchecked((short)(pcm[j]|(pcm[j+1]<<8)))/32768f;
        }
        // Start background verification before synchronous tail inference. The
        // generation used here belongs to the upcoming Flush, never a prior cut.
        bool launch=!pending&&speculative&&!Backlog&&quiet.VoiceMs>=110&&
            FramesMs+5-attemptAt>=70&&(quiet.SilenceMs>=15||
            (quiet.SilenceMs>=10&&gate.TailQuiet>=10&&GateScore>=.80));
        // Speculate on an early acoustic cue. The live stream still consumes
        // each real sample. No draft ever overrides authorization or a stop.
        if(Fused&&!launch&&!pending&&speculative&&!Backlog&&quiet.VoiceMs>=110&&
            FramesMs+5-attemptAt>=70&&quiet.SilenceMs==10&&read>=7200){
            launch=AcousticEndpoint.Score(history,read,quiet.SilenceMs-5,0)>=AcousticEndpoint.Low;
        }
        if(Learned&&WatchEdits&&!launch&&!pending&&speculative&&!Backlog&&quiet.VoiceMs>=110&&
            FramesMs+5-attemptAt>=70&&quiet.SilenceMs>=5&&Boundary.ForecastReady)
            launch=true; // prepare only, both reviews and PadReady are still mandatory
        if(Learned&&!launch&&!pending&&speculative&&!Backlog&&quiet.VoiceMs>=110&&
            FramesMs+5-attemptAt>=70&&quiet.SilenceMs>=5&&Boundary.ForecastReady&&
            Boundary.Risk<=SpeechContinuation.Speculative)launch=true;
        int generation=Revision+(launch?1:0);
        if(proof!=null)proof.Push(chunk,generation,!Backlog&&(launch||pending)&&
            ((overlapTail&&launch)||(gate.Quiet>=5&&gate.TailQuiet>=5&&quiet.SilenceMs>=5)||OfferAt!=0),pending?Draft:null);
        if(check!=null)check.Observe(pcm,offset,FramesMs+5,quiet.Started,quiet.SilenceMs,generation,pending);
        live.Feed(chunk,Hop);read+=Hop;
        if(live.Pump(token)){
            LastChange=Now;
            Notice(live.Text);
            if(live.Text.Length>0&&FirstPartial==0)FirstPartial=LastChange;
            if(!pending)Show(live.Text,false);
        }
        if(proof!=null&&read==Rate)CheckPrefix();
        if(!quiet.Started&&FramesMs>=5500)throw new Halt("没有检测到人声。");
        if(!pending&&speculative&&!Backlog){
            if(launch)Flush();
            else CatchUp(false);
        }
        if(check!=null)check.Poll();
        if(!Backlog)OfferIfReady();
        if(proof!=null){
            var reply=proof.Poll(Revision,pending?Draft:null);
            if(reply!=null&&reply.Generation==Revision&&ReviewAt==0&&OfferAt!=0&&pending){
                token.ThrowIfCancellationRequested();
                ReviewRaw=reply.Text;
                Notice(reply.Text);
                soft=Denied(reply.Text)||Denied(Draft);
                ReviewRequested=reply.Requested;ReviewStarted=reply.Started;ReviewReady=reply.At;Agreement=reply.Agreed;
                Reviewed=Proof.Choose(Draft,reply.Text);
                Decide(reply.Text,true);
                IncompleteCorrection=Fused&&!Learned&&Reviewed!=Draft&&SemanticEndpoint.Score(Reviewed)<SemanticEndpoint.Threshold;
                ReviewAt=Now;
                if(Reviewed!=Draft)Show(Reviewed,true);
            }
        }
        if(DraftRisk!=null)DraftRisk.Flag(Veto);
        // This boundary ends dictation only. The user reviews the editable
        // draft separately. No ASR decision authorizes a click or keystroke.
        bool protecting=Protect&&OfferAt!=0&&FramesMs-OfferFrame<600;
        if(!protecting&&!Backlog&&quiet.Started&&quiet.VoiceMs>=110&&
           (DictationEnd!=null ? DictationEnd.TrySeal(quiet.SilenceMs) :
            quiet.SilenceMs>=(WatchEdits?1050:700))){
            if(!pending)Flush();
            Result=ReviewAt==0?Draft:Reviewed;
            if(Result.Length==0||(ReviewAt==0&&live.Text.Length>0&&live.Text!=Result)){
                string confirmed=live.Finish(token);
                if(DraftRisk!=null)DraftRisk.Candidate(confirmed);
                if(confirmed.Length>0)Result=Proof.Choose(Result,confirmed);
            }
            if(check!=null&&check.CorrectionRevision==Revision&&check.Correction.Length>0){
                // Only the 700ms user-editable path reads full GPU corrections.
                if(DraftRisk!=null)DraftRisk.Candidate(check.Correction);
                string corrected=Proof.Choose(Result,check.Correction);
                if(!Veto||StopIntent.Denied(corrected))Result=corrected;
            }
            if(DraftRisk!=null){
                DraftRisk.Flag(proof==null||proof.Failed||ReviewAt==0||
                                 String.IsNullOrWhiteSpace(ReviewRaw));
                DraftRisk.Candidate(Result);
            }
            CommitAt=Now;
        }
    }
    public void Dispose(){
        if(check!=null)check.Dispose();if(proof!=null)proof.Dispose();live.Dispose();if(shadow!=null)shadow.Dispose();
        Array.Clear(history,0,history.Length);Array.Clear(chunk,0,chunk.Length);
    }
}
}
