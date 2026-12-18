using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TapIsle.Core;
using static TapIsle.UiText;

namespace TapIsle
{
    // The rule editor uses exactly the same draggable action cards and validation as a shortcut.
    internal sealed partial class HotkeyDialog
    {
        private SmartRule _rule;
        private AppSettings _settings;
        private RuleRow _when;
        private NumericUpDown _cooldown;
        private ComboBox _match;
        private Panel _filters;
        private Label _emptyFilters;
        private readonly List<RuleRow> _rows=new List<RuleRow>();
        public SmartRule RuleResult {get;private set;}

        private void BuildRuleFields(SmartRule rule,AppSettings settings,Label name,Label execute)
        {
            _rule=rule;_settings=settings;
            Text=(settings.Rules.Contains(rule)? T("编辑智能规则","Edit rule"):T("添加智能规则","New rule"))+"   ·   Beta 3";
            MinimumSize=new Size(740,550);
            ClientSize=new Size(852,Math.Max(520,Math.Min(718,AvailableHeight())));
            name.Text=T("规则名称","Rule name");
            name.Location=new Point(24,14);
            _label.SetBounds(24,39,350,26);
            _label.MaxLength=80;
            _label.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            name.ForeColor=Theme.Muted;
            var coolLabel=new Label{AutoSize=true,Left=ClientSize.Width-350,Top=14,ForeColor=Theme.Muted,
                Text=T("触发冷却（秒）","Cooldown (seconds)"),Anchor=AnchorStyles.Top|AnchorStyles.Right};
            _cooldown=new NumericUpDown{Minimum=1,Maximum=86400,Value=Math.Min(86400,Math.Max(1,rule.Cooldown)),
                Left=coolLabel.Left,Top=39,Width=134,Anchor=coolLabel.Anchor,BorderStyle=BorderStyle.FixedSingle};
            _enabled.Text=T("启用规则","Enabled");
            _enabled.SetBounds(ClientSize.Width-155,37,131,27);
            Controls.AddRange(new Control[]{coolLabel,_cooldown});
            Label Heading(string text,int top) {
                var title=new Label {Text=text,AutoSize=true,Left=24,Top=top,ForeColor=Theme.Accent,
                    Font=new Font(Font.FontFamily,10.5f,FontStyle.Bold)};
                Controls.Add(title);return title;
            }
            Heading(T("01    当","01    When"),94);
            Heading(T("02    如果","02    If"),155);
            _when=new RuleRow(settings,null,rule);
            _when.SetBounds(148,83,ClientSize.Width-172,46);
            _when.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            Controls.Add(_when);
            _match=new SafePick{Left=148,Top=155,Width=222};
            _match.Items.AddRange(new[]{T("满足全部条件","Match all conditions"),T("满足任一条件","Match any condition")});
            _match.SelectedIndex=rule.Any?1:0;
            var more=new MainForm.SoftButton{Text=T("＋ 添加条件","+ Add condition"),Top=151,Width=170,Height=32,Left=ClientSize.Width-194,
                Anchor=AnchorStyles.Top|AnchorStyles.Right,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,ForeColor=Theme.Accent,BackColor=Theme.Surface};
            more.FlatAppearance.BorderColor=Theme.CardBorderStrong;
            var guide=new MainForm.SoftButton{Text=T("资源说明","Resource use"),Left=378,Top=151,Width=132,Height=32,
                FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,ForeColor=Theme.Accent,BackColor=BackColor};
            guide.FlatAppearance.BorderSize=0;
            guide.Click+=(s,e)=>MessageBox.Show(this,T(
                "绿色 · 轻量　读取已有状态、接收事件或按时触发。\n\n蓝色 · 适中　查询系统状态，或处理较频繁的焦点变化。\n\n橙色 · 较高　需要查看进程列表。应用启动和退出共用一次扫描，约每 3 秒一次。\n\n「如果」只在事件发生时按需检查，多个条件可共用同一次查询。颜色表示相对开销，并非实时内存用量，也不包括执行动作的开销。",
                "Green · Low   Existing state, events or schedules.\n\nBlue · Moderate   System queries or frequent focus changes.\n\nOrange · Higher   Process scans. App start and exit triggers share one scan every 3 seconds.\n\nConditions run only when an event occurs and can share results. Colors estimate relative work, excluding actions. They do not measure memory usage."),
                guide.Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
            Controls.Add(guide);
            _filters=new BufferedPanel{Left=24,Top=193,Width=ClientSize.Width-48,Height=96,AutoScroll=true,
                Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right,BackColor=Theme.Surface};
            _emptyFilters=new Label{Dock=DockStyle.Fill,Padding=new Padding(18,0,10,0),TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=Theme.Muted,Text=T("暂无条件。事件发生时直接执行下方动作。","No conditions. Actions run whenever the event occurs.")};
            _filters.Controls.Add(_emptyFilters);
            Controls.AddRange(new Control[]{_match,more,_filters});
            execute.Text=T("03    执行","03    Run");
            execute.ForeColor=Theme.Accent;
            execute.Font=new Font(Font.FontFamily,10.5f,FontStyle.Bold);
            _summary.Left=148;
            _label.TabIndex=0;_cooldown.TabIndex=1;_enabled.TabIndex=2;_when.TabIndex=3;_match.TabIndex=4;more.TabIndex=5;_filters.TabIndex=6;_actions.TabIndex=7;
            _actions.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            bool arranging=false, pending=false;
            void LayoutRows()
            {
                if(arranging || IsDisposed || WindowState==FormWindowState.Minimized)return;
                arranging=true;
                try
                {
                    _filters.SuspendLayout();
                    _match.Width=Math.Max(Px(222),PickerWidth(_match));
                    _when.Arrange();
                    int count=_rows.Count;
                    int visible=Math.Max(1,Math.Min(count,ClientSize.Height>=Px(680)?3:ClientSize.Height>=Px(570)?2:1));
                    _filters.Height=Px(46*visible+2);
                    _filters.AutoScrollMinSize=new Size(0,Px(count*46));
                    int y=_filters.AutoScrollPosition.Y;
                    int width=_filters.Width-(count>visible ? SystemInformation.VerticalScrollBarWidth : 0)-Px(2);
                    for(int i=0;i<count;i++) _rows[i].SetBounds(0,y+Px(46*i),width,Px(46));
                    _emptyFilters.Visible=count==0;
                    _match.Enabled=count>0;more.Enabled=count<20;
                    execute.Location=new Point(Px(24),_filters.Bottom+Px(17));
                    _summary.Top=execute.Top+Px(3);
                    int top=execute.Top+Px(30);
                    _actions.SetBounds(Px(16),top,ClientSize.Width-Px(32),Math.Max(Px(100),ClientSize.Height-top-Px(72)));
                }
                finally{_filters.ResumeLayout();arranging=false;}
            }
            void Add(RuleCondition c)
            {
                var row=new RuleRow(settings,c,null);
                _rows.Add(row);
                row.Remove.Click+=(s,e)=>{
                    _rows.Remove(row);_filters.Controls.Remove(row);row.Dispose();LayoutRows();
                };
                _filters.Controls.Add(row);
            }
            foreach(var c in rule.Conditions)Add(c);
            more.Click+=(s,e)=>{
                if(_rows.Count>=20)return;
                Add(new RuleCondition());LayoutRows();
                ScheduleLayout();_filters.ScrollControlIntoView(_rows.Last());_rows.Last().Kind.Focus();
            };
            
            void ScheduleLayout()
            {
                if(!IsHandleCreated || IsDisposed || pending)return;
                pending=true;
                BeginInvoke((Action)(()=>{
                    pending=false;
                    if(IsDisposed)return;
                    LayoutRows();
                    _filters.PerformLayout();
                    RelayoutActionCards();
                    _actions.PerformLayout();
                }));
            }
            Resize+=(s,e)=>{LayoutRows();ScheduleLayout();};
            Shown+=(s,e)=>{LayoutRows();ScheduleLayout();};
            DpiChanged+=(s,e)=>ScheduleLayout();
            _filters.ClientSizeChanged+=(s,e)=>LayoutRows();
            LayoutRows();
        }

        private void SaveRule(string label,List<HotkeyAction> actions)
        {
            var result=new SmartRule{
                Id=_rule.Id, Label=label,Enabled=_enabled.Checked,Cooldown=(int)_cooldown.Value,
                Trigger=_when.KindKey,Target=_when.Value,Days=_when.Days,
                Any=_match.SelectedIndex==1, Conditions=_rows.Select(r=>r.Condition()).ToList(),Actions=actions
            };
            var error=RuleCatalog.Validate(result,_settings);
            if(error==null && _settings.Rules.Any(r=>r.Id!=result.Id && string.Equals(r.Label,label,StringComparison.OrdinalIgnoreCase)))
                error=T("规则名称已存在","Rule name already in use.");
            if(error!=null){_status.Text=error;return;}
            if(result.Enabled && !ConfirmAutomation(this,result))return;
            RuleResult=result;
            DialogResult=DialogResult.OK;
            Close();
        }

        internal static bool ConfirmAutomation(IWin32Window owner,SmartRule rule)
        {
            if(!rule.Actions.Any(a=>a.Type=="system" || a.Type=="key" || a.Type=="window" || a.Type=="open_app"))return true;
            return MessageBox.Show(owner,T("此规则会自动运行程序、发送按键或控制系统和窗口。按键和窗口命令作用于执行时的前台窗口，可能影响未保存的工作。确认启用？",
                "This rule may launch apps, send keys or control Windows automatically. Keys and window actions affect the foreground window and may affect unsaved work. Enable it?"),
                rule.Label,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private sealed class SafePick:ComboBox
        {
            internal SafePick(){DropDownStyle=ComboBoxStyle.DropDownList;DropDownHeight=320;FlatStyle=FlatStyle.Flat;DropDown+=FitDropDown;}
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if(DroppedDown)base.OnMouseWheel(e);
                else if(Parent?.Parent is ScrollableControl scroll && scroll.AutoScroll)WheelRouter.Forward(scroll,e.Delta);
            }
        }
        private sealed class RuleRow:Panel
        {
            private readonly AppSettings settings;
            private readonly bool trigger;
            public readonly ComboBox Kind=new SafePick{DrawMode=DrawMode.OwnerDrawFixed};
            private readonly ComboBox op=new SafePick(),pick=new SafePick();
            private readonly TextBox value=new TextBox(),end=new TextBox();
            private readonly Label hint=new Label{TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted};
            private readonly Label between=new Label{Text="–",TextAlign=ContentAlignment.MiddleCenter};
            private readonly Button browse=new MainForm.SoftButton{Text=T("选择程序","Browse"),Cursor=Cursors.Hand};
            public readonly Button Remove=new MainForm.SoftButton{Text=T("删除","Delete"),Cursor=Cursors.Hand};
            private RuleOption option;
            private bool updating;
            internal string KindKey => option?.Key;
            internal string Value => option.Input=="" ? "" :
                (option.Input=="day" || option.Input=="group" || option.Input=="key") ? (pick.SelectedItem as RuleOption)?.Key ?? "" :
                option.Input=="app" ? RuleCatalog.ProcessKey(value.Text) :
                option.Input=="time" ? RuleCatalog.FormatTime(value.Text) : value.Text.Trim();
            internal int Days => option.Input=="time" && trigger && pick.SelectedItem is RuleOption day ? int.Parse(day.Key) : 127;
            internal RuleCondition Condition() => new RuleCondition{Kind=KindKey,Op=(op.SelectedItem as RuleOption)?.Key,
                Value=Value,End=option.Input=="time" ? RuleCatalog.FormatTime(end.Text) : end.Text.Trim()};
            internal RuleRow(AppSettings settings,RuleCondition filter,SmartRule rule)
            {
                this.settings=settings;
                trigger=rule!=null;
                DoubleBuffered=true;
                BackColor=Theme.Surface;
                Controls.AddRange(new Control[]{Kind,op,value,between,end,pick,hint,browse,Remove});
                foreach(var b in new[]{browse,Remove})
                {
                    b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
                    b.ForeColor=b==browse?Theme.Accent:Theme.Danger;
                    b.BackColor=b==browse?Theme.ButtonFace:Theme.Surface;
                }
                value.BorderStyle=end.BorderStyle=BorderStyle.FixedSingle;
                Kind.AccessibleName=trigger?T("触发事件","Event"):T("条件类型","Condition");
                Kind.DrawItem+=DrawOption;
                Kind.DropDown+=(s,e)=>Kind.DropDownWidth=Math.Max(Kind.DropDownWidth,PickerWidth(Kind)+ScalePx(19));
                op.AccessibleName=T("比较","Operator");pick.AccessibleName=T("目标","Target");
                value.AccessibleName=T("值","Value");end.AccessibleName=T("上限","End");
                browse.Click+=(s,e)=>{
                    using(var dialog=new OpenFileDialog{Filter=T("应用程序|*.exe","Applications|*.exe"),CheckFileExists=true})
                        if(dialog.ShowDialog(this)==DialogResult.OK) value.Text=System.IO.Path.GetFileName(dialog.FileName);
                };
                var options=trigger?RuleCatalog.Triggers:RuleCatalog.Fields;
                Kind.Items.AddRange(options);
                Kind.SelectedItem=options.FirstOrDefault(x=>x.Key==(trigger?rule.Trigger:filter.Kind)) ?? options[0];
                Kind.SelectedIndexChanged+=(s,e)=>UpdateFields(null,null);
                op.SelectedIndexChanged+=(s,e)=>Arrange();
                foreach(var box in new[]{value,end})
                {
                    box.Leave+=(s,e)=>NormalizeTime(box);
                    box.TextChanged+=(s,e)=>{if(!updating && option.Input=="time")UpdateDayHint();};
                }
                value.HandleCreated+=(s,e)=>{if(option?.Input=="app") SetHint(value.Handle,0,T("如 notepad.exe","e.g. notepad.exe"));};
                Resize+=(s,e)=>Arrange();
                UpdateFields(rule,filter);
            }

            private void DrawOption(object sender,DrawItemEventArgs e)
            {
                e.DrawBackground();
                if(e.Index<0 || e.Index>=Kind.Items.Count)return;
                var item=(RuleOption)Kind.Items[e.Index];
                var bounds=e.Bounds;
                int size=ScalePx(9);
                var dot=new Rectangle(bounds.X+ScalePx(5),bounds.Y+(bounds.Height-size)/2,size,size);
                var color=item.Cost==1?Color.FromArgb(25,151,105):item.Cost==2?Color.FromArgb(47,122,222):Color.FromArgb(216,116,17);
                var state=e.Graphics.Save();
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var brush=new SolidBrush(color))e.Graphics.FillEllipse(brush,dot);
                e.Graphics.DrawEllipse(Pens.White,dot);
                e.Graphics.Restore(state);
                bounds.Width-=ScalePx(19);bounds.X+=ScalePx(19);
                TextRenderer.DrawText(e.Graphics,item.Name,e.Font,bounds,e.ForeColor,
                    TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                e.DrawFocusRectangle();
            }
            private void UpdateFields(SmartRule rule,RuleCondition filter)
            {
                updating=true;
                option=(RuleOption)Kind.SelectedItem;
                Kind.AccessibleDescription=option.Cost==1?T("轻量","Low cost"):option.Cost==2?T("适中","Moderate cost"):T("较高","Higher cost");
                string input=option.Input;
                string arg=rule?.Target ?? filter?.Value;
                value.Text=arg ?? (input=="time"?"09:00":input=="%"?"30":"");
                end.Text=filter?.End ?? (input=="time"?"18:00":"");
                op.Items.Clear();pick.Items.Clear();
                if(!trigger)
                {
                    var ops=RuleCatalog.Numeric(input)?RuleCatalog.Compare:RuleCatalog.YesNo;
                    op.Items.AddRange(ops);op.SelectedItem=ops.FirstOrDefault(x=>x.Key==filter?.Op) ?? ops[0];
                }
                if(input=="group" || input=="key" || input=="day" || (input=="time" && trigger))
                {
                    var choices=RuleCatalog.Targets(settings,input);
                    pick.Items.AddRange(choices);
                    var key=input=="time" ? (rule?.Days ?? 127).ToString() : arg;
                    pick.SelectedItem=choices.FirstOrDefault(x=>x.Key==key) ?? (key==null?choices.FirstOrDefault():null);
                }
                if(input=="time")
                {
                    value.Text=RuleCatalog.FormatTime(value.Text);
                    end.Text=RuleCatalog.FormatTime(end.Text);
                }
                hint.Text=input=="app" ? (option.Key=="start" || option.Key=="exit" ? T("每 3 秒检查","Every 3 s") : T("按进程名匹配","Process name")) : input=="time" || input=="#" ? "" :
                    input=="min"?T("分钟","min"):input;
                if(value.IsHandleCreated) SetHint(value.Handle,0,input=="app" ? T("如 notepad.exe","e.g. notepad.exe") : "");
                if(trigger && input=="")hint.Text=T("此事件无需填写参数","No further setup for this event.");
                updating=false;
                Arrange();
            }

            private static void SetHint(IntPtr handle,int always,string hint) => SendMessage(handle,0x1501,(IntPtr)always,hint);
            [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
            private static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,string text);
            internal void NormalizeTime(TextBox box)
            {
                if(option.Input=="time")box.Text=RuleCatalog.FormatTime(box.Text);
            }
            private void UpdateDayHint()
            {
                bool overnight=!trigger && RuleCatalog.Range((op.SelectedItem as RuleOption)?.Key)
                    && RuleCatalog.TimeMinutes(end.Text)<RuleCatalog.TimeMinutes(value.Text);
                hint.Text=overnight ? T("（次日）","(next day)") : "";
                hint.Visible=overnight;
            }
            private int ScalePx(int n) => (FindForm() as HotkeyDialog)?.Px(n) ?? n;
            internal void Arrange()
            {
                if(option==null || updating || Width<ScalePx(355))return;
                SuspendLayout();
                try
                {
                    int gap=ScalePx(10),x=gap,right=ClientSize.Width-gap;
                    void Place(Control control,int width)
                    {
                        int height=control is Button?ScalePx(30):control is Label?ScalePx(32):control.PreferredSize.Height;
                        control.SetBounds(x,(Height-height)/2,Math.Max(1,width),height);
                        x=control.Right+gap;
                    }
                    string input=option.Input;
                    bool span=!trigger && RuleCatalog.Range((op.SelectedItem as RuleOption)?.Key);
                    bool selection=input=="day" || input=="group" || input=="key" || (input=="time" && trigger);
                    op.Visible=Remove.Visible=!trigger;
                    pick.Visible=selection;
                    browse.Visible=input=="app";
                    value.Visible=input=="app" || RuleCatalog.Numeric(input);
                    end.Visible=between.Visible=span;
                    hint.Visible=hint.Text!="" && !selection;
                    Kind.ItemHeight=Math.Max(Kind.Font.Height+ScalePx(3),ScalePx(20));
                    int kindWidth=TextRenderer.MeasureText(option.Name,Kind.Font).Width+SystemInformation.VerticalScrollBarWidth+ScalePx(29);
                    Place(Kind,Math.Max(ScalePx(trigger?242:180),kindWidth));
                    if(!trigger)
                    {
                        Place(op,Math.Max(ScalePx(104),PickerWidth(op)));
                        int deleteWidth=Math.Max(ScalePx(80),TextRenderer.MeasureText(Remove.Text,Remove.Font).Width+ScalePx(16));
                        right-=deleteWidth+gap;
                        Remove.SetBounds(right+gap,(Height-ScalePx(32))/2,deleteWidth,ScalePx(32));
                    }
                    if(input=="app")
                    {
                        int reserve=ScalePx(104);
                        int note=Math.Max(ScalePx(120),hint.PreferredWidth)+gap;
                        bool show=right-x>reserve+note+ScalePx(146);
                        hint.Visible=show;
                        Place(value,right-x-reserve-(show?note:0));
                        Place(browse,reserve-gap);
                        if(show)Place(hint,right-x);
                    }
                    else if(input=="time" && trigger)
                    {
                        Place(pick,Math.Max(ScalePx(155),PickerWidth(pick)));Place(value,ScalePx(100));
                    }
                    else if(selection) Place(pick,right-x);
                    else if(RuleCatalog.Numeric(input))
                    {
                        int space=right-x-ScalePx(input=="time" ? (span?92:0) : 58);
                        if(span)
                        {
                            int width=Math.Min(ScalePx(132),(space-ScalePx(42))/2);
                            Place(value,width);Place(between,ScalePx(22));Place(end,width);
                        }
                        else Place(value,Math.Min(space,ScalePx(154)));
                        Place(hint,right-x);
                        if(input=="time")UpdateDayHint();
                    }
                    else if(trigger)Place(hint,right-x);
                }
                finally{ResumeLayout();}
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                using(var stroke=new Pen(Theme.CardBorder)) e.Graphics.DrawLine(stroke,0,Height-1,Width,Height-1);
            }
        }
    }
}
