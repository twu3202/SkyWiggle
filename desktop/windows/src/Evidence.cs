using System;
using System.Collections.Generic;
using System.Threading;
using System.Text.RegularExpressions;
namespace Wiggle {
// Only observed samples reach the GPU. Decisions poll a per-utterance
// mailbox. A stale completion has no way to reach the next utterance.
internal sealed class Evidence : IDisposable {
    readonly byte[] pcm=new byte[16*32000];
    readonly bool required,edit;
    GpuTicket active;
    int onset=-1,next=0,lastEnd=0,lastFinal=-1,retryAfter;
    public int Requests,Replies,Rejected;
    public long FirstAt,LastAt;
    public string First="",Latest="",Correction="";
    public int CorrectionRevision;
    public bool Veto,Uncertain,Failed;
    public bool Ready{get{return !required||(!Failed&&Gpu.Online&&FirstAt!=0);}}
    public string Status{get{return Failed?"GPU 校对失败":!required?"可编辑草稿":
        Veto?"GPU 检出否定或取消":Uncertain?"GPU 语义待确认":!Ready?"等待 GPU 校对":"GPU 已复核";}}
    public Evidence(bool mandatory,bool editing){required=mandatory;edit=editing;}
    public void Observe(byte[] data,int offset,int elapsed,bool started,int silence,int revision,bool candidate){
        Buffer.BlockCopy(data,offset,pcm,elapsed*32-160,160);
        if(!started)return;
        if(onset<0){onset=Math.Max(0,elapsed-40);next=onset+620;}
        Poll();
        if(active!=null||Failed||elapsed<retryAfter)return;
        if(!Gpu.Online){if(required)Failed=true;return;}
        // The full-turn candidate is only for a user-editable draft. It may
        // never silently replace the literal of a pre-authorized action.
        bool final=edit&&candidate&&silence>=85&&elapsed<=4000&&revision!=lastFinal;
        if(!final&&elapsed<next&&!(Requests==0&&candidate&&silence>=25&&elapsed-onset>=490))return;
        if(!final&&Requests>0&&silence>=100)return;
        int begin=final?0:Math.Max(Math.Max(0,onset-150),elapsed-3950);
        if(elapsed-begin<250)return;
        active=Gpu.Submit(pcm,begin,elapsed,final?revision:-1);
        if(active==null){
            // A slow GPU cannot make the capture loop repeatedly copy the
            // entire growing utterance. Retry only a newer prefix.
            retryAfter=elapsed+80;
            if(required&&!Gpu.Online)Failed=true;
            return;
        }
        Requests++;lastEnd=elapsed;
        if(final)lastFinal=revision;
        next=lastEnd+460;
    }
    public void Poll(){
        var q=active;
        if(q==null)return;
        if(q.Fault||StreamTurn.Ms(StreamTurn.Now-q.Sent)>3000){
            q.Abandoned=true;Failed=true;active=null;return;
        }
        if(!q.Done)return;
        active=null;Replies++;
        string text=Regex.Replace(q.Text??"",@"[\s。！？，、,.!？?]+$","").Trim();
        bool usable=text.Length>0&&text.Length<=100&&Regex.IsMatch(text,@"[\u4e00-\u9fffa-zA-Z0-9]");
        if(usable){
            if(FirstAt==0){First=text;FirstAt=q.Received;}
            LastAt=q.Received;Latest=text;
            Veto|=StopIntent.Hard(text);
            // Explicit negatives stay latched. Weak intent from a partial
            // can be revised by a longer prefix containing the same audio.
            if(q.Begin<=onset||StopIntent.Denied(text))Uncertain=StopIntent.Denied(text)&&!Veto;
            if(q.Generation>=0){Correction=text;CorrectionRevision=q.Generation;}
        }else Rejected++;
    }
    public void Dispose(){
        if(active!=null)active.Abandoned=true;
        active=null;Array.Clear(pcm,0,pcm.Length);
    }
}
}
