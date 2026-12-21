using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Wiggle {
internal sealed class BarInstance : IDisposable {
    readonly EventWaitHandle request;
    readonly RegisteredWaitHandle listener;
    public readonly bool First;
    public BarInstance(string name,Dispatcher ui,Action show){
        bool first;
        request=new EventWaitHandle(false,EventResetMode.AutoReset,name,out first);
        First=first;
        if(!first){request.Set();return;}
        listener=ThreadPool.RegisterWaitForSingleObject(request,delegate(object state,bool timeout){
            if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Loaded,show);
        },null,Timeout.Infinite,false);
    }
    public void Dispose(){
        if(listener!=null)listener.Unregister(null);
        request.Dispose();
    }
}

internal sealed partial class Panel {
    bool parked;
    void Park(){
        if(closed||parked)return;
        parked=true;
        Stop("已接管");
        composing=false;
        // Retain the draft but never the previous target or approval.
        target.SelectedItem=null;
        Status("");
        // A hidden HWND loses its taskbar entry. Iconify it so one click
        // restores the same WPF tree, without a separate notification icon.
        if(view.WindowState!=WindowState.Minimized)view.WindowState=WindowState.Minimized;
    }
    void RestoreInput(){
        if(closed||!view.IsVisible||view.WindowState==WindowState.Minimized)return;
        parked=false;
        if(running==null){goal.Focus();Keyboard.Focus(goal);}
    }
    public void Recall(){
        if(closed)return;
        if(!view.IsVisible)view.Show();
        if(view.WindowState==WindowState.Minimized)view.WindowState=WindowState.Normal;
        view.Activate();
        RestoreInput();
    }
    void BindLifetime(){
        view.StateChanged+=(s,e)=>{
            if(view.WindowState==WindowState.Minimized)Park();
            else if(parked)RestoreInput();
        };
        view.Activated+=(s,e)=>{if(parked)RestoreInput();};
    }
}
}
