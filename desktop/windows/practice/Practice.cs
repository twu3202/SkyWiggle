using System;
using System.Drawing;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("SkyWiggle Practice")]
[assembly: System.Reflection.AssemblyVersion("0.3.2.24")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.2.24")]
[assembly: System.Reflection.AssemblyProduct("SkyWiggle Desktop")]

namespace Wiggle {
internal sealed class Practice : Form {
    static readonly Color Ink = Color.FromArgb(22, 41, 82);
    static readonly Color Blue = Color.FromArgb(36, 75, 200);
    static readonly Color Muted = Color.FromArgb(83, 105, 137);
    static readonly Color Tint = Color.FromArgb(232, 239, 255);

    readonly float factor;
    readonly Label feedback, position;
    readonly ListBox lines;
    int clicks, lastTop = -1;

    [STAThread]
    static void Main() {
        using (var form = new Practice())
        using (var refresh = new System.Windows.Forms.Timer { Interval = 100 }) {
            // ListBox has no Scroll event. Read only this list's visible position.
            refresh.Tick += delegate { form.ShowPosition(); };
            form.Shown += delegate { form.ShowPosition(); refresh.Start(); };
            Application.Run(form);
        }
    }

    int Px(int value) { return (int)Math.Round(value * factor); }

    Rectangle Box(int x, int y, int width, int height) {
        return Rectangle.FromLTRB(Px(x), Px(y), Px(x + width), Px(y + height));
    }

    Label Caption(string text, Rectangle bounds, int size, Color color, FontStyle style) {
        var label = new Label {
            Text = text, Bounds = bounds, ForeColor = color,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Microsoft YaHei UI", size * factor, style, GraphicsUnit.Pixel)
        };
        Controls.Add(label);
        return label;
    }

    Button ActionButton(string text, Rectangle bounds, int size, Color background) {
        var button = new Button {
            Text = text, Bounds = bounds, FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei", size * factor, GraphicsUnit.Pixel),
            BackColor = background, ForeColor = Ink
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(189, 205, 235);
        Controls.Add(button);
        return button;
    }

    internal Practice() {
        Text = "SkyWiggle · 练习场";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Color.White;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(864, 540);
        var area = Environment.UserInteractive ? Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea : new Rectangle(0,0,1024,768);
        factor = Math.Min(1f, Math.Min((area.Width - (Width - ClientSize.Width)) / 864f,
                                      (area.Height - (Height - ClientSize.Height)) / 540f));
        ClientSize = new Size(Px(864), Px(540));
        Location = new Point(area.Left + (area.Width - Width) / 2,
                             area.Top + (area.Height - Height) / 2);

        Caption("点击练习", Box(43, 24, 200, 36), 24, Ink, FontStyle.Bold);
        var badge = Caption("离线模拟", Box(277, 29, 90, 28), 14, Blue, FontStyle.Bold);
        badge.TextAlign = ContentAlignment.MiddleCenter;
        badge.BackColor = Tint;
        Caption("仅在本窗口演示，不会更改系统或文件。", Box(44, 61, 328, 28), 15, Muted, FontStyle.Regular);
        feedback = Caption("等待点击", Box(46, 98, 321, 46), 17, Blue, FontStyle.Bold);
        feedback.TextAlign = ContentAlignment.MiddleCenter;
        feedback.BackColor = Tint;

        // Keep the TestPad layout, native button rendering and point sizes at full size.
        var keyFont = new Font("Arial", 10 * factor);
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++) {
                string digit = (7 + column - 3 * row).ToString();
                var key = new Button {
                    Text = digit, FlatStyle = FlatStyle.System, Font = keyFont,
                    Bounds = Box(46 + column * 109, 160 + row * 65, 103, 60)
                };
                key.Click += delegate { Report("已按下 " + digit + " 键"); };
                Controls.Add(key);
            }

        var settings = ActionButton("设置", Box(46, 374, 212, 60), 25, Tint);
        // Keep the OCR target unique even after a successful click.
        settings.Click += delegate { Report("已点击文字按钮"); };
        var reset = ActionButton("重置", Box(264, 374, 103, 60), 17, Color.White);
        Caption("试试点击数字键，再上下滚动右侧列表。", Box(44, 451, 328, 26), 15, Muted, FontStyle.Regular);
        Caption("关闭练习场后不保留记录。", Box(44, 477, 328, 26), 15, Muted, FontStyle.Regular);

        lines = new ListBox {
            Font = new Font("Segoe UI", 12 * factor), ForeColor = Ink,
            Bounds = Box(439, 30, 404, 470), AccessibleName = "滚动练习列表"
        };
        for (int i = 1; i <= 500; i++) lines.Items.Add("   第 " + i.ToString("000") + " 行");
        lines.MouseClick += delegate(object sender, MouseEventArgs e) {
            int index = lines.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && index >= 0)
                Report("已点击第 " + (index + 1) + " 行");
        };
        Controls.Add(lines);
        position = Caption("", Box(438, 500, 405, 31), 15, Blue, FontStyle.Bold);
        reset.Click += delegate {
            clicks = 0;
            feedback.Text = "计数已清零，等待点击";
            lines.ClearSelected();
            lines.TopIndex = 0;
            ShowPosition();
        };
    }

    void Report(string action) {
        feedback.Text = action + "    ·    共点击 " + (++clicks) + " 次";
    }

    void ShowPosition() {
        int top = lines.TopIndex;
        if (top == lastTop) return;
        lastTop = top;
        position.Text = "滚动练习    ·    首行 " + (top + 1) + "    /    共 " + lines.Items.Count + " 行";
    }
}
}
