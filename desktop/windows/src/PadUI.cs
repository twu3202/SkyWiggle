using System;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace Wiggle {
internal sealed partial class Panel {
    // An explicitly started, non-persistent transaction. All completion
    // callbacks are bound to this particular form, never the selected app.
    async void RunPad(){
        if(closed||running!=null)return;
        Options.IsChecked=false;SafeDefaults();Clear();
        if(!Confirm("本次只在新建的练习框试写，不操作其他应用。\n\n等“正在听”后说“输入收到”，接着可以说“取消”。写入后会继续监听约一秒的静音，听到续说可能更久。可能听错、误撤或来不及撤回。\n\nEsc、手动操作或点结束可接管，已写入的字会保留。关闭练习窗口会丢弃内容。"))return;
        if(closed||running!=null)return;
        var baseline=Win.InputTime();
        if(Win.GetForegroundWindow()!=handle){Status("窗口已切换，未开始练习。");return;}
        if(!Win.RegisterHotKey(handle,ESC,0x4000,27)){Status("Esc 被占用，未执行。");return;}
        escapeInstalled=true;
        int id=++revision;
        var cancel=running=new CancellationTokenSource(245000);
        var token=cancel.Token;
        Forms.Form pad=null;
        PadLease lease=null;
        Forms.Label info=null;
        try{
            Busy(true);Activity("正在预热 · Esc 停止");
            await Task.Run(()=>Gpu.Wait(token),token);
            token.ThrowIfCancellationRequested();
            if(closed||revision!=id)return;
            if(Win.GetForegroundWindow()!=handle||Win.InputTime()!=baseline){
                Status("预热期间已接管，未开始练习。");return;
            }
            cancel.CancelAfter(24000);
            pad=new Forms.Form{Text="SkyWiggle · 撤回练习",ClientSize=new Drawing.Size(480,156),
                FormBorderStyle=Forms.FormBorderStyle.FixedSingle,MaximizeBox=false,StartPosition=Forms.FormStartPosition.CenterScreen,
                BackColor=Drawing.Color.White,AutoScaleMode=Forms.AutoScaleMode.None};
            info=new Forms.Label{Text="准备听写",Bounds=new Drawing.Rectangle(20,18,444,31)};
            var exit=new Forms.Button{Text="结束",Bounds=new Drawing.Rectangle(379,108,81,30)};
            pad.Controls.Add(info);pad.Controls.Add(exit);
            pad.Controls.Add(new Forms.Label{Text="仅本窗口 · Esc 或手动操作接管",Bounds=new Drawing.Rectangle(20,114,340,30)});
            pad.Show();exit.Focus();
            lease=new PadLease();
            lease.Field.Bounds=new Drawing.Rectangle(20,55,440,32);
            pad.Controls.Add(lease.Field);
            if(Win.GetForegroundWindow()!=pad.Handle||Win.InputTime()!=baseline){
                info.Text="未开始监听 · 请关闭后重试";
                Status(info.Text);return;
            }
            IntPtr padHandle=pad.Handle;
            Action stop=()=>{
                lease.TakeOver();
                if(!closed&&running==cancel&&!token.IsCancellationRequested)cancel.Cancel();
            };
            exit.Click+=(s,e)=>{stop();info.Text="已结束 · 关闭窗口将丢弃内容";};
            pad.FormClosing+=(s,e)=>stop();
            pad.Deactivate+=(s,e)=>stop();
            lease.Field.MouseDown+=(s,e)=>stop();
            lease.Field.KeyDown+=(s,e)=>stop();
            var monitor=new Forms.Timer{Interval=25};
            monitor.Tick+=(s,e)=>{
                if(closed||running!=cancel||token.IsCancellationRequested||pad.IsDisposed){
                    monitor.Stop();monitor.Dispose();return;
                }
                if(Win.InputTime()!=baseline||Win.GetForegroundWindow()!=pad.Handle)stop();
            };
            monitor.Start();
            var transaction=new EditTransaction(lease,operation=>{
                if(view.Dispatcher.HasShutdownStarted||token.IsCancellationRequested)return false;
                return view.Dispatcher.Invoke(new Func<bool>(()=>{
                    if(closed||revision!=id||running!=cancel||token.IsCancellationRequested||
                        pad.IsDisposed||Win.InputTime()!=baseline||Win.GetForegroundWindow()!=pad.Handle)return false;
                    var ok=operation();
                    if(ok)info.Text=lease.Owned?"已试写 · 仍在听，可说取消":"已撤回";
                    return ok;
                }));
            });
            Action ready=()=>view.Dispatcher.BeginInvoke(new Action(()=>{
                if(!closed&&revision==id&&running==cancel&&!token.IsCancellationRequested&&!pad.IsDisposed){
                    info.Text="正在听 · 请说“输入收到”，随后可说“取消”";
                    Activity("撤回练习 · 正在听 · Esc 停止");
                }
            }));
            transaction.Authorized=()=>Win.InputTime()==baseline&&Win.GetForegroundWindow()==padHandle;
            string result=await LocalDictation.ListenPad(token,ready,transaction);
            token.ThrowIfCancellationRequested();
            if(!pad.IsDisposed&&!closed&&id==revision){
                info.Text=result=="applied"?"已结束 · 文字保留":result=="model"||result=="veto"?
                    "已结束 · 已撤回本次试写":result=="takeover"?"已接管 · 请核对内容":"已结束 · 未写入";
                Status(info.Text);
            }
        }catch(Exception ex){
            if(pad!=null&&!pad.IsDisposed&&info!=null)info.Text="已停止 · 请核对内容";
            if(!closed&&id==revision)Status(ex is Halt?ex.Message:"已停止，请核对练习框。");
        }finally{
            if(lease!=null)lease.Seal();
            cancel.Cancel();UnregisterEsc();running=null;cancel.Dispose();
            if(!closed)Busy(false);
        }
    }
}
}
