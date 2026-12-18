using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    internal sealed partial class MainForm : Form
    {
        private static Color Bg => Theme.Background;
        private static Color CardBg => Theme.Surface;
        private static Color TextColor => Theme.Text;
        private static Color Muted => Theme.Muted;
        private static Color Accent => Theme.Accent;
        private static readonly Color Green = Color.FromArgb(22, 163, 74);
        private static readonly Color Red = Color.FromArgb(220, 38, 38);
        private static Color Line => Theme.ChromeBorder;

        private readonly AppController _controller;
        private readonly bool _startMinimized;
        private readonly Timer _refresh;
        private readonly List<Button> _navButtons = new List<Button>();
        private readonly List<Panel> _pages = new List<Panel>();
        private readonly List<Panel> _chromePanels = new List<Panel>();
        private Timer _pairRotateTimer;
        private bool _updateBusy;
        private bool _silentUpdateCheck;
        private Label _hotkeyTitle, _appsTitle;
        private TextBox _search;
        private SingleLineTitle _pageTitle;
        private Button _refreshCode;
        private Label _qrNote;
        private string _pairQrPayload;
        private List<string> _ipCache = new List<string>();
        private bool _readingAddresses;
        private DateTime _ipCacheUtc = DateTime.MinValue;
        private Font _navFontNormal;
        private Font _navFontBold;

        private Label _statusDot;
        private Label _statusText;
        private Label _headerPeerCount;
        private Label _serviceStatus;
        private Label _pairCodeLabel;
        private PictureBox _pairQr;
        private ComboBox _pairMode;
        private Label _ipLabel;
        private Label _installLabel;
        private Label _bottomLeft;
        private Label _bottomRight;
        private Label _transferText;
        private CheckBox _requirePairing;
        private readonly List<TransferRecord> _transfers = new List<TransferRecord>();
        private ListView _appsList;
        private ListView _hotkeysList;
        private TextBox _logBox;
        private TextBox _textTransfer;
        private ProgressBar _progress;
        private NumericUpDown _portInput;
        private TextBox _receiveInput;

        private CheckBox _bleEnabled;
        private CheckBox _minimizeTray;
        private CheckBox _showLinkPage;
        private CheckBox _acrylicBlur;
        private CheckBox _runAtStartup;
        private NotifyIcon _tray;
        private Icon _originalBrand, _jadeBrand;
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        private static Bitmap JadeMark(Bitmap source){
            var result=new Bitmap(96,96);
            using(var g=Graphics.FromImage(result))
            using(var colors=new ImageAttributes()){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                colors.SetColorMatrix(new ColorMatrix {
                    Matrix11=.29f, Matrix21=.71f, Matrix22=.22f, Matrix12=.78f
                });
                g.DrawImage(source,new Rectangle(0,0,96,96),0,0,source.Width,source.Height,GraphicsUnit.Pixel,colors);
            }
            return result;
        }
        private Button _serviceButton;
        private string _lastClipboard = string.Empty;
        private int _currentPage;
        private bool _reallyExit;
        internal bool RestartRequested { get; private set; }
        private Button _startupState;
        private void RefreshStartupState()
        {
            _startupState.Text = AppController.StartupState();
            _startupState.Width = Math.Max(180, TextRenderer.MeasureText(_startupState.Text, _startupState.Font).Width + 32);
            _startupState.Left = _runAtStartup.Right + 14;
        }

        private void SetLoginStartup()
        {
            bool previous = _controller.Settings.RunAtStartup;
            bool applied = _controller.ApplyStartupSetting(_runAtStartup.Checked);
            if (applied) _controller.Settings.RunAtStartup = _runAtStartup.Checked;
            if (!applied || !_controller.Settings.TrySave()) {
                if (applied) _controller.ApplyStartupSetting(previous);
                _runAtStartup.Checked = _controller.Settings.RunAtStartup = previous;
                MessageBox.Show(this, UiText.T("无法保存启动项。请解压到固定的短路径，再检查 Windows 启动应用。", "Could not save startup. Extract to a short, permanent path and check Startup Apps."), "TapIsle");
            }
            RefreshStartupState();
        }
        private bool _refreshing;
        private readonly Dictionary<int, HotkeyBinding> _registeredHotkeys = new Dictionary<int, HotkeyBinding>();
        private readonly Dictionary<string, DateTime> _hotkeyCooldown = new Dictionary<string, DateTime>();
        private readonly HashSet<string> _executingHotkeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _runningActionChain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _executingLock = new object();
        private readonly object _chainLock = new object();
        private readonly Dictionary<string, List<DateTime>> _chainHits = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);

        private bool TryEnterExecuting(string id)
        {
            lock (_executingLock) return _executingHotkeys.Add(id);
        }

        private void ExitExecuting(string id)
        {
            lock (_executingLock) _executingHotkeys.Remove(id);
        }

        private bool TryEnterChain(string id)
        {
            lock (_chainLock)
            {
                if (!_runningActionChain.Add(id)) return false;
                var now = DateTime.UtcNow;
                List<DateTime> hits;
                if (!_chainHits.TryGetValue(id, out hits))
                {
                    hits = new List<DateTime>();
                    _chainHits[id] = hits;
                }
                hits.RemoveAll(t => (now - t).TotalSeconds > 3);
                hits.Add(now);
                if (hits.Count > 8)
                {
                    _runningActionChain.Remove(id);
                    Log.Warn(UiText.T("已强制拦截疑似死循环快捷键: ", "Blocked possible loop: ") + id);
                    return false;
                }
                return true;
            }
        }

        private void ExitChain(string id)
        {
            lock (_chainLock) _runningActionChain.Remove(id);
        }

        public MainForm(AppController controller, bool startMinimized = false)
        {
            _controller = controller;
            UiText.Configure(controller.Settings.Language);
            _startMinimized = startMinimized;
            Text = UiText.T("TapIsle · 键屿", "TapIsle · 键屿");
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimumSize = new Size(920, 590);
            Size = new Size(1120, 820);
            BackColor = Theme.BackdropTop;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }


            BuildUi();
            MakeLabelsTransparent(this);
            BuildTray();

            _controller.LogReceived += OnLogReceived;
            _controller.PeersChanged += OnPeersChanged;
            _controller.TransferChanged += OnTransferChanged;
            _controller.FileReceived += OnFileReceived;
            _controller.ClipboardFromPhone += OnClipboardFromPhone;
            _controller.PhoneTextReceived += OnPhoneTextReceived;
            _controller.HotkeyRequested += OnRemoteHotkeyRequested;
            _controller.ActionCommandRequested += OnRemoteActionCommand;

            _refresh = new Timer { Interval = 5000 };
            _refresh.Tick += (s, e) => RefreshState();


            // Rotate the one-time pairing code periodically so an old QR / code
            // stops working even if this instance keeps running for days.
            _pairRotateTimer = new Timer { Interval = 180000 };
            _pairRotateTimer.Tick += (s, e) =>
            {
                try
                {
                    if (_controller.Server == null) return;
                    _controller.RotatePairCode();
                    if (Visible && WindowState != FormWindowState.Minimized) RefreshState();
                }
                catch { }
            };
            _pairRotateTimer.Start();

            VisibleChanged += (s, e) => SyncRefresh();
            Shown += OnShown;
            Resize += OnFormResize;
            FormClosing += OnFormClosing;
            FormClosed += OnFormClosed;
            RefreshState();
        }

        private void BuildUi()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Theme.Chrome };
            _chromePanels.Add(header);
            header.Paint += (s, e) => { using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1); };
            Controls.Add(header);

            var subtitle = _pageTitle = new SingleLineTitle {
                Text = UiText.T("快捷操作", "Shortcuts"), ForeColor = TextColor, Left = 22, Top = 0,
                Width = 144, Height = header.Height, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold)
            };
            header.Controls.Add(subtitle);
            var find = new Panel { Name = "FindBar", Left = 170, Top = 20, Width = 400, Height = 42, BackColor = Theme.Background };
            var searchFocus=new GlassSpring(find,21);
            find.Paint += (s,e) => {
                var r = find.ClientRectangle;
                if (r.Width < 24 || r.Height < 24) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(header.BackColor);
                r.Inflate(-1,-1);
                float focus=searchFocus.Moving?searchFocus.Value:(find.ContainsFocus?1:0);
                using(var p = RoundedPath(r,Theme.StrongGlass?r.Height/2:12))
                using(var b = new SolidBrush(find.BackColor))
                using(var pen = new Pen(Theme.StrongGlass?Theme.Mix(Theme.Border,Accent,focus):find.ContainsFocus ? Accent : Theme.Border)){
                    if(Theme.StrongGlass)Theme.PaintLens(e.Graphics,r,p,find.BackColor,false,focus,.35f);
                    else e.Graphics.FillPath(b,p);
                    e.Graphics.DrawPath(pen,p);
                }
            };
            var caption = new Label { Text = UiText.T("搜索", "Search"), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            var keyHint = new Label { Text = UiText.T("仅主窗口  Ctrl + K", "In app  Ctrl + K"), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleRight };
            _search = new TextBox { AccessibleName = UiText.T("搜索快捷键、组合键或应用。Ctrl + K 仅在 TapIsle 主窗口内生效", "Search shortcuts, keys or apps. Ctrl + K works only in the TapIsle window."),
                BorderStyle = BorderStyle.None, BackColor = find.BackColor, ForeColor = Theme.Text };
            find.Controls.AddRange(new Control[] { caption, _search, keyHint });
            Action alignSearch = () =>
            {
                int gap = Math.Max(8, find.Font.Height * 2 / 3);
                int h = find.ClientSize.Height - 6;
                int left = caption.GetPreferredSize(Size.Empty).Width + gap;
                int right = keyHint.GetPreferredSize(Size.Empty).Width + gap;
                caption.SetBounds(gap+4, 3, left, h);
                keyHint.SetBounds(find.ClientSize.Width - right - gap - 4, 3, right, h);
                _search.SetBounds(caption.Right, Math.Max(0, (find.Height - _search.PreferredHeight) / 2),
                    Math.Max(1, keyHint.Left - caption.Right), _search.PreferredHeight);
            };
            find.Resize += (s,e) => alignSearch();
            find.FontChanged += (s,e) => alignSearch();
            Shown += (s,e) => alignSearch();
            alignSearch();
            foreach (var label in new[] { caption, keyHint })
            {
                label.Cursor = Cursors.IBeam;
                label.Click += (s,e) => _search.Focus();
            }
            _search.TextChanged += (s,e) =>
            {
                if (_currentPage != 0) SelectPage(0);
                RefreshHotkeys();
                RefreshApps();
                RefreshRules();
            };
            _search.KeyDown += (s,e) =>
            {
                if (e.KeyCode == Keys.Escape) { _search.Clear(); e.SuppressKeyPress = true; }
            };
            header.Controls.Add(find);
            _search.GotFocus += (s,e) => {searchFocus.To(1);find.Invalidate();};
            _search.LostFocus += (s,e) => {searchFocus.To(0);find.Invalidate();};

            var headerStatus = new Panel { Anchor = AnchorStyles.Top | AnchorStyles.Right, Width = 190, Height = header.Height, BackColor = Theme.Chrome };
            _chromePanels.Add(headerStatus);
            header.Controls.Add(headerStatus);
            _statusDot = new Label
            {
                Text = "●",
                ForeColor = Muted,
                Font = new Font("Microsoft YaHei UI", 13F),
                AutoSize = true,
                Left = 12,
                Top = 24
            };
            headerStatus.Controls.Add(_statusDot);
            _statusText = new Label
            {
                Text = UiText.T("服务未启动", "Service idle"),
                ForeColor = TextColor,
                AutoSize = true,
                Left = 0,
                Top = 22
            };
            headerStatus.Controls.Add(_statusText);
            _headerPeerCount = new Label
            {
                Text = UiText.T("暂无手机连接", "No devices"),
                ForeColor = Muted,
                AutoSize = true,
                Left = 0,
                Top = 46
            };
            headerStatus.Controls.Add(_headerPeerCount);
            Action placeStatusText = () =>
            {
                _statusText.Left = _statusDot.Right + 6;
                _headerPeerCount.Left = _statusText.Left;
            };
            headerStatus.Layout += (s, e) => placeStatusText();
            placeStatusText();
            Action layoutBar = () => {
                int gap = Math.Max(12,header.Font.Height);
                subtitle.Width = Math.Max((int)(144 * header.DeviceDpi / 96f), subtitle.LineWidth);
                int statusWidth = Math.Max(_statusText.PreferredWidth, _headerPeerCount.PreferredWidth);
                headerStatus.Width = Math.Max(190 * header.DeviceDpi / 96, _statusDot.Right + 6 + statusWidth + gap);
                headerStatus.Left = header.ClientSize.Width - headerStatus.Width;
                int left = subtitle.Right + gap;
                int available = header.ClientSize.Width - headerStatus.Width - left - gap;
                int min = caption.PreferredWidth + keyHint.PreferredWidth + 8*gap;
                bool compact = available < min;
                int y = compact ? subtitle.Height : (subtitle.Height-find.Height)/2;
                if(compact) {left = subtitle.Left; available = header.ClientSize.Width-left-gap;}
                header.Height = compact ? y + find.Height + gap : subtitle.Height;
                find.SetBounds(left,y,Math.Max(1,Math.Min(available,subtitle.Width*3)),find.Height);
                alignSearch();
            };
            header.Resize += (s,e) => layoutBar();
            _headerPeerCount.SizeChanged += (s,e) => layoutBar();
            _statusText.SizeChanged += (s,e) => layoutBar();
            subtitle.TextChanged += (s,e) => layoutBar();
            subtitle.FontChanged += (s,e) => layoutBar();
            find.FontChanged += (s,e) => layoutBar();
            Shown += (s,e) => layoutBar();

            var sidebar = new GlassSidebar { Dock = DockStyle.Left, Width = 168, BackColor = Theme.Chrome, Padding = new Padding(14, 16, 14, 16) };
            _chromePanels.Add(sidebar);
            Controls.Add(sidebar);
            var wordmark = new SingleLineTitle {Text="TapIsle", Left=57, Top=0, Height=82, Width=110,
                Font=new Font("Segoe UI",14f,FontStyle.Bold), ForeColor=TextColor, TextAlign=ContentAlignment.MiddleLeft};
            sidebar.Controls.Add(wordmark);
            Action fitBrand = () => {
                int margin = Math.Max(8,wordmark.Left/5);
                wordmark.Width = wordmark.LineWidth;
                sidebar.Width = Math.Max((int)(168 * sidebar.DeviceDpi / 96f), wordmark.Right + margin);
                foreach (var item in _navButtons) item.Width = sidebar.Width - item.Left*2;
                sidebar.Invalidate();
            };
            wordmark.FontChanged += (s,e) => fitBrand();
            Shown += (s,e) => fitBrand();
            DpiChanged += (s,e) => BeginInvoke((Action)(() => {fitBrand(); layoutBar();}));
            Bitmap mark;
            using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("TapIsle.Brand.png"))
            using (var image = Image.FromStream(stream)) mark = new Bitmap(image);
            var jade=JadeMark(mark);
            _originalBrand=Icon;
            IntPtr handle=jade.GetHicon();
            try { _jadeBrand=(Icon)Icon.FromHandle(handle).Clone(); }
            finally { DestroyIcon(handle); }
            sidebar.Disposed += (s,e) => {mark.Dispose();jade.Dispose();};
            Disposed += (s,e)=>_jadeBrand.Dispose();
            sidebar.Paint += (s,e) => {
                float k = wordmark.Left / 57f;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(Theme.StrongGlass ? jade : mark, 17*k, 24*k, 34*k, 34*k);
            };
            sidebar.Paint += (s, e) => { using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height); };

            _navFontNormal = new Font("Microsoft YaHei UI", 10F);
            _navFontBold = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            string[] names = { UiText.T("快捷操作", "Shortcuts"), UiText.T("设备互联", "Devices"), UiText.T("偏好设置", "Settings"), UiText.T("关于", "About") };
            string[] icons = { "\uE765", "\uE8EA", "\uE713", "\uE946" };
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                var button = new SoftButton
                {
                    Text = names[i],
                    TextAlign = ContentAlignment.MiddleLeft,
                    FlatStyle = FlatStyle.Flat,
                    FlatAppearance = { BorderSize = 0 },
                    Height = 44,
                    Width = 152,
                    Top = 92 + i * 52,
                    Left = 8,
                    BackColor = Theme.Chrome,
                    ForeColor = TextColor,
                    Font = _navFontNormal,
                    Padding = new Padding(46, 0, 0, 0),
                    Cursor = Cursors.Hand
                };
                button.FlatAppearance.MouseOverBackColor = Theme.NavActive;
                button.Glyph = icons[index];
                button.Click += (s, e) => SelectPage(index);
                sidebar.Controls.Add(button);
                _navButtons.Add(button);
            }

            var version = new Label
            {
                Text = "v" + Protocol.Version,
                ForeColor = Muted,
                AutoSize = true,
                Left = 20,
                Top = 420
            };
            sidebar.Controls.Add(version);
            sidebar.Resize += (s, e) => version.Top = Math.Max(6, sidebar.Height - 34);

            var content = new SurfaceHost { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(18, 14, 18, 0) };
            Controls.Add(content);
            content.BringToFront();

            _pages.Add(BuildQuickPage());
            _pages.Add(BuildLinkPage());
            _pages.Add(BuildSettingsPage());
            _pages.Add(BuildAboutPage());
            foreach (var page in _pages)
            {
                page.Dock = DockStyle.Fill;
                page.Visible = false;
                content.Controls.Add(page);
            }

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = Theme.Chrome };
            _chromePanels.Add(bottom);
            bottom.Paint += (s, e) => { using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, 0, 0, bottom.Width, 0); };
            Controls.Add(bottom);
            content.BringToFront();
            _bottomLeft = new Label { Text = UiText.T("本机地址: -", "Local IP: —"), ForeColor = Muted, AutoSize = true, Left = 22, Top = 7 };
            bottom.Controls.Add(_bottomLeft);
            _bottomRight = new Label { Text = "", ForeColor = Muted, AutoSize = true, Top = 7, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            bottom.Controls.Add(_bottomRight);
            bottom.Resize += (s, e) => PositionBottomRight();
            PositionBottomRight();

            ApplyLinkVisibility();
            SelectPage(0);
        }

        private Panel BuildLinkPage()
        {
            var page = NewScrollPage();
            BuildDeviceCards(page);
            BuildFileCards(page);
            return page;
        }

        private void BuildDeviceCards(Panel page)
        {
            var top = NewCard(340);
            var topTitle = NewTitle(UiText.T("连接设置管理", "Connections"));
            top.Controls.Add(topTitle);

            var connectHint = NewMuted(UiText.T("手机和电脑连接同一个 Wi-Fi。手机 App 会自动发现本机，也可以手动输入下面的 IP。", "Use the same Wi-Fi on both devices. The app can find this PC or use the IP below."), 18, 0, 700);
            connectHint.AutoSize = true;
            connectHint.MaximumSize = new Size(700, 0);
            connectHint.Top = topTitle.Bottom + 8;
            top.Controls.Add(connectHint);
            top.PerformLayout();
            top.Resize += (s, e) => connectHint.MaximumSize = new Size(Math.Max(200, top.Width - 36), 0);

            _pairCodeLabel = new Label
            {
                Text = "000 000",
                Font = new Font("Consolas", 28F, FontStyle.Bold),
                ForeColor = Accent,
                AutoSize = true,
                Left = 18,
                Top = connectHint.Bottom + 12
            };
            top.Controls.Add(_pairCodeLabel);

            var pairHint = new Label
            {
                Text = UiText.T("首次配对码（在手机上输入一次，之后自动记住）", "Pairing code · Enter once on your phone"),
                ForeColor = Muted,
                AutoSize = true,
                Left = 22,
                Top = _pairCodeLabel.Bottom + 2
            };
            top.Controls.Add(pairHint);

            _pairQr = new PictureBox
            {
                Width = 180,
                Height = 180,
                SizeMode = PictureBoxSizeMode.CenterImage,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Left = top.Width - 202,
                Top = connectHint.Bottom + 8,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Visible = false
            };
            top.Controls.Add(_pairQr);

            _pairMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 180,
                Left = top.Width - 202,
                Top = _pairQr.Top + _pairQr.Height + 8,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _pairMode.Items.Add(UiText.T("手机 App", "App"));
            _pairMode.Items.Add(UiText.T("网页浏览器", "Web"));
            _pairMode.SelectedIndex = string.Equals(_controller.Settings.DefaultConnectMode, "web", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _pairMode.SelectedIndexChanged += (s, e) =>
            {
                _controller.Settings.DefaultConnectMode = _pairMode.SelectedIndex == 1 ? "web" : "app";
                _controller.SaveSettings();
                _ipCacheUtc = DateTime.MinValue;
                RefreshState();
            };
            top.Controls.Add(_pairMode);
            _qrNote = new Label { Left = _pairMode.Left - 66, Width = 246, Height = 32,
                Top = _pairMode.Bottom + 6, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                TextAlign = ContentAlignment.MiddleRight, ForeColor = Muted };
            top.Controls.Add(_qrNote);
            _pairQr.SizeChanged += (s,e) => { _pairQrPayload = null; };

            _serviceStatus = new Label
            {
                Text = UiText.T("服务未启动", "Service idle"),
                ForeColor = Muted,
                AutoSize = false,
                Width = 230,
                Height = 24,
                Left = 560,
                Top = 22,
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold)
            };
            top.Controls.Add(_serviceStatus);
            top.Resize += (s, e) => _serviceStatus.Left = top.Width - _serviceStatus.Width - 12;

            _requirePairing = new SlideCheck
            {
                Text = UiText.T("连接时需要配对码", "Require pairing code"),
                Checked = true,
                AutoSize = true,
                Left = 22,
                Top = pairHint.Bottom + 10,
                ForeColor = TextColor
            };
            _requirePairing.CheckedChanged += (s, e) =>
            {
                if (_refreshing) return;
                if (!_requirePairing.Checked && MessageBox.Show(this,
                    UiText.T("关闭后，同一网络中的设备可能无需配对码即可控制电脑。确认关闭？", "Devices on this network may control this PC without a code. Turn off pairing checks?"),
                    UiText.T("关闭配对验证", "Disable pairing checks"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    _requirePairing.Checked = true;
                    return;
                }
                _controller.Settings.RequirePairing = _requirePairing.Checked;
                _controller.SaveSettings();
            };
            top.Controls.Add(_requirePairing);

            _ipLabel = new Label
            {
                Text = UiText.T("本机地址: 正在获取...", "Local IP: Checking…"),
                ForeColor = TextColor,
                AutoSize = false, AutoEllipsis = true, Width = 500, Height = 22,
                Left = 22,
                Top = _requirePairing.Bottom + 8
            };
            top.Controls.Add(_ipLabel);

            _installLabel = new Label
            {
                Text = "",
                ForeColor = Muted,
                AutoSize = false,
                Width = 480,
                Height = 42,
                Left = 22,
                Top = _ipLabel.Bottom + 6
            };
            top.Controls.Add(_installLabel);

            int left = 22;
            int buttonsTop = Math.Max(_installLabel.Bottom, _qrNote.Bottom) + 14;
            var copy = SmallButton(UiText.T("复制配对码", "Copy code"), 112);
            copy.Left = left; copy.Top = buttonsTop;
            copy.Click += async (s, e) =>
            {
                if (_controller.Clipboard == null) { SetTransientStatus(UiText.T("剪贴板服务未启动", "Clipboard service offline")); return; }
                try
                {
                    await _controller.Clipboard.SetTextAsync(_controller.Settings.PairCode);
                    SetTransientStatus(UiText.T("配对码已复制", "Code copied"));
                }
                catch (Exception ex) { SetTransientStatus(UiText.T("复制失败：", "Copy failed: ") + ex.Message); }
            };
            top.Controls.Add(copy);

            var reset = SmallButton(UiText.T("重置配对", "Reset pairs"), 100);
            reset.Left = left += 122; reset.Top = buttonsTop;
            reset.Click += (s, e) =>
            {
                if (MessageBox.Show(this, UiText.T("确定清空所有已配对手机并生成新配对码？", "Remove all paired phones and generate a new code?"), UiText.T("重置配对", "Reset pairs"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                _controller.ResetPairing();
                RefreshState();
                SetTransientStatus(UiText.T("配对信息已重置", "Pairings reset"));
            };
            top.Controls.Add(reset);

            var firewall = SmallButton(UiText.T("防火墙放行", "Firewall"), 110);
            firewall.Left = left += 110; firewall.Top = buttonsTop;
            firewall.Click += (s, e) => AddFirewallRule();
            top.Controls.Add(firewall);

            _serviceButton = SmallButton(UiText.T("停止服务", "Stop"), 100);
            _serviceButton.Left = left += 120; _serviceButton.Top = buttonsTop;
            _serviceButton.Click += (s, e) => ToggleService();
            top.Controls.Add(_serviceButton);

            _refreshCode = SmallButton(UiText.T("换配对码", "New code"), 94);
            _refreshCode.Left = _serviceButton.Right + 10;
            _refreshCode.Top = buttonsTop;
            _refreshCode.Click += (s,e) =>
            {
                _controller.RotatePairCode();
                _pairRotateTimer.Stop();
                _pairRotateTimer.Start();
                _ipCacheUtc = DateTime.MinValue;
                RefreshState();
                SetTransientStatus(UiText.T("已更换配对码，原有配对保留", "Code changed. Existing pairs kept."));
            };
            top.Controls.Add(_refreshCode);
            top.Height = Math.Max(buttonsTop + 32, _qrNote.Bottom) + 18;
            top.Resize += (s,e) => {
                int room = Math.Max(180, _qrNote.Left - _ipLabel.Left - 6);
                _ipLabel.Width = _installLabel.Width = room;
            };
            AddCard(page, top);

            var peers = NewCard(150);
            var peersTitle = NewTitle(UiText.T("连接信息", "Devices"));
            peers.Controls.Add(peersTitle);
            var peersHint = NewMuted(UiText.T("手机连接状态和已保存的配对设备分开查看，弹窗内数据完整，可滚动浏览。", "View connected devices and saved pairings. Scroll for details."), 18, 0, 760);
            peersHint.AutoSize = true;
            peersHint.MaximumSize = new Size(760, 0);
            peersHint.Top = peersTitle.Bottom + 6;
            peers.Controls.Add(peersHint);
            var connectionInfo = SmallButton(UiText.T("查看连接信息", "View devices"), 140);
            connectionInfo.Left = 18;
            connectionInfo.Top = 84;
            connectionInfo.Click += (s, e) => ShowConnectionInfoDialog();
            peers.Controls.Add(connectionInfo);
            AddCard(page, peers);
        }

        private void ShowConnectionInfoDialog()
        {
            using (var form = new Form
            {
                Text = UiText.T("连接信息", "Devices"),
                Width = 980,
                Height = 620,
                MinimumSize = new Size(760, 520),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Bg,
                Font = new Font("Microsoft YaHei UI", 9F),
                AutoScaleMode = AutoScaleMode.Dpi,
                AutoScaleDimensions = new SizeF(96F, 96F)
            })
            {
                var connectedTitle = new Label
                {
                    Text = UiText.T("当前已连接手机", "Connected devices"),
                    Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold),
                    ForeColor = TextColor,
                    AutoSize = true,
                    Left = 18,
                    Top = 16
                };
                form.Controls.Add(connectedTitle);

                var connected = NewListView();
                connected.Columns.Add(UiText.T("设备", "Device"), 190);
                connected.Columns.Add(UiText.T("通道", "Link"), 70);
                connected.Columns.Add(UiText.T("地址", "Address"), 170);
                connected.Columns.Add(UiText.T("连接时间", "Since"), 170);
                connected.Columns.Add(UiText.T("设备 ID", "Device ID"), 220);
                connected.Columns.Add(UiText.T("文件传输", "Files"), 90);
                connected.SetBounds(18, 46, form.ClientSize.Width - 36, 180);
                connected.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;

                var peers = _controller.Server != null ? _controller.Server.Peers : new List<IPeer>();
                foreach (var peer in peers)
                {
                    var item = new ListViewItem(peer.DeviceName ?? UiText.T("手机", "Phone"));
                    item.Tag = peer.DeviceId;
                    item.SubItems.Add(peer.Channel ?? "-");
                    item.SubItems.Add(peer.Address ?? "-");
                    item.SubItems.Add(peer.ConnectedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                    item.SubItems.Add(peer.DeviceId ?? "-");
                    item.SubItems.Add(peer.SupportsFiles ? UiText.T("支持", "Yes") : UiText.T("不支持", "No"));
                    connected.Items.Add(item);
                }
                form.Controls.Add(connected);
                if (connected.Items.Count == 0)
                {
                    connected.Visible = false;
                    form.Controls.Add(new Label
                    {
                        Text = UiText.T("当前没有手机或网页端连接。", "No devices connected."),
                        ForeColor = Muted,
                        AutoSize = true,
                        Left = 18,
                        Top = 56
                    });
                }

                var pairedTitle = new Label
                {
                    Text = UiText.T("已保存的配对设备", "Paired devices"),
                    Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold),
                    ForeColor = TextColor,
                    AutoSize = true,
                    Left = 18,
                    Top = 242
                };
                form.Controls.Add(pairedTitle);

                var paired = NewListView();
                paired.Columns.Add(UiText.T("设备", "Device"), 190);
                paired.Columns.Add(UiText.T("在线状态", "Status"), 90);
                paired.Columns.Add(UiText.T("最后连接", "Last seen"), 170);
                paired.Columns.Add(UiText.T("最后地址", "Last address"), 170);
                paired.Columns.Add(UiText.T("设备 ID", "Device ID"), 220);
                paired.SetBounds(18, 272, form.ClientSize.Width - 36, form.ClientSize.Height - 386);
                paired.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;

                var pairedList = _controller.Pairs.All();
                foreach (var device in pairedList)
                {
                    bool online = peers.Any(p => string.Equals(p.DeviceId, device.DeviceId, StringComparison.OrdinalIgnoreCase));
                    var item = new ListViewItem(string.IsNullOrWhiteSpace(device.Name) ? UiText.T("手机", "Phone") : device.Name);
                    item.Tag = device.DeviceId;
                    item.SubItems.Add(online ? UiText.T("在线", "Online") : UiText.T("离线", "Offline"));
                    item.SubItems.Add(device.LastSeenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                    item.SubItems.Add(string.IsNullOrWhiteSpace(device.LastAddress) ? "-" : device.LastAddress);
                    item.SubItems.Add(string.IsNullOrWhiteSpace(device.DeviceId) ? "-" : device.DeviceId);
                    paired.Items.Add(item);
                }
                form.Controls.Add(paired);
                if (paired.Items.Count == 0)
                {
                    paired.Visible = false;
                    var pairedEmpty = new Label
                    {
                        Text = UiText.T("还没有保存的手机配对。\n网页端登录不会显示在这里；手机首次连接需要在“互联”页输入配对码。", "No paired phones yet.\nWeb sessions are separate. Enter the code from Devices on your phone."),
                        ForeColor = Muted,
                        AutoSize = false,
                        Left = 18,
                        Top = 280,
                        Width = form.ClientSize.Width - 36,
                        Height = 44
                    };
                    form.Controls.Add(pairedEmpty);
                }

                var disconnect = new SoftButton
                {
                    Text = UiText.T("断开选中手机", "Disconnect"),
                    Width = 132,
                    Height = 32,
                    Left = 18,
                    Top = form.ClientSize.Height - 46,
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom
                };
                disconnect.Click += (s, e) =>
                {
                    if (connected.SelectedItems.Count == 0)
                    {
                        MessageBox.Show(form, UiText.T("请先在上方“当前已连接手机”中选择一台。", "Select a connected device above."), UiText.T("连接信息", "Devices"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    string id = connected.SelectedItems[0].Tag as string;
                    if (string.IsNullOrEmpty(id)) return;
                    bool isWeb = _controller.Server != null &&
                        _controller.Server.Peers.Any(p => p.IsWeb && string.Equals(p.DeviceId, id, StringComparison.OrdinalIgnoreCase));
                    if (_controller.Server != null) _controller.Server.DisconnectPeer(id, true);
                    if (isWeb)
                    {
                        SetTransientStatus(UiText.T("已断开网页端，30 分钟内不会自动重连", "Web disconnected. Reconnect paused for 30 minutes."));
                    }
                    else
                    {
                        _controller.RotatePairCode();
                        RefreshState();
                        SetTransientStatus(UiText.T("已断开手机，配对码已刷新", "Disconnected. New code ready."));
                    }
                    form.DialogResult = DialogResult.OK;
                    form.Close();
                };
                form.Controls.Add(disconnect);

                var delete = new SoftButton
                {
                    Text = UiText.T("删除选中配对", "Forget"),
                    Width = 132,
                    Height = 32,
                    Left = 160,
                    Top = form.ClientSize.Height - 46,
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom
                };
                delete.Click += (s, e) =>
                {
                    if (paired.SelectedItems.Count == 0)
                    {
                        MessageBox.Show(form, UiText.T("请先在下方“已保存的配对设备”中选择一台。", "Select a paired device below."), UiText.T("连接信息", "Devices"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    string id = paired.SelectedItems[0].Tag as string;
                    if (string.IsNullOrEmpty(id)) return;
                    if (_controller.Server != null) _controller.Server.DisconnectPeer(id, true);
                    _controller.Pairs.Remove(id);
                    _controller.RotatePairCode();
                    RefreshState();
                    SetTransientStatus(UiText.T("已删除配对设备，配对码已刷新", "Pairing removed. New code ready."));
                    form.DialogResult = DialogResult.OK;
                    form.Close();
                };
                form.Controls.Add(delete);

                var hint = new Label
                {
                    Text = UiText.T("断开/删除会同时刷新配对码与二维码。", "Disconnecting or removing a device refreshes both codes."),
                    ForeColor = Muted,
                    AutoSize = true,
                    Left = 304,
                    Top = form.ClientSize.Height - 38
                };
                hint.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                form.Controls.Add(hint);

                var remaining = _controller.Server != null ? _controller.Server.WebBlockRemaining : TimeSpan.Zero;
                var webBlockNote = new Label
                {
                    Text = remaining > TimeSpan.Zero
                        ? UiText.T("网页端重连限制剩余约 ", "Web reconnect paused for about ") + Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes)) + UiText.T(" 分钟（断开网页端后生效）。", " more min.")
                        : UiText.T("当前没有网页端重连限制。", "Web reconnect is allowed."),
                    ForeColor = remaining > TimeSpan.Zero ? Color.FromArgb(180, 83, 9) : Muted,
                    AutoSize = true,
                    Left = 18,
                    Top = form.ClientSize.Height - 78,
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom
                };
                form.Controls.Add(webBlockNote);
                var allowWeb = new SoftButton
                {
                    Text = UiText.T("允许网页端重新连接", "Allow web reconnect"),
                    Width = 190,
                    Height = 32,
                    Left = 302,
                    Top = form.ClientSize.Height - 46,
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
                    Enabled = remaining > TimeSpan.Zero
                };
                allowWeb.Click += (s2, e2) =>
                {
                    if (_controller.Server != null) _controller.Server.ClearWebBlock();
                    SetTransientStatus(UiText.T("已允许网页端重新连接", "Web reconnect enabled"));
                    form.DialogResult = DialogResult.OK;
                    form.Close();
                };
                form.Controls.Add(allowWeb);
                hint.Left = 510;

                var close = new SoftButton
                {
                    Text = UiText.T("关闭", "Close"),
                    Width = 90,
                    Height = 32,
                    Left = form.ClientSize.Width - 108,
                    Top = form.ClientSize.Height - 44,
                    DialogResult = DialogResult.OK,
                    Anchor = AnchorStyles.Right | AnchorStyles.Bottom
                };
                form.Controls.Add(close);
                form.CancelButton = close;
                form.AcceptButton = close;
                Theme.Apply(form);
                // Bottom-row positions must be computed after DPI autoscaling;
                // otherwise the buttons end up clipped below the client area.
                form.Shown += (s3, e3) =>
                {
                    int h = form.ClientSize.Height;
                    int bottom = h - 46;
                    disconnect.Top = bottom;
                    delete.Top = bottom;
                    allowWeb.Top = bottom;
                    close.Top = h - 44;
                    hint.Top = h - 38;
                    webBlockNote.Top = h - 78;
                    paired.Height = Math.Max(80, h - 386);
                };
                form.ShowDialog(this);
            }
        }

        private void ShowTransferHistoryDialog()
        {
            using (var form = new Form
            {
                Text = UiText.T("传输记录", "Transfers"),
                Width = 1080,
                Height = 600,
                MinimumSize = new Size(820, 460),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Bg,
                Font = new Font("Microsoft YaHei UI", 9F)
            })
            {
                var list = NewListView();
                list.Columns.Add(UiText.T("时间", "Time"), 150);
                list.Columns.Add(UiText.T("文件", "File"), 220);
                list.Columns.Add(UiText.T("方向", "Direction"), 70);
                list.Columns.Add(UiText.T("大小", "Size"), 100);
                list.Columns.Add(UiText.T("状态", "Status"), 80);
                list.Columns.Add(UiText.T("完整路径 / 错误", "Full path / Error"), 430);
                list.SetBounds(18, 18, form.ClientSize.Width - 36, form.ClientSize.Height - 92);
                list.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
                list.ShowItemToolTips = true;

                foreach (var record in _transfers)
                {
                    var item = new ListViewItem(record.Time.ToString("yyyy-MM-dd HH:mm:ss"));
                    item.SubItems.Add(string.IsNullOrWhiteSpace(record.FileName) ? "-" : record.FileName);
                    item.SubItems.Add(record.Direction ?? "-");
                    item.SubItems.Add(Protocol.HumanSize(record.Total));
                    item.SubItems.Add(record.Failed ? UiText.T("失败", "Failed") : UiText.T("完成", "Done"));
                    string detail = record.Failed && !string.IsNullOrWhiteSpace(record.Error)
                        ? UiText.T("错误：", "Error: ") + record.Error
                        : (string.IsNullOrWhiteSpace(record.FullPath) ? "-" : record.FullPath);
                    item.SubItems.Add(detail);
                    item.ToolTipText = detail;
                    list.Items.Add(item);
                }
                form.Controls.Add(list);

                var hint = new Label
                {
                    Text = _transfers.Count == 0
                        ? UiText.T("还没有传输记录。发送或接收文件后会显示在这里。", "No transfers yet.")
                        : UiText.T("共 ", "Total: ") + _transfers.Count + UiText.T(" 条记录；完整路径列可横向滚动查看。", ". Scroll sideways for full paths."),
                    ForeColor = Muted,
                    AutoSize = true,
                    Left = 18,
                    Top = form.ClientSize.Height - 56
                };
                hint.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                form.Controls.Add(hint);

                var copy = new SoftButton
                {
                    Text = UiText.T("复制路径", "Copy path"),
                    Width = 100,
                    Height = 32,
                    Left = 18,
                    Top = form.ClientSize.Height - 36,
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom
                };
                copy.Click += (s, e) =>
                {
                    if (list.SelectedItems.Count == 0) return;
                    var detail = list.SelectedItems[0].SubItems[5].Text;
                    try { Clipboard.SetText(detail); } catch { }
                };
                form.Controls.Add(copy);

                var remaining = _controller.Server != null ? _controller.Server.WebBlockRemaining : TimeSpan.Zero;
                var webBlockNote = new Label
                {
                    Text = remaining > TimeSpan.Zero
                        ? UiText.T("网页端重连限制剩余约 ", "Web reconnect paused for about ") + Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes)) + UiText.T(" 分钟（断开网页端后生效）。", " more min.")
                        : UiText.T("当前没有网页端重连限制。", "Web reconnect is allowed."),
                    ForeColor = remaining > TimeSpan.Zero ? Color.FromArgb(180, 83, 9) : Muted,
                    AutoSize = true,
                    Left = 18,
                    Top = form.ClientSize.Height - 78
                };
                form.Controls.Add(webBlockNote);
                var allowWeb = new SoftButton
                {
                    Text = UiText.T("允许网页端重新连接", "Allow web reconnect"),
                    Width = 190,
                    Height = 32,
                    Left = 302,
                    Top = form.ClientSize.Height - 46,
                    Enabled = remaining > TimeSpan.Zero
                };
                allowWeb.Click += (s2, e2) =>
                {
                    if (_controller.Server != null) _controller.Server.ClearWebBlock();
                    SetTransientStatus(UiText.T("已允许网页端重新连接", "Web reconnect enabled"));
                    form.DialogResult = DialogResult.OK;
                    form.Close();
                };
                form.Controls.Add(allowWeb);
                hint.Left = 510;

                var close = new SoftButton
                {
                    Text = UiText.T("关闭", "Close"),
                    Width = 90,
                    Height = 32,
                    Left = form.ClientSize.Width - 108,
                    Top = form.ClientSize.Height - 36,
                    DialogResult = DialogResult.OK,
                    Anchor = AnchorStyles.Right | AnchorStyles.Bottom
                };
                form.Controls.Add(close);
                form.CancelButton = close;
                form.AcceptButton = close;
                Theme.Apply(form);
                form.ShowDialog(this);
            }
        }

        private Panel BuildQuickPage()
        {
            var page = new AcrylicPanel { AutoScroll = true };
            var canvas = new SurfaceHost { BackColor = Theme.Background, Margin = Padding.Empty };
            page.Controls.Add(canvas);

            var apps = NewCard(330);
            var appsTitle = NewTitle(UiText.T("应用标签", "Apps"));
            _appsTitle = appsTitle;
            apps.Controls.Add(appsTitle);
            var appsHint = NewMuted(UiText.T("拖入程序或快捷方式，手机和网页都能启动。", "Drop apps here to launch them from your phone."), 18, 0, 760);
            appsHint.AutoSize = true;
            appsHint.MaximumSize = new Size(760, 0);
            appsHint.Top = appsTitle.Bottom + 5;
            apps.Resize += (s,e) => appsHint.MaximumSize = new Size(Math.Max(180, apps.Width - 36), 0);
            apps.Controls.Add(appsHint);

            _appsList = NewListView();
            if (_appsList is WheelListView) ((WheelListView)_appsList).ScrollPage = page;
            _appsList.Columns.Add(UiText.T("标签", "Label"), 140);
            _appsList.Columns.Add(UiText.T("目标", "Target"), 520);
            _appsList.Left = 18;
            _appsList.Top = appsHint.Bottom + 14;
            _appsList.Width = apps.Width - 36;
            _appsList.Height = apps.Height - _appsList.Top - 64;
            _appsList.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            _appsList.AllowDrop = true;
            _appsList.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            _appsList.DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return;
                AddAppFiles(files);
            };
            _appsList.DoubleClick += (s, e) => RenameSelectedApp();
            apps.Controls.Add(_appsList);

            var addApp = ActionButton(UiText.T("添加应用", "Add app"), 100);
            addApp.Height = 32;
            addApp.Left = 18; addApp.Top = 282; addApp.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            addApp.Click += (s, e) => ChooseApps();
            apps.Controls.Add(addApp);

            var renameApp = SmallButton(UiText.T("重命名", "Rename"), 90);
            renameApp.Left = 128; renameApp.Top = 282; renameApp.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            renameApp.Click += (s, e) => RenameSelectedApp();
            apps.Controls.Add(renameApp);

            var removeApp = SmallButton(UiText.T("移除", "Remove"), 80);
            removeApp.Left = 228; removeApp.Top = 282; removeApp.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            removeApp.Click += (s, e) => RemoveSelectedApp();
            apps.Controls.Add(removeApp);


            var hotkeys = NewCard(390);
            var hotkeyTitle = NewTitle(UiText.T("全局快捷键", "Global shortcuts"));
            _hotkeyTitle = hotkeyTitle;
            hotkeys.Controls.Add(hotkeyTitle);
            BuildGroupBar(hotkeys);

            _hotkeysList = NewListView();
            if (_hotkeysList is WheelListView) ((WheelListView)_hotkeysList).ScrollPage = page;
            _hotkeysList.Columns.Add(UiText.T("启用", "On"), 72);
            _hotkeysList.Columns.Add(UiText.T("名称", "Name"), 160);
            _hotkeysList.Columns.Add(UiText.T("快捷键", "Shortcut"), 166);
            Action fitShortcut = () => {
                int measured = TextRenderer.MeasureText("Ctrl + Alt + 8", _hotkeysList.Font).Width + 36;
                int width = Math.Max(measured,(int)(166 * _hotkeysList.DeviceDpi / 96f));
                if (_hotkeysList.Columns[2].Width < width) _hotkeysList.Columns[2].Width = width;
            };
            _hotkeysList.FontChanged += (s,e) => fitShortcut();
            _hotkeysList.HandleCreated += (s,e) => fitShortcut();
            Shown += (s,e) => fitShortcut();
            _hotkeysList.Columns.Add(UiText.T("动作序列", "Actions"), 150);
            _hotkeysList.ShowItemToolTips = true;
            int statusWidth = TextRenderer.MeasureText(UiText.T("注册失败", "Group off"), _hotkeysList.Font).Width + 22;
            _hotkeysList.Columns.Add(UiText.T("状态", "Status"), Math.Max(80,statusWidth));
            _hotkeysList.Left = 18;
            _hotkeysList.Top = _groupBar.Bottom + 8;
            _hotkeysList.Width = hotkeys.Width - 36;
            _hotkeysList.Height = hotkeys.Height - _hotkeysList.Top - 72;
            _hotkeysList.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            _hotkeysList.KeyDown += (s,e) => {
                if (e.KeyData != Keys.Delete) return;
                e.SuppressKeyPress = true;
                RemoveSelectedHotkey();
            };
            _hotkeysList.DoubleClick += (s, e) => EditSelectedHotkey();
            if (_hotkeysList is WheelListView)
                ((WheelListView)_hotkeysList).LeftButtonDownFilter = point =>
                {
                    var hit = _hotkeysList.HitTest(point);
                    if (hit.Item == null || ColumnAt(_hotkeysList, point.X) != 0) return false;
                    var binding = hit.Item.Tag as HotkeyBinding;
                    if (binding != null) ToggleHotkeyBinding(binding);
                    return true;
                };
            hotkeys.Controls.Add(_hotkeysList);
            ConnectGroupDrag();

            var addHk = ActionButton(UiText.T("添加快捷键", "New shortcut"), UiText.English ? 150 : 124);
            addHk.Height = 32;
            addHk.Left = 18; addHk.Top = 332; addHk.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            addHk.Click += (s, e) => AddHotkey();
            hotkeys.Controls.Add(addHk);

            var editHk = SmallButton(UiText.T("编辑", "Edit"), 70);
            editHk.Left = addHk.Right+10; editHk.Top = 332; editHk.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            editHk.Click += (s, e) => EditSelectedHotkey();
            hotkeys.Controls.Add(editHk);

            var removeHk = SmallButton(UiText.T("删除", "Delete"), 88);
            removeHk.ForeColor=Theme.Danger;
            removeHk.Left = editHk.Right+10; removeHk.Top = 332; removeHk.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            removeHk.Click += (s, e) => RemoveSelectedHotkey();
            hotkeys.Controls.Add(removeHk);

            var testHk = SmallButton(UiText.T("执行测试", "Test"), 105);
            testHk.Left = removeHk.Right+10; testHk.Top = 332; testHk.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            testHk.Click += (s, e) => TestSelectedHotkey();
            hotkeys.Controls.Add(testHk);
            var rules=BuildRulesCard(page);
            // Only clear on a click outside a list and its own commands. Losing
            // keyboard focus also happens when opening the move menu or a dialog.
            var clicks = new FormClicks(this, target => {
                if (SelectedRule!=null && target != _rulesList && target != _editRule && target != _removeRule && target != _checkRule)
                    _rulesList.ClearSelected();
                if (_hotkeysList.SelectedIndices.Count>0 && target != _hotkeysList && target != editHk && target != removeHk && target != testHk && target != _moveTo)
                    _hotkeysList.SelectedItems.Clear();
            });
            Disposed += (s,e) => clicks.Dispose();
            canvas.Controls.AddRange(new Control[] { rules, hotkeys, apps });
            bool adjusting = false, scrollCheckPending = false;
            void ArrangeQuickPage()
            {
                if (adjusting || !page.Visible || page.Width < 400 || page.Height < 100) return;
                // Resolve the scrollbar and both columns before moving any native list.
                // A docked auto-size table otherwise sizes the old rows at the new width first.
                int D(int v) => (int)Math.Round(v * page.DeviceDpi / 96f);
                int gap = D(14), top = rules.Height + gap;
                bool wide = page.Width >= D(1090);
                bool rulesOnRight = page.Width >= D(1260) + SystemInformation.VerticalScrollBarWidth;
                int leftY = rulesOnRight ? 0 : top;
                int rightY = wide ? top : top + D(390) + gap;
                int bottom = wide ? Math.Max(page.Height - D(16), Math.Max(leftY + D(390), rightY + D(330)))
                                  : rightY + D(330);
                int height = bottom + gap;
                int width = Math.Max(D(624), page.Width -
                    (height > page.Height ? SystemInformation.VerticalScrollBarWidth : 0));
                int rightX = rulesOnRight ? Math.Min(width-D(600),(int)Math.Round(width*.58)) :
                    wide ? (int)Math.Round(width*.62) : 0;
                int leftWidth = wide ? rightX - D(16) : width;
                var left = new Rectangle(0,leftY,leftWidth,bottom-leftY);
                var right = new Rectangle(rightX,rightY,width-rightX,bottom-rightY);
                if(!wide)left.Height=D(390);
                int rulesX = rulesOnRight ? rightX : 0;
                var ruleBox = new Rectangle(rulesX,0,width-rulesX,rules.Height);
                var size = new Size(width,height);
                if (canvas.Size == size && rules.Bounds == ruleBox && hotkeys.Bounds == left && apps.Bounds == right) return;
                adjusting = true;
                page.SuspendLayout();
                canvas.SuspendLayout();
                try
                {
                    page.AutoScrollMinSize = size;
                    canvas.Size = size;
                    rules.Bounds = ruleBox;
                    hotkeys.Bounds = left;
                    apps.Bounds = right;
                }
                finally
                {
                    canvas.ResumeLayout(true);
                    page.ResumeLayout(true);
                    // ScrollableControl can retain the previous virtual width after a column change.
                    adjusting = false;
                    if (!scrollCheckPending && page.IsHandleCreated && page.HorizontalScroll.Visible && width <= page.ClientSize.Width)
                    {
                        scrollCheckPending = true;
                        page.BeginInvoke((Action)(() => {
                            scrollCheckPending = false;
                            if (!page.IsDisposed && page.Visible && page.HorizontalScroll.Visible && canvas.Width <= page.ClientSize.Width)
                                page.PerformLayout();
                        }));
                    }
                }
            }
            rules.SizeChanged += (s,e) => ArrangeQuickPage();
            page.SizeChanged += (s,e) => ArrangeQuickPage();
            page.VisibleChanged += (s,e) => ArrangeQuickPage();
            page.DpiChangedAfterParent += (s,e) => ArrangeQuickPage();

            RefreshApps();
            RefreshHotkeys();
            return page;
        }

        private void ChooseApps()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = UiText.T("选择要添加到手机快捷操作的应用", "Select apps for mobile shortcuts"),
                Multiselect = true,
                Filter = UiText.T("程序或快捷方式|*.exe;*.lnk;*.bat;*.cmd|所有文件|*.*", "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*")
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) AddAppFiles(dialog.FileNames);
            }
        }

        private void AddAppFiles(IEnumerable<string> files)
        {
            int added = 0;
            foreach (string file in files)
            {
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;
                string full;
                try { full = Path.GetFullPath(file); } catch { continue; }
                if (_controller.Settings.Apps.Any(a => string.Equals(a.Target, full, StringComparison.OrdinalIgnoreCase))) continue;
                string label = Path.GetFileNameWithoutExtension(full);
                if (string.IsNullOrWhiteSpace(label)) label = UiText.T("应用", "App");
                string unique = label;
                int n = 2;
                while (_controller.Settings.Apps.Any(a => string.Equals(a.Label, unique, StringComparison.OrdinalIgnoreCase)))
                    unique = label + " " + (n++);
                _controller.Settings.Apps.Add(new AppEntry { Label = unique, Target = full });
                added++;
            }
            if (added > 0)
            {
                RefreshApps();
                _controller.NotifyAppsChanged();
                SetTransientStatus(UiText.T("已添加 ", "Added ") + added + UiText.T(" 个应用标签", " apps"));
            }
        }

        private void RenameSelectedApp()
        {
            if (_appsList == null || _appsList.SelectedItems.Count == 0) return;
            if (_appsList.SelectedItems.Count != 1) {
                MessageBox.Show(this, UiText.T("重命名时，请只选择一个应用。", "Select one app to rename."), "TapIsle");
                return;
            }
            var app = _appsList.SelectedItems[0].Tag as AppEntry;
            if (app == null) return;
            string label = Prompt.Show(this, UiText.T("重命名应用标签", "Rename app"), UiText.T("手机端显示的标签", "Label on phone"), app.Label);
            if (string.IsNullOrWhiteSpace(label)) return;
            if (_controller.Settings.Apps.Any(a => a != app && string.Equals(a.Label, label.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, UiText.T("标签已存在，请换一个。", "Label already in use."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            app.Label = label.Trim();
            RefreshApps();
            _controller.NotifyAppsChanged();
        }

        private void RemoveSelectedApp()
        {
            if (_appsList == null || _appsList.SelectedItems.Count == 0) return;
            var apps = new HashSet<AppEntry>(_appsList.SelectedItems.Cast<ListViewItem>()
                .Select(row => row.Tag).OfType<AppEntry>());
            if (apps.Count == 0) return;
            var prompt = apps.Count == 1
                ? string.Format(UiText.T("移除应用标签“{0}”？", "Remove app “{0}”?"), apps.First().Label)
                : string.Format(UiText.T("移除选中的 {0} 个应用标签？", "Remove all {0} selected apps?"), apps.Count);
            if (MessageBox.Show(this, prompt, "TapIsle", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _controller.Settings.Apps.RemoveAll(apps.Contains);
            RefreshRuleReferences();
            RefreshApps();
            _controller.NotifyAppsChanged();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.K))
            {
                SelectPage(0);
                _search.Focus();
                _search.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        private bool Matches(string value)
        {
            return value.IndexOf(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void RefreshApps()
        {
            if (_appsList == null) return;
            _appsList.BeginUpdate();
            try
            {
                _appsList.Items.Clear();
                foreach (var app in _controller.Settings.Apps)
                {
                    if (!Matches(app.Label + " " + app.Target)) continue;
                    var item = new ListViewItem(app.Label);
                    item.SubItems.Add(app.Target);
                    item.ToolTipText = app.Label + Environment.NewLine + app.Target;
                    item.Tag = app;
                    _appsList.Items.Add(item);
                }
            }
            finally { _appsList.EndUpdate(); }
            _appsTitle.Text = UiText.T("应用标签   ·   ", "Apps   ·   ") + _appsList.Items.Count;
        }

        private void AddHotkey()
        {
            using (var dialog = new HotkeyDialog(null, NextDefaultHotkeyName(), _controller.Settings.Hotkeys, _controller.Settings.Groups, _controller.Settings.Apps))
            {
                dialog.Validator = result =>
                {
                    if (HotkeyLabelExists(result.Label, null))
                        return UiText.T("名称 “", "Name “") + result.Label + UiText.T("” 已存在，请换一个。", "” already exists.");
                    if (HotkeyComboExists(result.Combo, null) &&
                        MessageBox.Show(this, UiText.T("该组合键与已有快捷键重复，仍要创建吗？\n重复可能导致其中一个无法注册。", "This combination is in use. Create anyway?\nOne shortcut may fail to register."),
                            UiText.T("快捷键重复", "Duplicate shortcut"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                        return UiText.T("组合键重复，未保存", "Duplicate shortcut. Not saved.");
                    return null;
                };
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
                dialog.Result.GroupId = CurrentGroup.Id;
                _controller.Settings.Hotkeys.Add(dialog.Result);
                PersistHotkeys();
                RefreshHotkeys();
                if (_controller.Settings.Active(dialog.Result) && !_registeredHotkeys.Values.Contains(dialog.Result))
                {
                    MessageBox.Show(this, UiText.T("该快捷键未能注册，可能已被系统或其他程序占用。\n可以换一个组合键。", "This shortcut may be in use by Windows or another app.\nTry a different combination."),
                        UiText.T("快捷键未注册", "Shortcut unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private string NextDefaultHotkeyName()
        {
            for (int i = 1; i < 100000; i++)
            {
                string name = UiText.T("快捷键", "Shortcut") + i;
                if (!HotkeyLabelExists(name, null)) return name;
            }
            return UiText.T("快捷键", "Shortcut");
        }

        private bool HotkeyLabelExists(string label, HotkeyBinding except)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            return _controller.Settings.Hotkeys.Any(h => h != except &&
                string.Equals(h.Label, label.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private bool HotkeyComboExists(string combo, HotkeyBinding except)
        {
            uint mods, key;
            string error;
            if (!HotkeyParser.TryParse(combo, out mods, out key, out error)) return false;
            string normalized = HotkeyParser.Format(mods, key);
            return _controller.Settings.Hotkeys.Any(h => h != except &&
                string.Equals(h.Combo, normalized, StringComparison.OrdinalIgnoreCase));
        }

        private void EditSelectedHotkey()
        {
            if (_hotkeysList == null || _hotkeysList.SelectedItems.Count == 0) return;
            if (RequireSingleHotkey()) EditHotkey(_hotkeysList.SelectedItems[0].Tag as HotkeyBinding);
        }

        private void EditHotkey(HotkeyBinding binding)
        {
            if (binding == null) return;
            using (var dialog = new HotkeyDialog(binding, null, _controller.Settings.Hotkeys, _controller.Settings.Groups, _controller.Settings.Apps))
            {
                dialog.Validator = result =>
                {
                    if (HotkeyLabelExists(result.Label, binding))
                        return UiText.T("名称 “", "Name “") + result.Label + UiText.T("” 已存在，请换一个。", "” already exists.");
                    if (HotkeyComboExists(result.Combo, binding) &&
                        MessageBox.Show(this, UiText.T("该组合键与其他快捷键重复，仍要保存吗？\n重复可能导致其中一个无法注册。", "This combination is in use. Save anyway?\nOne shortcut may fail to register."),
                            UiText.T("快捷键重复", "Duplicate shortcut"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                        return UiText.T("组合键重复，未保存", "Duplicate shortcut. Not saved.");
                    return null;
                };
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
                int index = _controller.Settings.Hotkeys.IndexOf(binding);
                if (index >= 0) _controller.Settings.Hotkeys[index] = dialog.Result;
                PersistHotkeys();
                RefreshHotkeys();
                if (_controller.Settings.Active(dialog.Result) && !_registeredHotkeys.Values.Contains(dialog.Result))
                {
                    MessageBox.Show(this, UiText.T("该快捷键未能注册，可能已被系统或其他程序占用。\n可以换一个组合键。", "This shortcut may be in use by Windows or another app.\nTry a different combination."),
                        UiText.T("快捷键未注册", "Shortcut unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private bool RequireSingleHotkey()
        {
            if (_hotkeysList.SelectedItems.Count == 1) return true;
            MessageBox.Show(this, UiText.T("编辑或执行测试时，请只选择一个快捷键。", "Select just one shortcut to edit or test."), "TapIsle",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        private void RemoveSelectedHotkey()
        {
            var batch = SelectedBindings();
            if (batch.Length == 0) return;
            string prompt = batch.Length == 1 ? string.Format(UiText.T("删除快捷键“{0}”？", "Delete shortcut “{0}”?"), batch[0].Label)
                : string.Format(UiText.T("删除选中的 {0} 个快捷键？", "Delete all {0} selected shortcuts?"), batch.Length);
            if (MessageBox.Show(this, prompt, "TapIsle", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                DeleteBindings(batch);
        }

        private void DeleteBindings(HotkeyBinding[] batch)
        {
            var selected = new HashSet<HotkeyBinding>(batch);
            if (_controller.Settings.Hotkeys.RemoveAll(h => !h.Protected && selected.Contains(h)) == 0) return;
            PersistHotkeys();
            RefreshHotkeys();
        }

        private void PersistHotkeys()
        {
            _controller.Settings.Normalize();
            _controller.NotifyAppsChanged();
            ApplyHotkeys();
            _rulesEngine?.GroupsChanged();
            RefreshRuleReferences();
        }

        private void ToggleHotkeyBinding(HotkeyBinding binding)
        {
            if (binding == null) return;
            if (binding.Protected)
            {
                SetTransientStatus(UiText.T("“防循环卡死”固定启用，不能关闭", "Loop guard is always on."));
                return;
            }
            binding.Enabled = !binding.Enabled;
            PersistHotkeys();
            hotkeySwitch.Start(_hotkeysList,binding,binding.Enabled);
            SetTransientStatus(binding.Label + (binding.Enabled ? UiText.T(" 已启用", " enabled") : UiText.T(" 已禁用", " disabled")));
        }

        private static readonly Color InactiveRow = Color.FromArgb(236, 238, 241);
        private static readonly Color InactiveInk = Color.FromArgb(90, 99, 111);
        private static readonly Color InactiveBadge = Color.FromArgb(218, 223, 229);

        private void RefreshHotkeys()
        {
            if (_hotkeysList == null) return;
            SyncGroupBar();
            _hotkeysList.BeginUpdate();
            try
            {
                _hotkeysList.Items.Clear();
                _hotkeysList.BackColor = !_allGroups && string.IsNullOrWhiteSpace(_search.Text) && !CurrentGroup.Enabled
                    ? InactiveRow : CardBg;
                foreach (var binding in _controller.Settings.Hotkeys)
                {
                    if (binding.Protected) continue;
                    if (string.IsNullOrWhiteSpace(_search.Text) && !_allGroups && binding.GroupId != CurrentGroup.Id && !string.IsNullOrEmpty(binding.GroupId)) continue;
                    var group = _controller.Settings.Groups.FirstOrDefault(g => g.Id == binding.GroupId);
                    if (!Matches(binding.Label + " " + binding.Combo + " " + group?.Name)) continue;
                    var item = new ListViewItem(binding.Enabled ? UiText.T("开", "On") : UiText.T("关", "Off"));
                    item.SubItems.Add(((_allGroups || !string.IsNullOrWhiteSpace(_search.Text)) && group != null ? group.Name + " / " : "") + binding.Label);
                    item.SubItems.Add(binding.Combo);
                    string sequence = binding.Actions == null ? "" : string.Join("  →  ",
                        binding.Actions.Where(a => a != null).Select(a => a.Type == "delay"
                            ? UiText.T("等待 ", "Wait ") + a.Arg + " ms" : ActionCatalog.LabelFor(a.Type)));
                    item.SubItems.Add(sequence);
                    item.ToolTipText = item.SubItems[1].Text + " · " + binding.Combo + Environment.NewLine + sequence;
                    bool inactive = !_controller.Settings.GroupActive(binding);
                    if (inactive) {
                        item.BackColor = InactiveRow;
                        item.ForeColor = InactiveInk;
                    }
                    string status = inactive ? UiText.T("组已停用", "Group off") : !binding.Enabled ? UiText.T("已停用", "Off") :
                        _registeredHotkeys.Values.Contains(binding) ? UiText.T("已注册", "Ready") : UiText.T("注册失败", "Unbound");
                    item.SubItems.Add(status);
                    item.Tag = binding;
                    _hotkeysList.Items.Add(item);
                }
            }
            finally { _hotkeysList.EndUpdate(); }
            _hotkeyTitle.Text = UiText.T("全局快捷键   ·   ", "Global shortcuts   ·   ") + _hotkeysList.Items.Count;
        }

        private void ApplyHotkeys()
        {
            if (Handle == IntPtr.Zero) return;
            foreach (int id in _registeredHotkeys.Keys.ToList())
            {
                try { UnregisterHotKey(Handle, id); } catch { }
            }
            _registeredHotkeys.Clear();
            int nextId = 0x4D00;
            foreach (var binding in _controller.Settings.Hotkeys.OrderByDescending(h=>h.Protected))
            {
                if (!_controller.Settings.Active(binding)) continue;
                uint mods, key;
                string error;
                if (!HotkeyParser.TryParse(binding.Combo, out mods, out key, out error))
                {
                    Log.Warn(UiText.T("快捷键 “", "Shortcut “") + binding.Label + UiText.T("” 无效: ", "” invalid: ") + error);
                    continue;
                }
                if (!RegisterHotKey(Handle, nextId, mods | HotkeyParser.ModNoRepeat, key))
                {
                    Log.Warn(UiText.T("快捷键注册失败（可能被其他程序占用）: ", "Could not register shortcut (possibly in use): ") + binding.Combo);
                    continue;
                }
                _registeredHotkeys[nextId] = binding;
                Log.Info(UiText.T("已注册快捷键: ", "Shortcut registered: ") + binding.Label + " = " + binding.Combo);
                nextId++;
            }
            if (_hotkeysList != null) RefreshHotkeys();
        }

        private async void TestSelectedHotkey()
        {
            if (_hotkeysList == null || _hotkeysList.SelectedItems.Count == 0)
            {
                MessageBox.Show(this, UiText.T("请先选择一个快捷键。", "Select a shortcut first."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!RequireSingleHotkey()) return;
            var binding = _hotkeysList.SelectedItems[0].Tag as HotkeyBinding;
            if (binding == null) return;
            if (!_controller.Settings.GroupActive(binding)) { SetTransientStatus(UiText.T("分组已停用，无法测试", "Enable the group before testing.")); return; }
            if (_controller.Clipboard == null)
            {
                MessageBox.Show(this, UiText.T("剪贴板/按键服务尚未启动。", "Clipboard or key service is offline."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (binding.Actions != null && binding.Actions.Any(a => a.Type == "system" || a.Type == "window"))
            {
                if (MessageBox.Show(this, UiText.T("执行测试将实际运行这组动作。窗口命令会作用于当前前台窗口。继续吗？", "This test runs the actions. Window commands affect the active window. Continue?"),
                    UiText.T("执行测试", "Test"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                    != DialogResult.Yes) return;
            }
            try
            {
                await RunBindingActionsAsync(binding);
                SetTransientStatus(UiText.T("已测试执行：", "Tested: ") + binding.Label);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("动作执行失败：\n", "Action failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ExecuteRegisteredHotkey(int id, long data)
        {
            HotkeyBinding binding;
            if (!_registeredHotkeys.TryGetValue(id, out binding))
            {
                Log.Warn(UiText.T("WM_HOTKEY 未找到绑定: ", "Unknown WM_HOTKEY binding: ") + id);
                return;
            }
            // Re-registering groups can reuse IDs while WM_HOTKEY is still queued.
            if (!HotkeyParser.MatchesMessage(binding.Combo,data) || !_controller.Settings.Active(binding))
            {
                Log.Warn(UiText.T("已忽略过期的快捷键消息","Ignored stale hotkey message"));
                return;
            }
            if(binding.Protected){ EmergencyStop(); return; }
            DateTime last;
            if (_hotkeyCooldown.TryGetValue(binding.Id, out last) &&
                (DateTime.UtcNow - last).TotalMilliseconds < 650)
            {
                Log.Warn(UiText.T("已拦截快捷键自触发/循环: ", "Blocked shortcut loop: ") + binding.Label);
                return;
            }
            _hotkeyCooldown[binding.Id] = DateTime.UtcNow;
            if (!TryEnterExecuting(binding.Id))
            {
                Log.Warn(UiText.T("已拦截快捷键重入: ", "Blocked repeat trigger: ") + binding.Label);
                return;
            }
            Log.Info(UiText.T("开始执行快捷键: ", "Starting shortcut: ") + binding.Label);
            var token = _sequenceStop.Token;
            Task.Run(async () =>
            {
                try
                {
                    if (binding.Actions!=null && binding.Actions.Any(a=>a?.Type=="key" || a?.Type=="paste_text"))
                    {
                        await NativeMethods.WaitForTriggerRelease((int)((data>>16)&0xffff),token);
                        bool current=false;
                        RunOnUi(()=>current=_registeredHotkeys.TryGetValue(id,out var active) && active==binding &&
                            HotkeyParser.MatchesMessage(active.Combo,data) && _controller.Settings.Active(active));
                        if(!current)return;
                    }
                    await RunBindingActionsAsync(binding,token,false);
                    Log.Info(UiText.T("执行快捷键: ", "Run shortcut: ") + binding.Label);
                }
                catch (Exception ex)
                {
                    Log.Warn(UiText.T("执行快捷键 “", "Shortcut “") + binding.Label + UiText.T("” 失败: ", "” failed: ") + ex.Message);
                }
                finally
                {
                    if (IsHandleCreated)
                    {
                        try { BeginInvoke(new Action(() => ExitExecuting(binding.Id))); } catch { }
                    }
                    else ExitExecuting(binding.Id);
                }
            });
        }

        private bool OnRemoteActionCommand(string type, string arg)
        {
            if (string.IsNullOrWhiteSpace(type)) return false;
            Action execute = () =>
            {
                switch ((type ?? "").ToLowerInvariant())
                {
                    case "enable_hotkey":
                        SetHotkeysEnabled(arg, true);
                        break;
                    case "disable_hotkey":
                        SetHotkeysEnabled(arg, false);
                        break;
                    case "toggle_hotkey":
                        ToggleHotkey(arg);
                        break;
                    case "notify":
                        string text = string.IsNullOrWhiteSpace(arg) ? UiText.T("TapIsle 通知", "TapIsle notification") : arg;
                        SetTransientStatus(text);
                        if (_tray != null) _tray.ShowBalloonTip(1800, "TapIsle", text, ToolTipIcon.Info);
                        break;
                }
            };
            if (InvokeRequired)
            {
                try { BeginInvoke(execute); } catch { return false; }
            }
            else execute();
            return true;
        }

        private bool OnRemoteHotkeyRequested(string hotkeyId)
        {            var binding = _controller.Settings.Hotkeys.FirstOrDefault(h =>
                string.Equals(h.Id, hotkeyId, StringComparison.OrdinalIgnoreCase));
            if (!_controller.Settings.Active(binding)) return false;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(async () => await ExecuteRemoteBindingAsync(binding)));
                return true;
            }
            _ = ExecuteRemoteBindingAsync(binding);
            return true;
        }

        private async Task ExecuteRemoteBindingAsync(HotkeyBinding binding)
        {
            if (binding == null) return;
            if (!TryEnterExecuting(binding.Id))
            {
                Log.Warn(UiText.T("已拦截远程快捷键重入: ", "Blocked remote repeat: ") + binding.Label);
                return;
            }
            try
            {
                await RunBindingActionsAsync(binding);
                SetTransientStatus(UiText.T("远程触发：", "Remote trigger: ") + binding.Label);
            }
            catch (Exception ex)
            {
                Log.Warn(UiText.T("远程快捷键失败: ", "Remote shortcut failed: ") + ex.Message);
            }
            finally
            {
                ExitExecuting(binding.Id);
            }
        }

        private Task RunBindingActionsAsync(HotkeyBinding binding)
        {
            return RunBindingActionsAsync(binding,_sequenceStop.Token,false);
        }

        private async Task RunBindingActionsAsync(HotkeyBinding binding, System.Threading.CancellationToken token, bool ruleRoot)
        {
            token.ThrowIfCancellationRequested();
            if(binding.Protected){ RunOnUi(EmergencyStop); return; }
            if ((!ruleRoot && !_controller.Settings.GroupActive(binding)) || binding.Actions == null) return;
            if (!TryEnterChain(binding.Id))
            {
                Log.Warn(UiText.T("已拦截动作循环: ", "Blocked action loop: ") + binding.Label);
                return;
            }
            try
            {
                foreach (var action in binding.Actions)
                {
                    token.ThrowIfCancellationRequested();
                    if (!ruleRoot && !_controller.Settings.GroupActive(binding)) return;
                    if(action?.Type=="delay" && int.TryParse(action.Arg,out int wait) && wait>=1 && wait<=60000)
                    {
                        await Task.Delay(wait,token);
                        continue;
                    }
                    if (action == null) continue;
                    if (string.Equals(action.Type, "toggle_hotkey", StringComparison.OrdinalIgnoreCase))
                    {
                        RunOnUi(() => { if(!token.IsCancellationRequested) ToggleHotkey(action.Arg); });
                        continue;
                    }
                    if (string.Equals(action.Type, "enable_hotkey", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(action.Type, "disable_hotkey", StringComparison.OrdinalIgnoreCase))
                    {
                        bool enable = string.Equals(action.Type, "enable_hotkey", StringComparison.OrdinalIgnoreCase);
                        RunOnUi(() => { if(!token.IsCancellationRequested) SetHotkeysEnabled(action.Arg, enable); });
                        continue;
                    }
                    if (string.Equals(action.Type, "notify", StringComparison.OrdinalIgnoreCase))
                    {
                        string text = string.IsNullOrWhiteSpace(action.Arg) ? UiText.T("TapIsle 快捷键已触发", "TapIsle shortcut triggered") : action.Arg;
                        RunOnUi(() =>
                        {
                            if(token.IsCancellationRequested)return;
                            SetTransientStatus(text);
                            if (_tray != null) _tray.ShowBalloonTip(1800, "TapIsle", text, ToolTipIcon.Info);
                        });
                        continue;
                    }
                    if (string.Equals(action.Type, "key", StringComparison.OrdinalIgnoreCase))
                    {
                        // If this keystroke is another TapIsle shortcut, run it inline
                        // instead of injecting a synthetic keystroke.  The chain
                        // guard can then see the whole A→B→A loop and stop it.
                        uint mods, vk;
                        string parseError;
                        if (HotkeyParser.TryParse(action.Arg, out mods, out vk, out parseError))
                        {
                            string combo = HotkeyParser.Format(mods, vk);
                            var target = _controller.Settings.Hotkeys.FirstOrDefault(h => _controller.Settings.Active(h) &&
                                string.Equals(h.Combo, combo, StringComparison.OrdinalIgnoreCase));
                            if (target != null)
                            {
                                if (string.Equals(target.Id, binding.Id, StringComparison.OrdinalIgnoreCase))
                                {
                                    Log.Warn(UiText.T("已拦截快捷键自循环: ", "Blocked self-trigger: ") + binding.Label);
                                    continue;
                                }
                                await RunBindingActionsAsync(target,token,false);
                                continue;
                            }
                        }
                    }
                    if(ruleRoot)
                    {
                        // Keep target lookup on the UI thread, and shell / OS work off it.
                        var next=action;
                        if(action.Type=="open_app")
                        {
                            if(Guid.TryParseExact(action.Arg,"N",out var appId) && !_controller.Settings.Apps.Any(a=>a.Id==action.Arg))
                                throw new InvalidOperationException(UiText.T("目标应用已删除","Missing app."));
                            string target=ActionRunner.ResolveApp(action.Arg,_controller.Settings);
                            await Task.Run(()=>ActionExecutor.OpenApp(target),token);
                        }
                        else await Task.Run(()=>ActionRunner.RunAsync(new[]{next},_controller.Clipboard,_controller.Settings),token);
                    }
                    else await ActionRunner.RunAsync(new[] { action }, _controller.Clipboard, _controller.Settings);
                }
            }
            finally
            {
                ExitChain(binding.Id);
            }
        }

        private void RunOnUi(Action action)
        {
            if (action == null) return;
            if (!InvokeRequired)
            {
                action();
                return;
            }
            if (IsHandleCreated && !IsDisposed && !Disposing) Invoke(action);
        }

        private void SetHotkeysEnabled(string value, bool enabled)
        {
            if (ApplyGroupTarget(value, enabled)) return;
            bool all = string.IsNullOrWhiteSpace(value) ||
                string.Equals(value, "__all__", StringComparison.OrdinalIgnoreCase);
            int changed = 0;
            foreach (var target in _controller.Settings.Hotkeys)
            {
                if (target == null || target.Protected) continue;
                if (!all && !string.Equals(target.Id, value, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(target.Label, value, StringComparison.OrdinalIgnoreCase)) continue;
                if (target.Enabled != enabled) { target.Enabled = enabled; changed++; }
            }
            PersistHotkeys();
            SetTransientStatus(enabled ? (UiText.T("已启用 ", "Enabled ") + (all ? UiText.T("全部", "All") : UiText.T("目标", "Target")) + UiText.T("快捷键（", "shortcuts (") + changed + UiText.T(" 个）", ")"))
                : (UiText.T("已停用 ", "Disabled ") + (all ? UiText.T("全部", "All") : UiText.T("目标", "Target")) + UiText.T("快捷键（", "shortcuts (") + changed + UiText.T(" 个）", ")")));
        }

        private void ToggleHotkey(string value)
        {
            if (ApplyGroupTarget(value, null)) return;
            var target = HotkeyGraph.ResolveToggleTarget(value, _controller.Settings.Hotkeys);
            if (target == null)
            {
                Log.Warn(UiText.T("切换快捷键失败：找不到目标 ", "Shortcut target missing: ") + (value ?? ""));
                return;
            }
            if (target.Protected)
            {
                SetTransientStatus(UiText.T("“防循环卡死”固定启用，不能关闭", "Loop guard is always on."));
                return;
            }
            target.Enabled = !target.Enabled;
            PersistHotkeys();
            hotkeySwitch.Start(_hotkeysList,target,target.Enabled);
            SetTransientStatus(target.Label + (target.Enabled ? UiText.T(" 已启用", " enabled") : UiText.T(" 已禁用", " disabled")));
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
            Theme.DarkenScrollbars(this);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
        private const uint RDW_INVALIDATE = 0x0001;
        private const uint RDW_ERASE = 0x0004;
        private const uint RDW_ALLCHILDREN = 0x0080;
        private const uint RDW_UPDATENOW = 0x0100;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDCEx(IntPtr hwnd, IntPtr region, uint flags);
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);

        private void PrimeSurface()
        {
            // Before the dock pass, the new client surface can be entirely uninitialized.
            // A cached client DC deliberately includes children until their first paint.
            var dc = GetDCEx(Handle, IntPtr.Zero, 2 /* DCX_CACHE */);
            if (dc == IntPtr.Zero) return;
            try {
                using (var g = Graphics.FromHdc(dc)) g.Clear(Theme.StrongGlass ? Theme.BackdropTopStrong : Theme.Background);
            } finally { ReleaseDC(Handle, dc); }
        }

        private const int WM_HOTKEY = 0x0312;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                Log.Info(UiText.T("收到 WM_HOTKEY id=", "Received WM_HOTKEY id=") + m.WParam.ToInt32());
                ExecuteRegisteredHotkey(m.WParam.ToInt32(),m.LParam.ToInt64());
                return;
            }

            const int WM_WINDOWPOSCHANGED = 0x47, WM_SIZE = 5;
            if (m.Msg == WM_SIZE) _lastSizeState = m.WParam.ToInt32();
            if (m.Msg != WM_WINDOWPOSCHANGED || _changingSize || !Visible || Disposing
                || _pages == null || _pages.Count <= _currentPage || m.LParam == IntPtr.Zero
                || (Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size + 16) & 1) != 0) // SWP_NOSIZE
            {
                base.WndProc(ref m);
                return;
            }

            // WinForms updates bounds before dispatching WM_SIZE. Begin the batch
            // here so the previous scroll position is still available.
            var page = _pages[_currentPage];
            int scroll = -page.AutoScrollPosition.Y;
            int previous = _lastSizeState;
            _changingSize = true;
            try
            {
                if (previous == 1 || (previous == 0 && IsZoomed(Handle))) PrimeSurface();
                SuspendLayout();
                try { base.WndProc(ref m); }
                finally { ResumeLayout(true); }
                if (_lastSizeState == previous || _lastSizeState == 1 || !IsHandleCreated || IsDisposed) return;
                if (_lastSizeState == 2 && previous == 0)
                {
                    _unzoomPage = page;
                    _unzoomScroll = scroll;
                }
                page.PerformLayout();
                if (_lastSizeState == 0 && _unzoomPage != null)
                {
                    if (page == _unzoomPage && _unzoomScroll > 0)
                        page.AutoScrollPosition = new Point(0, _unzoomScroll);
                    _unzoomPage = null;
                }
                RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
                    RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | 0x0400 /* RDW_FRAME */);
            }
            finally { _changingSize = false; }
        }

        private int _lastSizeState;
        private bool _changingSize;
        private Panel _unzoomPage;
        private int _unzoomScroll;

        protected override void OnLayout(LayoutEventArgs e)
        {
            // Docking children into a minimized, zero-area client needlessly
            // rebuilds every card and discards scroll and text layout.
            if (WindowState != FormWindowState.Minimized && ClientSize.Width > 0 && ClientSize.Height > 0)
                base.OnLayout(e);
        }

        private void BuildFileCards(Panel page)
        {
            var drop = NewCard(218);
            var dropTitle = NewTitle(UiText.T("WiFi 文件互传", "Wi-Fi file transfer"));
            drop.Controls.Add(dropTitle);
            var dropHint = NewMuted(UiText.T("把文件拖到下面区域，或点击选择文件。手机会自动保存到“下载/TapIsle”。", "Drop files below or choose files. Your phone saves them to Downloads/TapIsle."), 18, 0, 760);
            dropHint.AutoSize = true;
            dropHint.MaximumSize = new Size(760, 0);
            dropHint.Top = dropTitle.Bottom + 8;
            drop.Controls.Add(dropHint);
            drop.PerformLayout();

            var zone = new Panel
            {
                Left = 18,
                Top = dropHint.Bottom + 12,
                Height = 92,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                AllowDrop = true
            };
            zone.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            drop.Controls.Add(zone);
            drop.Resize += (s, e) => zone.Width = drop.Width - 36;
            var zoneLabel = new Label
            {
                Text = UiText.T("拖放文件到这里", "Drop files here"),
                ForeColor = Muted,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Fill,
                AllowDrop = true,
                Cursor = Cursors.Hand
            };
            zone.Controls.Add(zoneLabel);
            DragEventHandler zoneDragEnter = (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragEventHandler zoneDragDrop = async (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return;
                try
                {
                    foreach (var file in files) await SendFileAsync(file);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, UiText.T("发送文件失败：\n", "File transfer failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            EventHandler zoneClick = async (s, e) =>
            {
                try { await ChooseAndSendFileAsync(); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, UiText.T("发送文件失败：\n", "File transfer failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            zone.DragEnter += zoneDragEnter;
            zone.DragDrop += zoneDragDrop;
            zone.Click += zoneClick;
            // The label covers the whole drop zone, so it must accept drag/drop
            // and clicks itself; WinForms does not bubble these to the parent.
            zoneLabel.DragEnter += zoneDragEnter;
            zoneLabel.DragDrop += zoneDragDrop;
            zoneLabel.Click += zoneClick;

            _progress = new ProgressBar { Left = 18, Top = zone.Bottom + 12, Height = 12, Style = ProgressBarStyle.Continuous };
            _progress.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            drop.Controls.Add(_progress);
            drop.Resize += (s, e) => _progress.Width = drop.Width - 36;
            _transferText = new Label { Text = UiText.T("等待传输", "Ready"), ForeColor = Muted, AutoEllipsis = true, Width = drop.Width - 36, Height = 22, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Left = 18, Top = _progress.Bottom + 8 };
            drop.Controls.Add(_transferText);
            drop.Height = _transferText.Bottom + 16;
            AddCard(page, drop);

            var history = NewCard(78);
            var folder = SmallButton(UiText.T("打开接收文件夹", "Open folder"), 140);
            folder.Left = 18;
            folder.Top = 20;
            folder.Click += (s, e) => OpenReceiveFolder();
            history.Controls.Add(folder);

            var choose = SmallButton(UiText.T("选择文件发送", "Send files"), 130);
            choose.Left = 170;
            choose.Top = 20;
            choose.Click += async (s, e) => await ChooseAndSendFileAsync();
            history.Controls.Add(choose);

            var record = SmallButton(UiText.T("查看传输记录", "History"), 130);
            record.Left = 312;
            record.Top = 20;
            record.Click += (s, e) => ShowTransferHistoryDialog();
            history.Controls.Add(record);
            AddCard(page, history);

            var textCard = NewCard(230);
            var textTitle = NewTitle(UiText.T("文本传输", "Text transfer"));
            textCard.Controls.Add(textTitle);

            _textTransfer = new WheelTextBox
            {
                ScrollPage = page,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Left = 18,
                Top = textTitle.Bottom + 12,
                Width = textCard.Width - 36,
                Height = 100,
                BackColor = Color.White,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
                Text = ""
            };
            textCard.Controls.Add(_textTransfer);
            textCard.Resize += (s, e) => _textTransfer.Width = textCard.Width - 36;

            var sendText = SmallButton(UiText.T("发送文本框内容", "Send text"), 150);
            sendText.Left = 18;
            sendText.Top = 194;
            sendText.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            sendText.Click += (s, e) =>
            {
                string text = _textTransfer.Text;
                if (string.IsNullOrEmpty(text)) { SetTransientStatus(UiText.T("文本框为空", "No text to send")); return; }
                if (_controller.Server == null) { SetTransientStatus(UiText.T("服务未启动，请先启动互联服务", "Start the link service first.")); return; }
                _controller.Server.BroadcastTextToPhone(text);
                if (_controller.WebRemote != null) _controller.WebRemote.SetText(text);
                SetTransientStatus(UiText.T("已发送文本框内容", "Text sent"));
            };
            textCard.Controls.Add(sendText);

            var readPhoneText = SmallButton(UiText.T("读取手机文本", "Get phone text"), 140);
            readPhoneText.Left = 178;
            readPhoneText.Top = 194;
            readPhoneText.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            readPhoneText.Click += (s, e) =>
            {
                try
                {
                    _controller.Server.RequestPhoneText();
                    SetTransientStatus(UiText.T("正在读取手机剪贴板…", "Reading phone clipboard…"));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            textCard.Controls.Add(readPhoneText);

            var clearText = SmallButton(UiText.T("清空文本", "Clear"), 100);
            clearText.Left = 326;
            clearText.Top = 194;
            clearText.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            clearText.Click += (s, e) =>
            {
                _textTransfer.Clear();
                _textTransfer.Focus();
                SetTransientStatus(UiText.T("文本框已清空", "Text cleared"));
            };
            textCard.Controls.Add(clearText);
            AddCard(page, textCard);
        }

        private Panel BuildSettingsPage()
        {
            var page = NewScrollPage();

            var languages = NewCard(110);
            languages.Controls.Add(NewTitle(UiText.T("界面语言", "Language")));
            var language = new ComboBox {Name="language", Left=18, Top=56, Width=215, DropDownStyle=ComboBoxStyle.DropDownList};
            language.Items.AddRange(new object[] { UiText.T("跟随系统", "System default"), "中文", "English" });
            language.SelectedIndex = _controller.Settings.Language == "zh" ? 1 : _controller.Settings.Language == "en" ? 2 : 0;
            language.SelectionChangeCommitted += (sender, args) => {
                string next = new[]{"system", "zh", "en"}[language.SelectedIndex];
                if (_controller.Settings.Language == next) return;
                string previous = _controller.Settings.Language;
                _controller.Settings.Language = next;
                if (!_controller.Settings.TrySave()) {
                    _controller.Settings.Language = previous;
                    language.SelectedIndex = previous == "zh" ? 1 : previous == "en" ? 2 : 0;
                    MessageBox.Show(this, UiText.T("语言设置保存失败，请检查配置目录权限。","Could not save language. Check folder permissions."),"TapIsle");
                    return;
                }
                if (MessageBox.Show(this, UiText.T("立即重启应用以切换语言？选择“否”将在下次启动时生效。重启会中断当前连接。",
                    "Restart now to change language? Choose No to apply it on next launch. Restarting disconnects devices."),
                    "TapIsle · 键屿", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                RestartRequested = true;
                _reallyExit = true;
                BeginInvoke(new Action(Close));
            };
            languages.Controls.Add(language);
            languages.Controls.Add(NewMuted(UiText.T("选择后可立即重启生效", "Restart now or on the next launch"), 250, 59, 380));
            AddCard(page, languages);
            var manage = NewCard(152);
            var manageTitle = NewTitle(UiText.T("连接设置管理", "Connections"));
            manage.Controls.Add(manageTitle);
            var manageHint = NewMuted(UiText.T("已配对手机、断开连接、删除配对和首次配对码，都在“互联”页。", "Manage paired phones, disconnect devices and view the pairing code in Devices."), 18, 0, 700);
            manageHint.AutoSize = true;
            manageHint.MaximumSize = new Size(700, 0);
            manageHint.Top = manageTitle.Bottom + 6;
            manage.Controls.Add(manageHint);
            var openManage = ActionButton(UiText.T("打开连接管理", "Open devices"), 150);
            openManage.Left = 18;
            openManage.Top = 104;
            openManage.Click += (s, e) => SelectPage(1);
            manage.Controls.Add(openManage);
            AddCard(page, manage);

            var card = NewCard(400);
            card.Controls.Add(NewTitle(UiText.T("连接与同步", "Connection and sync")));

            card.Controls.Add(new Label { Text = UiText.T("TCP 端口", "TCP port"), Left = 18, Top = 64, AutoSize = true, ForeColor = TextColor });
            _portInput = new NumericUpDown
            {
                Left = 18,
                Top = 86,
                Width = 120,
                Minimum = 1024,
                Maximum = 65500,
                Value = _controller.Settings.Port,
                BackColor = Color.White,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            card.Controls.Add(_portInput);
            card.Controls.Add(new Label
            {
                Text = UiText.T("回车或离开输入框后保存端口并重启服务。", "Enter or leave the field to save and restart the service."),
                Left = 150,
                Top = 89,
                AutoSize = true,
                ForeColor = Muted
            });

            card.Controls.Add(new Label { Text = UiText.T("接收文件夹", "Download folder"), Left = 18, Top = 122, AutoSize = true, ForeColor = TextColor });
            _receiveInput = new TextBox
            {
                Left = 18,
                Top = 144,
                Width = 560,
                Text = _controller.Settings.ReceiveFolder,
                BackColor = Color.White,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            card.Controls.Add(_receiveInput);
            var browse = SmallButton(UiText.T("浏览...", "Browse"), 80);
            browse.Left = 586;
            browse.Top = 143;
            browse.Click += (s, e) =>
            {
                using (var dialog = new FolderBrowserDialog())
                {
                    dialog.SelectedPath = _receiveInput.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK) {
                        _receiveInput.Text = dialog.SelectedPath;
                        SavePreference(_receiveInput);
                    }
                }
            };
            card.Controls.Add(browse);
            card.Resize += (s,e) => {
                browse.Left = Math.Min(_receiveInput.Left + (int)(568*card.DeviceDpi/96f), card.Width - browse.Width - _receiveInput.Left);
                _receiveInput.Width = Math.Max(100, browse.Left - _receiveInput.Left - 8);
            };

            _bleEnabled = new SlideCheck
            {
                Text = UiText.T("启用 BLE 蓝牙备用通道", "Use Bluetooth LE as a fallback"),
                Left = 18,
                Top = 188,
                AutoSize = true,
                Checked = _controller.Settings.BleEnabled
            };
            card.Controls.Add(_bleEnabled);

            _minimizeTray = new SlideCheck
            {
                Text = UiText.T("关闭窗口时最小化到托盘（最小化按钮仍保留任务栏）", "Close to tray. Minimize keeps the taskbar button."),
                Left = 18,
                Top = 216,
                AutoSize = true,
                Checked = _controller.Settings.MinimizeToTray
            };
            card.Controls.Add(_minimizeTray);

            _runAtStartup = new SlideCheck
            {
                Text = UiText.T("登录时自动启动到托盘", "Start in tray at sign-in"),
                Left = 18,
                Top = 244,
                AutoSize = true,
                Checked = _controller.Settings.RunAtStartup
            };
            card.Controls.Add(_runAtStartup);
            _startupState = SmallButton("", 240);
            _startupState.SetBounds(354, 242, 240, 28);
            _runAtStartup.SizeChanged += (s,e) => _startupState.Left = _runAtStartup.Right + 14;
            _startupState.FontChanged += (s,e) => RefreshStartupState();
            _startupState.Click += (s,e) => {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); }
                catch { MessageBox.Show(this, UiText.T("请打开任务管理器的启动应用页。","Open Startup Apps in Task Manager."),"TapIsle"); }
            };
            card.Controls.Add(_startupState);
            _runAtStartup.Click += (s,e) => {
                SetLoginStartup();
                var paused = _runAtStartup.Checked ? AppController.PausedEntry() : null;
                if (paused != null)
                    MessageBox.Show(this, string.Format(UiText.T("启动路径已保存。请在 Windows 启动应用中确认“{0}”已开启。", "Startup path saved. Check that “{0}” is enabled in Windows Startup Apps."),paused),"TapIsle");
            };
            Activated += (s,e) => { if (_startupState.Visible) RefreshStartupState(); };
            _startupState.VisibleChanged += (s,e) => { if (_startupState.Visible) RefreshStartupState(); };
            RefreshStartupState();

            _showLinkPage = new SlideCheck
            {
                Text = UiText.T("显示“互联”页（手机连接、剪贴板文本和文件传输）", "Show Devices for connections, text and files"),
                Left = 18,
                Top = 272,
                AutoSize = true,
                Checked = _controller.Settings.ShowLinkPage
            };
            card.Controls.Add(_showLinkPage);

            _acrylicBlur = new SlideCheck
            {
                Text = UiText.T("增强玻璃质感 · 雾玉", "Enhanced glass · Mist jade"),
                Left = 18,
                Top = 300,
                AutoSize = true,
                Checked = _controller.Settings.AcrylicBlur
            };
            _acrylicBlur.Click += (s,e) =>
            {
                if (!_acrylicBlur.Checked) { SavePreference(_acrylicBlur); return; }
                if (MessageBox.Show(this, UiText.T(
                    "开启后，渐变和高光会增加绘制时的资源占用，尤其是在调整窗口大小时。继续开启吗？",
                    "Glass highlights and gradients use more resources during redraws, especially when resizing. Enable enhanced glass?"),
                    UiText.T("增强玻璃质感", "Enhanced glass"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information) != DialogResult.Yes) { _acrylicBlur.Checked = false; return; }
                SavePreference(_acrylicBlur);
            };
            card.Controls.Add(_acrylicBlur);

            foreach (var toggle in new[] { _bleEnabled, _minimizeTray, _showLinkPage })
                toggle.Click += (s,e) => SavePreference((Control)s);
            foreach (var field in new Control[] { _portInput, _receiveInput }) {
                field.Validated += (s,e) => SavePreference((Control)s);
                field.KeyDown += (s,e) => {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    SavePreference((Control)s);
                };
            }

            var restart = SmallButton(UiText.T("恢复默认设置", "Reset settings"), 130);
            restart.Left = 18;
            restart.Top = 338;
            restart.Click += (s, e) =>
            {
                if (MessageBox.Show(this, UiText.T("恢复端口、同步和界面设置默认值？配对设备不会被删除。", "Reset port, sync and appearance? Paired devices will be kept."), UiText.T("恢复默认", "Reset"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                _controller.Settings.Port = Protocol.DefaultPort;
                _controller.Settings.ReceiveFolder = AppPaths.DefaultReceiveFolder;
                _controller.Settings.AutoClipboardSync = false;
                _controller.Settings.AutoClipboardPush = false;
                _controller.Settings.BleEnabled = true;
                _controller.Settings.MinimizeToTray = true;
                _controller.Settings.ShowLinkPage = true;
                if (_controller.ApplyStartupSetting(false)) _controller.Settings.RunAtStartup = false;
                _controller.Settings.AcrylicBlur = false;
                _controller.SaveSettings();
                ApplyGlassStyle(false);
                LoadSettingsToUi();
                RefreshStartupState();
                ApplyLinkVisibility();
                RestartIfRunning(UiText.T("设置已恢复", "Settings reset"));
            };
            card.Controls.Add(restart);
            AddCard(page, card);

            var logCard = NewCard(310);
            var logBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 10, 8), BackColor = Theme.Background };
            _logBox = new WheelTextBox
            {
                ScrollPage = page,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Theme.Background,
                ForeColor = Theme.Text,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill
            };
            logBody.Controls.Add(_logBox);

            var logBottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(18, 6, 18, 6) };
            var clearLog = SmallButton(UiText.T("清空日志", "Clear"), 100);
            clearLog.Left = 0;
            clearLog.Top = 8;
            clearLog.Click += (s, e) => { _pendingLogs.Clear(); _logBox.Clear(); };
            logBottom.Controls.Add(clearLog);

            logCard.Controls.Add(logBody);
            logCard.Controls.Add(logBottom);
            var logTitle = NewTitle(UiText.T("运行日志", "Activity log"));
            logTitle.AutoSize = false;
            logTitle.Dock = DockStyle.Top;
            logTitle.Height = 46;
            logTitle.TextAlign = ContentAlignment.MiddleLeft;
            logTitle.Padding = new Padding(18, 0, 0, 0);
            logCard.Controls.Add(logTitle);
            AddCard(page, logCard);
            return page;
        }

        private Panel BuildAboutPage()
        {
            var page = NewScrollPage();

            var about = NewCard(268);
            about.Controls.Add(NewTitle(UiText.T("关于 TapIsle", "About TapIsle")));
            var ver = new Label
            {
                Text = "TapIsle · 键屿  " + Protocol.Version,
                ForeColor = TextColor,
                Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold),
                AutoSize = true,
                Left = 18,
                Top = 64
            };
            about.Controls.Add(ver);
            var dir = new Label
            {
                Text = UiText.T("日志目录：", "Log folder: ") + AppPaths.DataDir,
                ForeColor = Muted,
                AutoSize = false,
                Left = 18,
                Top = 100,
                Width = 660,
                Height = 22
            };
            about.Controls.Add(dir);
            var openDir = SmallButton(UiText.T("打开日志目录", "Open logs"), 130);
            openDir.Left = 18;
            openDir.Top = 138;
            openDir.Click += (s, e) =>
            {
                try { Process.Start("explorer.exe", "\"" + AppPaths.DataDir + "\""); } catch { }
            };
            about.Controls.Add(openDir);
            var checkUpdate = SmallButton(UiText.T("检测更新", "Updates"), 110);
            checkUpdate.Left = 158;
            checkUpdate.Top = 138;
            checkUpdate.Click += (s, e) => CheckForUpdates();
            about.Controls.Add(checkUpdate);
            var autoUpdate = new SlideCheck
            {
                Text = UiText.T("启动时自动检测更新", "Check on startup"),
                AutoSize = true,
                Left = 396,
                Top = 144,
                ForeColor = Muted,
                Checked = _controller.Settings.AutoCheckUpdates
            };
            autoUpdate.CheckedChanged += (s2, e2) =>
            {
                _controller.Settings.AutoCheckUpdates = autoUpdate.Checked;
                _controller.SaveSettings();
            };
            about.Controls.Add(autoUpdate);
            var exitApp = SmallButton(UiText.T("退出程序", "Exit"), 100);
            exitApp.Left = 278;
            exitApp.Top = 138;
            exitApp.Click += (s, e) => { _reallyExit = true; Close(); };
            about.Controls.Add(exitApp);
            about.Controls.Add(new Label
            {
                Text = UiText.T("问题反馈 / 意见反馈：Sandy.feedback@outlook.com", "Feedback: Sandy.feedback@outlook.com"),
                ForeColor = Muted,
                AutoSize = true,
                Left = 18,
                Top = 194
            });
            var copyMail = SmallButton(UiText.T("复制邮箱", "Copy email"), 96);
            copyMail.Left = 470;
            copyMail.Top = 186;
            copyMail.Click += async (s, e) =>
            {
                if (_controller.Clipboard == null) { SetTransientStatus(UiText.T("剪贴板服务未启动", "Clipboard service offline")); return; }
                try
                {
                    await _controller.Clipboard.SetTextAsync("Sandy.feedback@outlook.com");
                    SetTransientStatus(UiText.T("反馈邮箱已复制", "Email copied"));
                }
                catch (Exception ex) { SetTransientStatus(UiText.T("复制失败：", "Copy failed: ") + ex.Message); }
            };
            about.Controls.Add(copyMail);
            AddCard(page, about);

            var support = NewCard(0);
            support.Controls.Add(NewTitle(UiText.T("支持作者", "Support TapIsle")));
            var note = new Label
            {
                Text = UiText.T("如果 TapIsle 对你有帮助，可以自愿赞助作者。费用将用于后续优化与开发新应用；不赞助也不影响任何功能的使用。", "If TapIsle helps you, you can support its development. Donations are voluntary and all features are free."),
                ForeColor = Muted,
                AutoSize = true,
                MaximumSize = new Size(660, 0),
                Left = 18,
                Top = 62
            };
            support.Controls.Add(note);
            var sponsor = ActionButton(UiText.T("支持作者", "Support TapIsle"), 140);
            sponsor.Left = 18;
            sponsor.Top = note.Bottom + 14;
            sponsor.Click += (s, e) => ShowSponsorDialog();
            support.Controls.Add(sponsor);
            var supportHint = new Label
            {
                Text = UiText.T("赞助完全自愿，感谢每一份支持。", "Thank you for your support."),
                ForeColor = Muted,
                AutoSize = true,
                Left = 18,
                Top = sponsor.Bottom + 12
            };
            support.Controls.Add(supportHint);
            support.Height = supportHint.Bottom + 20;
            AddCard(page, support);

            return page;
        }

        private void ShowSponsorDialog()
        {
            using (var form = new Form
            {
                Text = UiText.T("支持作者", "Support TapIsle"),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size(470, 538),
                BackColor = Bg,
                Font = new Font("Microsoft YaHei UI", 9F),
                AutoScaleMode = AutoScaleMode.Dpi,
                AutoScaleDimensions = new SizeF(96F, 96F)
            })
            {
                form.Controls.Add(new Label
                {
                    Text = UiText.T("自愿赞助，感谢支持", "Support TapIsle"),
                    Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
                    ForeColor = TextColor,
                    AutoSize = true,
                    Left = 22,
                    Top = 14
                });

                var blue = new FadePictureBox { Bounds = new Rectangle(91, 52, 126, 126),
                    Picture = LoadSponsorImage("sponsor_intro.png", 320), Opacity = 0 };
                var pearl = new FadePictureBox { Bounds = new Rectangle(253, 52, 126, 126),
                    Picture = LoadSponsorImage("sponsor_pearl.png", 320), Opacity = 0 };
                form.Controls.AddRange(new Control[] { blue, pearl });

                var codes = new Panel
                {
                    Left = 0,
                    Top = 190,
                    Width = 470,
                    Height = 226,
                    BackColor = Theme.Surface
                };
                var wxLabel = new Label
                {
                    Text = UiText.T("微信", "WeChat"),
                    Left = 45,
                    Top = 186,
                    Width = 170,
                    Height = 22,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Muted,
                    Visible = true
                };
                var aliLabel = new Label
                {
                    Text = UiText.T("支付宝", "Alipay"),
                    Left = 255,
                    Top = 186,
                    Width = 170,
                    Height = 22,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Muted,
                    Visible = true
                };
                var wxQr = new FadePictureBox
                {
                    Left = 45,
                    Top = 8,
                    Width = 170,
                    Height = 170,
                    Opacity = 0f,
                    Picture = LoadSponsorImage("sponsor_wechat.png")
                };
                var aliQr = new FadePictureBox
                {
                    Left = 255,
                    Top = 8,
                    Width = 170,
                    Height = 170,
                    Opacity = 0f,
                    Picture = LoadSponsorImage("sponsor_alipay.png")
                };
                codes.Controls.Add(wxLabel);
                codes.Controls.Add(aliLabel);
                codes.Controls.Add(wxQr);
                codes.Controls.Add(aliQr);
                form.Controls.Add(codes);

                form.Controls.Add(new Label
                {
                    Text = UiText.T("扫码赞助，完全自愿。费用用于后续优化与开发新应用，不赞助也不影响任何功能的使用。", "Scan to donate. All features remain free."),
                    ForeColor = Muted,
                    AutoSize = false,
                    Left = 22,
                    Top = 421,
                    Width = 426,
                    Height = 60
                });

                var close = new SoftButton
                {
                    Text = UiText.T("关闭", "Close"),
                    Left = 368,
                    Top = 489,
                    Width = 80,
                    Height = 30,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Theme.Background,
                    ForeColor = TextColor,
                    DialogResult = DialogResult.OK
                };
                close.FlatAppearance.BorderColor = Line;
                form.Controls.Add(close);
                form.AcceptButton = close;
                form.CancelButton = close;

                Theme.Apply(form);
                using (var animation = new Timer { Interval = 16 })
                {
                    var clock = new Stopwatch();
                    void Frame() {
                        double ms = SystemInformation.IsMenuAnimationEnabled ? clock.Elapsed.TotalMilliseconds : 600;
                        foreach (var image in new[] { blue, pearl, wxQr, aliQr }) {
                            double delay = image == blue ? 0 : image == pearl ? 65 : 125;
                            image.Opacity = (float)(1 - Math.Pow(1 - Math.Min(1, Math.Max(0, ms-delay)/300), 3));
                            image.Invalidate();
                        }
                        if (ms >= 425) animation.Stop();
                    }
                    animation.Tick += (s,e) => Frame();
                    form.Shown += (s,e) => { clock.Start(); animation.Start(); Frame(); };
                    try { form.ShowDialog(this); }
                    finally {
                        animation.Stop();
                        foreach (var image in new[] { blue, pearl, wxQr, aliQr }) image.Picture?.Dispose();
                    }
                }
            }
        }

        private static Image LoadSponsorImage(string fileName, int preview = 0)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (string dir in new[] { System.IO.Path.Combine(baseDir, "assets"), baseDir })
            {
                try
                {
                    string path = System.IO.Path.Combine(dir, fileName);
                    if (!System.IO.File.Exists(path)) continue;
                    if (preview == 0) return new Bitmap(path);
                    using (var full = new Bitmap(path)) return new Bitmap(full, preview, preview);
                }
                catch { }
            }
            return null;
        }

        private Panel NewScrollPage()
        {
            var page = new AcrylicPanel { AutoScroll = true, Padding = new Padding(0) };
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Background
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(table);
            // Let docking account for scrollbar changes. Keep a scrollable
            // minimum for the fixed controls at high display scaling.
            table.MinimumSize = new Size(624, 0);
            table.SizeChanged += (s, e) =>
            {
                if (page.AutoScrollMinSize.Width != table.MinimumSize.Width)
                    page.AutoScrollMinSize = new Size(table.MinimumSize.Width, 0);
            };
            return page;
        }

        private void AddCard(Panel page, Panel card)
        {
            var table = page.Controls.OfType<TableLayoutPanel>().FirstOrDefault();
            if (table == null)
            {
                page.Controls.Add(card);
                return;
            }
            card.Dock = DockStyle.Top;
            card.Margin = new Padding(0, 0, 0, 14);
            table.RowCount = table.RowStyles.Count + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(card, 0, table.RowCount - 1);
        }

        private static void MakeLabelsTransparent(Control root)
        {
            foreach (Control child in root.Controls)
            {
                if ((child is Label && child.BackColor != Accent) || child is CheckBox) child.BackColor = Color.Transparent;
                if (child.GetType() == typeof(Panel) && child.Parent is GlassPanel && child.BackColor == Color.White)
                    child.BackColor = Color.Transparent;
                MakeLabelsTransparent(child);
            }
        }

        private Panel NewCard(int height)
        {
            return new GlassPanel
            {
                Height = height,
                FillTop = Theme.CardTop,
                FillBottom = Theme.CardBottom,
                BorderColor = Theme.CardBorder,
                Padding = new Padding(18),
                Margin = new Padding(0, 0, 0, 14)
            };
        }

        private Label NewTitle(string text)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
                ForeColor = TextColor,
                AutoSize = true,
                Left = 18,
                Top = 16
            };
        }

        private Label NewMuted(string text, int left, int top, int width)
        {
            return new Label
            {
                Text = text,
                ForeColor = Muted,
                AutoSize = false,
                Left = left,
                Top = top,
                Width = width,
                Height = 22
            };
        }

        private sealed class SingleLineTitle : Label
        {
            private GlassSpring arrival;
            private int direction;
            public void ShowTitle(string title, int step)
            {
                if(Text==title)return;
                Text=title;
                if(step==0 || !GlassSpring.Enabled || !IsHandleCreated)return;
                if(arrival==null)arrival=new GlassSpring(this,21);
                direction=Math.Sign(step);
                arrival.Snap(1);
                arrival.To(0);
                Invalidate();
            }
            private const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            public int LineWidth { get { return TextRenderer.MeasureText(Text, Font, Size.Empty, Flags).Width + 6; } }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                var bounds=ClientRectangle;
                var ink=ForeColor;
                if(Theme.StrongGlass && arrival!=null && arrival.Moving){
                    bounds.Y+=(int)Math.Round(direction*arrival.Value*Font.Height*.53f);
                    ink=Theme.Mix(ink,Theme.ChromeStrong,.66f*arrival.Value);
                }
                TextRenderer.DrawText(e.Graphics,Text,Font,bounds,ink,Flags | TextFormatFlags.PreserveGraphicsClipping);
            }
        }

        internal sealed class SlideCheck : CheckBox
        {
            private readonly GlassSpring thumb;
            public SlideCheck() {
                DoubleBuffered = true; Cursor = Cursors.Hand;
                thumb=new GlassSpring(this,27,()=>Invalidate(new Rectangle(0,0,Height*2,Height)));
            }
            protected override void OnCheckedChanged(EventArgs e){
                thumb?.To(Checked?1:0);
                base.OnCheckedChanged(e);
            }
            public override Size GetPreferredSize(Size proposed) {
                return new Size(TextRenderer.MeasureText(Text,Font).Width + Font.Height*3 + 10, Font.Height + 6);
            }
            protected override void OnPaint(PaintEventArgs e) {
                // ButtonBase may only invalidate the check glyph on hover.
                // Rebuild the backing pixels before drawing antialiased text.
                var g = e.Graphics;
                base.OnPaintBackground(e);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int h = Math.Max(12,Height-5);
                var track = new Rectangle(1,2,h*2,h);
                if(Theme.StrongGlass)DrawGlassToggle(g,track,thumb.Moving?thumb.Value:(Checked?1:0),false);
                else {
                    using(var path=RoundedPath(track,h/2))
                    using(var b=new SolidBrush(Checked ? Accent : Color.FromArgb(182,198,219)))g.FillPath(b,path);
                    g.FillEllipse(Brushes.White,Checked ? track.Right-h+2 : 3,4,h-4,h-4);
                }
                int x = track.Right+Font.Height/2;
                TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Width-x,Height),Enabled ? TextColor : Muted,
                    TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
            }
        }

        internal sealed class SoftButton : Button
        {
            public string Glyph;
            private readonly GlassSpring hover,press,light;
            public SoftButton() {
                FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
                BackColor=Theme.ButtonFace; ForeColor=Theme.Text; Cursor=Cursors.Hand;
                FlatAppearance.MouseOverBackColor=Theme.NavActive;
                DoubleBuffered=true;
                hover=new GlassSpring(this,23);
                press=new GlassSpring(this,32);
                light=new GlassSpring(this,31);
                light.Snap(.5f);
            }
            protected override void OnMouseEnter(EventArgs e){
                base.OnMouseEnter(e);
                hover.To(Enabled?1:0);
            }
            protected override void OnMouseMove(MouseEventArgs e){
                base.OnMouseMove(e);
                if(Theme.StrongGlass && Width>0)light.To(Math.Max(0,Math.Min(1,e.X/(float)Width)));
            }
            protected override void OnMouseLeave(EventArgs e){
                base.OnMouseLeave(e);
                hover.To(0);
                light.To(.5f);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                if(e.Button==MouseButtons.Left && Glyph!=null && Parent is GlassSidebar sidebar){
                    sidebar.Press(this,new Point(Left+e.X,Top+e.Y));
                    return;
                }
                if(e.Button==MouseButtons.Left)press.To(1);
                base.OnMouseDown(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e){
                if(!Capture)press.To(0);
                base.OnMouseCaptureChanged(e);
            }
            protected override void OnMouseUp(MouseEventArgs e){
                press.To(0);
                base.OnMouseUp(e);
            }
            protected override void OnClick(EventArgs e){
                if(GlassSpring.Enabled){
                    press.Snap(Math.Max(.74f,press.Value));
                    press.To(0);
                    Invalidate();
                }
                base.OnClick(e);
            }
            private Color PaintGlassButton(Graphics g,Rectangle box)
            {
                float hot=Enabled?Math.Max(0,hover.Value):0;
                float push=Math.Max(0,press.Value);
                bool primary=BackColor==Accent;
                bool nav=Glyph!=null && Parent is GlassSidebar;
                if(nav){
                    ((GlassSidebar)Parent).Lens(g,Left,Top);
                    if(hot<.005f && push<.005f)return ForeColor;
                }
                int inset=Math.Max(0,(int)Math.Round(1.5f-hot*1.5f+push*Height*.08f));
                box.Inflate(-inset,-inset);
                if(box.Width<4 || box.Height<4)return ForeColor;
                Color fill=primary?Color.FromArgb(116,230,199):BackColor;
                if(nav){
                    // Leave the sliding selection visible under a separate hover reflection.
                    using(var shape=RoundedPath(box,box.Height/2))
                    using(var shine=new LinearGradientBrush(box,
                        Color.FromArgb((int)(hot*72),Color.White),
                        Color.FromArgb((int)(hot*78+push*60),111,226,196),70f))
                        g.FillPath(shine,shape);
                }else{
                    fill=Theme.Mix(fill,primary?Color.FromArgb(73,220,188):Theme.NavActive,hot*.68f);
                    fill=Theme.Mix(fill,Color.FromArgb(35,170,145),push*.21f);
                    using(var shape=RoundedPath(box,box.Height/2)){
                        var shadow=g.Save();
                        g.TranslateTransform(0,1+hot);
                        using(var shade=new SolidBrush(Color.FromArgb((int)(22+hot*14),57,102,89)))
                            g.FillPath(shade,shape);
                        g.Restore(shadow);
                        Theme.PaintLens(g,box,shape,fill,primary,light.Value,hot*.68f+push*.3f);
                    }
                }
                return primary?Color.FromArgb(5,67,60):ForeColor;
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                // Repaint the matching slice of the parent under rounded corners.
                if (Parent != null && (Parent is GlassPanel || Parent.BackColor.A < 255)) {
                    var saved = g.Save();
                    try {
                        g.TranslateTransform(-Left, -Top);
                        using (var paint = new PaintEventArgs(g, Bounds)) {
                            InvokePaintBackground(Parent, paint);
                            InvokePaint(Parent, paint);
                        }
                    } finally { g.Restore(saved); }
                } else g.Clear(Parent == null ? Theme.Surface : Parent.BackColor);
                var box=ClientRectangle;
                if(box.Width<4 || box.Height<4)return;
                box.Inflate(-1,-1);
                Color ink=ForeColor;
                if(Theme.StrongGlass) ink=PaintGlassButton(g,box);
                else{
                    var fill=BackColor;
                    if(Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position))){
                        if(!FlatAppearance.MouseOverBackColor.IsEmpty) fill=FlatAppearance.MouseOverBackColor;
                        if(Capture) fill=ControlPaint.Dark(fill,.08f);
                    }
                    using(var p=RoundedPath(box,Math.Min(11,box.Height/3)))
                    using(var b=new SolidBrush(fill))g.FillPath(b,p);
                }
                PaintContent(g,box,ink);
                if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,box);
            }
            internal void PaintContent(Graphics g,Rectangle box,Color ink)
            {
                if(!Enabled) ink=Muted;
                var flags=TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
                if(Glyph!=null){
                    using(var iconFont=new Font("Segoe MDL2 Assets",12f))
                        TextRenderer.DrawText(g,Glyph,iconFont,new Rectangle(box.Left-1,box.Top-1,Height,Height),ink,flags|TextFormatFlags.HorizontalCenter);
                    box.X+=Height; box.Width-=Height;
                }else flags|=TextFormatFlags.HorizontalCenter;
                int measured = TextRenderer.MeasureText(g,Text,Font,Size.Empty,flags).Width;
                int available=box.Width-(Theme.StrongGlass && Glyph==null ? Math.Min(22,box.Width/5) : 6);
                if (measured <= available) TextRenderer.DrawText(g,Text,Font,box,ink,flags);
                else using (var fitted = new Font(Font.FontFamily,Math.Max(7f,Font.SizeInPoints*available/Math.Max(1,measured)),Font.Style))
                    TextRenderer.DrawText(g,Text,fitted,box,ink,flags);
            }
        }

        private Button SmallButton(string text, int width)
        {
            var button = new SoftButton
            {
                Text = text,
                Width = width,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.ButtonFace,
                ForeColor = TextColor,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            button.FlatAppearance.MouseOverBackColor = Theme.NavActive;
            button.FlatAppearance.BorderColor = Theme.ButtonBorder;
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private Button ActionButton(string text, int width)
        {
            var button = new SoftButton
            {
                Text = text,
                Width = width,
                Height = 38,
                FlatStyle = FlatStyle.Flat,
                BackColor = Accent,
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold)
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Theme.StrongGlass ? Color.FromArgb(27,68,61) : Color.FromArgb(24,74,204);
            return button;
        }

        private ListView NewListView()
        {
            var list = new WheelListView
            {
                View = View.Details,
                FullRowSelect = true,
                ShowItemToolTips = true,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                BackColor = CardBg,
                ForeColor = TextColor,
                Font = new Font("Microsoft YaHei UI", 9F),
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            // A dummy image list gives the rows a comfortable height for Chinese text.
            list.SmallImageList = new ImageList { ImageSize = new Size(1, 44) };
            list.HandleCreated += (s, e) => Theme.DarkenScrollbars(list);
            list.OwnerDraw = true;
            list.DrawColumnHeader += (s, e) =>
            {
                e.DrawDefault = false;
                using (var brush = new SolidBrush(Theme.Background))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                using (var pen = new Pen(Line))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, e.Bounds,
                    TextColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            };
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += (s, e) =>
            {
                if (ReferenceEquals(list, _hotkeysList) && e.ColumnIndex == 0)
                {
                    var saved = e.Graphics.Save();
                    try { DrawHotkeyToggle(e); } finally { e.Graphics.Restore(saved); }
                    return;
                }
                if (ReferenceEquals(list, _hotkeysList) || ReferenceEquals(list, _appsList))
                {
                    var textBounds = e.Bounds;
                    textBounds.Inflate(-5, 0);
                    bool selected = e.Item.Selected;
                    bool muted = list == _hotkeysList && e.Item.BackColor == InactiveRow;
                    using (var brush = new SolidBrush(selected ? Theme.NavActive : muted ? InactiveRow : list.BackColor))
                        e.Graphics.FillRectangle(brush, e.Bounds);
                    var color = muted ? InactiveInk : e.ColumnIndex == 2 ? Accent : e.ColumnIndex >= 3 ? Muted : TextColor;
                    if (e.ColumnIndex == 2 && list == _hotkeysList && textBounds.Width > 26 && e.SubItem.Text.Length > 0) {
                        var key = new Rectangle(textBounds.Left, textBounds.Top + 7,
                            Math.Min(textBounds.Width,TextRenderer.MeasureText(e.SubItem.Text,list.Font).Width+16),textBounds.Height-14);
                        using(var shape=RoundedPath(key,8))
                        using(var tint=new SolidBrush(muted ? InactiveBadge : Theme.NavActive)) e.Graphics.FillPath(tint,shape);
                        textBounds.Inflate(-8,0);
                    }
                    bool wrap = e.ColumnIndex != 2 && TextRenderer.MeasureText(e.SubItem.Text,list.Font).Width > textBounds.Width;
                    var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
                    if (wrap) {
                        flags |= TextFormatFlags.WordBreak;
                        int needed = TextRenderer.MeasureText(e.SubItem.Text,list.Font,new Size(Math.Max(1,textBounds.Width),int.MaxValue),flags).Height;
                        textBounds.Y += Math.Max(0,(textBounds.Height-needed)/2);
                    } else flags |= TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
                    TextRenderer.DrawText(e.Graphics,e.SubItem.Text,list.Font,textBounds,color,flags);
                    using (var rule = new Pen(Theme.Background))
                        e.Graphics.DrawLine(rule, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    return;
                }
                e.DrawDefault = true;
            };
            list.Resize += (s, e) =>
            {
                if (list.Columns.Count == 0) return;
                if (list == _hotkeysList && list.Columns.Count == 5)
                {
                    int flexible = list.ClientSize.Width - list.Columns[0].Width - list.Columns[1].Width
                        - list.Columns[2].Width - list.Columns[4].Width - SystemInformation.VerticalScrollBarWidth - 4;
                    int target = Math.Max(TextRenderer.MeasureText(UiText.T("打开应用或文件","Open app or file"), list.Font).Width + 22, flexible);
                    if (list.Columns[3].Width != target) list.Columns[3].Width = target;
                    return;
                }
                int used = 0;
                for (int i = 0; i < list.Columns.Count - 1; i++) used += list.Columns[i].Width;
                int width = list.ClientSize.Width - used - 4;
                if (width > 80 && list.Columns[list.Columns.Count - 1].Width != width) list.Columns[list.Columns.Count - 1].Width = width;
            };
            return list;
        }

        private static int ColumnAt(ListView list, int x)
        {
            int left = 0;
            for (int i = 0; i < list.Columns.Count; i++)
            {
                int width = list.Columns[i].Width;
                if (x >= left && x < left + width) return i;
                left += width;
            }
            return -1;
        }

        private void DrawHotkeyToggle(DrawListViewSubItemEventArgs e)
        {
            var binding = e.Item.Tag as HotkeyBinding;
            bool on = binding != null && binding.Enabled;
            bool muted = e.Item.BackColor == InactiveRow;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            using (var bg = new SolidBrush(e.Item.Selected ? Theme.NavActive : e.Item.BackColor))
                g.FillRectangle(bg, e.Bounds);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = Math.Min(e.Bounds.Width - 8, Math.Max(46, (int)(g.DpiX * .44f)));
            int h = Math.Min(e.Bounds.Height - 4, Math.Max(20, (int)(g.DpiY * .18f)));
            if (w < 30 || h < 8) return;
            int x = e.Bounds.Left + Math.Max(4, (e.Bounds.Width - w) / 2);
            int y = e.Bounds.Top + Math.Max(0, (e.Bounds.Height - h) / 2);
            var track = new Rectangle(x, y, w, h);
            if(Theme.StrongGlass){
                float t=hotkeySwitch.Position(binding,on);
                DrawGlassToggle(g,track,t,muted);
                if(t>.08f && t<.92f)return;
                using(var font=new Font("Microsoft YaHei UI",7F,FontStyle.Bold))
                TextRenderer.DrawText(g,t>.5f?UiText.T("开","On"):UiText.T("关","Off"),font,
                    new Rectangle(t>.5f?x+2:x+h,y,w-h-2,h),t>.5f?Color.White:TextColor,
                    TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
                return;
            }
            using (var path = RoundedPath(track, h / 2))
            using (var brush = new SolidBrush(on ? (muted ? InactiveInk : Accent) : muted ? InactiveBadge : Color.FromArgb(203, 213, 225)))
                g.FillPath(brush, path);
            int knob = h - 4;
            int knobX = on ? x + w - knob - 2 : x + 2;
            using (var knobBrush = new SolidBrush(Color.White))
                g.FillEllipse(knobBrush, knobX, y + 2, knob, knob);
            using (var captionFont = new Font("Microsoft YaHei UI", 7F, FontStyle.Bold))
            TextRenderer.DrawText(g, on ? UiText.T("开", "On") : UiText.T("关", "Off"),
                captionFont,
                new Rectangle(on ? x + 2 : x + h, y, w - h - 2, h),
                on ? Color.White : Color.FromArgb(71, 85, 105),
                TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }

        internal static GraphicsPath RoundedPath(Rectangle rect, int radius)
        {
            int d = Math.Max(2, radius * 2);
            var path = new GraphicsPath();
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void BuildTray()
        {
            try
            {
                _tray = new NotifyIcon
                {
                    Icon = Icon ?? SystemIcons.Application,
                    Text = UiText.T("TapIsle - 右键可退出", "TapIsle - Right-click to exit"),
                    Visible = true
                };
                var menu = new ContextMenuStrip();
                menu.Items.Add(UiText.T("显示 TapIsle", "Show TapIsle"), null, (s, e) => ShowFromTray());
                menu.Items.Add(UiText.T("发送电脑剪贴板", "Send PC clipboard"), null, async (s, e) => await SendComputerClipboardAsync());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(UiText.T("退出 TapIsle", "Exit TapIsle"), null, (s, e) =>
                {
                    _reallyExit = true;
                    Close();
                });
                _tray.ContextMenuStrip = menu;
                _tray.DoubleClick += (s, e) => ShowFromTray();
                Log.Info(UiText.T("托盘图标已创建（右键可退出）", "Tray icon created"));
            }
            catch (Exception ex)
            {
                _tray = null;
                Log.Warn(UiText.T("托盘图标创建失败: ", "Tray icon unavailable: ") + ex.Message);
            }
        }

        private void OnShown(object sender, EventArgs e)
        {
            bool started = false;
            if (AppPaths.IsFallbackDataDir)
            {
                Log.Warn(UiText.T("程序运行在受限环境，数据目录改为 ", "Restricted environment. Data folder: ") + AppPaths.DataDir
                    + UiText.T("；托盘和启动浏览器/应用可能被系统拦截。请把 exe 复制到桌面后从资源管理器运行。", ". Windows may block the tray and app launching. Run the EXE from Explorer."));
                MessageBox.Show(this,
                    UiText.T("TapIsle 当前运行在受限环境中（无法写入 AppData）。\n\n", "TapIsle cannot write to AppData.\n\n")
                    + UiText.T("这会导致 Windows 托盘图标、打开浏览器和启动其他应用被系统拦截。\n\n", "Windows may block the tray icon, browser and other apps.\n\n")
                    + UiText.T("请把 TapIsle.exe 复制到桌面或普通文件夹，然后从资源管理器双击运行。", "Copy TapIsle.exe to a regular folder and open it from Explorer."),
                    UiText.T("TapIsle 运行环境提示", "Restricted environment"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (_controller.Settings.RunAtStartup && !_controller.ApplyStartupSetting(true))
                SetTransientStatus(UiText.T("未能更新登录启动路径，请检查启动应用设置", "Check Windows startup apps. Could not update the startup path."));
            RefreshStartupState();
            if (_tray != null) _tray.Visible = true;
            ApplyGlassStyle(_controller.Settings.AcrylicBlur);
            try
            {
                _controller.Start();
                started = true;
            }
            catch (Exception ex)
            {
                Log.Error(UiText.T("服务启动失败: ", "Service failed: ") + ex.Message);
                MessageBox.Show(this, UiText.T("服务启动失败：\n", "Service failed:\n") + ex.Message
                    + UiText.T("\n\n请打开“设置 → 运行日志”查看原因。常见原因是端口被占用，或防火墙/安全软件阻止程序监听。", "\n\nCheck Settings → Activity log. The port may be busy or blocked."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            // Global hotkeys are a local feature and must work even if the phone service failed.
            ApplyHotkeys();
            _rulesEngine = new RuleEngine(this,_controller,ExecuteRule,RefreshRuleStatus);
            _rulesEngine.Configure(true);
            if (!_startMinimized) { ShowChangelogIfNeeded(); CheckFirewallPermission(); }
            if (started && _startMinimized && _tray != null)
            {
                BeginInvoke(new Action(() =>
                {
                    Hide();
                }));
            }
            RefreshState();
        }

        private static bool HasFirewallAllowRule()
        {
            try
            {
                var psi = new ProcessStartInfo("netsh.exe",
                    "advfirewall firewall show rule name=TapIsle verbose")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null) return true;
                    string output = process.StandardOutput.ReadToEnd();
                    output += process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(3000))
                    {
                        try { process.Kill(); } catch { }
                        return true;
                    }
                    string exe = Application.ExecutablePath;
                    return output.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return true; }
        }

        private async void CheckFirewallPermission()
        {
            bool allowed = await Task.Run(() => HasFirewallAllowRule());
            if (IsDisposed || !IsHandleCreated) return;
            if (allowed)
            {
                if (_controller.Settings.AutoCheckUpdates)
                {
                    BeginInvoke((Action)(() =>
                    {
                        CheckForUpdates(true);
                    }));
                }
                return;
            }

            bool firstRun = !_controller.Settings.FirewallPrompted;
            _controller.Settings.FirewallPrompted = true;
            _controller.SaveSettings();
            Log.Warn(UiText.T("未检测到 TapIsle 的防火墙放行规则（首次提示=", "No TapIsle firewall rule (first prompt=") + firstRun + "）");

            string text = firstRun
                ? UiText.T("首次运行需要允许 TapIsle 通过 Windows 防火墙，否则手机和网页都无法连接。\n\n", "Allow TapIsle through Windows Firewall to connect your phone or browser.\n\n")
                  + UiText.T("是否现在添加放行规则？\n\n", "Add a rule now?\n\n")
                  + UiText.T("（会弹出 UAC 权限提示，请选择“是”）", "(Windows will ask for permission.)")
                : UiText.T("未检测到 TapIsle 的防火墙放行规则，手机和网页可能连不上。\n\n", "No firewall rule found. Phones and browsers may fail to connect.\n\n")
                  + UiText.T("是否现在添加放行规则？\n\n", "Add a rule now?\n\n")
                  + UiText.T("也可以稍后在“互联”页点击“防火墙放行”。", "You can also choose Firewall under Devices.");
            var result = MessageBox.Show(this, text, UiText.T("TapIsle 防火墙", "TapIsle firewall"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result == DialogResult.Yes)
            {
                AddFirewallRule();
            }
            else
            {
                Log.Warn(UiText.T("用户未放行防火墙，手机/网页可能无法连接", "Firewall rule skipped. Connections may fail."));
            }

            if (_controller.Settings.AutoCheckUpdates)
            {
                BeginInvoke((Action)(() =>
                {
                    CheckForUpdates(true);
                }));
            }
        }

        private void ShowChangelogIfNeeded()
        {
            if (string.Equals(_controller.Settings.LastSeenVersion, Protocol.Version,
                StringComparison.OrdinalIgnoreCase)) return;
            _controller.Settings.LastSeenVersion = Protocol.Version;
            _controller.SaveSettings();
            using (var dialog = new ChangelogDialog()) dialog.ShowDialog(this);
        }

        private void OnFormResize(object sender, EventArgs e)
        {
            SyncRefresh();
        }

        private void SyncRefresh()
        {
            if (_refresh == null || IsDisposed || Disposing || _refreshing) return;
            bool active = Visible && WindowState != FormWindowState.Minimized;
            _refresh.Enabled = active && _currentPage == 1 && _controller.Settings.ShowLinkPage;
            if (active && !_wasActive)
            {
                _ipCacheUtc = DateTime.MinValue;
                RefreshState();
            }
            if (active && _currentPage == 2) FlushLogs();
            _wasActive = active;
        }

        private bool _wasActive;
        private sealed class SurfaceHost : Panel
        {
            [DllImport("user32.dll")]
            private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);
            public SurfaceHost() { DoubleBuffered = true; ResizeRedraw = true; }
            public void SetPainting(bool enabled)
            {
                if (!IsHandleCreated) return;
                SendMessage(Handle, 11, enabled ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
                if (enabled) RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_reallyExit && _controller.Settings.MinimizeToTray && _tray != null &&
                e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            StopRuleEngine();
            _refresh.Stop();
            if (_pairRotateTimer != null) _pairRotateTimer.Stop();
            _refresh.Dispose();
            _pairRotateTimer?.Dispose();
            _pairQr?.Image?.Dispose();
            foreach (int id in _registeredHotkeys.Keys.ToList())
            {
                try { UnregisterHotKey(Handle, id); } catch { }
            }
            _registeredHotkeys.Clear();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            try { if (_navFontNormal != null) _navFontNormal.Dispose(); } catch { }
            try { if (_navFontBold != null) _navFontBold.Dispose(); } catch { }
            _controller.Dispose();
        }

        internal void ShowFromTray()
        {
            if (_tray != null) _tray.Visible = true;
            Show();
            ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        internal void SelectPageForTest(int index)
        {
            SelectPage(index);
        }

        private void SelectPage(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            if (index == 1 && !_controller.Settings.ShowLinkPage) return;
            var next = _pages[index];
            var host = (SurfaceHost)next.Parent;
            int step=index-_currentPage;
            bool freeze = host.IsHandleCreated && host.Visible && step!=0;
            if (freeze) host.SetPainting(false);
            host.SuspendLayout();
            try
            {
                _currentPage = index;
                next.Bounds = host.DisplayRectangle;
                next.BringToFront();
                next.Visible = true;
                for (int i = 0; i < _pages.Count; i++)
                    if (i != index) _pages[i].Visible = false;
                _pageTitle.ShowTitle(_navButtons[index].Text,freeze?step:0);
            }
            finally { try { host.ResumeLayout(true); } finally { if (freeze) host.SetPainting(true); } }
            next.PerformLayout();
            if (index == 1 && (DateTime.UtcNow - _ipCacheUtc).TotalSeconds >= 4) _ipCacheUtc = DateTime.MinValue;
            SyncRefresh();
            if (Visible) RefreshState();
            for (int i = 0; i < _navButtons.Count; i++)
            {
                bool selected = i == index;
                _navButtons[i].BackColor = selected
                    ? Theme.NavActive
                    : (Theme.StrongGlass ? Theme.ChromeStrong : Theme.Chrome);
                _navButtons[i].ForeColor = selected ? Accent : Muted;
                _navButtons[i].FlatAppearance.MouseOverBackColor = selected ? Theme.NavActiveStrong : Theme.Background;
                _navButtons[i].Font = selected ? _navFontBold : _navFontNormal;
            }
            ((GlassSidebar)_navButtons[index].Parent).Follow(_navButtons[index],freeze);
        }

        private void ApplyLinkVisibility()
        {
            if (_navButtons.Count < 2 || _pages.Count < 2) return;
            bool show = _controller.Settings.ShowLinkPage;
            _navButtons[1].Visible = show;
            _pages[1].Visible = show && _currentPage == 1;
            int top = _navButtons[0].Height * 92 / 44;
            for (int i = 0; i < _navButtons.Count; i++)
            {
                if (i == 1 && !show) continue;
                _navButtons[i].Top = top;
                top += _navButtons[i].Height * 52 / 44;
            }
            if (!show && _currentPage == 1) SelectPage(0);
        }

        private void RefreshAddresses()
        {
            if (_readingAddresses || !IsHandleCreated || IsDisposed || Disposing) return;
            _readingAddresses = true;
            Task.Run(() =>
            {
                var addresses = LinkServer.LocalIPv4Addresses();
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _readingAddresses = false;
                        if (IsDisposed || Disposing) return;
                        _ipCache = addresses;
                        _ipCacheUtc = DateTime.UtcNow;
                        if (Visible && WindowState != FormWindowState.Minimized) RefreshState();
                    }));
                }
                catch (InvalidOperationException) { _readingAddresses = false; }
            });
        }

        private void RefreshState()
        {
            if (_refreshing || Disposing || IsDisposed) return;
            _refreshing = true;
            try
            {
                bool running = _controller.IsRunning && _controller.Server != null;
                var peers = running ? _controller.Server.Peers : new List<IPeer>();

                _statusDot.ForeColor = running ? Green : Red;
                _statusText.Text = running ? UiText.T("服务运行中", "Running") : UiText.T("服务已停止", "Stopped");
                _headerPeerCount.Text = peers.Count == 0 ? UiText.T("暂无手机连接", "No devices") : peers.Count + UiText.T(" 台手机已连接", " connected");
                _serviceStatus.Text = running ? UiText.T("● 运行中 · 端口 ", "● Port ") + _controller.Settings.Port : UiText.T("● 已停止", "● Stopped");
                _serviceStatus.ForeColor = running ? Green : Red;
                if (_serviceButton != null) _serviceButton.Text = running ? UiText.T("停止服务", "Stop") : UiText.T("启动服务", "Start");

                if (Visible && WindowState != FormWindowState.Minimized &&
                    (_ipCacheUtc == DateTime.MinValue || (_currentPage == 1 && (DateTime.UtcNow - _ipCacheUtc).TotalSeconds >= 4)))
                    RefreshAddresses();
                var ips = _ipCache;
                _ipLabel.Text = ips.Count == 0 ? UiText.T("本机地址: 未检测到局域网 IP", "No local IP") : UiText.T("本机地址: ", "Local IP: ") + string.Join("    ", ips);
                _bottomLeft.Text = ips.Count == 0 ? UiText.T("本机地址: -", "Local IP: —") : UiText.T("本机地址: ", "Local IP: ") + ips[0];
                PositionBottomRight();
                if (_controller.ApkShare != null && _controller.ApkShare.IsRunning && ips.Count > 0)
                    _installLabel.Text = UiText.T("安装 APK：http://", "APK: http://") + ips[0] + ":" + ApkShareServer.Port;
                else if (_controller.ApkShare != null && _controller.ApkShare.IsRunning)
                    _installLabel.Text = UiText.T("安装 APK：连接 Wi-Fi 后访问电脑 IP:", "APK: Connect to Wi-Fi and visit PC IP:") + ApkShareServer.Port;
                else
                    _installLabel.Text = _controller.Settings.RequirePairing
                        ? UiText.T("鼠标控制 · ", "Mouse · ") + Protocol.Version + UiText.T("   安卓或网页端打开「功能」", "   Open Tools on Android or web")
                        : UiText.T("鼠标控制 · Beta   需开启配对并重新连接", "Mouse control · Beta   Enable pairing and reconnect");
                _installLabel.Visible = _installLabel.Text.Length > 0;
                _pairCodeLabel.Text = FormatPairCode(_controller.Settings.PairCode);
                if ((_currentPage == 1 && Visible && WindowState != FormWindowState.Minimized) || !running) UpdatePairQr(ips);
                _requirePairing.Checked = _controller.Settings.RequirePairing;
            }
            finally
            {
                _refreshing = false;
            }
        }

        private void UpdatePairQr(System.Collections.Generic.List<string> ips)
        {
            if (_pairQr == null) return;
            bool web = _pairMode.SelectedIndex == 1;
            bool online = _controller.Server?.IsRunning == true && (!web || _controller.WebRemote?.IsRunning == true);
            bool available = online && ips != null && ips.Count > 0 && _controller.Settings.ShowLinkPage;
            _refreshCode.Enabled = online;
            _qrNote.Text = !online ? UiText.T("服务未启动", "Service idle") : !available ? UiText.T("未找到局域网地址", "No local IP") :
                web ? UiText.T("网址固定，需输入配对码", "Enter the code on the web") : UiText.T("App 扫码连接 · 含配对码", "App: pairing code included");
            if (!available)
            {
                _pairQrPayload = null;
                var oldImage = _pairQr.Image;
                _pairQr.Image = null;
                if (oldImage != null) oldImage.Dispose();
                _pairQr.Visible = false;
                return;
            }
            string host = ips[0];
            string payload = web
                ? "http://" + host + ":" + WebRemoteServer.Port + "/"
                : "tapisle://pair?host=" + Uri.EscapeDataString(host)
                    + "&port=" + _controller.Settings.Port
                    + "&code=" + Uri.EscapeDataString(_controller.Settings.PairCode)
                    + "&name=" + Uri.EscapeDataString(_controller.Settings.ServerName ?? "PC");
            if (payload == _pairQrPayload && _pairQr.Image != null)
            {
                _pairQr.Visible = true;
                return;
            }
            var image = PairingQr.Create(payload, 5, Math.Min(_pairQr.ClientSize.Width, _pairQr.ClientSize.Height));
            if (image == null)
            {
                _pairQrPayload = null;
                _pairQr.Image?.Dispose();
                _pairQr.Image = null;
                _qrNote.Text = UiText.T("二维码生成失败，请手动连接", "QR unavailable. Connect manually.");
                _pairQr.Visible = false;
                return;
            }
            _pairQrPayload = payload;
            var old = _pairQr.Image;
            _pairQr.Image = image;
            if (old != null) old.Dispose();
            _pairQr.Visible = true;
        }

        private static string FormatPairCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length != 6) return code ?? "------";
            return code.Substring(0, 3) + " " + code.Substring(3);
        }

        private void OnPeersChanged()
        {
            if (IsDisposed) return;
            try { BeginInvoke(new Action(()=>{_rulesEngine?.PeersChanged();RefreshState();})); } catch { }
        }

        private readonly Queue<string> _pendingLogs = new Queue<string>();

        private void FlushLogs()
        {
            if (_pendingLogs.Count == 0 || _logBox == null || _logBox.IsDisposed) return;
            _logBox.AppendText(string.Join(Environment.NewLine, _pendingLogs) + Environment.NewLine);
            _pendingLogs.Clear();
            if (_logBox.GetLineFromCharIndex(_logBox.TextLength) > 2500)
            {
                var lines = _logBox.Lines;
                _logBox.Text = string.Join(Environment.NewLine, lines.Skip(lines.Length - 2000));
            }
        }

        private void OnLogReceived(string line)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (_logBox == null || _logBox.IsDisposed) return;
                    if (!_logBox.Visible || WindowState == FormWindowState.Minimized)
                    {
                        if (_pendingLogs.Count >= 2000) _pendingLogs.Dequeue();
                        _pendingLogs.Enqueue(line);
                        return;
                    }
                    FlushLogs();
                    _logBox.AppendText(line + Environment.NewLine);
                    if (_logBox.GetLineFromCharIndex(_logBox.TextLength) > 2500)
                    {
                        var lines = _logBox.Lines;
                        _logBox.Text = string.Join(Environment.NewLine, lines.Skip(lines.Length - 2000).ToArray());
                    }
                }));
            }
            catch { }
        }

        private void OnTransferChanged(FileTransferInfo info)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (_progress != null)
                    {
                        int percent = info.Total <= 0 ? 0 : (int)Math.Min(100, info.Transferred * 100 / info.Total);
                        _progress.Value = Math.Max(0, Math.Min(100, percent));
                    }
                    if (_transferText != null)
                    {
                        string state = info.Failed ? UiText.T("失败：", "Failed: ") + info.Error : info.Done ? UiText.T("完成", "Done") : UiText.T("传输中", "Transferring");
                        _transferText.Text = (info.IsReceive ? UiText.T("接收 ", "Receiving ") : UiText.T("发送 ", "Sending ")) + info.FileName + "  "
                            + Protocol.HumanSize(info.Transferred) + " / " + Protocol.HumanSize(info.Total) + "  " + state;
                    }
                    if (info.Done || info.Failed) AddFileHistory(info);
                }));
            }
            catch { }
        }

        private void AddFileHistory(FileTransferInfo info)
        {
            _transfers.Insert(0, new TransferRecord
            {
                Time = DateTime.Now,
                FileName = Path.GetFileName(info.FileName),
                Direction = info.IsReceive ? UiText.T("接收", "Receive") : UiText.T("发送", "Send"),
                FullPath = info.Path,
                Total = info.Total,
                Failed = info.Failed,
                Error = info.Error
            });
            if (_transfers.Count > 300) _transfers.RemoveRange(300, _transfers.Count - 300);
        }

        private void OnFileReceived(string path, string peer)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_tray != null)
                            _tray.ShowBalloonTip(1600, UiText.T("文件接收成功", "File received"), peer + UiText.T(" 发送了 ", " sent ") + Path.GetFileName(path), ToolTipIcon.Info);
                    }
                    catch { }
                    ReceivedFolder.Reveal(path);
                }));
            }
            catch { }
        }

        private void OnClipboardFromPhone(string text)
        {
            _lastClipboard = text ?? string.Empty;
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    SetTransientStatus(UiText.T("已收到手机文本 (", "Phone text received (") + _lastClipboard.Length + UiText.T(" 字符)", " chars)"));
                }));
            }
            catch { }
        }

        private void OnPhoneTextReceived(string text)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (_textTransfer != null) _textTransfer.Text = text ?? string.Empty;
                    SetTransientStatus(UiText.T("已读取手机文本", "Phone text received"));
                }));
            }
            catch { }
        }

        private async Task SendComputerClipboardAsync()
        {
            try
            {
                if (!EnsureClipboard()) return;
                if (_controller.Server == null) { SetTransientStatus(UiText.T("服务未启动，请先启动互联服务", "Start the link service first.")); return; }
                string text = await _controller.Clipboard.GetTextAsync();
                if (string.IsNullOrEmpty(text))
                {
                    MessageBox.Show(this, UiText.T("电脑剪贴板里没有文本。", "PC clipboard has no text."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _controller.Server.BroadcastClipboard(text, true);
                SetTransientStatus(UiText.T("已发送电脑剪贴板 (", "PC clipboard sent (") + text.Length + UiText.T(" 字符)", " chars)"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("发送失败：\n", "Send failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task CopySelectionAsync()
        {
            try
            {
                if (!EnsureClipboard()) return;
                bool ok = await _controller.Clipboard.CopySelectionAsync();
                if (!ok)
                {
                    MessageBox.Show(this, UiText.T("没有读到选中内容。请先在电脑上选中文字，再点这个按钮。", "Select text on this PC first."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string text = await _controller.Clipboard.GetTextAsync();
                _controller.Server.BroadcastClipboard(text, true);
                _lastClipboard = text;
                SetTransientStatus(UiText.T("已复制选中内容并发送 (", "Selection copied and sent (") + text.Length + UiText.T(" 字符)", " chars)"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("操作失败：\n", "Failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task PasteLastClipboardAsync()
        {
            try
            {
                if (string.IsNullOrEmpty(_lastClipboard))
                {
                    MessageBox.Show(this, UiText.T("还没有收到手机剪贴板内容。", "No phone clipboard yet."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!EnsureClipboard()) return;
                await _controller.Clipboard.PasteTextAsync(_lastClipboard);
                SetTransientStatus(UiText.T("已粘贴手机剪贴板", "Phone clipboard pasted"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("粘贴失败：\n", "Paste failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenUrlOnPc()
        {
            string url = Prompt.Show(this, UiText.T("在电脑打开网址", "Open URL on PC"), UiText.T("网址（http / https）", "URL (HTTP / HTTPS)"), "https://");
            if (string.IsNullOrWhiteSpace(url)) return;
            SendActionToPhone("open_url", url);
        }

        private void OpenAppOnPc()
        {
            string target = Prompt.Show(this, UiText.T("在电脑打开应用", "Open app on PC"), UiText.T("应用名、exe 路径或协议，例如 notepad、calc、ms-settings:", "App name, path or protocol, e.g. notepad, calc, ms-settings:"), "");
            if (string.IsNullOrWhiteSpace(target)) return;
            SendActionToPhone("open_app", target);
        }

        private void SendActionToPhone(string action, string arg)
        {
            var peer = _controller.Server == null ? null : _controller.Server.PrimaryPeer;
            if (peer == null)
            {
                MessageBox.Show(this, UiText.T("还没有手机连接。请先在手机上连接 TapIsle。", "Connect your phone first."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var message = new Dictionary<string, object>
            {
                { "type", "action" },
                { "id", "pc-" + Guid.NewGuid().ToString("N") },
                { "action", action },
                { "arg", arg }
            };
            var ignored = peer.SendAsync(message).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    try { BeginInvoke(new Action(() => SetTransientStatus(UiText.T("发送快捷动作失败", "Action failed")))); } catch { }
                }
            });
            SetTransientStatus(UiText.T("已发送快捷动作：", "Action sent: ") + action);
        }

        private async Task ChooseAndSendFileAsync()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = UiText.T("选择要发送到手机的文件", "Choose files to send");
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                foreach (var file in dialog.FileNames) await SendFileAsync(file);
            }
        }

        private async Task SendFileAsync(string path)
        {
            try
            {
                if (_controller.Server == null || !_controller.Server.Peers.Any(p => p.SupportsFiles))
                {
                    MessageBox.Show(this, UiText.T("还没有手机或网页端连接。", "Connect a phone or browser first."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                int count = await _controller.Server.SendFileToAllAsync(path);
                SetTransientStatus(UiText.T("文件已发送给 ", "File sent to ") + count + UiText.T(" 个连接", " connections"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("发送文件失败：\n", "File transfer failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenReceiveFolder()
        {
            try
            {
                Directory.CreateDirectory(_controller.Settings.ReceiveFolder);
                Process.Start("explorer.exe", "\"" + _controller.Settings.ReceiveFolder + "\"");
            }
            catch (Exception ex) { Log.Warn(UiText.T("打开文件夹失败: ", "Could not open folder: ") + ex.Message); }
        }

        private bool EnsureClipboard()
        {
            if (_controller.Clipboard != null) return true;
            MessageBox.Show(this, UiText.T("剪贴板服务尚未启动。", "Clipboard service offline."), "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        private void AddFirewallRule()
        {
            try
            {
                string args = "advfirewall firewall add rule name=\"TapIsle\" dir=in action=allow program=\"" +
                              Application.ExecutablePath + "\" enable=yes profile=any";
                var info = new ProcessStartInfo("netsh.exe", args) { UseShellExecute = true, Verb = "runas" };
                Process.Start(info);
                Log.Info(UiText.T("已请求管理员权限添加防火墙规则", "Requested permission to add a firewall rule."));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("添加防火墙规则失败：\n", "Firewall rule failed:\n") + ex.Message + UiText.T("\n\n也可以手动在 Windows 防火墙中允许 TapIsle。", "\n\nYou can allow TapIsle manually in Windows Firewall."),
                    "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ToggleService()
        {
            try
            {
                if (_controller.IsRunning)
                {
                    _controller.Stop();
                    SetTransientStatus(UiText.T("服务已停止", "Stopped"));
                }
                else
                {
                    _controller.Start();
                    SetTransientStatus(UiText.T("服务已启动", "Service started"));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("操作失败：\n", "Failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshState();
        }

        private const string UpdateApiUrl = "https://api.github.com/repos/Sandy2157/TapIsle/releases/latest";

        private async void CheckForUpdates(bool automatic = false)
        {
            if (_updateBusy) { if (!automatic) _silentUpdateCheck = false; return; }
            _silentUpdateCheck = automatic;
            _updateBusy = true;
            try
            {
                ReleaseInfo release;
                try
                {
                    release = await Task.Run(() => FetchLatestRelease(UpdateApiUrl));
                }
                catch (WebException wex)
                {
                    var response = wex.Response as HttpWebResponse;
                    int code = response == null ? 0 : (int)response.StatusCode;
                    if (response != null) response.Dispose();
                    if (code == 404)
                    {
                        if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this,
                            UiText.T("当前版本：", "Current version: ") + Protocol.Version + "\n\n"
                            + UiText.T("GitHub 上还没有可用的 Release（仓库可能仍是私人，或尚未发布版本）。\n", "No GitHub release available yet.\n")
                            + UiText.T("发布 Release 后即可自动检测更新。", "Update checks will work after a release is published."),
                            UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (code == 0)
                    {
                        if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this,
                            UiText.T("无法连接 GitHub（网络、代理或 hosts 限制）。\n\n", "Cannot reach GitHub. Check your network or proxy.\n\n") + wex.Message,
                            UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this, UiText.T("检测更新失败（HTTP ", "Update check failed (HTTP ") + code + "）：\n" + wex.Message,
                            UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return;
                }

                if (IsDisposed || Disposing) return;
                string latest = (release.TagName ?? "").Trim();
                if (latest.StartsWith("v", StringComparison.OrdinalIgnoreCase)) latest = latest.Substring(1);
                if (string.IsNullOrEmpty(latest))
                {
                    if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this, UiText.T("GitHub 返回的版本号为空。", "Missing GitHub version."), UiText.T("检测更新", "Updates"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (IsNewerVersion(latest, Protocol.Version))
                {
                    string notes = (release.Body ?? "").Trim();
                    if (notes.Length > 1500)
                    {
                        int cut = 1500;
                        if (char.IsHighSurrogate(notes[cut - 1])) cut--;
                        notes = notes.Substring(0, cut) + "…";
                    }
                    release.Body = notes;
                    using (var prompt = new UpdatePromptForm(release, latest))
                    {
                        prompt.ShowDialog(this);
                        if (prompt.InstallStarted)
                        {
                            _reallyExit = true;
                            Close();
                        }
                    }
                }
                else
                {
                    if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this, UiText.T("当前已是最新版本 ", "Up to date: ") + Protocol.Version + UiText.T("（GitHub 最新：", " (latest: ") + latest + "）。",
                        UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                if (!_silentUpdateCheck && !IsDisposed) MessageBox.Show(this, UiText.T("检测更新失败：\n", "Update check failed:\n") + ex.Message, UiText.T("检测更新", "Updates"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _updateBusy = false;
            }
        }

        private const string ReleasePage = "https://github.com/Sandy2157/TapIsle/releases/";

        private static ReleaseInfo FetchLatestRelease(string url)
        {
            try { return FetchReleaseApi(url); }
            catch (WebException ex) when (ex.Response is HttpWebResponse response &&
                ((int)response.StatusCode == 403 || (int)response.StatusCode == 429))
            {
                response.Dispose();
                // The public redirect contains only a tag. Never infer a trusted installer from it.
                var request = (HttpWebRequest)WebRequest.Create(ReleasePage + "latest");
                request.AllowAutoRedirect = false;
                request.UserAgent = "TapIsle/" + Protocol.Version;
                request.Timeout = request.ReadWriteTimeout = 10000;
                using (var page = (HttpWebResponse)request.GetResponse())
                    return ParseReleaseRedirect((int)page.StatusCode, page.Headers["Location"]);
            }
        }

        private static ReleaseInfo ParseReleaseRedirect(int status, string location)
        {
            if (status < 300 || status >= 400 || location == null ||
                !location.StartsWith(ReleasePage + "tag/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.T("无法确认 GitHub 最新版本，请稍后重试。", "Cannot verify the latest GitHub version. Try again later."));
            string tag = location.Substring(ReleasePage.Length + 4);
            return ParseRelease(new Dictionary<string,object> {
                { "tag_name", tag },
                { "body", UiText.T("GitHub 接口暂时限流，请打开官方发布页查看说明和下载。", "GitHub API rate limit reached. Open the release page for notes and downloads.") }
            }, false);
        }

        private static ReleaseInfo FetchReleaseApi(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "TapIsle/" + Protocol.Version;
            request.Accept = "application/vnd.github+json";
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string json = reader.ReadToEnd();
                var obj = Json.ParseObject(json);
                if (obj == null) throw new InvalidDataException(UiText.T("GitHub 返回内容无法解析", "Invalid GitHub response"));
                return ParseRelease(obj, File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "unins000.exe")));
            }
        }

        private static ReleaseInfo ParseRelease(Dictionary<string, object> obj, bool installed)
        {
            const string repo = ReleasePage;
            string tag = Json.Str(obj, "tag_name") ?? "";
            Version version;
            if (!System.Text.RegularExpressions.Regex.IsMatch(tag, @"\A[vV]?[0-9]+(\.[0-9]+){1,3}\z") ||
                !TryParseVersion(tag, out version))
                throw new InvalidDataException(UiText.T("版本标签无效", "Invalid release tag"));
            var info = new ReleaseInfo {
                TagName = tag, Name = Json.Str(obj, "name"), Body = Json.Str(obj, "body"),
                HtmlUrl = repo + "tag/" + tag
            };
            string v = "v" + tag.TrimStart('v', 'V');
            var assets = Json.List<Dictionary<string, object>>(obj, "assets");
            if (assets == null) return info;
            foreach (var asset in assets)
            {
                if (asset == null) continue;
                string name = Json.Str(asset, "name");
                bool setup = name == "TapIsle-" + v + "-Setup.exe" || name == "TapIsle_" + v + "_Setup.exe" || name == "KeyDeck_" + v + "_Setup.exe";
                if (!setup && name != "TapIsle-" + v + ".zip" && name != "KeyDeck-" + v + ".zip") continue;
                string url = repo + "download/" + tag + "/" + name;
                if (Json.Str(asset, "browser_download_url") != url) continue;
                string digest = Json.Str(asset, "digest") ?? "";
                if (!System.Text.RegularExpressions.Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z")) continue;
                info.AssetName = name;
                info.AssetUrl = url;
                info.Sha256 = digest.Substring(7);
                if (setup == installed) break;
            }
            return info;
        }

        private static bool IsNewerVersion(string candidate, string current)
        {
            Version a, b;
            if (TryParseVersion(candidate, out a) && TryParseVersion(current, out b))
                return a > b;
            return false;
        }

        private static bool TryParseVersion(string text, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            int cut = text.IndexOfAny(new[] { '-', '+' });
            if (cut >= 0) text = text.Substring(0, cut);
            string[] parts = text.Split('.');
            if (parts.Length < 1 || parts.Length > 4) return false;
            int[] numbers = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                int number;
                if (!int.TryParse(parts[i], out number) || number < 0) return false;
                numbers[i] = number;
            }
            // Missing components count as 0 so "1.0.0.0" equals "1.0.0".
            version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
            return true;
        }

        private static void OpenHttpsUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(uri.AbsoluteUri); } catch { }
        }

        private void ApplyGlassStyle(bool strong)
        {
            Color oldText=TextColor, oldMuted=Muted, oldAccent=Accent, oldBackground=Bg, oldFace=Theme.ButtonFace;
            Theme.StrongGlass = strong;
            Icon=strong ? _jadeBrand : _originalBrand;
            if(_tray!=null)_tray.Icon=Icon;
            AcrylicEffects.Apply(this, strong);
            var chrome = strong ? Theme.ChromeStrong : Theme.Chrome;
            foreach (var panel in _chromePanels) panel.BackColor = chrome;
            _pages[0].Parent.BackColor = strong ? Theme.BackdropTopStrong : Bg;
            foreach (var page in _pages)
            {
                page.BackColor = _pages[0].Parent.BackColor;
                page.Controls[0].BackColor = page.BackColor;
            }

            // Existing handles keep their assigned colours. Retint semantic roles only,
            // preserving errors, status indicators, QR codes and transparent labels.
            void Restyle(Control root)
            {
                foreach (Control child in root.Controls)
                {
                    if (child.ForeColor==oldText) child.ForeColor=TextColor;
                    else if (child.ForeColor==oldMuted) child.ForeColor=Muted;
                    else if (child.ForeColor==oldAccent) child.ForeColor=Accent;
                    if (child is GlassPanel glass)
                    {
                        glass.FillTop = strong ? Theme.CardTopStrong : Theme.CardTop;
                        glass.FillBottom = strong ? Theme.CardBottomStrong : Theme.CardBottom;
                        glass.BorderColor = strong ? Theme.CardBorderStrong : Theme.CardBorder;
                    }
                    else if (child is SoftButton button && button.Glyph==null)
                    {
                        if (button.BackColor==oldAccent) button.BackColor=Accent;
                        else if (button.BackColor==oldFace) button.BackColor=Theme.ButtonFace;
                        button.FlatAppearance.MouseOverBackColor=button.BackColor==Accent
                            ? (strong ? Color.FromArgb(27,68,61) : Color.FromArgb(24,74,204)) : Theme.NavActive;
                    }
                    else if (child is ListView || child is ListBox)
                    {
                        if (child.BackColor!=InactiveRow) child.BackColor=CardBg;
                    }
                    else if (child.BackColor==oldBackground) child.BackColor=Bg;
                    else if (child is TextBoxBase || child is ComboBox || child is NumericUpDown) child.BackColor=Theme.Input;
                    Restyle(child);
                }
            }
            Restyle(this);
            _search.BackColor=_search.Parent.BackColor;
            for(int i=0;i<_navButtons.Count;i++)
            {
                var nav=_navButtons[i];
                bool selected=i==_currentPage;
                nav.BackColor=selected ? Theme.NavActive : chrome;
                nav.ForeColor=selected ? Accent : Muted;
                nav.FlatAppearance.MouseOverBackColor=selected ? Theme.NavActiveStrong : Bg;
            }
            var current=_navButtons[_currentPage];
            ((GlassSidebar)current.Parent).Follow(current,false);
            Invalidate(true);
        }

        private void SavePreference(Control field)
        {
            var settings = _controller.Settings;
            int port = settings.Port;
            string folder = settings.ReceiveFolder;
            bool ble = settings.BleEnabled, tray = settings.MinimizeToTray;
            bool devices = settings.ShowLinkPage, glass = settings.AcrylicBlur;
            string note = UiText.T("设置已保存", "Settings saved");
            if (field == _portInput) settings.Port = (int)_portInput.Value;
            if (field == _receiveInput) {
                string requested = _receiveInput.Text.Trim();
                if (requested == folder) return;
                settings.ReceiveFolder = string.IsNullOrEmpty(requested) ? AppPaths.DefaultReceiveFolder : requested;
                if (!settings.EnsureReceiveFolder()) settings.ReceiveFolder = folder;
                _receiveInput.Text = settings.ReceiveFolder;
                if (requested.Length > 0 && !string.Equals(requested,settings.ReceiveFolder,StringComparison.OrdinalIgnoreCase))
                    note = UiText.T("接收目录不可写，已改用 ", "Folder unavailable. Using ") + settings.ReceiveFolder;
            }
            if (field == _bleEnabled) settings.BleEnabled = _bleEnabled.Checked;
            if (field == _minimizeTray) settings.MinimizeToTray = _minimizeTray.Checked;
            if (field == _showLinkPage) settings.ShowLinkPage = _showLinkPage.Checked;
            if (field == _acrylicBlur) settings.AcrylicBlur = _acrylicBlur.Checked;
            if (field == _portInput && settings.Port == port) return;
            if (!settings.TrySave()) {
                settings.Port = port;
                settings.ReceiveFolder = folder;
                settings.BleEnabled = ble;
                settings.MinimizeToTray = tray;
                settings.ShowLinkPage = devices;
                settings.AcrylicBlur = glass;
                LoadSettingsToUi();
                MessageBox.Show(this, UiText.T("设置保存失败，请检查配置目录权限。", "Cannot save settings. Check folder permissions."), "TapIsle");
                return;
            }
            if (glass != settings.AcrylicBlur) ApplyGlassStyle(settings.AcrylicBlur);
            if (devices != settings.ShowLinkPage) {
                _controller.ApplyNetworkSetting();
                ApplyLinkVisibility();
            }
            if (ble != settings.BleEnabled && _controller.IsRunning) _controller.RestartBle();
            if (settings.Port != port) {
                try { _controller.Server?.BroadcastConfig(); } catch (Exception ex) { Log.Warn(ex.Message); }
                RestartIfRunning(UiText.T("端口已修改，服务已重启", "Port changed. Service restarted."));
            } else SetTransientStatus(note);
            RefreshState();
        }

        private void RestartIfRunning(string status)
        {
            if (!_controller.IsRunning)
            {
                SetTransientStatus(status);
                return;
            }
            try
            {
                _controller.Restart();
                RefreshState();
                SetTransientStatus(status);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("重启服务失败：\n", "Restart failed:\n") + ex.Message, "TapIsle", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadSettingsToUi()
        {
            _portInput.Value = _controller.Settings.Port;
            _receiveInput.Text = _controller.Settings.ReceiveFolder;
            _bleEnabled.Checked = _controller.Settings.BleEnabled;
            _minimizeTray.Checked = _controller.Settings.MinimizeToTray;
            _showLinkPage.Checked = _controller.Settings.ShowLinkPage;
            _runAtStartup.Checked = _controller.Settings.RunAtStartup;
            if (_acrylicBlur != null) _acrylicBlur.Checked = _controller.Settings.AcrylicBlur;
        }

        private DateTime _transientUntil;
        private void PositionBottomRight()
        {
            if (_bottomRight == null || _bottomRight.Parent == null) return;
            _bottomRight.AutoSize = false;
            _bottomRight.AutoEllipsis = true;
            _bottomRight.TextAlign = ContentAlignment.MiddleRight;
            int left = _bottomLeft.Right + 16;
            _bottomRight.SetBounds(left, 0, Math.Max(0, _bottomRight.Parent.ClientSize.Width - left - 22), _bottomRight.Parent.ClientSize.Height);
        }

        private void SetTransientStatus(string text)
        {
            _bottomRight.Text = text;
            PositionBottomRight();
            _transientUntil = DateTime.UtcNow.AddSeconds(4);
            var timer = new Timer { Interval = 4200 };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
                if (DateTime.UtcNow >= _transientUntil) _bottomRight.Text = "";
            };
            timer.Start();
        }

        private sealed class FadePictureBox : Control
        {
            public Image Picture;
            public float Opacity = 1f;

            public FadePictureBox()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = Color.White;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Picture == null) return;
                var matrix = new ColorMatrix { Matrix33 = Math.Max(0f, Math.Min(1f, Opacity)) };
                using (var attributes = new ImageAttributes())
                {
                    attributes.SetColorMatrix(matrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    var destination = new Rectangle(0, (int)((1-Opacity)*Height*.12f), Width, Height);
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(Picture, destination, 0, 0, Picture.Width, Picture.Height,
                        GraphicsUnit.Pixel, attributes);
                }
            }
        }

        private sealed class AcrylicPanel : Panel
        {
            public AcrylicPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Theme.PaintBackdrop(e.Graphics, ClientRectangle);
            }
        }

        private sealed class TransferRecord
        {
            public DateTime Time;
            public string FileName;
            public string Direction;
            public string FullPath;
            public long Total;
            public bool Failed;
            public string Error;
        }

        private sealed class Prompt : Form
        {
            private readonly TextBox _box;
            public string Value { get { return _box.Text.Trim(); } }

            private Prompt(string title, string label, string initial)
            {
                Text = title;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = false;
                ClientSize = new Size(520, 145);
                Font = new Font("Microsoft YaHei UI", 9F);

                var caption = new Label { Text = label, Left = 18, Top = 16, AutoSize = true };
                Controls.Add(caption);
                _box = new TextBox { Left = 18, Top = 42, Width = 480, Text = initial };
                Controls.Add(_box);
                var ok = new SoftButton { Text = UiText.T("确定", "OK"), Left = 330, Top = 88, Width = 78, DialogResult = DialogResult.OK };
                var cancel = new SoftButton { Text = UiText.T("取消", "Cancel"), Left = 420, Top = 88, Width = 78, DialogResult = DialogResult.Cancel };
                Controls.Add(ok);
                Controls.Add(cancel);
                AcceptButton = ok;
                CancelButton = cancel;
                Theme.Apply(this);
            }

            public static string Show(IWin32Window owner, string title, string label, string initial)
            {
                using (var dialog = new Prompt(title, label, initial))
                {
                    return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Value : null;
                }
            }
        }
    }
}
