using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
namespace Wiggle {
// The only write that may be undone is to this turn's own private EDIT.
// No caller-supplied target handle and no generic undo command.
internal sealed class EditTransaction {
    readonly PadLease lease;
    readonly Func<Func<bool>,bool> dispatch;
    static readonly Regex Write=new Regex(@"^(?:请|帮我|请帮我)?(?:输入|填入|写入)([一-鿿a-zA-Z0-9 ]{1,32})$");
    public long AppliedAt,ReturnedAt,ResumedAt;
    public int ApplyFrame,ReturnFrame,Decision=-1,Revision;
    int speaking;
    public long AcousticAt;
    public double Risk;
    public bool Lost,Sealed;
    public CancellationToken Watch;
    public Func<bool> Authorized;
    public bool Active{get{return !Watch.IsCancellationRequested&&(Authorized==null||Authorized());}}
    public string Reason="empty";
    string accepted,previous,gpu,partialAtWrite;
    bool priorReview;
    public EditTransaction(PadLease pad,Func<Func<bool>,bool> ui){
        lease=pad;dispatch=ui;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetWindowText(IntPtr h,StringBuilder buf,int n);
    bool Readback(string value){
        var data=new StringBuilder(64);
        return lease.Field.IsHandleCreated &&
            GetWindowText(lease.Field.Handle,data,data.Capacity)==value.Length&&data.ToString()==value;
    }
    public void Step(StreamTurn t,bool drained){
        if(Lost||Sealed||ReturnedAt!=0)return;
        if(AppliedAt==0){
            if(!drained||!t.PadReady||!t.Learned||!t.CanRelease||t.ActionState!=1||t.Protect&&!t.Settled(true))return;
            var m=Write.Match(t.ReviewRaw);
            if(!m.Success||StopIntent.Denied(t.ReviewRaw))return;
            string value=m.Groups[1].Value;
            accepted=t.ReviewRaw;partialAtWrite=t.Partial;
            if(!dispatch(()=>Active&&lease.Apply(value)&&Readback(value)&&lease.Owned)){
                Lost=true;Reason="takeover";return;
            }
            AppliedAt=StreamTurn.Now;ApplyFrame=t.FramesMs;Revision=t.Revision;Reason="applied";
            return;
        }
        bool resumed=t.Revision!=Revision;
        if(resumed&&ResumedAt==0)ResumedAt=StreamTurn.Now;
        bool newlyConfirmed=false;
        if(resumed&&AcousticAt==0){
            speaking=t.Silence==0?speaking+5:0;
            if(speaking>=25&&t.Boundary.ForecastReady&&t.Boundary.Risk>=.50){
                AcousticAt=StreamTurn.Now;newlyConfirmed=true;
            }
        }
        bool reviewed=t.ReviewAt!=0;
        string current=reviewed?t.ReviewRaw:t.Ready?t.Draft:t.Partial;
        if(!t.Veto&&!t.ProofFailed&&!newlyConfirmed){
            if(!resumed&&t.LatestGpu==gpu)return;
            if(previous==current&&gpu==t.LatestGpu&&priorReview==reviewed)return;
        }
        previous=current;gpu=t.LatestGpu;priorReview=reviewed;
        Decision=ActionDecision.Predict(accepted,current,gpu,t.Silence,reviewed,out Risk);
        // Resuming the live decoder can reveal text it already held when we
        // wrote. A short impulse alone must not turn that stale text into a veto.
        bool changed=resumed&&AcousticAt!=0&&current!=partialAtWrite&&!String.IsNullOrWhiteSpace(current)&&
                     !accepted.StartsWith(current,StringComparison.Ordinal);
        bool learned=Decision==2&&((changed&&(reviewed||StopIntent.Denied(current)))||t.Veto||StopIntent.Denied(gpu));
        if(!learned&&!t.Veto&&!t.ProofFailed)return;
        if(!dispatch(()=>Active&&lease.Owned&&lease.Retract()&&Readback(""))){
            Lost=true;Reason="takeover";return;
        }
        ReturnedAt=StreamTurn.Now;ReturnFrame=t.FramesMs;
        Reason=learned?"model":"veto";
    }
    public void Close(){
        if(!Sealed){
            Sealed=true;
            dispatch(()=>{lease.Seal();return true;});
        }
    }
}
}
