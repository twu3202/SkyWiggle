using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
internal static class Voice {
    internal static SpeechRecognitionEngine NewRecognizer() {
        var language=new CultureInfo("zh-CN");
        var installed=SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r=>r.Culture.Name==language.Name);
        Halt.Unless(installed!=null,"本机缺少普通话离线识别器，请改用文字。");
        var engine=new SpeechRecognitionEngine(installed);
        try {
            engine.InitialSilenceTimeout=TimeSpan.FromSeconds(5);
            engine.BabbleTimeout=TimeSpan.FromSeconds(4);
            engine.EndSilenceTimeout=TimeSpan.FromMilliseconds(340);
            engine.EndSilenceTimeoutAmbiguous=TimeSpan.FromMilliseconds(600);
            engine.MaxAlternates=4;
            var list=new List<string>{"向下滚动","向上滚动","往上滚动","往下滚动","向上翻页","向下翻页","往上翻","往下翻","向下滚动一页","向上滚动一页","上一页","下一页","回到上面","继续往下","上翻一页","下翻一页"};
            foreach(string verb in new[]{"回到","返回","退回","翻到","跳到","转到","进入","打开","显示","切到","切换到","前往","请翻到","请转到","请打开","帮我翻到","去",""})
                foreach(string page in new[]{"上页","上一页","下页","下一页"})
                    if(!list.Contains(verb+page))list.Add(verb+page);
            foreach(string d in Command.Digits){
                foreach(string form in new[]{"点击{0}键","按下数字{0}","点击数字{0}","点一下数字{0}","点击{0}","按下{0}键","点一下{0}键"})
                    list.Add(string.Format(form,d));
            }
            foreach(string n in Command.Numbers){
                list.Add("点击编号"+n);list.Add("选择编号"+n);
            }
            foreach(string menu in new[]{"文件","编辑","视图","帮助"}){
                list.Add("展开"+menu+"菜单");list.Add("打开"+menu+"菜单");
            }
            foreach(string label in new[]{"文件","设置","工具","编辑","帮助","首页","查看","返回","刷新","搜索","播放","下一页","上一页","更多","放大","缩小","历史记录","收藏","视频","图片","音乐","前进","新建","选项","关于","窗口","目录","下载","下一步","文字","主页","插入","格式","视图","菜单","计算器","数字","开始","字体"})
                list.Add("点击文字"+label);
            var choices=new GrammarBuilder{Culture=language};
            choices.Append(new Choices(list.ToArray()));
            engine.LoadGrammar(new Grammar(choices));
            var cancel=new GrammarBuilder{Culture=language};
            cancel.Append(new Choices("停","停止","先停一下","先别动","不要","等一下","取消","等等","别点了","不要操作","算了","不对","请勿","停止操作","暂停","不要点击","先别点"));
            engine.LoadGrammar(new Grammar(cancel));
            var before=new GrammarBuilder{Culture=language};
            before.Append(new Choices("不要","先不要","别","请勿","请不要","不用","千万别"));
            before.Append(choices);
            engine.LoadGrammar(new Grammar(before));
            var after=new GrammarBuilder{Culture=language};
            after.Append(choices);
            after.Append(new Choices("别点了","不要","先不要","停","取消","不对","算了","不要按","先停一下","不要点","然后取消","不对不要","等等","别按了"));
            engine.LoadGrammar(new Grammar(after));
            return engine;
        } catch {engine.Dispose();throw;}
    }
    static string Accepted(RecognitionResult result,bool veto){
        Halt.Unless(result!=null && !veto && !Command.Negative(result.Text),"未听清或听到取消，未执行。");
        Halt.Unless(result.Confidence>=.55f,"语音置信度不足，未执行。");
        Halt.Unless(!result.Alternates.Any(a=>Command.Negative(a.Text) && a.Confidence>=.3f),"有否定或停止的可能，未执行。");
        var plan=Command.Read(result.Text);
        foreach(var option in result.Alternates){
            if(option.Text==result.Text || result.Confidence-option.Confidence>.0025f)continue;
            var other=Command.Read(option.Text)[0];
            Halt.Unless(other.Goal==plan[0].Goal && other.Region==plan[0].Region && other.Literal==plan[0].Literal,"两个识别结果过于接近，未执行。");
        }
        Halt.Unless(plan.Length==1,"每次只听一句。");
        return result.Text;
    }
    public static Task<string> Listen(CancellationToken token,Action ready){
        return Recognize(token,ready,null);
    }
    public static Task<string> Listen(CancellationToken token,Action ready,Action<string> hypothesis){
        return Listen(token,ready,WithConfidence(hypothesis));
    }
    public static Task<string> Listen(CancellationToken token,Action ready,Action<string,float> hypothesis){
        return Recognize(token,ready,null,hypothesis);
    }
    internal static Action<string,float> WithConfidence(Action<string> sink){
        if(sink==null)return null;
        return (text,confidence)=>sink(text);
    }
    // A partial is a replaceable hint only. Never run input actions from this callback.
    // A null hint invalidates any outstanding prediction, including in-flight work.
    static bool Conflicts(string previous,string next){
        if(previous==null || previous==next)return false;
        if(!next.StartsWith(previous,StringComparison.Ordinal))return true;
        // Even an extension can change a complete command, e.g. 编号三 -> 编号三十.
        Command first;
        try{first=Command.Read(previous)[0];}catch(Halt){return false;}
        try{
            var plan=Command.Read(next);
            return plan.Length!=1 || first.Goal!=plan[0].Goal || first.Region!=plan[0].Region ||
                first.Literal!=plan[0].Literal;
        }catch(Halt){return true;}
    }
    internal static async Task<string> Recognize(CancellationToken token,Action ready,Stream sample,
            Action<string,float> hypothesis=null,SpeechAudioFormatInfo format=null,Action negative=null){
        token.ThrowIfCancellationRequested();
        using(var engine=NewRecognizer()) {
            var gate=new object();
            bool veto=false,closed=false,accepted=false;
            string previous=null;
            // Keep engine cleanup off its own event stack. Never deliver a hint after close.
            var tcs=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action revoke=()=>{
                previous=null;
                if(hypothesis!=null)hypothesis(null,0);
            };
            engine.SpeechHypothesized+=(s,e)=>{
                lock(gate){
                    if(closed || token.IsCancellationRequested)return;
                    try{
                        var part=e.Result;
                        if(part==null || string.IsNullOrWhiteSpace(part.Text)){revoke();return;}
                        // A weak one-syllable guess on the onset of 点击 may be a false stop.
                        // Always revoke it, but only a stronger negative vetoes the final.
                        if(Command.Negative(part.Text)){
                            if(part.Confidence>=.40f){veto=true;if(negative!=null)negative();}
                            revoke();return;
                        }
                        if(hypothesis==null || veto)return;
                        if(Conflicts(previous,part.Text))revoke();
                        if(token.IsCancellationRequested || closed)return;
                        previous=part.Text;
                        hypothesis(previous,part.Confidence);
                    }catch(Exception err){closed=true;tcs.TrySetException(err);}
                }
            };
            engine.SpeechRecognitionRejected+=(s,e)=>{
                lock(gate){
                    if(closed)return;
                    veto=true;
                    try{if(negative!=null)negative();revoke();}catch(Exception err){closed=true;tcs.TrySetException(err);}
                }
            };
            engine.RecognizeCompleted+=(s,e)=>{
                lock(gate){
                    if(closed)return;
                    closed=true;
                    if(e.Cancelled||token.IsCancellationRequested){tcs.TrySetCanceled();return;}
                    try{
                        if(e.Error!=null)throw e.Error;
                        string final=Accepted(e.Result,veto);
                        if(Conflicts(previous,final))revoke();
                        tcs.TrySetResult(final);
                    }catch(Exception err){tcs.TrySetException(err);}
                }
            };
            if(format!=null) engine.SetInputToAudioStream(sample,format);
            else if(sample==null) engine.SetInputToDefaultAudioDevice();
            else engine.SetInputToWaveStream(sample);
            string result;
            try {
                using(token.Register(()=>tcs.TrySetCanceled()))
                using(var timeout=new CancellationTokenSource())
                using(timeout.Token.Register(()=>tcs.TrySetException(new Halt("监听已超时，未执行。")))){
                    token.ThrowIfCancellationRequested();
                    engine.RecognizeAsync(RecognizeMode.Single);
                    token.ThrowIfCancellationRequested();
                    ready();
                    timeout.CancelAfter(9500);
                    result=await tcs.Task.ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                accepted=true;
            } finally {
                lock(gate){closed=true;}
                try {engine.RecognizeAsyncCancel();} catch {}
                try {engine.SetInputToNull();}catch {}
                if((!accepted || token.IsCancellationRequested) && previous!=null)
                    try{revoke();}catch(Exception){}
            }
            token.ThrowIfCancellationRequested();
            return result;
        }
    }
}
}
