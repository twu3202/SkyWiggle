using System;
namespace Wiggle {
// Causal boundary candidate. No action, transcript replacement, or access to
// future samples. Only StreamTurn can combine this with the mandatory proofs.
internal sealed class Endpoint {
    public double Acoustic,Semantic,Prosody=-1;
    public double Risk=1,MinRisk=1;
    public int Updates,VoicedUpdates,FirstLow,FirstBalanced,Recoveries;
    public bool ForecastReady;
    readonly SpeechContinuation forecast=new SpeechContinuation();
    // Called on every observed frame, including speech, before the first
    // draft exists. No ASR text or endpoint annotation reaches the GRU.
    public void Observe(byte[] pcm,int off,int elapsed,int silence){
        Risk=forecast.Push(pcm,off);
        Updates++;
        if(silence==0)VoicedUpdates++;
        ForecastReady=forecast.Ready;
        if(!ForecastReady)return;
        MinRisk=Math.Min(MinRisk,Risk);
        if(Risk<=SpeechContinuation.Speculative&&FirstLow==0)FirstLow=elapsed;
        if(Risk<=SpeechContinuation.Balanced&&FirstBalanced==0)FirstBalanced=elapsed;
    }
    public bool Adaptive(float[] h,int n,string text,int silence,int tail,int near,
                           double classic,bool fast,bool deny,bool approved,bool agree,bool reversible){
        if(text!=last){Semantic=SemanticEndpoint.Score(text);last=text;}
        if(deny&&silence>=15){Path="negative";Held=false;return true;}
        if(!ForecastReady||silence<10)return false;
        if(silence<=250)Acoustic=AcousticEndpoint.Score(h,n,silence,tail);
        bool floor=tail>=5&&(near>=5||fast);
        if(floor&&Prosody<0&&n>=7200)Prosody=TurnProsody.Score(h,n);
        bool weak=Semantic<SemanticEndpoint.Threshold;
        bool pause=Prosody>=0&&Prosody<TurnProsody.Low;
        bool soft=weak||pause;
        if(soft&&!Held){
            Held=true;Ambiguous++;Path=weak?"incomplete":"listen";
        }
        // A questionable draft may now become eligible only with a later
        // reviewed transcript, low continuation risk and independent support.
        bool floorOk=AtFloor(h,n,silence,tail);
        if(!approved||!floorOk){Suppressed++;return false;}
        bool end=Risk<=SpeechContinuation.Balanced;
        bool stronglyEnded=Risk<=SpeechContinuation.Conservative;
        bool fastEvidence=floor&&(fast||classic>=.80||near>=10);
        // Only a transaction in a fresh, process-owned EDIT can take this
        // risk. Ordinary actions cannot be undone on later disconfirmation.
        if(reversible&&fastEvidence&&Risk<=.50&&Acoustic>=AcousticEndpoint.Low){
            if(Held)Recoveries++;
            Held=false;Path="provisional";return true;
        }
        // Silence from one threshold does not settle an incomplete clause.
        // If the prosodic signal has not reached a reliable floor yet, keep
        // following the unpadded stream. A new syllable retires the draft.
        if(!reversible&&Prosody<0&&(weak||Risk>.10)){Suppressed++;return false;}
        if(!soft && ((fastEvidence&&Risk<=.50) ||
           (end&&Acoustic>=AcousticEndpoint.Low&&silence>=20))){
            if(Held)Recoveries++;
            Held=false;Path=fastEvidence?"terminal":"continuous";return true;
        }
        // Marked hesitation keeps the proposed action retractable. Even
        // strong silence cannot bypass the action head or a hard veto.
        bool supported=agree || (Acoustic>=AcousticEndpoint.Medium && !weak);
        // A falling sentence and a comma can share exactly the same words.
        // Reserve a longer listening interval only for an ambiguous inflection.
        int required=pause?(reversible?110:300):weak?65:30;
        if(silence>=required&&supported&&
           (stronglyEnded || (end&&silence>=100) || (Risk<=.30&&silence>=180&&agree))){
            if(Held)Recoveries++;
            Held=false;Path=soft?"recovered":"sustained";return true;
        }
        Suppressed++;return false;
    }
    public static void Warm(){
        var h=new float[9600];
        for(int i=0;i<8800;i++)h[i]=.05f*(float)Math.Sin(.07*i);
        var gate=new Endpoint();
        gate.Candidate(h,h.Length,"输入示例",50,20,20,.95,true,false);
        gate.Resume();
        var b=new byte[160];
        gate.Observe(b,0,5,0);
        ActionDecision.Predict("输入","输入示例","",30,true);
        StopIntent.Denied("请先别写入");
        SpeechTail.Fast(h,h.Length,50,20);
    }
    // A low RMS can occur while the last syllable is still decaying.
    // Permit the noisy-room path only when recent energy has become
    // stationary or a sustained pause is established.
    static bool AtFloor(float[] h,int n,int silence,int tail){
        if(tail>=5||silence>=80)return true;
        if(silence<40||n<640)return false;
        double min=double.MaxValue,max=0;
        for(int i=n-640;i<n;i+=160){
            double sum=0,sq=0;
            for(int j=i;j<i+160;j++){double v=h[j];sum+=v;sq+=v*v;}
            double e=Math.Max(0,sq-sum*sum/160);
            min=Math.Min(min,e);max=Math.Max(max,e);
        }
        return max<=min*3+1e-9;
    }
    public int Ambiguous,Resumed,Suppressed;
    public string Path="pending";
    public bool Held;
    int prior;
    string last;
    public void Resume(){
        if(Held)Resumed++;
        Acoustic=Semantic=0;Prosody=-1;Held=false;last=null;prior=0;Path="pending";
    }
    public bool Candidate(float[] h,int n,string text,int silence,int tail,int near,
                          double classic,bool fast,bool deny){
        if(text!=last){Semantic=SemanticEndpoint.Score(text);last=text;}
        if(silence<10)return false;
        if(deny&&silence>=25){Path="negative";return true;}
        if(silence<=250)Acoustic=AcousticEndpoint.Score(h,n,silence,tail);
        // Once the envelope reaches its near-zero floor we can use the
        // pitch/energy model. A short, isolated zero is not a terminal cue.
        bool floor=tail>=5&&(near>=5||fast);
        if(floor&&Prosody<0&&n>=7200){
            Prosody=TurnProsody.Score(h,n);
            if(Prosody<TurnProsody.Low){Held=true;Ambiguous++;Path="listen";}
        }
        bool complete=Semantic>=SemanticEndpoint.Threshold;
        // A likely continuation stays reversible until actual speech resumes.
        // No timeout here may convert an uncertain pause into an automatic edit.
        if(!complete&&!Held){
            // Silence cannot rescue an incomplete semantic hypothesis.
            // Keep the draft editable, or retire it if the voice resumes.
            Held=true;Ambiguous++;Path="incomplete";
        }
        if(Held){Suppressed++;return false;}
        if(floor&&complete&&Prosody>=.55&&(classic>=.80||fast&&Prosody>=TurnProsody.High)){
            Path="prosody";return true;
        }
        if(floor&&tail>=15&&complete&&Prosody>=.50&&(classic>=.80||fast)){
            Path="quiet";return true;
        }
        // RMS-based evidence for noisy recordings. Require a second hop when
        // no near-zero tail was observed. A low score alone never commits.
        bool candidate=Acoustic>=AcousticEndpoint.Medium&&complete;
        prior=candidate?prior+1:0;
        if(prior>=2&&silence>=25&&AtFloor(h,n,silence,tail)&&(near>0||silence>=40)){
            Path="voice";return true;
        }
        if(Acoustic>=AcousticEndpoint.High&&silence>=55&&AtFloor(h,n,silence,tail)){
            Path="strong";return true;
        }
        if(silence>=200){Path="quiet200";return true;}
        return false;
    }
}
}
