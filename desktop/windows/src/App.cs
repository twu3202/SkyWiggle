using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Markup;

namespace Wiggle {
internal sealed partial class Panel {
    const int ESC=0x2051,MIC=0x2052;
    readonly Window view;
    readonly ComboBox target;
    readonly TextBox goal;
    readonly Button[] tools;
    readonly CheckBox physical,hot,numbers;
    readonly VisionCache vision=new VisionCache();
    IntPtr handle;
    bool escapeInstalled,micInstalled,closed;
    CancellationTokenSource running;
    Shot snapshot;
    Preview pending;
    ActionPoint manual;
    void PointHere(int x,int y){
        if(closed||running!=null||!UI<Button>("Act").IsEnabled||snapshot==null||Options.IsChecked==true)return;
        var p=new System.Drawing.Point(x,y);
        if(!snapshot.Content.Contains(p)){Status("Choose a point inside the window.");return;}
        goal.Text="Manual point ("+x+", "+y+")";
        var command=new Command{Text=goal.Text};
        manual=new ActionPoint{At=p,Method="Manual adjustment"};
        pending=new Preview(snapshot,command,manual,physical.IsChecked==true);
        Display(snapshot,manual,null);
        ActionTitle("Confirm click");
        Text("Headline","Point selected · No click sent");
        var at=snapshot.ToDesktop(p);
        Text("Timing","Screen  ("+at.X+", "+at.Y+")");
        Text("Result","Recheck before click");
        Text("Headline","Confirm point within 30 s");Status("");
    }
    Turn current;
    Process practice;
    void ResetPreview(){
        pending=null;manual=null;
        ActionTitle("");
    }
    async void OpenPractice(){
        if(running!=null||closed)return;
        target.SelectedItem=null;hot.IsChecked=false;Clear();
        Busy(true);
        int id=++revision;
        try{
            if(practice==null||practice.HasExited)
                practice=Process.Start(new ProcessStartInfo(PathOf("Practice.exe")){UseShellExecute=false});
            for(int i=0;i<65;i++){
                if(closed||revision!=id)return;
                if(practice.HasExited)break;
                var list=Win.ListTargets();
                var found=list.FirstOrDefault(t=>t.PID==practice.Id);
                if(found!=null){
                    target.ItemsSource=list;target.SelectedItem=found;
                    view.Activate();
                    Text("Hint","Try “scroll down” or “click 6”");goal.Focus();
                    return;
                }
                await Task.Delay(50);
            }
            Status("Practice window missing. Refresh the window list.");
        }catch{Status("Could not start practice. Check Practice.exe.");}
        finally{if(!closed)Busy(false);}
    }
    Model.Region[] boxes;
    Window badge;
    int revision;
    readonly DraftGuard draftGuard=new DraftGuard();
    const string DraftLocked="Voice draft locked. Edit the text or dictate again. No command was run.";
    bool RefuseDraft(){
        if(!draftGuard.Refuse(goal.Text))return false;
        Status(DraftLocked);
        return true;
    }
    string PathOf(string file){return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file);}
    T UI<T>(string id)where T:class { var v=view.FindName(id) as T;if(v==null)throw new Exception(id);return v; }
    void Text(string id,string text){
        var block=UI<TextBlock>(id);block.Text=text;
        if(id=="Result")block.ToolTip=text;
    }
    System.Windows.Controls.Primitives.ToggleButton Options {
        get{return UI<System.Windows.Controls.Primitives.ToggleButton>("Options");}
    }
    static Visibility Show(bool value){return value?Visibility.Visible:Visibility.Collapsed;}
    void ActionTitle(string label){
        bool confirming=label.Length>0;
        UI<FrameworkElement>("Arrow").Visibility=Show(!confirming);
        UI<TextBlock>("ActionLabel").Visibility=Show(confirming);
        Text("ActionLabel",label);
        var button=UI<Button>("Act");
        button.Background=new SolidColorBrush(confirming?Color.FromRgb(33,78,228):Color.FromRgb(22,28,41));
        button.ToolTip=confirming?label:"Submit command · Preview before clicking";
        System.Windows.Automation.AutomationProperties.SetName(button,confirming?label:"Run command");
    }
    void Modes(){
        var button=UI<Button>("Speak");
        button.ToolTip="Mandarin only · Review the draft and submit manually";
        System.Windows.Automation.AutomationProperties.SetName(button,"Mandarin dictation");
        UI<TextBlock>("Direct").Visibility=Visibility.Collapsed;
        button.Background=Brushes.Transparent;
        int route=UI<ComboBox>("ScrollRoute").SelectedIndex;
        Text("Mode",physical.IsChecked==true?"Mouse":route==1?"Region lines":route==2?"Window lines":"");
        UI<TextBlock>("Mode").Visibility=Show(route>0||physical.IsChecked==true);
    }
    void Scope(){
        var t=target.SelectedItem as Target;
        Text("Scope",t==null?"":t.Name);
        UI<TextBlock>("Scope").Visibility=Show(t!=null);
        UI<TextBlock>("Scope").ToolTip=t==null?"Ctrl+L  Select window":t.Name+" · Ctrl+L to switch";
        Text("Hint",t==null?"Enter a command  ·  Ctrl+L to select a window":"Try “scroll down”  ·  Ctrl+L to switch");
    }
    void Fold(){
        UI<Border>("Picture").Visibility=Visibility.Collapsed;
        ResetPreview();
    }
    void Pick(){
        if(target.SelectedItem==null){ShowPicker();return;}
        goal.Focus();
    }
    void PositionBar(SizeChangedEventArgs e){
        if(!view.IsLoaded||view.WindowState==WindowState.Minimized||handle==IntPtr.Zero)return;
        var device=PresentationSource.FromVisual(view);
        if(device==null || device.CompositionTarget==null)return;
        var bounds=System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var area=Rect.Transform(new Rect(bounds.X,bounds.Y,bounds.Width,bounds.Height),device.CompositionTarget.TransformFromDevice);
        double bottom=view.Top+e.PreviousSize.Height;
        if(double.IsNaN(bottom)||e.PreviousSize.Height<1)bottom=area.Bottom-30;
        view.Top=Math.Max(area.Top,Math.Min(area.Bottom,bottom)-e.NewSize.Height);
        view.Left=Math.Max(area.Left,Math.Min(view.Left,area.Right-e.NewSize.Width));
    }
    void SafeDefaults(){
        hot.IsChecked=false;
        physical.IsChecked=false;
        UI<ComboBox>("ScrollRoute").SelectedIndex=0;
        UI<CheckBox>("VoicePreview").IsChecked=true;
        UI<CheckBox>("Quick").IsChecked=false;
        UI<CheckBox>("AutoWriteOnce").IsChecked=false;
        UI<CheckBox>("CorrectionOnce").IsChecked=false;
        Options.IsChecked=false;HidePicker();DismissApps();
        Modes();
    }
    readonly DispatcherTimer toast=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
    void Status(string text){
        toast.Stop();
        Text("Status",text);
        UI<Border>("Notice").Visibility=Show(!string.IsNullOrEmpty(text));
    }
    void Brief(string text){Status(text);toast.Start();}
    public Panel(){
        using(var s=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Live.xaml"),Encoding.UTF8))
            view=(Window)XamlReader.Parse(s.ReadToEnd());
        var icons=new IconBitmapDecoder(new Uri(PathOf("SkyWiggle.ico")),BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        view.Icon=icons.Frames[1];UI<Image>("Logo").Source=icons.Frames.Last();
        tools=Array.ConvertAll(new[]{"Refresh","Speak","Act"},id=>UI<Button>(id));
        target=UI<ComboBox>("Targets");goal=UI<TextBox>("Goal");
        hot=UI<CheckBox>("Hot");physical=UI<CheckBox>("Physical");numbers=UI<CheckBox>("Numbers");
        Clear();
        toast.Tick+=(s,e)=>Status("");
        UI<Button>("Dismiss").Click+=(s,e)=>{DismissApps();Status("");goal.Focus();};
        UI<Button>("Fold").Click+=(s,e)=>{Fold();Status("");goal.Focus();};
        UI<Border>("Bar").MouseLeftButtonDown+=(s,e)=>{
            if(!e.Handled && e.LeftButton==MouseButtonState.Pressed && running==null)view.DragMove();
        };
        view.SizeChanged+=(s,e)=>PositionBar(e);
        view.Loaded+=(s,e)=>{
            var area=SystemParameters.WorkArea;
            view.Width=Math.Min(610,area.Width);
            view.Left=area.Left+(area.Width-view.Width)/2;
            view.Top=Math.Max(area.Top,area.Bottom-view.ActualHeight-30);
            UI<Grid>("FrameBox").Height=Math.Max(105,Math.Min(300,area.Height-270));
            Clear();goal.Focus();AppCatalog.Warm();
        };
        UI<CheckBox>("Quick").Checked+=(s,e)=>Modes();
        UI<CheckBox>("Quick").Unchecked+=(s,e)=>Modes();
        UI<CheckBox>("VoicePreview").Checked+=(s,e)=>Modes();
        UI<CheckBox>("VoicePreview").Unchecked+=(s,e)=>Modes();
        Modes();
        InitPlanner();
        var surface=UI<Canvas>("Surface");
        surface.MouseLeftButtonDown+=(s,e)=>{
            var pt=e.GetPosition(surface);
            PointHere((int)pt.X,(int)pt.Y);e.Handled=true;
        };
        goal.TextChanged+=(s,e)=>{
            if(running==null)draftGuard.Edit(goal.Text);
            UI<TextBlock>("Hint").Visibility=Show(running==null&&goal.Text.Length==0);
            if(pending!=null){Text("Headline","Preview expired");Fold();}
            if(running==null){Status("");DismissApps();}
            ResetPreview();
        };
        physical.Checked+=(s,e)=>{UI<ComboBox>("ScrollRoute").IsEnabled=false;ResetPreview();Modes();};
        physical.Unchecked+=(s,e)=>{UI<ComboBox>("ScrollRoute").IsEnabled=true;ResetPreview();Modes();};
        UI<ComboBox>("ScrollRoute").SelectionChanged+=(s,e)=>{ResetPreview();Modes();};
        UI<Button>("Refresh").Click+=(s,e)=>ShowPicker();
        UI<Button>("Speak").Click+=(s,e)=>ListenFromBar();
        UI<Button>("Act").Click+=(s,e)=>Submit(false);
        UI<Button>("CancelPick").Click+=(s,e)=>{HidePicker();goal.Focus();};
        UI<Button>("Stop").Click+=(s,e)=>Stop("Stopped. Submit a new command to continue.");
        target.SelectionChanged+=(s,e)=>{
            SafeDefaults();Clear();Scope();Status("");
            if(!refreshing && target.SelectedItem!=null && running==null){Brief("Window selected. Submit the command again.");goal.Focus();}
        };
        numbers.Checked+=(s,e)=>DrawLabels();numbers.Unchecked+=(s,e)=>DrawLabels();
        hot.Checked+=(s,e)=>{
            if(handle==IntPtr.Zero || !Win.RegisterHotKey(handle,MIC,0x4003,32)){
                hot.IsChecked=false;Status("Shortcut unavailable. Use the microphone button.");return;
            }
            micInstalled=true;
            Status("Press Ctrl+Alt+Space, release the keys and wait for the dictation prompt.");
        };
        hot.Unchecked+=(s,e)=>UnregisterMic();
        view.SourceInitialized+=(s,e)=>{
            handle=new WindowInteropHelper(view).Handle;
            HwndSource.FromHwnd(handle).AddHook(HotKey);
        };
        BindLifetime();
        view.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape||(e.Key==Key.ImeProcessed&&e.ImeProcessedKey==Key.Escape)){e.Handled=true;Park();}};
        BindBarKeys();
        view.Closing+=(s,e)=>{closed=true;toast.Stop();Stop("Closing.");UnregisterMic();vision.Dispose();};
    }
    public Window Window {get{return view;}}
    void UnregisterMic(){if(micInstalled)Win.UnregisterHotKey(handle,MIC);micInstalled=false;}
    void UnregisterEsc(){if(escapeInstalled)Win.UnregisterHotKey(handle,ESC);escapeInstalled=false;}
    IntPtr HotKey(IntPtr hwnd,int msg,IntPtr id,IntPtr unused,ref bool used){
        if(msg==0x0312){
            if(id.ToInt32()==ESC){used=true;if(escapeInstalled)Park();}
            if(id.ToInt32()==MIC && micInstalled){
                used=true;
                if(running!=null) Stop("Stopped via the dictation shortcut.");
                else if(!parked && UI<Button>("Speak").IsEnabled)ListenFromBar();
            }
        }
        return IntPtr.Zero;
    }
    void Refresh(){
        var prior=target.SelectedItem as Target;
        var windows=Win.ListTargets();target.ItemsSource=windows;
        target.SelectedItem=windows.FirstOrDefault(t=>prior!=null && prior.Handle==t.Handle && prior.PID==t.PID && prior.Thread==t.Thread);
        Scope();
    }
    void Clear(){
        vision.Clear();snapshot=null;boxes=null;ResetPreview();
        UI<Image>("Screen").Source=null;
        UI<Canvas>("Labels").Children.Clear();
        UI<Grid>("Pin").Visibility=Visibility.Collapsed;
        Fold();
        numbers.Visibility=Visibility.Collapsed;
        Scope();
        Text("ShotTitle","Window preview");Text("Timing","");Text("Headline","Ready");
        Text("Result","Check the point and target window.");
    }
    void DrawLabels(){
        var canvas=UI<Canvas>("Labels");canvas.Children.Clear();
        if(boxes==null || numbers.IsChecked!=true)return;
        for(int i=0;i<boxes.Length;i++){
            var b=boxes[i];var tag=new Border{Background=Brushes.MidnightBlue,CornerRadius=new CornerRadius(5),Padding=new Thickness(4,0,4,0),Opacity=.89};
            tag.Child=new TextBlock{Text=(i+1).ToString(),Foreground=Brushes.White,FontSize=23,FontWeight=FontWeights.Bold};
            Canvas.SetLeft(tag,Math.Max(1,Math.Min(1392,b.x-6)));Canvas.SetTop(tag,Math.Max(1,Math.Min(869,b.y-17)));canvas.Children.Add(tag);
        }
    }
    void Display(Shot shot,ActionPoint action,Model.Region[] found){
        snapshot=shot;boxes=found;
        UI<Border>("Picture").Visibility=Visibility.Visible;
        var source=shot.Preview();
        source.Freeze();UI<Image>("Screen").Source=source;
        numbers.Visibility=found!=null&&found.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(found!=null)numbers.IsChecked=true;DrawLabels();
        var pin=UI<Grid>("Pin");
        pin.Visibility=action==null?Visibility.Collapsed:Visibility.Visible;
        if(action!=null) {
            Canvas.SetLeft(pin,action.At.X-33);Canvas.SetTop(pin,action.At.Y-33);
            Text("Symbol",action.Direction==0?"●":action.Direction>0?"↓":"↑");
        }
        Text("ShotTitle",found!=null?"Numbered regions · Scan again if the window changes":"Before action · Select a new point on the image");
    }
    bool BadgeFits(System.Drawing.Rectangle targetBounds){
        var area=SystemParameters.WorkArea;
        var scale=PresentationSource.FromVisual(view).CompositionTarget.TransformToDevice;
        var a=scale.Transform(new Point(area.Right-350,area.Top+12));
        var b=scale.Transform(new Point(area.Right-10,area.Top+90));
        return !targetBounds.IntersectsWith(System.Drawing.Rectangle.FromLTRB((int)a.X,(int)a.Y,(int)b.X,(int)b.Y));
    }
    void Badge(bool show){
        if(badge!=null){badge.Close();badge=null;}
        if(!show)return;
        var area=SystemParameters.WorkArea;
        badge=new Window{Width=315,Height=54,WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,
            ResizeMode=ResizeMode.NoResize,Topmost=true,Background=Brushes.MidnightBlue,
            Left=area.Right-340,Top=area.Top+22,Focusable=false};
        badge.Content=new TextBlock{Text="Listening in Mandarin · Esc to cancel",Foreground=Brushes.White,FontSize=16,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        badge.Show();
    }
    void Activity(string label){
        Text("LiveState",label);
        UI<TextBlock>("LiveState").ToolTip=label;
    }
    void Busy(bool value) {
        if(value){HidePicker();Options.IsChecked=false;}
        UI<TextBlock>("LiveState").Visibility=Show(value);
        UI<TextBlock>("Hint").Visibility=Show(!value&&goal.Text.Length==0);
        goal.Visibility=value?Visibility.Hidden:Visibility.Visible;
        Activity(value?"Preparing…":"");
        Options.IsEnabled=!value;
        UI<Button>("Stop").Visibility=Show(value);
        UI<Button>("Act").Visibility=Show(!value);
        UI<Button>("Speak").Visibility=Show(!value);
        UI<Button>("Fold").IsEnabled=!value;
        if(value){Status("");UI<Border>("Picture").Visibility=Visibility.Collapsed;}
        foreach(var b in tools)b.IsEnabled=!value;
        UI<CheckBox>("VoicePreview").IsEnabled=false;
        UI<CheckBox>("Quick").IsEnabled=false;
        UI<ComboBox>("ScrollRoute").IsEnabled=!value && physical.IsChecked!=true;
        target.IsEnabled=physical.IsEnabled=hot.IsEnabled=!value;goal.IsReadOnly=value;
        if(!value && view.IsActive && !closed && Options.IsChecked!=true)goal.Focus();
    }
    void Stop(string message){
        draftGuard.Stop(goal.Text);
        if(launchSent)message="Verification stopped. The app may already be open.";
        ++revision;
        if(running!=null)running.Cancel();
        if(native!=null)message+=" "+EngineMessages.English(native.Receipt());
        UnregisterEsc();Badge(false);
        if(!closed){Activity("Stopped");SafeDefaults();Clear();Brief(message+(current==null?"":" "+EngineMessages.English(current.Receipt())));}
    }
    async void Run(string mode) {
        if(running!=null||closed||parked)return;
        if(mode!="scan"&&mode!="preview"&&mode!="act")return;
        Options.IsChecked=false;
        var t=target.SelectedItem as Target;
        if(t==null){ShowPicker();return;}
        if((mode=="act"||mode=="preview")&&RefuseDraft())return;
        if((mode=="act"||mode=="preview") && string.IsNullOrWhiteSpace(goal.Text)){goal.Focus();Brief("Enter a command or use the microphone.");return;}
        if(!Win.RegisterHotKey(handle,ESC,0x4000,27)){Status("Esc is unavailable. No action was taken.");return;}
        escapeInstalled=true;
        int id=++revision;
        var cancel=new CancellationTokenSource();running=cancel;
        var token=cancel.Token;
        bool act=mode=="act",scan=mode=="scan";
        bool mouse=physical.IsChecked==true;
        string text=EnglishCommand.Canonical(goal.Text);
        var prior=snapshot;var regions=boxes;
        var approved=mode=="act"?pending:null;
        var correction=approved==null?null:manual;
        ResetPreview();
        var log=new List<string>();
        Flow flow=null;LiveVideo video=null;
        Busy(true);
        try {
            var turn=current=new Turn(t,handle,token,mouse,UI<ComboBox>("ScrollRoute").SelectedIndex);
            Command[] commands=scan?new Command[0]:correction!=null?new[]{new Command{Text=text}}:Command.Read(text);
            if(commands!=null && commands.Length>1 && mouse)throw new Halt("The system mouse supports one step. Turn it off for multiple scrolls.");
            if(commands!=null && !act && commands.Length>1)throw new Halt("Preview one command at a time.");
            await turn.Activate();
            bool visual=!scan&&approved==null&&commands[0].Goal!=null;
            if(!visual)vision.Clear();
            flow=new Flow(token,prior,regions,visual?vision:null,live:true);
            video=new LiveVideo(turn,flow,token);
            bool click=!scan && commands[0].Direction==0;
            if(click && approved==null)act=false;
            if(!act && commands.Length>1)throw new Halt("Preview one command at a time.");
            Text("Headline",scan?"Number regions":act?"Running":"Locating target");
            Activity(scan?"Numbering regions…":act?"Running…":"Preparing preview…");
            if(scan){
                Shot frame=await Task.Run(()=>flow.Latest(),token);
                var found=await Task.Run(()=>Model.Regions(frame),token);
                turn.Check();
                Display(frame,null,found);
                Text("Headline","Regions found · "+found.Length);
                Text("Timing","Up to 49 regions");
                Text("Result","Try “click #3”. Numbers may cover static text. Check the point first.");
                Status("");
                if(Win.GetForegroundWindow()==t.Handle)view.Activate();
                return;
            }
            double total=0;
            for(int i=0;i<commands.Length;i++){
                if(i>0)await Task.Yield();
                turn.Check();
                var cmd=commands[i];
                var clock=Stopwatch.StartNew();
                Shot frame=null;
                long sentAt=0;
                var suggestion=await Task.Run(()=>{
                    var d=approved==null?flow.Decide(cmd):flow.Bind(approved,cmd,mouse);
                    frame=d.Image;
                    var plan=d.Plan;
                    turn.Check();
                    flow.Validate(d);
                    if(act){
                        // No capture worker may race an explicitly selected physical batch.
                        if(mouse)video.StopForPhysical();
                        turn.Execute(frame,plan,cmd,approved,delegate{
                            flow.Commit(d,frame,i+1<commands.Length?commands[i+1]:null);
                            sentAt=Flow.Now;
                        });
                    }
                    return plan;
                },token);
                total+=clock.Elapsed.TotalMilliseconds;
                turn.Check();
                var pt=frame.ToDesktop(suggestion.At);
                if(!act){
                    pending=new Preview(frame,cmd,suggestion,mouse);
                    ActionTitle(click?"Confirm click":"Confirm");
                }
                string feedback="";
                if(act){
                    int delta=await Task.Run(()=>mouse?Feedback.Observe(frame,suggestion,turn.Capture,token):flow.After(frame,suggestion,sentAt,180),token);
                    turn.Check();
                    feedback=delta>12?" · Image changed":" · No visible change";
                    if(delta<=12 && i+1<commands.Length)throw new Halt("No visible change in the target region. Remaining scrolls cancelled.");
                }
                if(i+1==commands.Length)Display(frame,suggestion,cmd.Region>0 && !act?regions:null);
                log.Add((commands.Length==1?goal.Text.Trim():cmd.Text)+" · "+EngineMessages.English(suggestion.Method)+" · "+video.Backend+feedback);
                Text("Result",string.Join("   /   ",log));
                Text("Timing","("+pt.X+", "+pt.Y+")    "+total.ToString("F1")+" ms");
                UI<TextBlock>("Timing").ToolTip=act?"Time from command readiness to dispatch, summed across steps. Excludes speech, activation, earlier inference and feedback.":"Time from command readiness to localization. Excludes speech, earlier inference and activation.";
            }
            token.ThrowIfCancellationRequested();
            Text("Headline",act?"Steps sent · "+turn.Sent:click?"Check point · 30 s to confirm":"Preview only");
            if(act){
                Fold();
                Brief("Steps sent · "+turn.Sent+" · "+log.Last()+" · Check the app’s response");
            }else Status("");
            if(!act && Win.GetForegroundWindow()==t.Handle)view.Activate();
            if(visual&&revision==id&&!closed)flow.Preserve(snapshot);
        }catch(Exception e){
            if(revision==id && !closed){
                SafeDefaults();Clear();
                Text("Headline","Stopped");
                Text("Result",current==null?"No action started.":EngineMessages.English(current.Receipt()));
                Status((e is Halt?EngineMessages.English(e.Message):"Could not read or control this window.")+(current!=null && (current.Sent>0||current.InFlight)?" "+EngineMessages.English(current.Receipt()):""));
            }
        }finally{
            cancel.Cancel();
            if(video!=null)video.Dispose();
            if(flow!=null)flow.Dispose();
            Badge(false);UnregisterEsc();running=null;current=null;cancel.Dispose();
            if(!closed)Busy(false);
        }
    }
    public void Verify(){
        LocalDictation.Verify();
        if(UI<CheckBox>("AutoWriteOnce").IsChecked!=false)throw new Exception("unexpected auto release");
        UI<CheckBox>("AutoWriteOnce").IsChecked=true;
        UI<CheckBox>("CorrectionOnce").IsChecked=true;
        SafeDefaults();
        if(UI<CheckBox>("CorrectionOnce").IsChecked!=false)throw new Exception("grace not cleared");
        if(UI<CheckBox>("AutoWriteOnce").IsChecked!=false)throw new Exception("release not cleared");
        SpokenWrite.Verify();
        PlannerChecks.Verify();
        string[] names={"Left document","Right document"};
        var tasks=Goals.Parse("在《Left》输入「Cloud」，并打开《Right》的「View」菜单。",names,-1);
        var first=new Planner(tasks).Step(-1,null,null);
        if(tasks.Count!=2||first.kind!="switch"||first.target!=0||tasks[1].Role!="menu")throw new Exception("plan");
        foreach(string bad in new[]{"不要在《Left》输入「1」","在两个窗口分别不要输入测试","在两个窗口别输入测试","点击《document》的「Help」","点击《Right》的「删除」","在《Missing》输入「1」"}){
            try{Goals.Parse(bad,names,-1);throw new Exception("unexpected permission");}catch(Halt){}
        }
        var pair=Goals.Parse("在两个窗口中输入你好世界",names,-1);
        if(pair.Count!=2||pair[0].Literal!="你好世界"||pair[1].Window!=1)throw new Exception("pair goals");
        if(Goals.Parse("在两个窗口分别输入样本",names,-1).Count!=2)throw new Exception("pair modifier");
        var keepOrder=new Planner(Goals.Parse("点击《Right》的「View」，然后在《Left》输入「text」。",names,0),false);
        if(keepOrder.Step(0,null,null).target!=1)throw new Exception("goal order");
        try{Goals.Resolve("C++",new[]{"C#"});throw new Exception("confusable");}catch(Halt){}
        if(Command.Read("请转到下一页")[0].Direction!=1)throw new Exception("paraphrase");
        Clear();
        physical.IsChecked=true;UI<CheckBox>("VoicePreview").IsChecked=false;
        if(UI<TextBlock>("Direct").Visibility!=Visibility.Collapsed)throw new Exception("unexpected live mode");
        SafeDefaults();
        if(UI<Border>("SettingsPanel").Visibility==Visibility.Visible||UI<Border>("Picture").Visibility==Visibility.Visible)
            throw new Exception("not a bar");
        using(var im=new System.Drawing.Bitmap(PathOf("checks\\frame0.png"))){
            var snap=new Shot(im,new System.Drawing.Rectangle(0,0,im.Width,im.Height),IntPtr.Zero,0);
            ActionPoint a;
            using(var model=new Model())a=model.Infer(snap,Command.Read("点击6键")[0],null,null).GetAwaiter().GetResult();
            Display(snap,a,Model.Regions(snap));
            if(Keyword.Load(PathOf("Commands.bin")).Count==0 || UI<CheckBox>("Quick").IsChecked==true)
                throw new Exception("speech model or unsafe defaults");
#if OPTIONAL_WGC
            if(!File.Exists(PathOf("SkyCapture.dll")))throw new Exception("capture library missing");
#endif
            using(var flow=new Flow(CancellationToken.None)){
                flow.Push(snap,Flow.Now);
                flow.Hint("点击六键",.98f);
                var prediction=flow.Decide(Command.Parse("点击6键"));
                flow.Validate(prediction);
                if(prediction.Plan.At!=a.At)throw new Exception("stream prediction");
            }
            if(UI<CheckBox>("VoicePreview").IsChecked!=true || physical.IsChecked!=false || UI<ComboBox>("ScrollRoute").SelectedIndex!=0)throw new Exception("unsafe defaults");
            if(a.At.X!=540||a.At.Y!=492||UI<Canvas>("Labels").Children.Count==0)throw new Exception("UI mapping");
            PointHere(180,604);
            if(manual==null || manual.At.X!=180 || pending==null)throw new Exception("manual correction");
            Preview.Validate(pending,snap,new Command{Text=goal.Text},manual,false);
            Stop("check");
            if(snapshot!=null || hot.IsChecked==true || manual!=null ||pending!=null)throw new Exception("stop");
        }
        vision.Dispose();
    }
}
internal static class App {
    [STAThread]public static int Main(string[] args) {
        bool uiTest=args.Length==1&&args[0]=="--verify-ui";
        bool verify=uiTest||(args.Length==1&&args[0]=="--verify");
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(!verify && !Environment.UserInteractive)return 2;
            Panel panel=null;
            using(var instance=verify?null:new BarInstance(@"Local\SkyWiggle.Flow.Bar",app.Dispatcher,()=>{
                if(panel!=null)panel.Recall();
            })){
            if(instance!=null&&!instance.First)return 0;
            bool highQoS=InferenceScheduling.PreferLowLatency();
            if(uiTest){
                Console.WriteLine(highQoS ? "Scheduling: high QoS" : "Scheduling: inherited");
                Panel.VerifyUI();
                return 0;
            }
            panel=new Panel();
            if(verify){panel.Verify();return 0;}
            app.MainWindow=panel.Window;
            try{return app.Run(panel.Window);}
            finally{Gpu.Close();}
            }
        }catch(Exception e){
            if(verify){Console.Error.WriteLine(e.ToString());return 1;}
            MessageBox.Show("Check that the app, vision model and icon are in the same folder.","SkyWiggle Desktop");
            return 1;
        }
    }
}
}
