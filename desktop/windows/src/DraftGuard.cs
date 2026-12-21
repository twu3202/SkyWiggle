using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Wiggle {
// A turn can propose text immediately. Only a continuous quiet interval can
// seal it, and only after the last frame of the last accepted packet.
internal sealed class DictationEnd {
    internal const int ManualMs=700, QuietMs=1600;
    readonly object sync=new object();
    int pending;
    bool sealedTurn, offered, requested;
    internal bool EndOfPacket;
    internal Action<bool> Availability;
    // Only end listening. Never grant permission to send any action.
    internal bool RequestFinish(){
        lock(sync){
            if(!offered||requested||sealedTurn)return false;
            requested=true;
            return true;
        }
    }
    internal void Resume(){
        lock(sync){
            requested=false;
            Notify(false);
        }
    }
    void Notify(bool value){
        if(offered==value)return;
        offered=value;
        var show=Availability;
        if(show!=null)show(value);
    }
    internal bool Enqueue(Func<bool> add){
        lock(sync){
            if(sealedTurn)return true; // outside the explicit capture boundary
            if(!add())return false;
            ++pending;
            return true;
        }
    }
    internal void BeginPacket(){
        lock(sync){
            if(pending<1||sealedTurn)throw new InvalidOperationException("audio packet order");
            --pending;
            EndOfPacket=false;
        }
    }
    internal bool TrySeal(int silenceMs){
        lock(sync){
            if(sealedTurn)return false;
            if(silenceMs<ManualMs){
                requested=false;
                Notify(false);
                return false;
            }
            if(!EndOfPacket||pending!=0)return false;
            if(!requested&&silenceMs<QuietMs){
                Notify(true);
                return false;
            }
            sealedTurn=true;
            Notify(false);
            return true;
        }
    }
}

// One-way latch per turn. A revised positive cannot cancel a previous veto.
// No audio or transcripts cross the proof-worker thread boundary here.
internal sealed class DraftEvidence {
    internal readonly DictationEnd End=new DictationEnd();
    int blocked;
    public bool Blocked {get{return Volatile.Read(ref blocked)!=0;}}
    public void Flag(bool veto){if(veto)Interlocked.Exchange(ref blocked,1);}
    public void Candidate(string text){
        if(String.IsNullOrWhiteSpace(text)||Blocked)return;
        var compact=Regex.Replace(text,@"\s+","");
        Flag(StopIntent.Denied(compact)||Regex.IsMatch(compact,@"改口|说错|换成|改为|改成|重新说|作废|撤回|撤销|取消|算了"));
    }
}

// UI thread only. Keep all unapproved versions of the last spoken draft
// through undo/redo and IME cancellation. A fresh accepted dictation can
// approve the same words. A real manual correction can be used as typed.
internal sealed class DraftGuard {
    public const string Message="语音稿已锁定。请修改文字或重新听写，未执行。";
    public bool Blocked {get;private set;}
    readonly HashSet<string> held=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    bool spoken;
    static string Key(string text){
        var b=new StringBuilder();
        string s=text??"";
        try{s=s.Normalize(NormalizationForm.FormKC);}
        catch(ArgumentException){return s;} // Incomplete IME surrogate pair.
        foreach(char c in s)
            if(!Char.IsWhiteSpace(c)&&!Char.IsPunctuation(c)&&
               Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format)b.Append(c);
        return b.ToString();
    }
    public void Begin(string before){
        held.Clear();
        Hold(before);
    }
    public void Hold(string text){
        spoken=true;
        string k=Key(text);
        if(k.Length>0)held.Add(k);
        Blocked=k.Length>0;
    }
    public void Finish(string text,DraftEvidence evidence){
        Hold(text);
        if(evidence!=null&&!evidence.Blocked){
            held.Remove(Key(text));
            Blocked=false;
        }
    }
    public void Stop(string text){
        if(spoken)Hold(text);
    }
    public void Edit(string text){
        Blocked=held.Contains(Key(text));
        if(!Blocked)spoken=false;
    }
    public bool Refuse(string text){
        return Blocked||held.Contains(Key(text));
    }
}
}
