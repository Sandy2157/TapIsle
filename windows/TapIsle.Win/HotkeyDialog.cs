using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    internal sealed partial class HotkeyDialog : Form
    {
        private readonly TextBox _label;
        private readonly TextBox _combo;
        private readonly CheckBox _enabled;
        private readonly Panel _actions;
        private readonly List<Panel> _actionCards = new List<Panel>();
        private readonly Label _status;
        private readonly HotkeyBinding _editing;
        private readonly IList<HotkeyBinding> _allHotkeys;
        private Panel _dragCard;
        private Panel _selectedCard;
        private Label _summary;
        private bool _layingOut;
        private bool _loading = true;
        private readonly Dictionary<Panel, int> _moving = new Dictionary<Panel, int>();
        // DeviceDpi can stay at 96 on .NET Framework even while GDI draws at 144.
        private float _layoutDpi = 96f;
        private int Px(int value) => (int)Math.Round(value * _layoutDpi / 96.0);
        private static int PickerWidth(ComboBox pick)
        {
            int width = 0;
            foreach (object item in pick.Items)
                width = Math.Max(width, TextRenderer.MeasureText(pick.GetItemText(item), pick.Font).Width);
            return width + SystemInformation.VerticalScrollBarWidth + 10;
        }
        private static void FitDropDown(object sender, EventArgs e)
        {
            var box = (ComboBox)sender;
            box.DropDownWidth = Math.Max(box.Width, Math.Min(Screen.FromControl(box).WorkingArea.Width - 40, PickerWidth(box)));
        }
        private int Step => Px(102);
        private int Inset => Px(8);
        private Point _dragStart;
        private int _dragStartContentY;
        private int _dragOriginalContentTop;
        private bool _dragging;
        private int _insertIndex = -1;
        private System.Windows.Forms.Timer _dragScrollTimer;

        public HotkeyBinding Result { get; private set; }
        public Func<HotkeyBinding, string> Validator { get; set; }

        private readonly IList<AppEntry> _apps;
        private readonly IList<HotkeyGroup> _groups;
        private sealed class Target {
            public string Id, Text;
            public override string ToString() { return Text; }
        }
        public HotkeyDialog(HotkeyBinding existing, string defaultLabel = null, IList<HotkeyBinding> allHotkeys = null)
            : this(existing,defaultLabel,allHotkeys,null) {}
        public HotkeyDialog(HotkeyBinding existing, string defaultLabel, IList<HotkeyBinding> allHotkeys, IList<HotkeyGroup> groups)
            : this(existing,defaultLabel,allHotkeys,groups,null) {}
        public HotkeyDialog(HotkeyBinding existing, string defaultLabel, IList<HotkeyBinding> allHotkeys, IList<HotkeyGroup> groups, IList<AppEntry> apps)
            : this(existing,defaultLabel,allHotkeys,groups,apps,null,null) {}

        public HotkeyDialog(SmartRule rule,AppSettings settings)
            : this(new HotkeyBinding { Label=rule.Label,Enabled=rule.Enabled,Actions=rule.Actions },null,
                settings.Hotkeys,settings.Groups,settings.Apps,rule,settings) {}

        private HotkeyDialog(HotkeyBinding existing, string defaultLabel, IList<HotkeyBinding> allHotkeys,
            IList<HotkeyGroup> groups, IList<AppEntry> apps, SmartRule rule,AppSettings settings)
        {
            _apps = apps ?? new List<AppEntry>();
            _groups = groups ?? new List<HotkeyGroup>{new HotkeyGroup()};
            _editing = existing ?? new HotkeyBinding();
            _allHotkeys = allHotkeys ?? new List<HotkeyBinding>();
            if (existing == null)
            {
                _editing.Combo = "ctrl+alt+";
                if (!string.IsNullOrWhiteSpace(defaultLabel)) _editing.Label = defaultLabel;
            }
            if (_editing.Protected) _editing.Enabled = true;
            Text = existing == null ? UiText.T("添加快捷键", "New shortcut") : UiText.T("编辑快捷键", "Edit shortcut");
            StartPosition = FormStartPosition.CenterParent;
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(736, 460);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 628);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.Background;

            var nameLabel = new Label { Text = UiText.T("名称", "Name"), Left = 20, Top = 14, AutoSize = true };
            Controls.Add(nameLabel);
            _label = new TextBox { Left = 20, Top = 40, Width = 280, Text = _editing.Protected ? UiText.T("防循环卡死", "Loop guard") : _editing.Label };
            Controls.Add(_label);

            var comboLabel = new Label { Text = UiText.T("快捷键", "Shortcut"), Left = 330, Top = 14, AutoSize = true };
            Controls.Add(comboLabel);
            _combo = new TextBox { Left = 330, Top = 40, Width = 220, Text = _editing.Combo };
            Controls.Add(_combo);
            var comboHint = KeyPicker(_combo);
            comboHint.SetBounds(560,36,110,32);
            Controls.Add(comboHint);

            var actionTitle = new Label { Text = UiText.T("动作序列", "Actions"), Left = 20, Top = 89, AutoSize = true,
                Font = new Font(Font.FontFamily, 12f, FontStyle.Bold) };
            _summary = new Label { Left = 126, Top = 94, AutoSize = true };
            Controls.Add(_summary);
            Controls.Add(actionTitle);

            _enabled = new MainForm.SlideCheck
            {
                Text = UiText.T("启用", "On"),
                Left = 634, AutoSize = true,
                Top = 91, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Width = 108,
                Checked = _editing.Enabled
            };
            Controls.Add(_enabled);
            _enabled.SizeChanged += (s,e) => _enabled.Left = ClientSize.Width - _enabled.Width - Px(22);

            _actions = new BufferedPanel
            {
                Left = 20,
                Top = 124,
                Width = 720,
                Height = 430,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom | AnchorStyles.Right,
                AutoScroll = true,
                BackColor = Color.White,
                BorderStyle = BorderStyle.None
            };
            _actions.ClientSizeChanged += (s, e) => RelayoutActionCards();
            Controls.Add(_actions);

            // Continuous auto-scroll while the pointer is held near an edge;
            // relying on mouse-move events alone made it feel like it did nothing.
            _dragScrollTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _dragScrollTimer.Tick += (s, e) => DragScrollTick();
            Disposed += (s, e) => { try { _dragScrollTimer.Stop(); _dragScrollTimer.Dispose(); } catch { } };
            Deactivate += (s, e) => FinishDrag();

            var add = new MainForm.SoftButton { Text = UiText.T("＋ 添加动作", "+ Add action"), Left = 20, Top = 574, Width = 132, Height = 32 };
            add.Click += (s, e) =>
            {
                AddActionRow(new HotkeyAction());
                _actions.ScrollControlIntoView(_actionCards.Last());
            };
            Controls.Add(add);
            var preview = new MainForm.SoftButton { Text = UiText.T("预览流程", "Preview"), Left = 162, Top = 574, Width = 96, Height = 32 };
            preview.Click += (s,e) => PreviewFlow();
            Controls.Add(preview);

            _status = new Label
            {
                Left = 268,
                Top = 564,
                Width = 286, AutoEllipsis = false,
                AutoSize = false,
                Height = 54, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(220, 38, 38)
            };
            Controls.Add(_status);

            var ok = new MainForm.SoftButton { Text = UiText.T("保存", "Save"), Left = 566, Top = 574, Width = 80, Height = 32, DialogResult = DialogResult.None };
            ok.Click += (s, e) => Save();
            Controls.Add(ok);

            var cancel = new MainForm.SoftButton { Text = UiText.T("取消", "Cancel"), Left = 658, Top = 574, Width = 80, Height = 32, DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            var actions = _editing.Actions != null && _editing.Actions.Count > 0
                ? _editing.Actions
                : new List<HotkeyAction> { rule==null ? new HotkeyAction() : new HotkeyAction("notify","") };
            foreach (var action in actions)
                AddActionRow(new HotkeyAction(action.Type, action.Arg));
            Theme.Apply(this);
            _loading = false;
            _actions.BackColor = Theme.Background;
            _summary.ForeColor = Theme.Muted;
            _status.Width = ok.Left - _status.Left - 8;
            _status.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            ok.BackColor = Theme.Accent;
            ok.ForeColor = Color.White;
            ok.FlatAppearance.BorderSize = 0;
            add.ForeColor = Theme.Accent;
            ok.Anchor = cancel.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            preview.Anchor = add.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            void LayoutFooter()
            {
                if (WindowState == FormWindowState.Minimized) return;
                int top = ClientSize.Height - Px(54);
                cancel.SetBounds(ClientSize.Width - Px(102), top, Px(80), Px(32));
                ok.SetBounds(cancel.Left - Px(92), top, Px(80), Px(32));
                add.SetBounds(Px(20), top, Px(132), Px(32));
                preview.SetBounds(Px(162), top, Px(96), Px(32));
                _status.SetBounds(Px(268), top - Px(10), ok.Left - Px(276), Px(54));
            }
            Load += (s,e) => {
                _layoutDpi = CurrentAutoScaleDimensions.Width;
                var clicks = new FormClicks(this, target => {
                    if (ActiveControl is TextBox field && field != target && field.Parent is RuleRow row && !target.CanSelect)
                        row.NormalizeTime(field);
                    if (target == _actions || !_actions.Contains(target)) SelectCard(null);
                    else if (target.Parent is ActionPanel card) SelectCard(card);
                });
                Disposed += (sender,args) => clicks.Dispose();
                LayoutFooter();
                ClientSizeChanged += (sender, args) => {
                    LayoutFooter();
                    // AutoScroll may still have the previous card width after a resize.
                    if (rule == null && _actions.HorizontalScroll.Visible) _actions.PerformLayout();
                };
                RelayoutActionCards();
            };
            DpiChanged += (s,e) => {
                _layoutDpi = e.DeviceDpiNew;
                BeginInvoke((Action)RelayoutActionCards);
            };
            Shown += (s, e) => RelayoutActionCards();
            RelayoutActionCards();
            _status.ForeColor = Theme.Danger;

            if(rule!=null)
            {
                comboLabel.Visible=_combo.Visible=comboHint.Visible=false;
                BuildRuleFields(rule,settings,nameLabel,actionTitle);
            }
            if (_editing.Protected)
            {
                _label.ReadOnly = true;
                _enabled.Enabled = false;
                _enabled.Checked = true;
                _enabled.Text = UiText.T("固定启用", "Always on");
                _actions.Enabled = false;
                add.Enabled = false;
            }
            ResumeLayout(true);
            if (rule == null && AvailableHeight() < 628)
                ClientSize = new Size(ClientSize.Width, (int)(Math.Max(430, AvailableHeight()) * CurrentAutoScaleDimensions.Height / 96f));
        }

        private int AvailableHeight() =>
            (int)(Screen.FromControl(this).WorkingArea.Height * 96f / CurrentAutoScaleDimensions.Height) - 65;

        private MainForm.SoftButton KeyPicker(TextBox field)
        {
            var button = new MainForm.SoftButton {
                Name="keyPicker", Text=UiText.T("选键 ▾","Keys ▾"),
                FlatStyle=FlatStyle.Flat, BackColor=Theme.ButtonFace, ForeColor=Theme.Accent,
                Cursor=Cursors.Hand
            };
            button.FlatAppearance.BorderSize=0;
            // WinForms still uses the dropdown handle after Closed returns.
            ContextMenuStrip menu=null;
            button.Disposed+=(s,e)=>menu?.Dispose();
            button.Click+=(s,e)=>{
                if(menu!=null){menu.Show(button,0,button.Height);return;}
                menu=new ContextMenuStrip();
                void Add(ToolStripItemCollection items,string caption,string key)
                {
                    items.Add(caption,null,(sender,args)=>{
                        var parts=field.Text.Replace('＋','+').ToLowerInvariant().Split('+')
                            .Select(p=>p.Trim()).TakeWhile(p=>p=="ctrl" || p=="control" || p=="shift" || p=="win" || p=="windows" || p=="alt")
                            .ToList();
                        parts.Add(key);
                        field.Text=string.Join("+",parts);
                        field.Focus();
                        field.SelectionStart=field.TextLength;
                    });
                }
                Add(menu.Items,"↑   Up","up");Add(menu.Items,"↓   Down","down");
                Add(menu.Items,"←   Left","left");Add(menu.Items,"→   Right","right");
                void Group(string title,IEnumerable<string> names)
                {
                    var group=new ToolStripMenuItem(title);
                    foreach(var key in names) Add(group.DropDownItems,key,key.ToLowerInvariant());
                    menu.Items.Add(group);
                }
                Group(UiText.T("导航与编辑","Navigation"),new[]{"Tab","Enter","Space","Esc","Backspace","Delete","Insert","Home","End","PageUp","PageDown","PrintScreen","Pause"});
                Group(UiText.T("功能键","Function keys"),Enumerable.Range(1,24).Select(i=>"F"+i));
                Group(UiText.T("数字小键盘（NumPad）","Numeric keypad (NumPad)"),Enumerable.Range(0,10).Select(i=>"NumPad"+i));
                Group(UiText.T("符号键","Punctuation"),new[]{"Minus","Plus","Comma","Period","Slash","Semicolon","Quote","Backtick","LeftBracket","RightBracket"});
                menu.Show(button,0,button.Height);
            };
            return button;
        }

        private void AddActionRow(HotkeyAction action)
        {
            var card = new ActionPanel
            {
                Width = 600,
                Height = 110,
                BackColor = Theme.Surface
            };

            var grip = new Label
            {
                Name = "grip", Text = "☰",
                Left = 6,
                Top = 8,
                Width = 24,
                Height = 36,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.SizeAll,
                ForeColor = Theme.Muted,
                Font = new Font("Microsoft YaHei UI", 12F)
            };
            card.Controls.Add(grip);

            var seq = new Label
            {
                Name = "seq", Cursor = Cursors.SizeAll,
                Text = (_actionCards.Count + 1).ToString(),
                Left = 4,
                Top = 52,
                Width = 54,
                Height = 22,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Accent,
                Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold)
            };
            card.Controls.Add(seq);

            var type = new ComboBox
            {
                Left = 34,
                Top = 10,
                Width = 154,
                Height = 28,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            type.Items.AddRange(ActionCatalog.TypeLabels);
            int index = Array.IndexOf(ActionCatalog.TypeKeys, action.Type ?? "key");
            type.SelectedIndex = index < 0 ? 0 : index;
            card.Controls.Add(type);

            var command = new ComboBox
            {
                Left = 198,
                Top = 10,
                Width = 340,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Visible = false
            };
            card.Controls.Add(command);
            var scope = new ComboBox {Name="scope",Visible=false,DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=Px(220)};
            card.Controls.Add(scope);
            foreach (var picker in new[] { type, scope, command }) picker.DropDown += FitDropDown;
            scope.Items.Add(UiText.T("整个分组", "Group"));
            foreach(var group in _groups) scope.Items.Add(UiText.T("组内 · ", "In · ")+group.Name);
            Action<string> fillTargets = desired => {
                command.Items.Clear();
                if(scope.SelectedIndex==0){
                    foreach(var group in _groups) command.Items.Add(new Target{Id="group:"+group.Id,Text=group.Name});
                }else if(scope.SelectedIndex>_groups.Count){
                    command.Items.Add(new Target{Id="__all__",Text=UiText.T("全部快捷键（逐项）", "All shortcuts")});
                }else if(scope.SelectedIndex>0){
                    var group=_groups[scope.SelectedIndex-1];
                    foreach(var h in _allHotkeys.Where(h=>h!=null && !h.Protected && (h.GroupId==group.Id || (string.IsNullOrEmpty(h.GroupId) && group==_groups[0]))))
                        command.Items.Add(new Target{Id=h.Id,Text=h.Label});
                }
                command.SelectedItem=command.Items.Cast<Target>().FirstOrDefault(t=>t.Id==desired);
                if(command.SelectedIndex<0 && string.IsNullOrEmpty(desired) && command.Items.Count>0) command.SelectedIndex=0;
            };
            scope.SelectionChangeCommitted+=(s,e)=>fillTargets(null);

            var arg = new TextBox { Left = 198, Top = 10, Width = 340, Text = action.Arg ?? "" };
            card.Controls.Add(arg);
            card.Controls.Add(KeyPicker(arg));

            var remove = new MainForm.SoftButton { Left = 530, Top = 8, Width = 62, Height = 32, Text = UiText.T("删除", "Delete") };
            remove.Click += (s, e) =>
            {
                int position = _actionCards.IndexOf(card);
                _actionCards.Remove(card);
                _actions.Controls.Remove(card);
                if (card == _selectedCard)
                    SelectCard(_actionCards.Count == 0 ? null : _actionCards[Math.Min(position, _actionCards.Count - 1)]);
                card.Dispose();
                RelayoutActionCards();
            };
            remove.FlatStyle = FlatStyle.Flat;
            remove.FlatAppearance.BorderSize = 0;
            remove.Cursor = Cursors.Hand;
            card.Controls.Add(remove);
            card.Paint += (sender, ev) =>
            {
                bool active = card == _selectedCard || (card == _dragCard && _dragging);
                if (card.Width < 32 || card.Height < 32) return;
                var g = ev.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Theme.Background);
                var bounds = new Rectangle(1,1,card.Width-3,card.Height-3);
                using (var path = MainForm.RoundedPath(bounds, Px(13)))
                using (var face = new SolidBrush(Theme.Surface))
                using (var pen = new Pen(active ? Theme.Accent : Theme.CardBorder, active ? 2 : 1)) {
                    g.FillPath(face,path);
                    g.DrawPath(pen,path);
                }
                using (var rail = MainForm.RoundedPath(new Rectangle(Px(6),Px(8),Px(52),card.Height-Px(16)),Px(10)))
                using (var fill = new SolidBrush(active ? Theme.NavActive : Theme.ButtonFace))
                    g.FillPath(fill,rail);
            };

            var hint = new Label
            {
                Name = "hint",
                Left = 34,
                Top = 52,
                Width = 510,
                Height = 34,
                ForeColor = Theme.Muted,
                Text = ActionCatalog.HintFor(action.Type ?? "key"),
                Font = new Font("Microsoft YaHei UI", 8F)
            };
            card.Controls.Add(hint);
            card.Enter += (s,e) => SelectCard(card);
            foreach (Control child in card.Controls)
                child.Enter += (s,e) => SelectCard(card);

            MouseEventHandler startDrag = (s, e) =>
            {
                if (e.Button != MouseButtons.Left || _dragCard != null) return;
                SelectCard(card);
                card.Focus();
                _dragCard = card;
                _dragStart = _actions.PointToClient(Cursor.Position);
                int scroll = ScrollY();
                _dragStartContentY = _dragStart.Y + scroll;
                _dragOriginalContentTop = card.Top + scroll;
                _insertIndex = _actionCards.IndexOf(card);
                _dragging = false;
                card.Capture = true;
            };
            MouseEventHandler moveDrag = (s, e) =>
            {
                if (_dragCard != card || e.Button != MouseButtons.Left) return;
                Point p = _actions.PointToClient(Cursor.Position);
                if (!_dragging && Math.Abs(p.Y - _dragStart.Y) < 6) return;
                if (!_dragging)
                {
                    _dragging = true;
                    card.BringToFront();
                    card.Invalidate();
                    _dragScrollTimer.Start();
                }
                UpdateDragFromCursor(p);
            };
            MouseEventHandler endDrag = (s, e) =>
            {
                if (_dragCard != card) return;
                FinishDrag();
            };
            card.MouseDown += startDrag;
            card.MouseMove += moveDrag;
            card.MouseUp += endDrag;
            // If the mouse capture is stolen (Alt+Tab, another window), finish the
            // drag instead of leaving the scroll timer running forever.
            card.MouseCaptureChanged += (s, e) =>
            {
                if (_dragCard == card && !card.Capture) FinishDrag();
            };
            seq.MouseDown += startDrag;
            seq.MouseMove += moveDrag;
            seq.MouseUp += endDrag;
            grip.MouseDown += startDrag;
            grip.MouseMove += moveDrag;
            grip.MouseUp += endDrag;
            hint.MouseDown += startDrag;
            hint.MouseMove += moveDrag;
            hint.MouseUp += endDrag;

            string lastType = action.Type ?? "key";
            bool updating = false;
            Action refresh = () =>
            {
                if (updating || type.SelectedIndex < 0) return;
                updating = true;
                try
                {
                    string key = ActionCatalog.TypeKeys[type.SelectedIndex];
                    if (!string.Equals(lastType, key, StringComparison.Ordinal))
                    {
                        arg.Text = "";
                        lastType = key;
                    }
                    bool system = key == "system";
                    bool window = key == "window";
                    bool toggle = key == "toggle_hotkey";
                    bool enableTarget = key == "enable_hotkey" || key == "disable_hotkey";
                    bool commandType = system || window || toggle || enableTarget || key == "open_app";
                    command.Visible = commandType;
                    scope.Visible = toggle || enableTarget;
                    if (toggle || enableTarget)
                    {
                        if (command.Tag as string != key)
                        {
                            command.Tag=key;
                            while(scope.Items.Count>_groups.Count+1)scope.Items.RemoveAt(scope.Items.Count-1);
                            if(enableTarget)scope.Items.Add(UiText.T("全部单项", "All items"));
                            var target=_allHotkeys.FirstOrDefault(h=>h.Id==action.Arg || h.Label==action.Arg);
                            int i=target==null ? -1 : _groups.ToList().FindIndex(g=>g.Id==target.GroupId);
                            scope.SelectedIndex=target!=null ? Math.Max(0,i)+1 :
                                enableTarget && action.Arg=="__all__" ? _groups.Count+1 : 0;
                            fillTargets(target?.Id ?? (action.Type==key ? action.Arg : null));
                        }
                        arg.Visible=false;
                    }
                    else if (key == "open_app")
                    {
                        if (command.Tag as string != key)
                        {
                            command.Tag = key;
                            command.Items.Clear();
                            foreach (var app in _apps) command.Items.Add(new Target { Id = app.Id, Text = app.Label });
                            command.Items.Add(new Target { Text = UiText.T("其他（路径）", "Other (path)") });
                            var selected = _apps.FirstOrDefault(app => app.Id == arg.Text ||
                                string.Equals(app.Label, arg.Text, StringComparison.OrdinalIgnoreCase));
                            command.SelectedIndex = selected == null ? _apps.Count : _apps.IndexOf(selected);
                            if (selected != null) arg.Clear();
                        }
                        arg.Visible = command.SelectedIndex == _apps.Count;
                        arg.ReadOnly = false;
                        arg.Cursor = Cursors.IBeam;
                    }
                    else if (commandType)
                    {
                        string[] labels = system ? ActionCatalog.SystemLabels : ActionCatalog.WindowLabels;
                        string[] values = system ? ActionCatalog.SystemValues : ActionCatalog.WindowValues;
                        if (command.Items.Count != labels.Length || command.Tag as string != key)
                        {
                            command.Items.Clear();
                            command.Items.AddRange(labels);
                            command.Tag = key;
                            int selected = string.IsNullOrEmpty(action.Arg) ? 0 : values.Length - 1;
                            for (int i = 0; i < values.Length; i++)
                            {
                                if (values[i] == (action.Arg ?? "")) { selected = i; break; }
                            }
                            command.SelectedIndex = selected;
                        }
                        bool custom = command.SelectedIndex == values.Length - 1;
                        arg.Visible = custom;
                        arg.ReadOnly = custom;
                        arg.Cursor = custom ? Cursors.Hand : Cursors.IBeam;
                    }
                    else
                    {
                        arg.Visible = true;
                        arg.ReadOnly = false;
                        arg.Cursor = Cursors.IBeam;
                    }
                    hint.Text = toggle || enableTarget ? UiText.T("整个分组只改总开关。组内操作只改所选快捷键，全部单项会改写各项开关。", "Group changes the main switch. All items changes each shortcut.") : ActionCatalog.HintFor(key);
                    LayoutFields(card, card.Width);
                }
                finally { updating = false; }
            };

            type.SelectedIndexChanged += (s, e) => refresh();
            command.SelectedIndexChanged += (s, e) =>
            {
                if (command.Tag as string == "system" || command.Tag as string == "window" || command.Tag as string == "open_app") refresh();
            };
            arg.Click += (s, e) =>
            {
                if (!arg.ReadOnly || !command.Visible) return;
                string title = command.Tag as string == "system" ? UiText.T("编辑自定义系统命令", "Custom system command") : UiText.T("编辑自定义窗口命令", "Custom window command");
                string value = PromptMultiline(title, arg.Text);
                if (value != null) arg.Text = value;
            };
            refresh();

            _actionCards.Add(card);
            _actions.Controls.Add(card);
            if (!_loading) { RelayoutActionCards(); SelectCard(card); }
        }

        private sealed class ActionPanel : Panel
        {
            public ActionPanel()
            {
                SetStyle(ControlStyles.Selectable, true);
                TabStop = false;
                DoubleBuffered = true;
            }
        }

        private void SelectCard(Panel card)
        {
            if (_selectedCard == card) return;
            var previous = _selectedCard;
            _selectedCard = card;
            if (previous != null && !previous.IsDisposed) previous.Invalidate(true);
            card?.Invalidate(true);
        }

        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel()
            {
                DoubleBuffered = true;
            }
        }

        private int ScrollY()
        {
            return -_actions.AutoScrollPosition.Y;
        }

        private int ActionCardWidth()
        {
            int bar = _actions.AutoScrollMinSize.Height > _actions.Height || _actions.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
            return Math.Max(Px(540), _actions.Width - bar - 2 * Inset);
        }

        private static void SetCardNumber(Panel card, int number)
        {
            var seq = card.Controls.OfType<Label>().FirstOrDefault(x => x.Name == "seq");
            if (seq != null) seq.Text = number.ToString();
        }

        /// <summary>Commits the current drag (or cancels it if nothing moved) and resets state.</summary>
        private void FinishDrag()
        {
            if (_dragCard == null) return;
            var card = _dragCard;
            _dragScrollTimer.Stop();
            _moving.Clear();
            _dragCard = null;
            card.Capture = false;
            card.Invalidate();
            bool moved = _dragging;
            int at = _insertIndex;
            _dragging = false;
            _insertIndex = -1;
            if (moved && at >= 0)
            {
                _actionCards.Remove(card);
                at = Math.Max(0, Math.Min(at, _actionCards.Count));
                _actionCards.Insert(at, card);
            }
            RelayoutActionCards();
        }

        private void UpdateDragFromCursor(Point p)
        {
            if (_dragCard == null) return;
            int scroll = ScrollY();
            int contentY = p.Y + scroll;
            int delta = contentY - _dragStartContentY;
            int maxTop = Inset + Math.Max(0, _actionCards.Count - 1) * Step;
            int contentTop = Math.Max(Inset, Math.Min(maxTop, _dragOriginalContentTop + delta));
            _dragCard.Top = contentTop - scroll;

            int insert = (contentTop - Inset + Step / 2) / Step;
            if (insert != _insertIndex)
            {
                _insertIndex = insert;
                ReflowActionCardsWithGap(insert);
            }
        }

        /// <summary>Scrolls continuously while the pointer is held near the panel edge.</summary>
        private void DragScrollTick()
        {
            if (!_dragging || _dragCard == null) return;
            Point p = _actions.PointToClient(Cursor.Position);
            int edge = Px(48);
            int dir = p.Y < edge ? -1 : (p.Y > _actions.ClientSize.Height - edge ? 1 : 0);
            if (dir != 0)
            {
                int scroll = ScrollY();
                int maxScroll = Math.Max(0, _actions.AutoScrollMinSize.Height - _actions.ClientSize.Height);
                int target = Math.Max(0, Math.Min(maxScroll, scroll + dir * Math.Min(Px(18), Math.Max(Px(2), (edge - Math.Min(p.Y, _actions.ClientSize.Height - p.Y)) / 3))));
                if (target != scroll)
                {
                    _actions.AutoScrollPosition = new Point(0, target);
                    p = _actions.PointToClient(Cursor.Position);
                }
            }
            if (dir != 0) UpdateDragFromCursor(p);
            if (_moving.Count == 0) return;
            int offset = ScrollY();
            foreach (var c in _moving.Keys.ToArray())
            {
                int remaining = _moving[c] - offset - c.Top;
                if (Math.Abs(remaining) <= 3)
                {
                    c.Top += remaining;
                    _moving.Remove(c);
                }
                else c.Top += (int)Math.Round(remaining * .42);
            }
        }

        /// <summary>While dragging, close the original hole and leave a gap at the drop position.
        /// Never touches AutoScrollMinSize: changing it while scrolled makes the
        /// panel jump back to the top.</summary>
        private void ReflowActionCardsWithGap(int insertIndex)
        {
            if (_actions == null) return;
            int scroll = ScrollY();
            _actions.SuspendLayout();
            try
            {
                int compacted = 0;
                foreach (var c in _actionCards)
                {
                    if (c == _dragCard) continue;
                    int slot = compacted < insertIndex ? compacted : compacted + 1;
                    int target = Inset + slot * Step;
                    if (c.Top + scroll != target) _moving[c] = target;
                    else _moving.Remove(c);
                    SetCardNumber(c, slot + 1);
                    compacted++;
                }
                if (_dragCard != null) SetCardNumber(_dragCard, insertIndex + 1);
            }
            finally
            {
                _actions.ResumeLayout(false);
            }
        }

        private void LayoutFields(Panel card, int width)
        {
            var type = card.Controls.OfType<ComboBox>().First();
            var command = card.Controls.OfType<ComboBox>().ElementAt(1);
            var arg = card.Controls.OfType<TextBox>().Single();
            var remove = card.Controls.OfType<Button>().Single(b=>b.Name!="keyPicker");
            string key = ActionCatalog.TypeKeys[type.SelectedIndex];
            bool custom = (key == "system" || key == "window" || key == "open_app") && command.SelectedIndex == command.Items.Count - 1;
            card.SuspendLayout();
            try
            {
                var seq = card.Controls["seq"];
                seq.SetBounds(Px(6), Px(12), Px(52), Px(28));
                seq.ForeColor = Theme.Accent;
                seq.BackColor = Color.Transparent;
                card.Controls["grip"].BackColor = Color.Transparent;
                card.Controls["grip"].SetBounds(Px(6), Px(43), Px(52), Px(32));
                type.SetBounds(Px(68), Px(15), Math.Max(Px(164), PickerWidth(type)), type.Height);
                int left = type.Right + Px(10);
                int deleteWidth = Math.Max(Px(80), TextRenderer.MeasureText(remove.Text,remove.Font).Width + Px(16));
                remove.SetBounds(width - Px(8) - deleteWidth, Px(11), deleteWidth, Px(32));
                remove.ForeColor = Theme.Danger;
                remove.BackColor = Theme.Mix(Theme.Surface, Theme.Danger, .06f);
                remove.FlatAppearance.MouseOverBackColor = Theme.Mix(Theme.Surface, Theme.Danger, .14f);
                int end = remove.Left - Px(12);
                if(key.EndsWith("_hotkey")) {
                    var scope=card.Controls["scope"];
                    scope.SetBounds(left,type.Top,Math.Max(Px(80),(end-left)*45/100),scope.Height);
                    left=scope.Right+Px(8);
                }
                command.SetBounds(left, type.Top, custom ? Px(146) : end - left, command.Height);
                int argLeft = custom ? command.Right + Px(10) : left;
                var picker=card.Controls["keyPicker"];
                picker.Visible=key=="key";
                picker.SetBounds(end-Px(84),remove.Top,Px(84),remove.Height);
                arg.SetBounds(argLeft, type.Top, Math.Max(Px(30),(key=="key"?picker.Left-Px(8):end)-argLeft), arg.Height);
                var hint = card.Controls["hint"];
                hint.SetBounds(type.Left, Px(49), end - type.Left, Px(40));
                hint.ForeColor = Theme.Muted;
            }
            finally { card.ResumeLayout(false); }
        }

        private void RelayoutActionCards()
        {
            if (_actions == null || _loading || _layingOut || _dragging) return;
            _layingOut = true;
            try
            {
                int count = _actionCards.Count;
                _summary.Text = count + UiText.T(" 步    ·    单击选中，拖动排序    ·    Alt + ↑ / ↓ 移动选中步骤", (count == 1 ? " step" : " steps") + "    ·    Select, then drag or use Alt + ↑ / ↓");
                _actions.AutoScrollMinSize = new Size(0, Inset + count * Step);
                int width = ActionCardWidth(), scroll = ScrollY();
                _actions.SuspendLayout();
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        var card = _actionCards[i];
                        card.SetBounds(Inset, Inset + i * Step - scroll, width, Step - Inset);
                        SetCardNumber(card, i + 1);
                        LayoutFields(card, width);
                    }
                }
                finally { _actions.ResumeLayout(true); }
            }
            finally { _layingOut = false; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Use the current visual order, independent of the form's tab order after a drag.
            if (!_dragging && _actions.Enabled && _selectedCard!=null && _selectedCard.Focused &&
                (keyData==Keys.Up || keyData==Keys.Down))
            {
                int next = _actionCards.IndexOf(_selectedCard) + (keyData==Keys.Up ? -1 : 1);
                if(next>=0 && next<_actionCards.Count){
                    var target=_actionCards[next];
                    target.Focus();
                    SelectCard(target);
                    _actions.ScrollControlIntoView(target);
                }
                return true;
            }
            if (!_dragging && _actions.Enabled && (keyData == (Keys.Alt | Keys.Up) || keyData == (Keys.Alt | Keys.Down)))
            {
                int from = _actionCards.IndexOf(_selectedCard);
                if (from >= 0)
                {
                    int to = from + (keyData == (Keys.Alt | Keys.Up) ? -1 : 1);
                    if (to >= 0 && to < _actionCards.Count)
                    {
                        var card = _actionCards[from];
                        _actionCards.RemoveAt(from);
                        _actionCards.Insert(to, card);
                        RelayoutActionCards();
                        card.Focus();
                        _actions.ScrollControlIntoView(card);
                    }
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private static string PromptMultiline(string title, string current)
        {
            using (var form = new Form
            {
                Text = title,
                Width = 560,
                Height = 300,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Theme.Surface,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9F)
            })
            {
                var box = new TextBox
                {
                    Multiline = true,
                    AcceptsReturn = true,
                    ScrollBars = ScrollBars.Vertical,
                    Dock = DockStyle.Fill,
                    Text = current ?? "",
                    Font = new Font("Consolas", 10F)
                };
                var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 14, 14, 10) };
                body.Controls.Add(box);
                var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(14, 8, 14, 8) };
                var ok = new MainForm.SoftButton { Text = UiText.T("保存", "Save"), Dock = DockStyle.Right, Width = 86, DialogResult = DialogResult.OK };
                var cancel = new MainForm.SoftButton { Text = UiText.T("取消", "Cancel"), Dock = DockStyle.Right, Width = 86, DialogResult = DialogResult.Cancel };
                bottom.Controls.Add(cancel);
                bottom.Controls.Add(ok);
                form.Controls.Add(body);
                form.Controls.Add(bottom);
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                Theme.Apply(form);
                return form.ShowDialog() == DialogResult.OK ? box.Text : null;
            }
        }

        private void PreviewFlow()
        {
            var lines = new List<string>();
            long wait = 0;
            foreach (var card in _actionCards)
            {
                var choices = card.Controls.OfType<ComboBox>().ToArray();
                string kind = ActionCatalog.TypeKeys[choices[0].SelectedIndex];
                string value = card.Controls.OfType<TextBox>().First().Text.Trim();
                if (kind == "system" || kind == "window")
                {
                    value = choices[1].SelectedIndex == choices[1].Items.Count - 1
                        ? UiText.T("自定义（仅预览类型）", "Custom command") : choices[1].Text;
                }
                else if (kind == "open_app" && choices[1].SelectedIndex < _apps.Count) value = choices[1].Text;
                else if (kind.EndsWith("_hotkey")) value = choices[2].Text + " / " + choices[1].Text;
                else if (kind == "paste_text") value = value.Length + UiText.T(" 个字符", " characters");
                else if (kind == "delay")
                {
                    int ms;
                    if (int.TryParse(value, out ms) && ms > 0 && ms <= 60000) wait += ms;
                    else value = UiText.T("无效延迟", "Invalid delay");
                }
                if (value.Length > 60) value = value.Substring(0, 60) + "…";
                lines.Add((lines.Count + 1) + ".  " + ActionCatalog.LabelFor(kind) + "    " + value);
            }
            using (var viewer = new Form { Text = UiText.T("仅预览 · ", "Preview · ") + lines.Count + UiText.T(" 步 · 累计等待 ", " steps · Total delay ") + wait + " ms",
                StartPosition = FormStartPosition.CenterParent, Size = new Size(530, 390), MinimizeBox = false,
                Font = Font, Padding = new Padding(18), BackColor = Color.White })
            {
                viewer.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill,
                    BackColor = Color.White, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                    ScrollBars = ScrollBars.Vertical, Text = string.Join(Environment.NewLine + Environment.NewLine, lines) });
                Theme.Apply(viewer);
                viewer.ShowDialog(this);
            }
        }

        private void Save()
        {
            _status.Text = "";
            string label = _label.Text.Trim();
            if (label.Length == 0)
            {
                _status.Text = UiText.T("请填写名称", "Enter a name.");
                return;
            }
            uint mods=0, key=0;
            string error;
            if (_rule==null && string.Equals(_combo.Text.Trim(), "ctrl+alt+", StringComparison.OrdinalIgnoreCase))
            {
                _status.Text = UiText.T("请补全快捷键，例如 ctrl+alt+1", "Enter a shortcut, e.g. Ctrl+Alt+1.");
                _combo.Focus();
                return;
            }
            if (_rule==null && !HotkeyParser.TryParse(_combo.Text, out mods, out key, out error))
            {
                _status.Text = error;
                return;
            }
            var list = new List<HotkeyAction>();
            if (_editing.Protected)
            {
                if (_editing.Actions != null)
                    foreach (var action in _editing.Actions)
                        if (action != null) list.Add(new HotkeyAction(action.Type, action.Arg));
            }
            else
            {
            foreach (var control in _actionCards)
            {
                var combos = control.Controls.OfType<ComboBox>().ToList();
                var type = combos.FirstOrDefault();
                var command = combos.Count > 1 ? combos[1] : null;
                var arg = control.Controls.OfType<TextBox>().FirstOrDefault();
                if (type == null || type.SelectedIndex < 0) continue;
                string typeKey = ActionCatalog.TypeKeys[type.SelectedIndex];
                string argValue;
                if (typeKey == "toggle_hotkey" || typeKey == "enable_hotkey" || typeKey == "disable_hotkey")
                {
                    var target = command?.SelectedItem as Target;
                    if(target==null){_status.Text=UiText.T("请选择有效的分组或组内快捷键", "Select a group or shortcut.");return;}
                    argValue=target.Id;
                }
                else if (typeKey == "open_app")
                {
                    var selected = command.SelectedItem as Target;
                    argValue = selected?.Id ?? arg.Text.Trim().Trim('"').Trim();
                }
                else if (typeKey == "system" || typeKey == "window")
                {
                    if (command == null || command.SelectedIndex < 0)
                    {
                        _status.Text = UiText.T("请选择命令", "Select a command.");
                        return;
                    }
                    string[] values = typeKey == "system" ? ActionCatalog.SystemValues : ActionCatalog.WindowValues;
                    argValue = values[command.SelectedIndex];
                    if (argValue == "__custom__")
                        argValue = arg == null ? "" : arg.Text.Trim();
                }
                else
                {
                    argValue = arg == null ? "" : arg.Text.Trim();
                }
                if (typeKey=="key") {
                    if(!HotkeyParser.TryParse(argValue,out uint actionMods,out uint actionKey,out error)){
                        _status.Text=error;
                        arg.Focus();
                        return;
                    }
                    argValue=HotkeyParser.Format(actionMods,actionKey);
                }
                int delay;
                if (typeKey == "delay" && (!int.TryParse(argValue, out delay) || delay < 1 || delay > 60000))
                {
                    _status.Text = UiText.T("等待时间应为 1 至 60000 毫秒", "Use 1 to 60000 ms.");
                    return;
                }
                if (argValue.Length == 0)
                {
                    _status.Text = UiText.T("请填写/选择 “", "Enter a value for “") + ActionCatalog.LabelFor(typeKey) + UiText.T("” 的参数", "”");
                    return;
                }
                list.Add(new HotkeyAction(typeKey, argValue));
            }
            }
            if (list.Count == 0)
            {
                _status.Text = UiText.T("至少添加一个动作", "Add an action first.");
                return;
            }
            if (_rule!=null) { SaveRule(label,list); return; }
            var result = new HotkeyBinding
            {
                Id = string.IsNullOrWhiteSpace(_editing.Id) ? Guid.NewGuid().ToString("N") : _editing.Id,
                Label = _editing.Protected ? _editing.Label : label,
                Combo = HotkeyParser.Format(mods, key),
                Enabled = _editing.Protected ? true : _enabled.Checked,
                Protected = _editing.Protected,
                GroupId = _editing.GroupId,
                Actions = list
            };
            var cycle = HotkeyGraph.FindCycle(result, _allHotkeys);
            if (cycle != null)
            {
                if (MessageBox.Show(this,
                    UiText.T("检测到快捷键循环：\n", "Shortcut loop detected:\n") + HotkeyGraph.Describe(cycle) +
                    UiText.T("\n\nA 触发 B、B 又触发 A（包括 A→B→C→…→A）会反复执行，可能拖慢甚至卡死电脑。\n仍要保存吗？", "\n\nA chain such as A → B → A can repeat and freeze your PC.\nSave anyway?"),
                    UiText.T("严重：检测到快捷键循环", "Warning: shortcut loop"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    _status.Text = UiText.T("存在快捷键循环，未保存", "Loop detected. Not saved.");
                    return;
                }
            }
            if (Validator != null)
            {
                string validation = Validator(result);
                if (!string.IsNullOrEmpty(validation))
                {
                    _status.Text = validation;
                    return;
                }
            }
            Result = result;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
