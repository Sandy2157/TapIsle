using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TapIsle.Core;
using static TapIsle.UiText;

namespace TapIsle
{
    internal sealed partial class MainForm
    {
        private RuleEngine _rulesEngine;
        private CancellationTokenSource _sequenceStop=new CancellationTokenSource();
        private Panel _rulesCard;
        private RuleList _rulesList;
        private Button _pauseRules,_editRule,_removeRule,_checkRule;
        private Label _ruleStatus;
        private readonly Dictionary<string,string> _ruleIssues=new Dictionary<string,string>();
        private SmartRule SelectedRule => _rulesList.SelectedItem as SmartRule;

        private Panel BuildRulesCard(Panel page)
        {
            _rulesCard=NewCard(78);
            var title=NewTitle(T("智能规则","Smart rules"));
            title.Top=13;
            var beta=NewMuted("BETA 3",0,17,84);
            beta.ForeColor=Accent;
            beta.Font=new Font("Segoe UI",8.5f,FontStyle.Bold);
            _ruleStatus=NewMuted("",19,42,396);
            _ruleStatus.AutoSize=false;
            _ruleStatus.TextAlign=ContentAlignment.MiddleLeft;
            _ruleStatus.Height=24;
            _pauseRules=SmallButton("",112);
            _pauseRules.Click+=(s,e)=>PauseRules();
            var add=ActionButton(T("＋ 添加规则","+ New rule"),134);
            add.Name="NewRule";
            add.Click+=(s,e)=>EditRule(null);
            _rulesList=new RuleList{Page=page,AccessibleName=T("智能规则","Smart rules"),
                BorderStyle=BorderStyle.None,IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,
                BackColor=Theme.Surface,ItemHeight=58};
            _rulesList.DrawItem+=DrawRule;
            _rulesList.DoubleClick+=(s,e)=>{
                if(_rulesList.PointToClient(Cursor.Position).X>_rulesList.ItemHeight && SelectedRule!=null)EditRule(SelectedRule);
            };
            _rulesList.MouseDown+=(s,e)=>{
                int index=_rulesList.IndexFromPoint(e.Location);
                if(e.Clicks>1 || e.Button!=MouseButtons.Left || index<0 || e.X>_rulesList.ItemHeight)return;
                var rule=(SmartRule)_rulesList.Items[index];
                _rulesList.SelectedIndex=index;
                ToggleRule(rule);
            };
            _rulesList.KeyDown+=(s,e)=>{
                if(SelectedRule==null)return;
                if(e.KeyCode==Keys.Enter)EditRule(SelectedRule);
                else if(e.KeyCode==Keys.Delete)DeleteRule();
                else if(e.KeyCode==Keys.Space)ToggleRule(SelectedRule);
                else return;
                e.SuppressKeyPress=true;
            };
            _editRule=SmallButton(T("编辑","Edit"),85);
            _checkRule=SmallButton(T("检查条件","Check conditions"),162);
            _removeRule=SmallButton(T("删除","Delete"),90);
            _removeRule.ForeColor=Theme.Danger;
            _rulesList.SelectedIndexChanged+=(s,e)=>UpdateRuleCommands();
            _editRule.Click+=(s,e)=>{if(SelectedRule!=null)EditRule(SelectedRule);};
            _removeRule.Click+=(s,e)=>DeleteRule();
            _checkRule.Click+=(s,e)=>CheckConditions();
            _rulesCard.Controls.AddRange(new Control[]{title,beta,_ruleStatus,_pauseRules,add,_rulesList,_editRule,_checkRule,_removeRule});
            bool arranging=false;
            void Arrange()
            {
                if(arranging || _rulesCard.IsDisposed)return;
                arranging=true;
                try
                {
                    int D(int v)=>(int)Math.Round(v*_rulesCard.DeviceDpi/96f);
                    int count=_rulesList.Items.Count;
                    int h=D(57);
                    if (_rulesList.ItemHeight != h) _rulesList.ItemHeight=h;
                    _rulesCard.Height=D(count==0?78:136)+Math.Min(count,3)*h;
                    int width=_rulesCard.ClientSize.Width;
                    add.SetBounds(width-D(152),D(21),D(134),D(36));
                    _pauseRules.SetBounds(add.Left-D(133),D(21),D(123),D(36));
                    beta.Left=title.Right+D(12);
                    _ruleStatus.Width=Math.Max(D(70),(_controller.Settings.Rules.Count==0?add.Left:_pauseRules.Left)-D(31));
                    _rulesList.SetBounds(D(18),D(77),Math.Max(D(280),width-D(36)),h*Math.Min(3,count));
                    _editRule.SetBounds(D(18),_rulesList.Bottom+D(10),D(88),D(32));
                    _checkRule.SetBounds(D(114),_editRule.Top,D(164),D(32));
                    _removeRule.SetBounds(width-D(112),_editRule.Top,D(94),D(32));
                    _rulesList.Invalidate();
                }
                finally{arranging=false;}
            }
            _rulesCard.SizeChanged+=(s,e)=>Arrange();
            _rulesCard.HandleCreated+=(s,e)=>Arrange();
            _layoutRules=Arrange;
            RefreshRuleReferences();
            RefreshRules();
            Shown+=(s,e)=>Arrange();
            Disposed+=(s,e)=>StopRuleEngine();
            return _rulesCard;
        }

        private Action _layoutRules;
        private void RefreshRules(string selectId=null)
        {
            if(_rulesList==null || _rulesList.IsDisposed)return;
            var previous=selectId ?? SelectedRule?.Id;
            int top=_rulesList.TopIndex;
            _rulesList.BeginUpdate();
            try
            {
                _rulesList.Items.Clear();
                foreach(var r in _controller.Settings.Rules)
                {
                    if(!Matches(r.Label+" "+RuleCatalog.Describe(r,_controller.Settings)))continue;
                    int index=_rulesList.Items.Add(r);
                    if(r.Id==previous)_rulesList.SelectedIndex=index;
                }
                if(selectId==null && top>0 && top<_rulesList.Items.Count)_rulesList.TopIndex=top;
                else if(selectId!=null && SelectedRule!=null)_rulesList.TopIndex=Math.Max(0,_rulesList.SelectedIndex-2);
            }
            finally{_rulesList.EndUpdate();}
            _editRule.Visible=_removeRule.Visible=_checkRule.Visible=_rulesList.Visible=_rulesList.Items.Count>0;
            UpdateRuleCommands();
            _layoutRules?.Invoke();
            RefreshRuleStatus();
        }

        private void UpdateRuleCommands()
        {
            _editRule.Enabled=_removeRule.Enabled=_checkRule.Enabled=SelectedRule!=null;
        }

        private void RefreshRuleReferences(bool reconfigure=true)
        {
            var config=_controller.Settings;
            int count=_ruleIssues.Count;
            _ruleIssues.Clear();
            foreach(var r in config.Rules)
            {
                string error=RuleCatalog.Validate(r,config);
                if(error!=null)_ruleIssues[r.Id]=error;
            }
            if(reconfigure && _rulesEngine!=null && (count!=_ruleIssues.Count ||
                (!config.RulesPaused && _rulesEngine.ActiveCount!=config.Rules.Count(r=>r.Enabled && !_ruleIssues.ContainsKey(r.Id)))))
                _rulesEngine.Configure();
            RefreshRuleStatus();
        }

        private void RefreshRuleStatus()
        {
            if(_rulesList==null || _rulesList.IsDisposed)return;
            var config=_controller.Settings;
            int count=config.Rules.Count;
            _pauseRules.Visible=count>0;
            _pauseRules.Text=config.RulesPaused ? T("恢复规则","Resume") : T("暂停全部","Pause all");
            _ruleStatus.ForeColor=_ruleIssues.Count>0 || _rulesEngine?.Warning!=null ? Theme.Danger:Theme.Muted;
            int enabled=config.Rules.Count(r=>r.Enabled && !_ruleIssues.ContainsKey(r.Id));
            _ruleStatus.Text=count==0 ? T("应用切换、定时或设备变化时，自动执行一组动作。","Run actions on an app, schedule or device event.")
                :config.RulesPaused ? T("全部已暂停，可恢复原有开关状态","All rules paused. Switches preserved.")
                :_rulesList.Items.Count==0 ? T("没有匹配的规则","No rules match your search.")
                :_rulesEngine?.Warning ?? (enabled+" / "+count+T(" 条已启用"," enabled")+
                (_ruleIssues.Count>0?T("   ·   请修复失效目标","   ·   Check invalid rules"):
                enabled==0 ? T("   ·   未启动监听","   ·   Monitoring off"):T("   ·   仅监听所需事件","   ·   Monitoring selected events")));
            _rulesList.Invalidate();
        }

        private void DrawRule(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=_rulesList.Items.Count)return;
            var r=(SmartRule)_rulesList.Items[e.Index];
            int D(int n)=>(int)Math.Round(n*_rulesList.DeviceDpi/96f);
            bool selected=(e.State&DrawItemState.Selected)!=0;
            var rect=e.Bounds;
            var g=e.Graphics;
            int x=rect.Left,y=rect.Top;
            bool issue=_ruleIssues.TryGetValue(r.Id,out var error);
            bool muted=!r.Enabled || _controller.Settings.RulesPaused || issue;
            using(var fill=new SolidBrush(selected?Theme.ButtonFace:Theme.Surface))g.FillRectangle(fill,rect);
            using(var pen=new Pen(Theme.Border))g.DrawLine(pen,x,rect.Bottom-1,rect.Right,rect.Bottom-1);
            int h=D(18);
            var toggle=new Rectangle(x+D(12),y+(rect.Height-h)/2,D(35),h);
            var old=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Theme.StrongGlass)DrawGlassToggle(g,toggle,ruleSwitch.Position(r,r.Enabled),_controller.Settings.RulesPaused || issue);
            else {
                using(var path=RoundedPath(toggle,h/2))
                using(var brush=new SolidBrush(!r.Enabled?Color.FromArgb(164,180,201):muted?Theme.Muted:Accent))g.FillPath(brush,path);
                g.FillEllipse(Brushes.White,(r.Enabled?toggle.Right-h:toggle.Left)+D(2),toggle.Top+D(2),h-D(4),h-D(4));
            }
            g.Restore(old);
            void TextAt(string text,int start,int top,int width,Color color,Font font)
            {
                TextRenderer.DrawText(g,text,font,new Rectangle(start,top,Math.Max(1,width),D(22)),color,
                    TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            }
            int left=x+D(58),right=rect.Right-D(rect.Width<D(680)?135:174);
            int middle=left+(right-left)*54/100;
            var ink=muted?Theme.Muted:Theme.Text;
            TextAt(r.Label,left,y+D(5),middle-left-D(8),ink,_editRule.Font);
            TextAt(RuleCatalog.Describe(r,_controller.Settings),left,y+D(28),middle-left-D(8),Theme.Muted,e.Font);
            string summary=r.Conditions.Count==0?T("无附加条件","No conditions"):
                string.Format(r.Any?T("满足任一 · {0} 项","Any of {0}"):T("满足全部 · {0} 项","All of {0}"),r.Conditions.Count);
            TextAt(summary,middle,y+D(5),right-middle-D(6),ink,e.Font);
            string steps=r.Actions.Count+T(" 步"," steps");
            if(r.Actions.Count==1)steps=T("1 步","1 step");
            string flow=steps+"  ·  "+string.Join(" → ",r.Actions.Select(a=>ActionCatalog.LabelFor(a.Type)));
            if(TextRenderer.MeasureText(flow,e.Font).Width>right-middle-D(8))
            {
                string first=ActionCatalog.LabelFor(r.Actions.FirstOrDefault()?.Type);
                flow=TextRenderer.MeasureText(steps+"  ·  "+first,e.Font).Width<=right-middle-D(8) ? steps+"  ·  "+first : steps;
            }
            TextAt(flow,
                middle,y+D(28),right-middle-D(6),Theme.Muted,e.Font);
            string state=issue?T("需修复","Needs attention"):!r.Enabled?T("已关闭","Off"):_controller.Settings.RulesPaused?T("已暂停","Paused"):T("已启用","On");
            TextAt(state,right,y+D(5),rect.Right-right-D(2),issue?Theme.Danger:muted?Theme.Muted:Accent,e.Font);
            var status=_rulesEngine?.Status(r);
            TextAt(error ?? (string.IsNullOrEmpty(status) ? T("冷却 ","Cooldown ")+r.Cooldown+" s" : status),
                right,y+D(28),rect.Right-right-D(2),Theme.Muted,e.Font);
            if(_rulesList.Focused && selected)e.DrawFocusRectangle();
        }
        private sealed class RuleList:ListBox
        {
            internal Panel Page;
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if((e.Delta>0 && TopIndex==0) || (e.Delta<0 && TopIndex+ClientSize.Height/ItemHeight>=Items.Count))
                    WheelRouter.Forward(Page,e.Delta);
                else base.OnMouseWheel(e);
            }
        }

        private void EditRule(SmartRule rule)
        {
            var config=_controller.Settings;
            var draft=rule??new SmartRule{ Enabled=true };
            using(var editor=new HotkeyDialog(draft,config))
            {
                editor.Icon=Icon;
                if(editor.ShowDialog(this)!=DialogResult.OK || editor.RuleResult==null)return;
                var next=editor.RuleResult;
                int index=config.Rules.IndexOf(rule);
                if(index<0)config.Rules.Add(next);else config.Rules[index]=next;
                if(!SaveRuleSettings())
                {
                    if(index<0)config.Rules.Remove(next);else config.Rules[index]=rule;
                    return;
                }
                if(!Matches(next.Label+" "+RuleCatalog.Describe(next,config)))_search.Clear();
                CommitRules(next.Id);
            }
        }
        private bool SaveRuleSettings()
        {
            if(_controller.Settings.TrySave())return true;
            MessageBox.Show(this,T("无法保存规则。请检查配置目录是否可写。","Could not save rules. Check access to the settings folder."),
                "TapIsle",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return false;
        }
        private void CommitRules(string id)
        {
            _rulesEngine?.Forget(id);
            RefreshRuleReferences(false);
            _rulesEngine?.Configure();
            RefreshRules(id);
        }
        private void ToggleRule(SmartRule rule)
        {
            if(!rule.Enabled)
            {
                var problem=RuleCatalog.Validate(rule,_controller.Settings);
                if(problem!=null){MessageBox.Show(this,problem,rule.Label);return;}
                if(!HotkeyDialog.ConfirmAutomation(this,rule))return;
            }
            rule.Enabled=!rule.Enabled;
            if(!SaveRuleSettings()){rule.Enabled=!rule.Enabled;return;}
            CommitRules(rule.Id);
            ruleSwitch.Start(_rulesList,rule,rule.Enabled);
        }
        private void DeleteRule()
        {
            var rule=SelectedRule;
            if(rule==null || MessageBox.Show(this,T("删除规则 “","Delete rule “")+rule.Label+T("”？","”?"),
                "TapIsle",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var rules=_controller.Settings.Rules;
            int i=rules.IndexOf(rule);
            if(i<0)return;
            rules.RemoveAt(i);
            if(!SaveRuleSettings()){rules.Insert(i,rule);return;}
            CommitRules(rule.Id);
        }
        private void PauseRules()
        {
            var config=_controller.Settings;
            config.RulesPaused=!config.RulesPaused;
            if(!SaveRuleSettings()){config.RulesPaused=!config.RulesPaused;return;}
            _rulesEngine?.Configure();
            RefreshRuleStatus();
        }
        private void CheckConditions()
        {
            var rule=SelectedRule;
            if(rule==null)return;
            var problem=RuleCatalog.Validate(rule,_controller.Settings);
            if(problem!=null){MessageBox.Show(this,problem,rule.Label);return;}
            try
            {
                var facts=new RuleFacts(_controller,DateTime.Now);
                var lines=new List<string>{ RuleCatalog.Describe(rule,_controller.Settings),"" };
                foreach(var item in rule.Conditions)
                {
                    var field=RuleCatalog.Fields.First(f=>f.Key==item.Kind);
                    bool numeric=RuleCatalog.Numeric(field.Input);
                    var op=(numeric ? RuleCatalog.Compare:RuleCatalog.YesNo).First(o=>o.Key==item.Op);
                    var value=item.Value;
                    if(field.Input=="key" || field.Input=="group" || field.Input=="day")
                        value=RuleCatalog.Targets(_controller.Settings,field.Input).First(t=>t.Key==value).Name;
                    lines.Add((facts.Test(item)?T("满足    ","Pass    "):T("未满足    ","Fail    "))+field.Name+"  "+op.Name+"  "+value+
                        (RuleCatalog.Range(item.Op)?" – "+item.End:""));
                }
                lines.Add("");
                lines.Add(facts.Match(rule)?T("当前条件满足。","Conditions met."):T("当前条件不满足。","Conditions not met."));
                lines.Add(T("仅检查当前状态，未执行任何动作。","Checked current state only. No actions ran."));
                MessageBox.Show(this,string.Join(Environment.NewLine,lines),rule.Label,MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,rule.Label,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        private Task ExecuteRule(SmartRule rule,CancellationToken token)
        {
            var sequence=new HotkeyBinding{ Id="rule:"+rule.Id,Label=rule.Label,Actions=rule.Actions };
            return RunBindingActionsAsync(sequence,token,true);
        }
        private void EmergencyStop()
        {
            var old=_sequenceStop;
            _sequenceStop=new CancellationTokenSource();
            old.Cancel();
            old.Dispose();
            if(_controller.Settings.Rules.Any(r=>r.Enabled))
            {
                _controller.Settings.RulesPaused=true;
                _rulesEngine?.Configure();
            }
            SetHotkeysEnabled("__all__",false);
            Log.Warn(T("防循环保护已中止待执行的动作，暂停规则并停用其他快捷键。","Loop guard stopped pending actions, paused rules and disabled other shortcuts."));
            SetTransientStatus(T("保护已触发，规则与快捷键已停止","Guard triggered. Rules and shortcuts stopped."));
        }
        private void StopRuleEngine()
        {
            _rulesEngine?.Dispose();
            _rulesEngine=null;
            if(_sequenceStop!=null){_sequenceStop.Cancel();_sequenceStop.Dispose();_sequenceStop=null;}
        }
    }
}
