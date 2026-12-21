using System;
using System.Drawing;
using System.Windows.Forms;
namespace Wiggle {
// Standalone disposable target. No persistence, submit button or automation.
internal sealed class BlankPad : Form {
    internal readonly TextBox Field;
    public BlankPad(){
        Text="Blank Pad";
        FormBorderStyle=FormBorderStyle.FixedSingle;
        AutoScaleMode=AutoScaleMode.None;
        ClientSize=new Size(620,220);MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(240,244,250);
        Controls.Add(new Label{Text="空白练习纸",Bounds=new Rectangle(32,28,520,34),
            ForeColor=Color.FromArgb(28,51,86),Font=new Font("Microsoft YaHei UI",15f,FontStyle.Bold)});
        Controls.Add(new Label{Text="内容只留在这个窗口，关闭即丢弃。",Bounds=new Rectangle(34,74,510,28),
            ForeColor=Color.FromArgb(71,90,114),Font=new Font("Microsoft YaHei UI",10f)});
        Field=new TextBox{Multiline=true,BorderStyle=BorderStyle.FixedSingle,BackColor=Color.White,
            Font=new Font("Microsoft YaHei UI",14f),Bounds=new Rectangle(34,117,552,63)};
        Controls.Add(Field);
        ActiveControl=Field;
    }
    [STAThread] static void Main(){using(var pad=new BlankPad())Application.Run(pad);}
}
}
