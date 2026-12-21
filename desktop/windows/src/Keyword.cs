using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Wiggle {
// One snapshot per Push. Confidence is a match score, not a calibrated probability.
// Complete is an acoustic observation only. It does not authorize any action.
internal sealed class KeywordResult {
    public string Text;
    public double Confidence,Progress,QuietMs,Distance,Margin;
    // Rejected can clear on a later block. Veto is sticky for this stream.
    public bool Active,Rejected,Complete,Veto;
}

internal sealed class Keyword {
    internal sealed class Pattern {
        public string Text,Key;
        public bool Reject;
        public float[][] Frames;
    }
    readonly List<Pattern> patterns=new List<Pattern>();
    const int Magic=0x314b5753,MaxPatterns=512,MaxFrames=600;
    public int Count {get{return patterns.Count;}}

    static string Intent(string text){
        switch(text){
            case "向下滚动":case "往下滚动":case "下一页":return "向下滚动";
            case "向上滚动":case "往上滚动":case "上一页":return "向上滚动";
            default:return text;
        }
    }
    void Register(string text,bool reject,float[][] frames){
        if(string.IsNullOrWhiteSpace(text) || text.Length>96 || frames.Length<6 ||
           frames.Length>MaxFrames || patterns.Count>=MaxPatterns)
            throw new InvalidDataException("Invalid keyword template, duration or count");
        foreach(string stop in new[]{"不","别","勿","停","取消","等一下","等等","稍等","算了","放弃"})
            if(text.Contains(stop))reject=true;
        patterns.Add(new Pattern{Text=text,Key=Intent(text),Reject=reject,Frames=frames});
    }
    public void Add(string text,byte[] pcm,bool reject=false){
        if(pcm==null || (pcm.Length&1)!=0 || pcm.Length>320000)
            throw new ArgumentException("Expected up to 10 s of mono signed PCM16 at 16000 Hz");
        var front=new KeywordAudio();
        var rows=new List<float[]>();
        for(int i=0;i<pcm.Length;i+=160){
            float[] row=front.Step(pcm,i,Math.Min(160,pcm.Length-i));
            if(row!=null)rows.Add(row);
        }
        Register(text,reject,rows.ToArray());
    }
    // Pattern data are immutable. A new stream takes a snapshot for one utterance.
    public KeywordStream Start(){
        if(patterns.Count==0)throw new InvalidOperationException("No keyword templates");
        return new KeywordStream(patterns.ToArray());
    }
    public void Save(string path){
        using(var writer=new BinaryWriter(File.Create(path),Encoding.UTF8)){
            writer.Write(Magic);writer.Write(patterns.Count);
            foreach(var p in patterns){
                writer.Write(p.Text);writer.Write(p.Reject);writer.Write(p.Frames.Length);
                foreach(var row in p.Frames)foreach(float v in row)writer.Write(v);
            }
        }
    }
    public static Keyword Load(string path){
        var model=new Keyword();
        using(var reader=new BinaryReader(File.OpenRead(path),Encoding.UTF8)){
            if(reader.BaseStream.Length>24000000 || reader.ReadInt32()!=Magic)
                throw new InvalidDataException("Unknown keyword model");
            int n=reader.ReadInt32();
            if(n<=0 || n>MaxPatterns)throw new InvalidDataException("Invalid keyword count");
            for(int i=0;i<n;i++){
                string text=reader.ReadString();bool reject=reader.ReadBoolean();int m=reader.ReadInt32();
                if(m<6 || m>MaxFrames)throw new InvalidDataException("Invalid keyword length");
                var frames=new float[m][];
                for(int j=0;j<m;j++){
                    var row=frames[j]=new float[KeywordAudio.Dim];
                    for(int k=0;k<row.Length;k++){
                        float v=reader.ReadSingle();
                        if(!(v>=-1.001f && v<=1.001f))throw new InvalidDataException("Invalid coefficient");
                        row[k]=v;
                    }
                }
                model.Register(text,reject,frames);
            }
            if(reader.BaseStream.Position!=reader.BaseStream.Length)
                throw new InvalidDataException("Trailing keyword data");
        }
        return model;
    }
}

// Causal analysis: 5 ms energy gate, 20 ms trailing Hann window, 10 ms feature hop.
// No centering, utterance normalization, lookahead or audio device dependency.
internal sealed class KeywordAudio {
    const int N=512,Window=320,Bands=26;
    internal const int Dim=15;
    static readonly double[] win=new double[Window],cos=new double[N/2],sin=new double[N/2];
    static readonly int[] rev=new int[N],edge=new int[Bands+2];
    static readonly double[] dct=new double[Bands*(Dim-1)];
    readonly double[] samples=new double[Window],real=new double[N],imag=new double[N],mel=new double[Bands];
    double peak,noise;
    int blocks,voiced;
    public int QuietMs;
    public bool Active {get{return voiced>0;}}

    static KeywordAudio(){
        for(int i=0;i<Window;i++)win[i]=.5-.5*Math.Cos(2*Math.PI*i/(Window-1));
        for(int i=0;i<N/2;i++){
            cos[i]=Math.Cos(2*Math.PI*i/N);sin[i]=-Math.Sin(2*Math.PI*i/N);
        }
        for(int i=0;i<N;i++)rev[i]=(rev[i>>1]>>1)|((i&1)*(N/2));
        for(int i=0;i<edge.Length;i++){
            double hz=790*Math.Pow(8200.0/790,i/(Bands+1.0))-700;
            edge[i]=(int)Math.Round(hz*N/16000);
        }
        for(int k=0;k<Dim-1;k++)for(int i=0;i<Bands;i++)
            dct[k*Bands+i]=Math.Cos(Math.PI*(i+.5)*(k+1)/Bands)*Math.Sqrt(2.0/Bands);
    }
    internal float[] Step(byte[] pcm,int offset,int count){
        Array.Copy(samples,80,samples,0,Window-80);
        double energy=0,sum=0;
        for(int j=0;j<80;j++){
            int i=offset+2*j;
            double s=2*j<count?(short)(pcm[i]|(pcm[i+1]<<8)):0;
            samples[Window-80+j]=s;sum+=s;energy+=s*s;
        }
        double rms=Math.Sqrt(Math.Max(0,energy/80-sum*sum/6400));
        blocks++;
        // Prefer a real quiet lead-in. A clipped recording may begin with
        // strong speech, which should not become its own noise estimate.
        if(blocks==1)noise=rms>300?12:rms;
        if(!Active && rms<noise)noise=rms;
        double threshold=Math.Max(30,Math.Max(noise*(Active?1.55:2.1),peak*.009));
        if(rms<threshold){
            if(!Active)noise=.92*noise+.08*rms;
            else QuietMs+=5;
            return null;
        }
        peak=Math.Max(peak,rms);QuietMs=0;
        if((++voiced&1)!=0)return null;
        for(int i=0;i<N;i++){
            real[rev[i]]=i<Window?samples[i]*win[i]:0;
            imag[i]=0;
        }
        for(int h=1;h<N;h*=2){
            int step=N/(2*h);
            for(int i=0;i<N;i+=2*h)for(int j=0;j<h;j++){
                int a=i+j,b=a+h,k=j*step;
                double r=cos[k]*real[b]-sin[k]*imag[b],v=cos[k]*imag[b]+sin[k]*real[b];
                real[b]=real[a]-r;imag[b]=imag[a]-v;real[a]+=r;imag[a]+=v;
            }
        }
        double floor=noise*noise*120;
        for(int i=0;i<=N/2;i++)real[i]=Math.Max(0,real[i]*real[i]+imag[i]*imag[i]-floor);
        double max=1;
        for(int i=0;i<Bands;i++){
            int left=edge[i],mid=edge[i+1],right=edge[i+2];
            double e=0;
            for(int j=left;j<mid;j++)e+=real[j]*(j-left)/(mid-left);
            for(int j=mid;j<right;j++)e+=real[j]*(right-j)/(right-mid);
            mel[i]=e/(right-left);max=Math.Max(max,mel[i]);
        }
        for(int i=0;i<Bands;i++)mel[i]=Math.Log(mel[i]+.002*max);
        var row=new float[Dim];
        // Unit length makes cosine cost gain invariant. A bias term limits the
        // influence of nearly flat spectra on unvoiced consonants.
        row[Dim-1]=2;double norm=4;
        for(int k=0;k<Dim-1;k++){
            double value=0;
            for(int i=0;i<Bands;i++)value+=dct[k*Bands+i]*mel[i];
            row[k]=(float)value;norm+=value*value;
        }
        float scale=(float)(1/Math.Sqrt(norm));
        for(int k=0;k<Dim;k++)row[k]*=scale;
        return row;
    }
}

internal sealed class KeywordStream {
    // A row of open-ended DTW per recording. Each input frame can stay,
    // advance one, or skip one template frame. Bound both tempo and memory.
    sealed class Track {
        public readonly Keyword.Pattern Pattern;
        double[] old,next;
        public double Cost=2,Progress;
        public Track(Keyword.Pattern p){
            Pattern=p;old=new double[p.Frames.Length+1];next=new double[old.Length];
            for(int i=1;i<old.Length;i++)old[i]=1e6;
        }
        public void Step(float[] x,int t){
            double best=1e6;int at=0;
            int lo=Math.Max(1,(t-4)/2),hi=Math.Min(old.Length-1,2*t);
            next[0]=1e6;
            for(int j=1;j<lo && j<next.Length;j++)next[j]=1e6;
            for(int j=lo;j<=hi;j++){
                var y=Pattern.Frames[j-1];
                double dot=0;
                for(int k=0;k<KeywordAudio.Dim;k++)dot+=x[k]*y[k];
                double prev=Math.Min(old[j-1],old[j]+.035);
                if(j>=2)prev=Math.Min(prev,old[j-2]+.035);
                double value=prev+Math.Max(0,1-dot);
                next[j]=value;
                if(value<best){best=value;at=j;}
            }
            for(int j=hi+1;j<next.Length && j<=hi+2;j++)next[j]=1e6;
            var swap=old;old=next;next=swap;
            Cost=Math.Min(2,best/t);Progress=(double)at/Pattern.Frames.Length;
        }
    }
    readonly Track[] tracks;
    readonly KeywordAudio front=new KeywordAudio();
    readonly byte[] pending=new byte[160];
    int filled,frames,stable;
    string key;
    bool veto;
    Track winner;
    double margin,confidence;
    internal KeywordStream(Keyword.Pattern[] patterns){
        tracks=Array.ConvertAll(patterns,p=>new Track(p));
    }
    void Step(byte[] pcm,int offset){
        if(veto)return;
        int gap=front.QuietMs;
        float[] row=front.Step(pcm,offset,160);
        // Speech restarting after a completed word invalidates the short-command
        // path. Leave a new clause, hesitation or correction to the full ASR.
        if(front.QuietMs==0 && (gap>=300 || (gap>=80 && winner!=null && winner.Progress>=.94))){
            veto=true;return;
        }
        if(row==null)return;
        if(++frames>650){veto=true;return;}
        winner=null;
        foreach(var track in tracks){
            track.Step(row,frames);
            if(winner==null || track.Cost<winner.Cost)winner=track;
        }
        var p=winner.Pattern;
        stable=p.Key==key?stable+1:1;key=p.Key;
        double other=2;
        foreach(var track in tracks)
            if(track.Pattern.Reject!=p.Reject || (!p.Reject && track.Pattern.Key!=key))
                other=Math.Min(other,track.Cost);
        margin=Math.Max(0,other-winner.Cost);
        confidence=Math.Max(0,1-winner.Cost/.34)*Math.Min(1,margin/.035);
        if(p.Reject && frames>=15 && stable>=3 && winner.Progress>=.55 &&
           winner.Cost<.18 && margin>=.018)veto=true;
    }
    public KeywordResult Push(byte[] pcm){return Push(pcm,0,pcm.Length);}
    public KeywordResult Push(byte[] pcm,int offset,int count){
        if(pcm==null || offset<0 || count<0 || count>pcm.Length-offset)
            throw new ArgumentException("Invalid PCM block");
        while(count>0){
            if(filled==0 && count>=160){Step(pcm,offset);offset+=160;count-=160;continue;}
            int n=Math.Min(count,160-filled);
            Buffer.BlockCopy(pcm,offset,pending,filled,n);
            offset+=n;count-=n;filled+=n;
            if(filled==160){Step(pending,0);filled=0;}
        }
        var r=new KeywordResult{Active=front.Active,QuietMs=front.QuietMs,Rejected=veto,Veto=veto,
            Distance=winner==null?2:winner.Cost,Progress=winner==null?0:winner.Progress,
            Margin=margin,Confidence=confidence};
        if(veto || winner==null || !front.Active)return r;
        bool blocked=winner.Pattern.Reject || winner.Cost>.21 || margin<.009;
        if(!blocked && frames>=15 && stable>=2 && r.Progress>=.25 && confidence>=.19){
            r.Text=winner.Pattern.Text;
            r.Complete=r.Progress>=.965 && front.QuietMs>=10 && stable>=3 &&
                winner.Cost<=.16 && margin>=.016 && confidence>=.33;
        }
        if(winner.Pattern.Reject || (front.QuietMs>=180 && !r.Complete)){
            r.Text=null;r.Rejected=true;
        }
        return r;
    }
}
}
