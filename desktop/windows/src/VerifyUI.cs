using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wiggle {
internal sealed partial class Panel {
    static bool HasSelector(DependencyObject node){
        var element=node as UIElement;
        if(element!=null&&element.Visibility!=Visibility.Visible)return false;
        if(node is ComboBox)return true;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(HasSelector(VisualTreeHelper.GetChild(node,i)))return true;
        return false;
    }
    static void CheckUI(bool ok,string reason){
        if(!ok)throw new InvalidOperationException(reason);
    }
    // Detached WPF tree. No Show, hotkeys, recording, capture or app launch.
    public static void VerifyUI(){
        var p=new Panel();
        try{
            CheckUI(p.view.Title=="SkyWiggle Desktop","window title");
            CheckUI(!Gpu.Online,"CPU dictation only");
            var fields=typeof(Panel).GetFields(BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static);
            CheckUI(!fields.Any(f=>f.FieldType.Namespace=="System.Windows.Forms"),"no shell controls");
            CheckUI(String.Equals(p.view.Language.IetfLanguageTag,"en-US",StringComparison.OrdinalIgnoreCase)&&p.UI<TextBlock>("Hint").Text.Contains("Ctrl+L")&&p.view.ShowInTaskbar,"English command bar");
            CheckUI(p.UI<Border>("SettingsPanel").Visibility==Visibility.Collapsed&&
                !p.UI<Border>("SettingsPanel").IsEnabled,"no settings drawer");
            var root=p.UI<Border>("Layout");
            root.Measure(new Size(610,Double.PositiveInfinity));
            root.Arrange(new Rect(0,0,610,root.DesiredSize.Height));
            CheckUI(root.DesiredSize.Height==82&&!HasSelector(root),"compact bar only");
            p.goal.Text="click 6";p.draftGuard.Hold(p.goal.Text);
            p.Submit(true);
            CheckUI(p.UI<TextBlock>("Status").Text==DraftLocked,"English guard message");
            p.UI<Button>("Stop").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckUI(p.UI<TextBlock>("Status").Text.StartsWith("Stopped"),"stop");
            CheckUI(Command.Read(EnglishCommand.Canonical("click 6"))[0].Query==6,"digit");
            CheckUI(Command.Read(EnglishCommand.Canonical("scroll down"))[0].Direction==1,"scroll");
            CheckUI(Command.Read(EnglishCommand.Canonical("click \"Help\""))[0].Literal=="Help","literal");
            CheckUI(Command.Read("点击六键")[0].Query==6&&Command.Read("向下滚动")[0].Direction==1,"Chinese commands");
            var plan=Goals.Parse(EnglishCommand.Canonical("type \"hello\""),new[]{"Test window"},-1);
            CheckUI(plan.Count==1&&plan[0].Role=="edit"&&plan[0].Literal=="hello","typed task");
            Console.WriteLine("PASS compact English UI, draft lock and bilingual command routing");
        }finally{
            p.toast.Stop();p.vision.Dispose();
        }
    }
}
}
