using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace Wiggle {
// The parser produces desired states, never a per-application action list.
internal sealed class Objective {
    public int Window;
    public string Role,Literal;
    public bool IsText {get{return Role=="edit"||Role=="search"||Role=="count"||Role=="convert";}}
    public override string ToString(){return Role+" "+Literal;}
}
internal sealed class Move {
    public string kind="stop",value="",method="",reason="";
    public int x=-1,y=-1,target=-1;
    public double ms=0;
    public bool menu,field,disclosure;
    public static Move Of(string k,string why){return new Move{kind=k,reason=why};}
}
internal static class Goals {
    static string Compact(string text){return Regex.Replace(text.Trim().ToLowerInvariant(),@"\s+"," ");}
    static readonly Regex Risk=new Regex(@"删除|付款|购买|下单|发送|转账|登录|密码|验证码|提交|发布|清空|重置|退出|安装|运行程序|下载|授权|格式化|终端|shutdown|delete|remove|pay\b|buy\b|send\b|install|submit|transfer|password|reset\b|post\b|publish|confirm|allow\b|accept\b|logout|sign.?in|save\b|checkout",RegexOptions.IgnoreCase);
    public static int Resolve(string name,string[] titles){
        string want=Compact(name);
        Halt.Unless(want.Length>0,"窗口名为空。");
        var all=Enumerable.Range(0,titles.Length).Where(i=>Compact(titles[i]).Contains(want)).ToList();
        var exact=all.Where(i=>Compact(titles[i])==want).ToList();
        if(exact.Count==1)return exact[0];
        Halt.Unless(all.Count==1,all.Count==0?"找不到已授权的窗口："+name:"窗口名不唯一："+name);
        return all[0];
    }
    static void CheckText(string t){
        Halt.Unless(!String.IsNullOrWhiteSpace(t)&&t.Length<=128&&
            !t.Any(c=>char.IsControl(c)||char.IsSurrogate(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format),
            "内容为空、过长或有控制字符。");
    }
    static string Verb(string part){
        if(Regex.IsMatch(part,@"转换为|转换成|转成|变为|转为|转大写|转小写|改成|转换格式|做格式转换"))return "convert";
        if(Regex.IsMatch(part,@"关闭|关掉|取消勾选"))return "off";
        if(Regex.IsMatch(part,@"开启|启用|勾选"))return "on";
        if(Regex.IsMatch(part,@"菜单|选单|下拉"))return "menu";
        if(Regex.IsMatch(part,@"词数|字数|单词数|统计|计数|多少个词|多少个单词"))return "count";
        if(Regex.IsMatch(part,@"查找|搜索|搜一下|检索|筛选|查询|搜出|搜一搜|搜|过滤|找出|匹配"))return "search";
        if(Regex.IsMatch(part,@"键入|填入|写入|写下|输入|填上|添加文本|插入|录入|写上|记下|填写"))return "edit";
        if(Regex.IsMatch(part,@"点|选择|选中|打开|展开|显示|切换到|切到|启用|开启|关闭|关掉|取消勾选"))return "label";
        if(Regex.IsMatch(part,@"切换|激活|转到|前台"))return "window";
        return "";
    }
    public static List<Objective> Parse(string text,string[] titles,int active){
        Halt.Unless(titles!=null&&titles.Length>=1&&titles.Length<=16&&titles.All(t=>t!=null&&t.Length<=500),"请限定目标窗口。");
        Halt.Unless(!String.IsNullOrWhiteSpace(text)&&text.Length<=350&&!Regex.IsMatch(text,@"[\x00-\x1f\u007f\u00a7\u00a4]"),"输入一条简短目标。");
        Halt.Unless(!StopIntent.Hard(text)&&!Risk.IsMatch(text)&&!StopIntent.Denied(EnglishCommand.IntentText(text)),"检测到否定、接管或敏感操作。");
        var values=new List<string>();
        string expr=Regex.Replace(text.Trim(),@"[「“""]([^」”""]+)[」”""]",m=>{
            string s=m.Groups[1].Value;CheckText(s);values.Add(s);return "§"+(values.Count-1)+"§";
        });
        expr=Regex.Replace(expr,@"《([^《》]+)》",m=>"¤"+Resolve(m.Groups[1].Value,titles)+"¤");
        if(!expr.Contains("¤")){
            foreach(int i in Enumerable.Range(0,titles.Length).OrderByDescending(j=>titles[j].Length)){
                string name=titles[i];
                if(name.Length>=2&&expr.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0)
                    expr=Regex.Replace(expr,Regex.Escape(name),"¤"+Resolve(name,titles)+"¤",RegexOptions.IgnoreCase);
            }
        }
        Halt.Unless(!Regex.IsMatch(expr,"[《》「」“”\"]"),"窗口名或文字引号不完整。");
        var chunks=Regex.Split(expr,@"[，,；;。]|然后|接着|与此同时|同时|再(?=在|到|让|把|去)|并且|并(?=在|让|把|到|去|打开|展开|选择|输入|写|查|搜)").Where(x=>x.Trim().Length>0).ToArray();
        var desired=new List<Objective>();int scope=active;
        var carry=new List<int>();string previous=null;
        foreach(string part in chunks){
            var ids=Regex.Matches(part,"¤([0-9]+)¤").Cast<Match>().Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToList();
            var args=Regex.Matches(part,"§([0-9]+)§").Cast<Match>().Select(m=>values[int.Parse(m.Groups[1].Value)]).ToList();
            string role=Verb(part);
            if(role=="" && ids.Count>0 && args.Count==0 && chunks.Length>1){carry.AddRange(ids);continue;}
            if(carry.Count>0){ids=carry.Concat(ids).Distinct().ToList();carry.Clear();}
            if(ids.Count==0){
                if(Regex.IsMatch(part,@"所有窗口|两个窗口|两边|各个窗口")){
                    // A collective objective does not specify an order.
                    // Apply the same request to the active window first.
                    ids=Enumerable.Range(0,titles.Length).OrderBy(i=>i==active?0:1).ToList();
                }
                else if(titles.Length==1)ids.Add(0);
                else if(scope>=0&&scope<titles.Length&&!Regex.IsMatch(part,@"在\S{1,30}(?:中|里|窗口)|另一个窗口"))ids.Add(scope);
            }
            Halt.Unless(ids.Count>0,"请用《窗口名》指明目标。");
            if(role=="label"&&args.Count==0&&Regex.IsMatch(part,"切到|切换到|显示|激活"))role="window";
            Halt.Unless(role!="","暂不支持这个目标。");
            if(args.Count==0&&role!="window"){
                // Bind literals locally. A quote in another clause is never a default.
                string plain=Regex.Replace(part,@"¤\d+¤|[。！!?？]","").Trim();
                var m=Regex.Match(plain,@"(?:输入|写入|键入|填写|搜索|查找|点击|展开|打开|选择|填入|统计|检索)(?:文字|一下)?\s*(.+?)(?:的词数|的字数|菜单)?$");
                string valueHere=m.Groups[1].Value.Trim();
                bool textRole=role=="search"||role=="edit"||role=="count"||role=="convert";
                bool reference=Regex.IsMatch(valueHere,@"^(?:同样|相同|同一段|同一个|上一段|原文|这个词|该词|这段|同词)(?:的)?(?:文字|内容|文本|词)?$");
                if(valueHere.Length==0 && Regex.IsMatch(plain,@"(?:同样|相同|上一段)(?:的内容)?(?:输入|写入|搜索|查找|填入|统计|检索)$"))
                    reference=true;
                if(reference){
                    Halt.Unless(textRole&&previous!=null,"请用「文字」指定内容或标签。");
                    args.Add(previous);
                }else{
                    Halt.Unless(valueHere.Length>0&&!Regex.IsMatch(valueHere,@"^(?:它|那个|这个|一样|同上|前者|后者|刚才|上述|之前|文字|一下|上一个|另一个|上面那个|相同的那个)$"),
                        "请用「文字」指定内容或标签。");
                    args.Add(valueHere);
                }
            }
            Halt.Unless(args.Count<=1,"一句中多个值不明确，请分句。");
            string value=args.FirstOrDefault()??"";
            if(role!="window")CheckText(value);
            if(role=="edit"||role=="search"||role=="count"||role=="convert")previous=value;
            foreach(int i in ids){
                Halt.Unless(!desired.Any(g=>g.Window==i&&g.Role==role),"同一窗口有重复目标，已停止。");
                desired.Add(new Objective{Window=i,Role=role,Literal=value});
            }
            scope=ids.Last();
        }
        Halt.Unless(carry.Count==0&&desired.Count>=1&&desired.Count<=6,"本次支持 1 至 6 个清晰目标。");
        return desired;
    }
}

internal sealed class Planner {
    // Recompute the least expensive unmet objective after each observation.
    // An open menu is transient and should be reached last. Focus is a
    // hypothesis until the input boundary reports that the field accepted text.
    readonly List<Objective> todo;
    readonly bool recover;
    Objective current;
    Move last;
    int tries,steps;
    bool touched,entered,opened;
    readonly List<Point> rejected=new List<Point>();
    public Planner(List<Objective> needs,bool recovery=true){todo=new List<Objective>(needs);recover=recovery;}
    public int Remaining {get{return todo.Count;}}
    void Complete(){todo.Remove(current);current=null;rejected.Clear();tries=0;touched=false;entered=false;opened=false;}
    static Point? CheckBoxAt(Bitmap b,Point label,int letters){
        int reach=Math.Min(190,letters*6+24);
        // A nearly square perimeter, blank margin and either solid fill with
        // a light check, or empty white interior. Avoid bordering paragraphs.
        for(int x=label.X-10;x>=Math.Max(16,label.X-reach);x--){
            for(int r=5;r<=11;r++)for(int dy=-3;dy<=3;dy++){
                int y=label.Y+dy;
                if(y<r+3||y>=b.Height-r-3||x>=b.Width-r-3)continue;
                if(b.GetPixel(x-r,y).GetBrightness()>.75||b.GetPixel(x+r,y).GetBrightness()>.75||
                   b.GetPixel(x,y+r).GetBrightness()>.75||b.GetPixel(x,y-r).GetBrightness()>.75)continue;
                int edges=0,margin=0;
                for(int t=1-r;t<r;t++)foreach(int sign in new[]{-1,1}){
                    if(b.GetPixel(x+sign*r,y+t).GetBrightness()<.78)edges++;
                    if(b.GetPixel(x+t,y+sign*r).GetBrightness()<.78)edges++;
                    if(b.GetPixel(x+sign*(r+2),y+t).GetBrightness()>.87)margin++;
                    if(b.GetPixel(x+t,y+sign*(r+2)).GetBrightness()>.87)margin++;
                }
                if(edges>=(2*r-1)*3.6&&margin>=(2*r-1)*3.7)return new Point(x,y);
            }
        }
        return null;
    }
    public Move Step(int active,Bitmap image,string feedback){
        if(last!=null){
            if(last.kind=="switch"){
                Halt.Unless(feedback=="ok"&&active==last.target,"切换未生效。");
            }else{
                Halt.Unless(current!=null&&active==current.Window,"窗口变化，已停止。");
                if(feedback=="no_focus"&&last.kind=="type"&&recover&&tries<3){
                    touched=false;
                }else{
                    Halt.Unless(feedback=="ok"||feedback=="unchanged","操作未确认，不会重发。");
                    if(last.disclosure){Halt.Unless(feedback=="ok","没有看到面板展开。");opened=true;}
                    else if(last.field)touched=true;
                    else if(last.kind=="type"&&feedback=="unchanged")throw new Halt("输入后未看到变化。");
                    else if(last.kind=="type"&&current.Role=="count")entered=true;
                    else if(feedback=="unchanged"&&last.kind=="click")throw new Halt("点击后未看到变化。");
                    else Complete();
                }
            }
            last=null;
        }
        if(++steps>13)throw new Halt("超出动作上限。");
        while(todo.Count>0){
            if(current==null)current=!recover?todo[0]:todo.OrderBy(g=>(g.Window==active?0:2)+(g.Role=="menu"?8:0)+(g.IsText?0:1)).First();
            if(active!=current.Window)return last=new Move{kind="switch",target=current.Window,reason="需激活目标窗口"};
            if(current.Role=="window"){Complete();continue;}
            Halt.Unless(image!=null,"没有新画面。");
            if(entered){
                var button=Ground.Caption(image,@"^(?:count(?:\s+(?:words?|characters?|letters?|tokens?|lines?))?|calculate|统计|计数|计算|字数统计)$");
                Halt.Unless(button.HasValue,"已输入，未确认唯一的计数按钮。");
                return last=new Move{kind="click",target=active,x=button.Value.X,y=button.Value.Y,
                    method="caption",reason="输入后按目标寻找可见计算按钮"};
            }
            if(current.IsText&&touched)
                return last=new Move{kind="type",value=current.Literal,target=active,reason="已有输入焦点候选"};
            if(current.IsText){
                string role=current.Role=="search"?"search":Regex.IsMatch(current.Literal,@"^-?\d+(\.\d+)?$")?"number":"edit";
                var points=FindField.Rank(image,role);
                foreach(var p in points){
                    if(rejected.Any(q=>Math.Abs(q.X-p.X)<20&&Math.Abs(q.Y-p.Y)<12))continue;
                    rejected.Add(p);tries++;
                    return last=new Move{kind="click",target=active,x=p.X,y=p.Y,field=true,method="pixel-field",
                        reason=tries==1?"从画面定位输入区":"重新定位未获得焦点的输入区"};
                }
                if(recover&&tries==0){
                    tries++;return last=new Move{kind="type",target=active,value=current.Literal,reason="仅尝试已有编辑焦点"};
                }
                throw new Halt("未找到可用的输入区。");
            }
            string method;
            if(current.Role=="on"||current.Role=="off"){
                // Prose can mention the option. Require a neighbouring square
                // with a legible state before clicking, else try a disclosure.
                Point? mark=null;
                try{
                    Point label=Ground.Locate(image,current.Literal,out method);
                    mark=CheckBoxAt(image,label,current.Literal.Length);
                }catch(Halt){}
                if(mark.HasValue) {
                    var p=mark.Value;
                    int ink=0;
                    for(int x=-3;x<=3;x++)for(int y=-3;y<=3;y++)
                        if(image.GetPixel(p.X+x,p.Y+y).GetBrightness()<.78)ink++;
                    Halt.Unless(ink==0||ink>=12,"选项状态不清。");
                    if((ink>0)==(current.Role=="on")){Complete();continue;}
                    return last=new Move{kind="click",target=active,x=p.X,y=p.Y,method="checkbox",reason="按当前勾选状态切换"};
                }
                Halt.Unless(!opened,"未找到目标旁的复选框。");
                var panel=Ground.Caption(image,@"^[^a-z0-9]*(?:(?:more|advanced|additional|extra|filter|search|all|show)\s+)?(?:settings|options|preferences|filters|details|parameters|设置|选项|更多|高级选项)\W*$");
                Halt.Unless(panel.HasValue,"没有可确认的复选框或设置入口。");
                return last=new Move{kind="click",disclosure=true,target=active,x=panel.Value.X,y=panel.Value.Y,
                    method="disclosure",reason="目标选项不可见，展开设置后重新观察"};
            }
            Point point=Ground.Locate(image,current.Literal,out method);
            return last=new Move{kind="click",target=active,x=point.X,y=point.Y,method=method,
                menu=current.Role=="menu",reason=current.Role=="menu"?"展开菜单":"定位可见标签"};
        }
        return Move.Of("done","预定操作已完成，需独立核验结果。");
    }
}
}
