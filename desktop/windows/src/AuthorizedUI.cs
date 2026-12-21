using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Bitmap=System.Drawing.Bitmap;

namespace Wiggle {
internal sealed partial class Panel {
    void InitAuthorized(){
        UI<Button>("PadRun").Click+=(s,e)=>RunPad();
        UI<Button>("SpokenRun").Click+=(s,e)=>SpokenOnce();
    }

    // Per-authorization state. Only the audio worker calls Sample, synchronously
    // after Push. The vision worker sees an immutable goal and can only propose.
    sealed class SpokenWrite {
        readonly DesktopActions actions;
        readonly Target target;
        readonly CancellationToken token;
        readonly uint baseline;
        readonly bool automatic,grace;
        Bitmap frame;
        Task<Move> proposal;
        string draft,planned,proof,partial;
        bool retired;
        int revision;
        long draftAt;
        static readonly Regex CommandForm=new Regex(
            @"\A(?:请帮我|请|帮我)?(?:在(?:当前|这个|所选)窗口[里中]?)?(?:输入|写入|填入)(?<value>[一-鿿a-zA-Z0-9 ]{1,32})\z");
        static readonly Regex Unsafe=new Regex(
            @"改|换|错|重来|重说|重新|重输|重写|更正|修正|还是|其实|算啦|等|撤|打断|取消|放弃|先|然后|接着|再|同时|并且|另外|两个|所有|两边|但是|不过|可是|回车|快捷|按键|按下|点击|打开|关闭|启动|执行|复制|粘贴|提交|保存|发送|发布|删除|清空|付款|支付|购买|密码|口令|密钥|验证码|卡号|账号|登录|授权|转账|终端|cancel|stop|abort|never|undo|instead|wait|donot|dont|not|nope|enter|return|ctrl|alt|shift|escape|launch|run|token|secret|login|passwd|password",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static void Safe(string s){
            if(String.IsNullOrEmpty(s))return;
            string compact=s.Replace(" ","");
            Halt.Unless(!StopIntent.Hard(compact)&&!Unsafe.IsMatch(compact),"检测到风险、否定或改口，已停止。");
        }
        static List<Objective> Parse(string text,string title){
            Safe(text);
            Halt.Unless(!String.IsNullOrWhiteSpace(text)&&!StopIntent.Denied(text.Replace(" ","")),
                "指令含有否定或歧义，已停止。");
            var m=CommandForm.Match(text);
            Halt.Unless(m.Success,"只支持“输入”加 1 至 32 字单行纯文字。");
            string value=m.Groups["value"].Value;
            Halt.Unless(value.Trim()==value&&!Regex.IsMatch(value.Replace(" ",""),"输入|写入|填入|键入|录入|搜索|查找|窗口|选择|切到|运行|安装|下载|退出|下单|重置|格式化"),
                "请仅说一个明确的输入目标。");
            var needs=Goals.Parse("输入「"+value+"」",new[]{title},0);
            Halt.Unless(needs.Count==1&&needs[0].Window==0&&needs[0].Role=="edit"&&needs[0].Literal==value,
                "不支持此目标。");
            return needs;
        }
        static string Payload(string text,bool automatic){
            if(automatic)return text;
            Halt.Unless(text!=null&&text.Length>2&&text.EndsWith("完毕",StringComparison.Ordinal)&&
                text.IndexOf("完毕",StringComparison.Ordinal)==text.Length-2,"首稿与校对都需要以“完毕”收尾。");
            return text.Substring(0,text.Length-2);
        }
        public static void Verify(){
            ExternalWrite.Verify();
            // No microphone or desktop access. A revoked worker cannot restore
            // an accepted proposal, even when its completion arrives late.
            var check=new SpokenWrite(null,null,CancellationToken.None,0,true);
            var late=new TaskCompletionSource<Move>();
            check.proposal=late.Task;
            check.draft=check.planned="输入草稿";
            if(check.Retire()||!check.retired)throw new InvalidOperationException("pending worker");
            late.SetResult(new Move());
            if(!check.Retire()||check.retired||check.proposal!=null||check.planned!=null||check.draft!=null)
                throw new InvalidOperationException("stale proposal");
            foreach(var s in new[]{"输入你好","输入你好完毕取消","输入确认完毕完毕","完毕"}){
                try{Payload(s,false);throw new InvalidOperationException("missing marker");}catch(Halt){}
            }
            if(Payload("输入你好完毕",false)!="输入你好"||Payload("输入你好",true)!="输入你好")
                throw new InvalidOperationException("marker");
            foreach(string bad in new[]{"输入","别输入春天","先不要输入晚饭","输入后再打开","输入春天然后取消","输入号码按回车","输入 123","输入稍等","输入转账","输入提交","输入以后重写","输入stop","输入第一个窗口","输入hello do not","输入甲更正乙","输入甲说错了"}){
                try{Parse(bad,"Blank Pad");throw new InvalidOperationException("accepted unsafe text");}
                catch(Halt){}
            }
            var needs=Parse("输入春暖花开","Blank Pad");
            using(var pad=new BlankPad())
            using(var frame=new Bitmap(pad.ClientSize.Width,pad.ClientSize.Height)){
                // A non-visible Form omits children from WM_PRINT. Render each
                // actual control offscreen at its laid-out position instead.
                using(var g=System.Drawing.Graphics.FromImage(frame))g.Clear(pad.BackColor);
                foreach(System.Windows.Forms.Control child in pad.Controls)
                    child.DrawToBitmap(frame,child.Bounds);
                var first=new Planner(needs,false).Step(0,frame,null);
                Halt.Unless(first.field&&first.method=="pixel-field"&&pad.Field.Bounds.Contains(first.x,first.y),
                    "离屏练习纸定位失败。");
            }
        }
        public SpokenWrite(DesktopActions a,Target t,CancellationToken cancel,uint input,bool auto,bool extra=false){
            grace=extra;
            automatic=auto;
            actions=a;target=t;token=cancel;baseline=input;
        }
        Move Locate(List<Objective> needs){
            token.ThrowIfCancellationRequested();
            actions.Check();
            var m=new Planner(needs,false).Step(0,frame,null);
            Halt.Unless(m.kind=="click"&&m.method=="pixel-field"&&m.field&&m.target==0&&!m.menu&&!m.disclosure,
                "没有定位到可用的输入框。");
            return m; // Only the point is used. A click is never dispatched.
        }
        // Only Sample schedules vision work. A stale worker must drain before
        // another Capture, since DesktopActions owns exactly one current frame.
        // No worker can publish into a later turn or dispatch an action.
        bool Retire(){
            proof=null;
            retired=true;
            if(!proposal.IsCompleted)return false;
            if(proposal.IsFaulted)GC.KeepAlive(proposal.Exception);
            proposal=null;
            if(frame!=null){frame.Dispose();frame=null;}
            draft=planned=null;
            retired=false;
            return true;
        }
        bool Sample(StreamTurn turn){
            proof=null;
            token.ThrowIfCancellationRequested();
            Halt.Unless(Win.InputTime()==baseline&&Win.GetForegroundWindow()==target.Handle,
                "检测到手动操作或前台变化，已停止。");
            Halt.Unless(!turn.HardVeto&&!turn.ProofFailed,"检测到否定或校对失败，已停止。");
            if(partial!=turn.Partial){partial=turn.Partial;Safe(partial);}
            Safe(turn.Draft);
            Safe(turn.Offer);
            if(turn.ReviewAt!=0)Safe(turn.ReviewRaw);

            // An early, unoffered acoustic cut can disappear when speech
            // resumes. Retire the provisional image, not the authorization.
            if(proposal!=null&&(retired||!turn.Preparing||revision!=turn.Revision||
                draftAt!=turn.DraftAt||draft!=turn.Draft)){
                if(!Retire())return false;
            }
            bool release=turn.CanRelease&&turn.Settled(grace);
            if(release&&automatic&&!ExternalWrite.Permit(turn.Draft,turn.ReviewRaw,turn.Silence,turn.Boundary.Prosody,grace)){
                if(proposal!=null)Retire();
                throw new Halt("可能还会续说或需要撤回，已取消自动输入。可改用语音填入核对草稿。");
            }
            if(!release&&turn.Done){
                if(turn.Boundary.Held)throw new Halt("这次停顿可能还会续说，未写入。请用语音填入核对。");
                if(turn.Veto)throw new Halt("校对时仍有否定或歧义，已停止。");
                throw new Halt(String.IsNullOrEmpty(turn.GpuStatus)?"未通过语音判停和校对。":
                    "未通过语音判停和校对。GPU 状态 "+turn.GpuStatus);
            }
            if(!turn.Preparing)return false;
            if(proposal==null){
                List<Objective> needs;
                try{needs=Parse(Payload(turn.Draft,automatic),target.Name);}
                catch(Halt){if(release)throw;return false;}
                planned=draft=turn.Draft;revision=turn.Revision;draftAt=turn.DraftAt;
                proposal=Task.Run(()=>{
                    token.ThrowIfCancellationRequested();
                    frame=actions.Capture();
                    return Locate(needs);
                },token);
            }
            if(turn.ReviewAt==0||turn.OfferAt==0||!proposal.IsCompleted)return false;
            Halt.Unless(turn.OfferAt>=draftAt&&turn.Offer==draft&&turn.ReviewAt>=draftAt,
                "校对不属于本轮。");
            // If proofreading changes the requested text, use the same image
            // and re-run grounding. Keep consuming audio during this work.
            if(planned!=turn.ReviewRaw){
                List<Objective> corrected;
                try{corrected=Parse(Payload(turn.ReviewRaw,automatic),target.Name);}
                catch(Halt){if(release)throw;return false;}
                proposal.GetAwaiter().GetResult();
                planned=turn.ReviewRaw;
                proposal=Task.Run(()=>Locate(corrected),token);
                return false;
            }
            if(!release||turn.Backlog)return false;
            Halt.Unless(turn.Reviewed==turn.ReviewRaw&&!String.IsNullOrWhiteSpace(turn.ReviewRaw),
                "未取得有效校对。");
            proposal.GetAwaiter().GetResult();
            proof=turn.ReviewRaw;
            return true;
        }
        void Commit(string final,Action recheck){
            token.ThrowIfCancellationRequested();
            Halt.Unless(!retired&&proposal!=null&&proof!=null&&final==proof&&planned==final,
                "没有同一轮的有效校对。");
            if(final!=draft&&automatic)
                Halt.Unless(SemanticEndpoint.Score(final)>=SemanticEndpoint.Threshold,"校对修改了内容且语义未完整，已停止。");
            var needs=Parse(Payload(final,automatic),target.Name);
            Halt.Unless(Stopwatch.GetTimestamp()-draftAt<5L*Stopwatch.Frequency,"本次首稿已过期。");
            var m=proposal.GetAwaiter().GetResult();
            actions.WriteBlankEdit(frame,m.x,m.y,needs[0].Literal,recheck);
        }
        public async Task Run(Action ready){
            try{
                var speech=LocalDictation.ListenAuthorized(token,ready,Sample,Commit,grace);
                await Task.WhenAny(speech);
                if(proposal!=null)await Task.WhenAll(speech,proposal);
                await speech;
            }finally{if(frame!=null)frame.Dispose();}
        }
    }

    async void SpokenOnce(){
        if(closed||running!=null)return;
        bool automatic=UI<CheckBox>("AutoWriteOnce").IsChecked!=true;
        bool extra=UI<CheckBox>("CorrectionOnce").IsChecked==true;
        Options.IsChecked=false;SafeDefaults();Clear();
        var selected=target.SelectedItem as Target;
        int id=++revision;
        uint baseline;
        try{
            Halt.Unless(selected!=null,"请先选择可丢弃的测试窗口。");
            Halt.Unless(Confirm(ShowName(selected)+
                "\n\n仅限可丢弃、没有真实业务的测试窗口。确认后激活它。请等到显示正在听再说话。请确保唯一空白原生 EDIT 已有焦点。"+
                (extra?"\n本次额外留出 550 毫秒听改口。更晚的取消仍可能来不及。":"")+
                (automatic?"\n自动判停。说“输入收到”。短暂停顿可能立即写错。":"\n本次要求以“完毕”收尾。说“输入收到完毕”。“完毕”不写入。")+
                "\n校对后会直接写入最多 32 字，不再弹窗。不点击、不按回车。"+
                "\n程序可能提前判停，或因停顿不确定而放弃本次输入。GPU 可能只听到前半句。输入时检测到续说会尝试停止后续字符，已输入的文字不会撤回。目标应用可能立即响应。"),
                "已取消。");
            if(closed||id!=revision||running!=null)return;
            baseline=Win.InputTime();
            AuthorizedInput(baseline);
            DesktopActions.VerifyTitle(selected);
        }catch(Exception e){Status(e is Halt?e.Message:"请重新选择测试窗口。");return;}
        if(!Win.RegisterHotKey(handle,ESC,0x4000,27)){Status("Esc 被占用，未执行。");return;}
        escapeInstalled=true;
        var cancel=running=new CancellationTokenSource(245000);
        var token=cancel.Token;
        try{
            Busy(true);
            Activity("正在预热 Qwen · Esc 停止");
            await Task.Run(()=>Gpu.Wait(token),token);
            AuthorizedInput(baseline);
            cancel.CancelAfter(30000);
            var a=native=new DesktopActions(new[]{selected},handle,token);
            AuthorizedInput(baseline);
            await Task.Run(()=>{a.Switch(0);a.ArmBlankEdit();},token);
            token.ThrowIfCancellationRequested();
            var turn=new SpokenWrite(a,selected,token,baseline,automatic,extra);
            Action ready=()=>view.Dispatcher.BeginInvoke(new Action(()=>{
                if(!closed&&id==revision&&running==cancel&&!token.IsCancellationRequested)
                    Activity(automatic?"正在听 · 自动判停 · GPU 前缀校对 · Esc 停止":"正在听 · 请以完毕收尾 · Esc 停止");
            }));
            Activity("准备听写和校对 · Esc 停止");
            await turn.Run(ready);
            if(!closed&&revision==id)Status(a.Receipt());
        }catch(Exception e){
            if(!closed&&revision==id)Status((e is Halt?e.Message:"已停止，请核对测试窗口。")+
                (native==null?"":native.Receipt()));
        }finally{
            string receipt=native==null?null:native.Receipt();
            cancel.Cancel();UnregisterEsc();native=null;running=null;cancel.Dispose();
            if(!closed){
                Busy(false);
                if(revision!=id&&receipt!=null)Status("已接管。最终回执："+receipt);
            }
        }
    }
}
}
