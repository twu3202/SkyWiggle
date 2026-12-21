using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Wiggle {
internal sealed partial class Panel {
    bool refreshing,composing;
    void BindBarKeys(){
        UI<Button>("CancelApp").Click+=(s,e)=>{DismissApps();Status("");goal.Focus();};
        // IME candidate selection must not turn the key-up into a submit.
        TextCompositionManager.AddPreviewTextInputStartHandler(goal,(s,e)=>composing=true);
        goal.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((s,e)=>composing=false),true);
        goal.LostKeyboardFocus+=(s,e)=>composing=false;
        goal.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Enter||composing||Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            if(e.IsRepeat)return;
            if(dictationSession!=null){FinishDictation();return;}
            Submit(true);
        };
        view.PreviewKeyDown+=(s,e)=>{
            if(running!=null||closed||e.IsRepeat)return;
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.L){
                e.Handled=true;ShowPicker();
            }
        };
    }
    void HidePicker(){
        target.IsDropDownOpen=false;
        UI<Border>("Picker").Visibility=Visibility.Collapsed;
    }
    void ShowPicker(){
        if(running!=null||closed)return;
        Options.IsChecked=false;DismissApps();
        Clear();Status("");
        refreshing=true;
        try{
            Refresh();
            UI<Border>("Picker").Visibility=Visibility.Visible;
            if(target.Items.Count==0)Status("No windows available. Open an app, then refresh.");
            target.Focus();
        }catch(Exception){Status("Could not list windows. Refresh and try again.");}
        finally{refreshing=false;}
    }
    void ListenFromBar(){
        if(running!=null||closed)return;
        HidePicker();
        RunCommand("dictate");
    }
    void Submit(bool fromEnter){
        if(closed||parked||running!=null||!UI<Button>("Act").IsEnabled)return;
        Options.IsChecked=false;
        if(RefuseDraft())return;
        string raw=goal.Text;
        string text=EnglishCommand.Canonical(raw);
        if(text==null){Status("Unclear or cancelled command. No action taken.");return;}
        if(text.Length==0){Brief("Enter a command or use the microphone.");goal.Focus();return;}
        var folders=FolderIntent.Parse(raw);
        if(folders!=null){
            FolderChoice selected=null;
            if(choosingDirectory){
                selected=UI<ComboBox>("AppChoices").SelectedItem as FolderChoice;
                if(selected==null){Status("Select a folder to open.");return;}
                if(fromEnter){Status("Check "+selected+", then click Confirm open.");return;}
            }
            LaunchApp(folders.Root??"folder",null,folders,selected);
            return;
        }
        string app=LaunchIntent.Parse(raw);
        if(app!=null){
            var choices=UI<ComboBox>("AppChoices");
            if(UI<Border>("Apps").Visibility==Visibility.Visible && choices.SelectedIndex<0){
                Status("Select an app and click the arrow.");return;
            }
            if(fromEnter&&UI<Border>("Apps").Visibility==Visibility.Visible){
                Status("Check the app, then click the confirmation button.");return;
            }
            LaunchApp(app,choices.SelectedItem as AppEntry);
            return;
        }
        var shortcut=text.ToLowerInvariant();
        if(shortcut=="scan"||text=="读取编号"){Run("scan");return;}
        if(shortcut=="select window"||shortcut=="switch window"||text=="选择窗口"||text=="切换窗口"){ShowPicker();return;}
        if(shortcut=="practice"||text=="打开练习场"){HidePicker();OpenPractice();return;}
        if(pending!=null||manual!=null){
            // Only the visible confirmation button can spend a pending click.
            if(fromEnter){Brief("Check the preview, then click the confirmation button.");return;}
            Run("act");return;
        }
        bool plan=Regex.IsMatch(text,@"[《》]|^(?:请|请帮我|帮我)?(?:输入|填入|写入|在两个窗口|在两边|在当前窗口)");
        if(!plan){
            try{Command.Read(text);}
            catch(Halt){
                HidePicker();
                Status(Command.Negative(text)?"Stopped. No command was run.":
                    "Unsupported command. Try “open browser”, “scroll down” or “click 6”.");
                return;
            }
        }
        if(target.SelectedItem==null&&(!plan||!Regex.IsMatch(text,"《[^》]+》"))){
            ShowPicker();return;
        }
        HidePicker();
        if(plan){RunCommand("plan");return;}
        Run(fromEnter?"preview":"act");
    }
    bool choosingDirectory;
    void DismissApps(){
        if(choosingDirectory||UI<Border>("Apps").Visibility==Visibility.Visible)ActionTitle("");
        choosingDirectory=false;
        UI<Border>("Apps").Visibility=Visibility.Collapsed;
        UI<ComboBox>("AppChoices").ItemsSource=null;
    }
    bool launchSent;
    // A blocked Shell provider must never leave the bar disabled. Observe any
    // late exception and let the cancelled token prohibit a deferred launch.
    static async Task<T> WithDeadline<T>(Task<T> work,CancellationTokenSource source,int ms){
        var token=source.Token;
        if(await Task.WhenAny(work,Task.Delay(ms,token))!=work){
            ObserveLater(work);
            token.ThrowIfCancellationRequested();
            source.Cancel();
            throw new TimeoutException();
        }
        return await work;
    }
    static void ObserveLater(Task work){
        work.ContinueWith(t=>GC.KeepAlive(t.Exception),TaskContinuationOptions.OnlyOnFaulted);
    }
    async void LaunchApp(string query, AppEntry choice,FolderIntent folders=null,FolderChoice folder=null){
        if(closed||running!=null)return;
        HidePicker();SafeDefaults();
        target.SelectedItem=null;
        Clear();
        var cancel=running=new CancellationTokenSource();
        int id=++revision;
        var token=cancel.Token;
        Busy(true);Activity("Looking for "+query+"…");
        try{
            if(handle!=IntPtr.Zero)escapeInstalled=Win.RegisterHotKey(handle,ESC,0x4000,27);
            Halt.Unless(escapeInstalled,"Esc is unavailable. Nothing was launched.");
            string result;
            {
                if(folders!=null&&folder==null){
                    var candidates=await WithDeadline(Task.Run(()=>FolderNavigation.Resolve(folders,token),token),cancel,3500);
                    if(closed||id!=revision||token.IsCancellationRequested)return;
                    if(candidates[0].Suggested){
                        var picker=UI<ComboBox>("AppChoices");
                        picker.ItemsSource=candidates;
                        picker.SelectedIndex=candidates.Length==1?0:-1;
                        choosingDirectory=true;
                        UI<Border>("Apps").Visibility=Show(candidates.Length>1);
                        ActionTitle("Confirm open");
                        Status(candidates.Length==1?"Folder not found. Did you mean "+candidates[0]+"?":"Folder not found. Choose a suggestion and check its path before confirming.");
                        return;
                    }
                    folder=candidates[0];
                }
                if(folders==null&&choice==null){
                    var apps=await WithDeadline(AppCatalog.Lookup(query,token),cancel,4500);
                    if(closed||token.IsCancellationRequested||id!=revision)return;
                    if(apps.Length==0){Status("Could not find “"+query+"”. Use the app name shown in Windows Start.");return;}
                    if(apps.Length!=1||apps[0].Association==null&&LaunchIntent.Normalize(apps[0].Name)!=LaunchIntent.Normalize(query)){
                        var list=UI<ComboBox>("AppChoices");
                        list.ItemsSource=apps;
                        list.SelectedIndex=apps.Length==1?0:-1;
                        UI<Border>("Apps").Visibility=Visibility.Visible;
                        ActionTitle("Confirm open");
                        Status("Check the matches, select an app and click Confirm open.");
                        return;
                    }
                    choice=apps[0];
                }
                Activity("Opening "+(folder==null?choice.Name:(folder.DirectoryPath??"File Explorer"))+"…");
                Action dispatch=()=>view.Dispatcher.Invoke(new Action(()=>{
                    token.ThrowIfCancellationRequested();
                    if(closed||running!=cancel||revision!=id)throw new OperationCanceledException();
                    launchSent=true;
                    UnregisterEsc();
                }));
                var opening=folder==null?AppCatalog.Open(choice,token,dispatch):FolderNavigation.Open(folder,token,dispatch);
                result=await WithDeadline(opening,cancel,11000);
            }
            if(closed||token.IsCancellationRequested||id!=revision)return;
            if(result.StartsWith("已打开",StringComparison.Ordinal)){goal.Clear();Brief(EngineMessages.English(result));}
            else Status(EngineMessages.English(result));
        }catch(OperationCanceledException){}
         catch(TimeoutException){
            if(!closed&&id==revision)Status(launchSent?"Launch requested. Window verification timed out. Check the taskbar.":"Windows app list did not respond. Nothing was launched. Try again.");
        }
         catch(Exception e){
            if(!closed&&id==revision)Status(e is Halt?EngineMessages.English(e.Message):folders!=null?"Could not open the folder. Check the path and permissions.":"Could not open the app. Check that it is installed and available in Windows Start.");
        }finally{
            UnregisterEsc();
            if(running==cancel){
                launchSent=false;running=null;
                if(!closed)Busy(false);
            }
            cancel.Dispose();
        }
    }
}
}
