using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Wiggle {
internal sealed partial class Panel {
    // The decoder may suggest, revise and withdraw. Only this panel owns the
    // draft. A user edit ends recording and prevents any later ASR write.
    async Task<string> StreamText(int id,CancellationTokenSource session,Action ready,DraftEvidence draftEvidence){
        string before=goal.Text;
        bool offered=false,editing=false,changing=false,done=false,success=false;
        string written=before;
        var indicator=UI<TextBlock>("Mode");
        string original=indicator.Text;
        var previousVisibility=indicator.Visibility;
        int latest=0;
        using(var follow=CancellationTokenSource.CreateLinkedTokenSource(session.Token)){
            Action take=()=>{
                if(!offered||changing||editing||done)return;
                editing=true;
                follow.Cancel();
            };
            TextChangedEventHandler changed=(s,e)=>take();
            MouseButtonEventHandler clicked=(s,e)=>take();
            TextCompositionEventHandler composition=(s,e)=>take();
            KeyEventHandler key=(s,e)=>{
                switch(e.Key){
                    case Key.Escape:case Key.LeftShift:case Key.RightShift:case Key.LeftCtrl:
                    case Key.RightCtrl:case Key.LeftAlt:case Key.RightAlt:case Key.LWin:
                    case Key.RWin:case Key.Enter:return;
                    default:take();break;
                }
            };
            goal.TextChanged+=changed;goal.PreviewMouseDown+=clicked;goal.PreviewKeyDown+=key;
            TextCompositionManager.AddPreviewTextInputStartHandler(goal,composition);
            Action<string,bool> show=(s,canEdit)=>{
                int version=Interlocked.Increment(ref latest);
                view.Dispatcher.BeginInvoke(new Action(()=>{
                    if(done||closed||editing||session!=running||revision!=id||version!=Volatile.Read(ref latest)||
                       session.IsCancellationRequested)return;
                    if(goal.Text!=written){editing=true;follow.Cancel();return;}
                    changing=true;
                    try{
                        offered=canEdit&&s.Length>0&&s.Length<=goal.MaxLength;
                        goal.Visibility=offered?Visibility.Visible:Visibility.Hidden;
                        goal.IsReadOnly=!offered;
                        UI<TextBlock>("LiveState").Visibility=offered?Visibility.Collapsed:Visibility.Visible;
                        indicator.Visibility=Visibility.Visible;
                        indicator.Text=offered?"Editable · Listening":"Dictating";
                        if(offered){
                            written=s;draftGuard.Hold(written);goal.Text=s;
                            goal.CaretIndex=goal.Text.Length;
                            if(view.IsActive)goal.Focus();
                            goal.ScrollToEnd();
                        }else{
                            written=before;draftGuard.Hold(before);if(goal.Text!=before)goal.Text=before;
                            string visible=s.Length>21?"…"+s.Substring(s.Length-21):s;
                            Activity(visible.Length==0?"Keep speaking…":visible);
                        }
                    }finally{changing=false;}
                }));
            };
            try{
                string text=await LocalDictation.Listen(follow.Token,ready,show,draftEvidence);
                if(editing)return null;
                session.Token.ThrowIfCancellationRequested();
                Halt.Unless(text.Length<=goal.MaxLength,"Draft too long. Try a shorter phrase.");
                success=true;return text;
            }catch(OperationCanceledException){
                if(!editing)throw;
                return null;
            }finally{
                done=true;
                goal.TextChanged-=changed;goal.PreviewMouseDown-=clicked;goal.PreviewKeyDown-=key;
                TextCompositionManager.RemovePreviewTextInputStartHandler(goal,composition);
                if(!closed){
                    if(!editing&&!success&&goal.Text==written){
                        draftGuard.Hold(before);
                        goal.Text=before;
                    }
                    if(editing)draftGuard.Edit(goal.Text);
                    indicator.Text=original;
                    indicator.Visibility=previousVisibility;
                    Modes();
                    if(editing)Brief(draftGuard.Blocked?DraftLocked:"Dictation stopped · Your edits were kept");
                }
            }
        }
    }
}
}
