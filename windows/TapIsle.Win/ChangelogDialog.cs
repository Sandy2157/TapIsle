using System;
using System.Drawing;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    internal sealed class ChangelogDialog : Form
    {
        public ChangelogDialog()
        {
            Text = UiText.T("TapIsle 更新内容", "What’s new in TapIsle");
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            Font = new Font("Microsoft YaHei UI", 10f);
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(610,620);
            Padding = new Padding(24,16,24,16);
            BackColor = Theme.Surface;
            var title = new Label {
                Dock=DockStyle.Top, Height=48, Text="TapIsle · " + Protocol.Version,
                Font=new Font(Font.FontFamily,16f,FontStyle.Bold), ForeColor=Theme.Text
            };
            var body = new RichTextBox {
                Dock=DockStyle.Fill, BackColor=BackColor, ForeColor=Theme.Text, ReadOnly=true,
                BorderStyle=BorderStyle.None, DetectUrls=false, WordWrap=true, ScrollBars=RichTextBoxScrollBars.Vertical
            };
            var footer = new Panel {Dock=DockStyle.Bottom,Height=54,Padding=new Padding(0,16,0,0)};
            var close = new MainForm.SoftButton {
                Text=UiText.T("知道了","Got it"), Dock=DockStyle.Right, Width=108,
                DialogResult=DialogResult.OK, FlatStyle=FlatStyle.Flat,
                BackColor=Theme.Accent, ForeColor=Color.White
            };
            close.FlatAppearance.BorderSize=0;
            footer.Controls.Add(close);
            Controls.Add(body);
            Controls.Add(title);
            Controls.Add(footer);
            AcceptButton=CancelButton=close;

            using (var heading = new Font(Font.FontFamily,11f,FontStyle.Bold))
            {
                void Line(string text,bool bold)
                {
                    body.SelectionStart=body.TextLength;
                    body.SelectionFont=bold?heading:Font;
                    body.SelectionColor=bold?Theme.Accent:Theme.Text;
                    body.AppendText(text+"\n");
                }
                void Section(string name,params string[] items)
                {
                    Line(name,true);
                    foreach(string item in items) Line("•  "+item,false);
                    Line("",false);
                }
                Section(UiText.T("智能规则（Beta）", "Smart rules (Beta)"),
                    UiText.T("用「当、如果、执行」创建自动化规则。应用切换、定时、电量变化和设备连接等事件都能触发动作。", "Build automations with When, If and Run. Trigger actions on app switches, schedules, battery changes, device connections and more."),
                    UiText.T("支持多条件判断、跨日时间段、触发冷却和防循环保护。", "Combine conditions, set overnight time ranges and use cooldowns and loop protection."),
                    UiText.T("新增三档资源占用提示，仅在需要时开启监听。", "Three levels indicate estimated resource use. Monitoring runs only when needed."));
                Section(UiText.T("手机变身无线鼠标", "Use your phone as a wireless mouse"),
                    UiText.T("安卓新增陀螺仪遥控鼠标和多手势触控板。虚拟摇杆支持精细移动、拖拽和四向滚动。", "Android adds an air mouse, a multi-touch trackpad and a joystick for fine movement, dragging and four-way scrolling."),
                    UiText.T("可分别调节灵敏度、自定义鼠标侧键、让指针回中或设置震动反馈。", "Adjust sensitivity for each mode, customize the side buttons, center the pointer and choose vibration feedback."),
                    UiText.T("改进平板适配，让指针连续移动更流畅。", "Improved tablet support and smoother continuous pointer movement."));
                Section(UiText.T("界面与交互", "Design and controls"),
                    UiText.T("更新三端界面和增强玻璃效果，加入流动导航、弹性动效和操作反馈。", "Refreshed all three interfaces with enhanced glass effects, fluid navigation and spring animations."),
                    UiText.T("优化电脑宽屏布局，偏好设置即时保存。改善窗口最大化、还原和页面切换时的显示。", "Windows now makes better use of wide screens and saves preferences immediately. Window resizing, restoring and page transitions are smoother."));
                Section(UiText.T("手机网页功能升级", "Mobile web"),
                    UiText.T("新增触控板、灵敏度调节和指针回中。支持按组筛选快捷键和一次上传多个文件。", "Use the trackpad, adjust sensitivity and center the pointer. Filter shortcuts by group and upload multiple files at once."));
                Section(UiText.T("其他改进", "Other improvements"),
                    UiText.T("新增选键菜单，可选择方向键、功能键和数字小键盘等特殊按键。", "Pick arrow keys, function keys, numeric keypad keys and other special keys from a menu."),
                    UiText.T("优化快捷键触发、文件传输、更新检测和连接稳定性。加强远程控制权限验证，修复多项已知问题。", "Improved shortcut handling, file transfers, update checks and connection stability. Strengthened permission checks for remote control and fixed several bugs."));
                Line(UiText.T("为获得完整功能体验，建议同步更新电脑端和 Android 端。网页端随电脑端更新，刷新即可生效。", "For all features, update both Windows and Android. Refresh the mobile web page after updating Windows."),false);
            }
            body.Select(0,0);
            Load+=(s,e)=>{
                var work=Screen.FromControl(Owner ?? this).WorkingArea;
                Size=new Size(Math.Min(Width,work.Width-32),Math.Min(Height,work.Height-48));
                body.ScrollToCaret();
            };
        }
    }
}

