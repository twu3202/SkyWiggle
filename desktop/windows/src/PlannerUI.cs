using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Bitmap=System.Drawing.Bitmap;

namespace Wiggle {
internal sealed partial class Panel {
    DesktopActions native;
    DictationEnd dictationSession;
    void FinishDictation(){
        var turn=dictationSession;
        if(turn!=null && !closed && !parked && running!=null &&
           !running.IsCancellationRequested && turn.RequestFinish())
            UI<Button>("FinishDraft").IsEnabled=false;
    }
    void InitPlanner(){
        view.Loaded+=(s,e)=>LocalDictation.Warm();
        // Public desktop uses local draft-only speech.
        UI<Button>("FinishDraft").Click+=(s,e)=>FinishDictation();

    }
    static readonly Dictionary<string,string> englishTypes=new Dictionary<string,string>{
        {"convert","Type original text only. Check conversion manually"},{"edit","Type"},{"count","Type and find the count button"},{"search","Fill search box"},
        {"menu","Open menu"},{"label","Click"},{"window","Switch window"},{"off","Disable option"},{"on","Enable option"}};
    string ShowName(Target t){
        DesktopActions.VerifyTitle(t);
        Halt.Unless(!Regex.IsMatch(t.Name,@"[\p{Cc}\p{Cf}]"),"The window title contains hidden characters.");
        using(var p=Process.GetProcessById((int)t.PID)){
            return t.Name+"  ("+p.ProcessName+" #"+t.PID+")";
        }
    }
    bool Confirm(string text){
        return MessageBox.Show(view,text+"\n\nFor test windows only. Press Esc or use the keyboard or mouse to stop further actions.","Allow once",
            MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    }
    Target PairWith(Target selected){
        var options=Win.ListTargets().Where(w=>w.Handle!=selected.Handle).ToArray();
        Halt.Unless(options.Length>0,"Open a second test window first.");
        var dialog=new Window{Title="Choose a second window",Owner=view,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=515,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,FontFamily=view.FontFamily,FontSize=14};
        var panel=new StackPanel{Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock{Text="First window  "+ShowName(selected),TextWrapping=TextWrapping.Wrap});
        var picker=new ComboBox{ItemsSource=options,Margin=new Thickness(0,14,0,14),Padding=new Thickness(7),MaxDropDownHeight=250};
        panel.Children.Add(picker);
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var back=new Button{Content="Cancel",IsCancel=true,Padding=new Thickness(16,6,16,6)};
        var next=new Button{Content="Review targets",IsEnabled=false,Margin=new Thickness(8,0,0,0),Padding=new Thickness(16,6,16,6)};
        picker.SelectionChanged+=(s,e)=>next.IsEnabled=picker.SelectedIndex>=0;
        next.Click+=(s,e)=>dialog.DialogResult=true;
        row.Children.Add(back);row.Children.Add(next);panel.Children.Add(row);dialog.Content=panel;
        Halt.Unless(dialog.ShowDialog()==true&&picker.SelectedIndex>=0,"Cancelled.");
        return options[picker.SelectedIndex];
    }
    Target[] Review(string text,Target selected,out List<Objective> goals){
        goals=null;
        Halt.Unless(!String.IsNullOrEmpty(text),"Enter a task in the command bar first.");
        var candidates=new List<Target>();
        // Match Goals.Parse: a quoted literal may itself contain 《...》.
        string scope=Regex.Replace(text,@"[「“""]([^」”""]+)[」”""]"," ");
        var names=Regex.Matches(scope,@"《([^《》]+)》").Cast<Match>().Select(m=>m.Groups[1].Value).ToArray();
        if(names.Length==0){
            Halt.Unless(selected!=null,"Select a target window first. Chinese commands may also specify 《window title》.");
            Halt.Unless(!Regex.IsMatch(scope,@"所有窗口|各个窗口"),"Specify each window title individually.");
            candidates.Add(selected);
            if(Regex.IsMatch(scope,@"两个窗口|两边"))candidates.Add(PairWith(selected));
        }else{
            var open=Win.ListTargets();var titles=open.Select(w=>w.Name).ToArray();
            foreach(string name in names){
                var t=open[Goals.Resolve(name,titles)];
                if(!candidates.Contains(t))candidates.Add(t);
            }
        }
        Halt.Unless(candidates.Count<=4,"Choose up to four windows.");
        foreach(var w in candidates)w.Check();
        goals=Goals.Parse(text,candidates.Select(t=>t.Name).ToArray(),-1);
        Halt.Unless(!goals.Take(goals.Count-1).Any(g=>g.Role=="menu"),"A menu must be the last target.");
        string review=String.Join("\n",goals.Select((g,i)=>(i+1)+". "+ShowName(candidates[g.Window])+
            "  ·  "+englishTypes[g.Role]+"  「"+g.Literal+"」"));
        Halt.Unless(Confirm("Review each window and task\n\n"+review+
            "\n\nAfter approval SkyWiggle will switch windows and use the screen image to perform up to 12 steps. It may click the wrong target or complete only part of the task. Native controls only. Options may open settings first. Menu actions try the top menu bar in the client area and then stop. They may hit a button instead."),"Cancelled.");
        return candidates.ToArray();
    }
    static bool Changed(Bitmap before,Bitmap after){
        if(before.Size!=after.Size)return false;
        int diff=0;
        for(int y=0;y<before.Height;y+=4)for(int x=0;x<before.Width;x+=4)
            if(before.GetPixel(x,y)!=after.GetPixel(x,y)&&++diff>5)return true;
        return false;
    }
    void NativeRun(DesktopActions a,List<Objective> goals,CancellationToken token){
        string feedback=null;
        var planner=new Planner(goals,false);
        Ground.Forget();
        try{
            for(int n=0;n<=12;n++){
                token.ThrowIfCancellationRequested();a.Check();
                using(var frame=a.Active<0?null:a.Capture()){
                    var m=planner.Step(a.Active,frame,feedback);
                    if(m.kind=="done")return;
                    Halt.Unless(n<12,"Action limit reached.");
                    feedback="ok";
                    if(m.kind=="switch"){a.Switch(m.target);continue;}
                    Halt.Unless(a.Active==m.target&&frame!=null,"The target window is not selected.");
                    if(m.kind=="type")a.Type(m.value);
                    else if(m.kind=="click"&&m.menu){
                        Halt.Unless(planner.Remaining==1,"Only the final step can open a menu.");
                        a.OpenMenu(frame,m.x,m.y);return;
                    }else if(m.kind=="click")a.Click(frame,m.x,m.y,m.field,m.method=="checkbox");
                    else throw new Halt("Cannot complete this task safely.");
                    if(!m.field){
                        var watch=Stopwatch.StartNew();feedback="unchanged";
                        do{
                            token.ThrowIfCancellationRequested();
                            using(var after=a.Capture())if(Changed(frame,after)){feedback="ok";break;}
                            token.WaitHandle.WaitOne(8);
                        }while(watch.ElapsedMilliseconds<160);
                    }
                }
            }
        }finally{Ground.Forget();}
    }
    static void ObserveFailure(Task operation){
        operation.ContinueWith(failed=>GC.KeepAlive(failed.Exception),TaskContinuationOptions.OnlyOnFaulted);
    }
    void AuthorizedInput(uint baseline){
        Halt.Unless(Win.GetForegroundWindow()==handle && !Win.Held() && Win.InputTime()==baseline,
            "Input or a focus change was detected after approval. Review the task again.");
    }
    async Task ListenChain(Target t,CancellationToken token,Action ready,uint baseline){
        DesktopActions.VerifyTitle(t);
        var turn=current=new Turn(t,handle,token,false,UI<ComboBox>("ScrollRoute").SelectedIndex);
        AuthorizedInput(baseline);
        await turn.Activate();
        DesktopActions.VerifyTitle(t);
        using(var flow=new Flow(token,live:true))
        using(var video=new LiveVideo(turn,flow,token)){
            var head=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(var lane=new Clauses(token,s=>head.TrySetResult(s),flow.Hint)){
                var listening=Task.Run(()=>lane.Listen(ready),token);
                Action<Command> execute=cmd=>{
                    token.ThrowIfCancellationRequested();turn.Check();
                    Halt.Unless(cmd.Direction!=0&&!lane.Veto,"Remaining steps stopped.");
                    var d=flow.Decide(cmd);
                    turn.Check();flow.Validate(d);
                    long mark=0;
                    turn.Execute(d.Image,d.Plan,cmd,null,delegate{
                        Halt.Unless(!lane.Veto,"Correction detected. Stopped.");
                        flow.Commit(d,d.Image,null);
                        DesktopActions.VerifyTitle(t);
                        turn.Check();
                        Halt.Unless(!lane.Veto,"Correction detected. Stopped.");
                        mark=Flow.Now;
                    });
                    Halt.Unless(flow.After(d.Image,d.Plan,mark,350)>12,"Could not verify scrolling. Stopped.");
                };
                bool sent=false;
                try{
                    while(!listening.IsCompleted){
                        if(sent)await Task.WhenAny(listening,Task.Delay(25,token));
                        else await Task.WhenAny(listening,head.Task,Task.Delay(25,token));
                        turn.Check();
                        if(!sent&&head.Task.IsCompleted&&!listening.IsCompleted){
                            await Task.Run(()=>execute(Command.Parse(head.Task.Result)),token);
                            sent=true;
                            Activity("Scrolled once · Listening for more");
                        }
                    }
                    var words=await listening;
                    var commands=Command.Read(words);
                    Halt.Unless(commands.Length>=2&&commands.All(c=>c.Direction!=0),"Use “然后” to connect two to four scroll commands in Mandarin.");
                    for(int i=sent?1:0;i<commands.Length;i++){
                        var cmd=commands[i];
                        await Task.Run(()=>execute(cmd),token);
                    }
                }finally{
                    if(!listening.IsCompleted){
                        lane.Dispose();
                        ObserveFailure(listening);
                    }
                }
            }
        }
    }
    async void RunCommand(string mode){
        if(running!=null||closed||parked)return;
        if(mode=="plan"&&RefuseDraft())return;
        if(mode!="dictate"&&mode!="plan")return;
        if(mode=="dictate")draftGuard.Begin(goal.Text);
        Options.IsChecked=false;SafeDefaults();Clear();
        var selected=target.SelectedItem as Target;
        List<Objective> desired=null;Target[] approved=null;
        int id=++revision;
        uint baseline=0;
        try{
            if(mode=="plan")approved=Review(EnglishCommand.Canonical(goal.Text),selected,out desired);
            if(mode!="dictate"){
                baseline=Win.InputTime();
                AuthorizedInput(baseline);
            }
        }catch(Exception e){Status(e is Halt?EngineMessages.English(e.Message):"Select the target window again.");return;}
        if(id!=revision||closed||running!=null)return;
        if(!Win.RegisterHotKey(handle,ESC,0x4000,27)){Status("Esc is unavailable. No command was run.");return;}
        escapeInstalled=true;
        var cancel=running=new CancellationTokenSource(30000);var token=cancel.Token;
        Busy(true);
        Action ready=()=>view.Dispatcher.BeginInvoke(new Action(()=>{
            if(id==revision&&!closed&&running==cancel)Activity(mode=="chain"?"Listening · Scroll only · Esc to stop":"Listening in Mandarin · Draft only");
        }));
        try{
            if(mode=="dictate")for(int n=0;n<35&&Win.Held();n++)await Task.Delay(10,token);
            else AuthorizedInput(baseline);
            token.ThrowIfCancellationRequested();
            if(mode=="plan"){
                Activity("Working in approved windows · Esc to stop");
                var a=native=new DesktopActions(approved,handle,token);
                AuthorizedInput(baseline);
                await Task.Run(()=>NativeRun(a,desired,token),token);
                if(!closed&&revision==id)Status(EngineMessages.English(a.Receipt()));
            }else if(mode=="dictate"){
                Activity("Preparing offline dictation…");
                var draftEvidence=new DraftEvidence();
                dictationSession=draftEvidence.End;
                draftEvidence.End.Availability=available=>view.Dispatcher.BeginInvoke(new Action(()=>{
                    if(id!=revision||closed||parked||running!=cancel||token.IsCancellationRequested||
                       dictationSession!=draftEvidence.End)return;
                    var finish=UI<Button>("FinishDraft");
                    finish.IsEnabled=available;
                    finish.Visibility=Show(available);
                }));
                string text=await StreamText(id,cancel,ready,draftEvidence);
                if(text==null)return;
                token.ThrowIfCancellationRequested();
                if(!closed&&revision==id){
                    Halt.Unless(text.Length<=goal.MaxLength,"Draft too long. Try a shorter phrase.");
                    draftGuard.Hold(text);
                    goal.Text=text;
                    draftGuard.Finish(text,draftEvidence);
                    Status(draftGuard.Blocked?DraftLocked:"Draft ready. Review it before submitting.");
                }
            }
        }catch(Exception e){
            if(!closed&&revision==id)Status((e is Halt?EngineMessages.English(e.Message):"Stopped. Check the window and device.")+
                (native!=null?EngineMessages.English(native.Receipt()):current!=null?EngineMessages.English(current.Receipt()):""));
        }finally{
            string receipt=native!=null?EngineMessages.English(native.Receipt()):current!=null?EngineMessages.English(current.Receipt()):null;
            dictationSession=null;
            UI<Button>("FinishDraft").Visibility=Visibility.Collapsed;
            cancel.Cancel();UnregisterEsc();native=null;current=null;running=null;cancel.Dispose();
            if(!closed){
                Busy(false);
                if(revision!=id && receipt!=null)Status("Stopped. Final result · "+receipt);
            }
        }
    }
}
}
