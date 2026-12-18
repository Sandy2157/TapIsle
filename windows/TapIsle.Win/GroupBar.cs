using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    internal sealed partial class MainForm
    {
        private Panel _groupBar;
        private ComboBox _groupPick;
        private SlideCheck _groupPower;
        private Button _moveTo;
        private readonly ContextMenuStrip _moveMenu = new ContextMenuStrip();
        private Button _protection;
        private bool _allGroups, _syncingGroups;
        private HotkeyGroup CurrentGroup => _groupPick.SelectedItem as HotkeyGroup ?? _controller.Settings.Groups[0];

        private void BuildGroupBar(Panel parent)
        {

            _protection = SmallButton(UiText.T("防循环卡死", "Loop guard"), 292);
            _protection.Name = "IndependentProtection";
            _protection.AccessibleDescription = UiText.T("独立保护，始终启用。点击编辑组合键", "Always on. Click to edit the key combination.");
            _protection.Left = parent.ClientSize.Width - _protection.Width - 18;
            _protection.Top = 12;
            _protection.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _protection.Click += (s,e) => EditHotkey(_controller.Settings.Hotkeys.FirstOrDefault(h => h.Protected));
            parent.Controls.Add(_protection);

            _groupBar = new Panel {Left=18, Top=_hotkeyTitle.Bottom+6, Width=parent.Width-36, Height=38,
                Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top};
            parent.Controls.Add(_groupBar);
            _groupPick = new ComboBox {Width=164,Top=5, DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=262};
            _groupPower = new SlideCheck {Left=176,Top=6,Text=UiText.T("组开关", "Group"),AutoSize=true};
            var manage = SmallButton(UiText.T("管理分组", "Groups"),88);
            manage.Left=272;
            _moveTo=SmallButton(UiText.T("移至分组", "Move to"),88);
            _moveTo.Left=368;
            // WinForms still dispatches the selected item after closing its dropdown.
            _moveTo.Disposed += (s,e) => _moveMenu.Dispose();
            var all = SmallButton(UiText.T("全部", "All"),68);
            all.Left=464;
            _groupBar.Controls.AddRange(new Control[]{_groupPick,_groupPower,manage,_moveTo,all});
            _groupPick.SelectionChangeCommitted += (s,e)=>{_allGroups=false;RefreshHotkeys();};
            _groupPower.Click += (s,e)=>{CurrentGroup.Enabled=_groupPower.Checked;PersistHotkeys();};
            manage.Click += (s,e)=> ManageGroups();
            _moveTo.Click += (s,e)=> MoveMenu(SelectedBindings());
            all.Click += (s,e)=>{_allGroups=!_allGroups;RefreshHotkeys();};
            all.Name="all";
            _groupBar.Resize+=(s,e)=>{
                int gap=Math.Max(5,_groupBar.Height/6);
                int right=_groupBar.ClientSize.Width;
                foreach(var c in new Control[]{all,_moveTo,manage,_groupPower}){
                    c.Left=right-c.Width;
                    right=c.Left-gap;
                }
                _groupPick.Width=Math.Max(50,Math.Min(right,_groupBar.Height*6));
                _groupPower.Left=_groupPick.Right+gap;
            };
            SyncGroupBar();
        }

        private void SyncGroupBar()
        {
            if (_groupPick==null || _syncingGroups) return;
            _syncingGroups=true;
            try {
                var emergency = _controller.Settings.Hotkeys.FirstOrDefault(h => h.Protected);
                _protection.Visible = emergency != null;
                if (emergency != null) {
                    bool registered = _registeredHotkeys.Values.Contains(emergency);
                    _protection.Text = UiText.T("防循环卡死  ·  ", "Guard  ·  ") + emergency.Combo + (registered ? UiText.T("  编辑", "  Edit") : UiText.T("  未注册", "  Unbound"));
                    _protection.ForeColor = registered ? Theme.Accent : Theme.Danger;
                }
                var group=CurrentGroup;
                var groups=_controller.Settings.Groups;
                if(!groups.Contains(group)) group=groups[0];
                if(!_groupPick.Items.Cast<HotkeyGroup>().SequenceEqual(groups)) {
                    _groupPick.Items.Clear();
                    _groupPick.Items.AddRange(groups.ToArray());
                }
                _groupPick.SelectedItem=group;
                _groupPower.Checked=group.Enabled;
                _groupPower.Text = group.Enabled ? UiText.T("组开启", "Active") : UiText.T("组停用", "Off");
                _groupPick.BackColor = group.Enabled ? Theme.Surface : InactiveRow;
                _groupPick.ForeColor = group.Enabled ? TextColor : InactiveInk;
                _groupBar.Controls["all"].Text=_allGroups ? UiText.T("当前组", "Current group") : UiText.T("全部", "All");
            } finally { _syncingGroups=false; }
        }

        private bool ApplyGroupTarget(string value, bool? enabled)
        {
            if (value == null || !value.StartsWith("group:",StringComparison.Ordinal)) return false;
            var group = _controller.Settings.Groups.FirstOrDefault(g => g.Id == value.Substring(6));
            if (group != null) {
                group.Enabled = enabled ?? !group.Enabled;
                PersistHotkeys();
                SetTransientStatus(group.Name+(group.Enabled ? UiText.T(" 已开启", " enabled") : UiText.T(" 已关闭", " disabled")));
            }
            return true;
        }

        private HotkeyBinding[] SelectedBindings(ListViewItem dragged = null)
        {
            var rows = _hotkeysList.SelectedItems.Cast<ListViewItem>();
            if (dragged != null && !dragged.Selected) rows = new[] { dragged };
            return rows.Select(row => row.Tag as HotkeyBinding)
                .Where(binding => binding != null && !binding.Protected).ToArray();
        }

        private void ConnectGroupDrag()
        {
            _hotkeysList.MultiSelect = true;
            _hotkeysList.ItemDrag += (s,e) => {
                var batch = SelectedBindings(e.Item as ListViewItem);
                if (batch.Length > 0) _hotkeysList.DoDragDrop(batch, DragDropEffects.Move);
            };
            foreach (Control c in new Control[]{_moveTo, _groupPick}) {
                c.AllowDrop = true;
                c.DragEnter += (s,e) => {
                    if (e.Data.GetDataPresent(typeof(HotkeyBinding[]))) e.Effect = DragDropEffects.Move;
                };
                c.DragDrop += (s,e) => {
                    var batch = e.Data.GetData(typeof(HotkeyBinding[])) as HotkeyBinding[];
                    if (batch != null) BeginInvoke(new Action(() => MoveMenu(batch)));
                };
            }
        }

        private void MoveMenu(HotkeyBinding[] batch)
        {
            if (IsDisposed || Disposing || _moveMenu.IsDisposed) return;
            if (batch.Length == 0) {
                SetTransientStatus(UiText.T("请先选中要移动的快捷键", "Select shortcuts to move first."));
                return;
            }
            if (_controller.Settings.Groups.Count < 2) {
                SetTransientStatus(UiText.T("请在管理分组中添加另一个分组", "Add another group first."));
                return;
            }
            PrepareMoveMenu(batch);
            _moveMenu.Show(_moveTo, 0, _moveTo.Height);
        }

        private static void ClearDestinations(ContextMenuStrip menu)
        {
            while (menu.Items.Count > 0) {
                var item = menu.Items[0];
                menu.Items.RemoveAt(0);
                item.Dispose();
            }
        }

        private void PrepareMoveMenu(HotkeyBinding[] batch)
        {
            ClearDestinations(_moveMenu);
            foreach (var group in _controller.Settings.Groups) {
                int count = batch.Count(h => h.GroupId != group.Id);
                bool current = count == 0;
                string suffix = current ? UiText.T("（当前组）", " (current)") : batch.Length > 1 ? UiText.T("（移入 ", " (move ") + count + UiText.T(" 项）", ")") : "";
                var entry = new ToolStripMenuItem(group.Name.Replace("&", "&&") + suffix) {
                    Enabled = !current, Checked = current
                };
                if (!current) entry.Click += (s,e) => MoveBindings(batch, group);
                _moveMenu.Items.Add(entry);
            }
        }

        private void MoveBindings(HotkeyBinding[] batch, HotkeyGroup destination)
        {
            var settings = _controller.Settings;
            if (destination == null || !settings.Groups.Contains(destination)) return;
            var selected = new System.Collections.Generic.HashSet<HotkeyBinding>(batch);
            selected.IntersectWith(settings.Hotkeys);
            selected.RemoveWhere(h => h == null || h.Protected);
            int moved = 0;
            foreach (var binding in selected) {
                if (binding.GroupId == destination.Id) continue;
                binding.GroupId = destination.Id;
                moved++;
            }
            if (moved == 0) return;

            _groupPick.SelectedItem = destination;
            _allGroups = false;
            _search.Clear();
            PersistHotkeys();
            ListViewItem first = null;
            foreach (ListViewItem row in _hotkeysList.Items) {
                if (!selected.Contains(row.Tag as HotkeyBinding)) continue;
                row.Selected = true;
                if (first == null) first = row;
            }
            if (first != null) {
                first.Focused = true;
                first.EnsureVisible();
            }
            SetTransientStatus(UiText.T("已将 ", "Moved ") + moved + UiText.T(" 项移至「", " to “") + destination.Name + (UiText.English ? "”" : "」"));
        }

        private void ManageGroups()
        {
            var settings=_controller.Settings;
            var groups=settings.Groups;
            using(var menu = new ContextMenuStrip())
            using(var d=new Form {Text=UiText.T("管理分组", "Groups"),Font=Font,BackColor=Theme.Surface,ClientSize=new Size(470,300),
                FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false}) {
                var list=new ListBox {Left=18,Top=18,Width=434,Height=146,AllowDrop=true,IntegralHeight=false};
                var name=new TextBox {Left=18,Top=176,Width=222,MaxLength=28};
                var add=SmallButton(UiText.T("添加", "Add"),90);add.Location=new Point(250,171);
                var rename=SmallButton(UiText.T("重命名", "Rename"),100);rename.Location=new Point(352,171);
                var remove=SmallButton(UiText.T("删除并移至…", "Move, delete"),124);remove.Location=new Point(18,248);
                var done=ActionButton(UiText.T("完成", "Done"),90);done.Location=new Point(362,246);
                var note=new Label{Left=18,Top=212,AutoSize=true,ForeColor=Muted,Text=UiText.T("拖动分组排序。删除分组会保留其中的快捷键。", "Drag to reorder. Deleting a group keeps its shortcuts.")};
                d.Controls.AddRange(new Control[]{list,name,add,rename,remove,done,note});
                Action<HotkeyGroup> redraw=g=>{
                    list.Items.Clear();
                    foreach(var x in groups) list.Items.Add((x.Enabled?UiText.T("开启    ", "On    "):UiText.T("关闭    ", "Off    "))+x.Name);
                    list.SelectedIndex=groups.IndexOf(g);
                    remove.Enabled=groups.Count>1;
                };
                Func<HotkeyGroup> selected=()=>groups[list.SelectedIndex];
                list.SelectedIndexChanged+=(s,e)=>{if(list.SelectedIndex>=0){name.Text=selected().Name;}};
                Action<HotkeyGroup> save=g=>{
                    _groupPick.Items.Clear();SyncGroupBar();_groupPick.SelectedItem=g;_allGroups=false;
                    PersistHotkeys();redraw(g);
                };
                Action<bool> change=create=>{
                    string text=name.Text.Trim();
                    if(text=="" || groups.Any(g=>(create || g!=selected()) && string.Equals(g.Name,text,StringComparison.OrdinalIgnoreCase))){
                        MessageBox.Show(d,UiText.T("请输入新的分组名称，名称不能为空或重复。", "Enter a unique group name."));return;
                    }
                    var g=create?new HotkeyGroup():selected();
                    if(create)groups.Add(g);
                    g.Name=text;save(g);
                };
                add.Click+=(s,e)=>change(true);
                rename.Click+=(s,e)=>change(false);
                remove.Click+=(s,e)=>{
                    var old=selected();
                    if(settings.Hotkeys.Any(h=>h.Actions!=null && h.Actions.Any(x=>x?.Arg=="group:"+old.Id))){
                        MessageBox.Show(d,UiText.T("有动作仍在控制此分组，请先修改这些动作。", "Edit actions that use this group first."));return;
                    }
                    ClearDestinations(menu);
                    foreach(var g in groups.Where(x=>x!=old)){
                        menu.Items.Add(g.Name.Replace("&","&&"),null,(sender,args)=>{
                            if(MessageBox.Show(d,UiText.T("删除「", "Delete “")+old.Name+UiText.T("」并将快捷键移到「", "” and move its shortcuts to “")+g.Name+UiText.T("」？移动后按目标组开关生效。", "”? The new group switch will apply."),UiText.T("确认", "Confirm"),MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                            foreach(var h in settings.Hotkeys.Where(h=>!h.Protected && h.GroupId==old.Id))h.GroupId=g.Id;
                            groups.Remove(old);save(g);
                        });
                    }
                    menu.Show(remove,0,remove.Height);
                };
                Point down=Point.Empty;
                list.MouseDown+=(s,e)=>down=e.Location;
                list.MouseMove+=(s,e)=>{if(e.Button==MouseButtons.Left && list.SelectedIndex>=0 && Math.Abs(e.Y-down.Y)>5)list.DoDragDrop(selected(),DragDropEffects.Move);};
                list.DragOver+=(s,e)=>{if(e.Data.GetDataPresent(typeof(HotkeyGroup)))e.Effect=DragDropEffects.Move;};
                list.DragDrop+=(s,e)=>{
                    int i=list.IndexFromPoint(list.PointToClient(new Point(e.X,e.Y)));
                    var g=e.Data.GetData(typeof(HotkeyGroup)) as HotkeyGroup;
                    if(i>=0 && groups.Remove(g)){groups.Insert(i,g);save(g);}
                };
                done.Click+=(s,e)=>d.Close();
                redraw(CurrentGroup);
                Theme.Apply(d);
                remove.ForeColor=Theme.Danger;
                d.ShowDialog(this);
            }
        }
    }
}
