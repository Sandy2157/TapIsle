using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;
using TapIsle.Core;

namespace TapIsle
{
    internal sealed class ReleaseInfo
    {
        public string TagName { get; set; }
        public string Name { get; set; }
        public string Body { get; set; }
        public string HtmlUrl { get; set; }
        public string AssetUrl { get; set; }
        public string Sha256 { get; set; }
        public bool IsZip { get { return AssetName != null && AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase); } }
        public string AssetName { get; set; }
    }

    /// <summary>
    /// Update prompt that can download the release asset directly, so users who
    /// cannot open GitHub in a browser can still update.
    /// </summary>
    internal sealed class UpdatePromptForm : Form
    {
        private readonly ReleaseInfo _release;
        private readonly TextBox _notes;
        private readonly Label _status;
        private readonly ProgressBar _progress;
        private readonly Button _download;
        private readonly Button _page;
        private readonly Button _later;
        private WebClient _client;
        private string _target;

        public bool InstallStarted { get; private set; }

        public UpdatePromptForm(ReleaseInfo release, string latest)
        {
            _release = release;
            Text = UiText.T("检测更新", "Updates");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(580, 430);
            BackColor = Color.White;
            Font = SystemFonts.MessageBoxFont;

            var title = new Label
            {
                Text = UiText.T("发现新版本 ", "Update available: ") + latest,
                Font = new Font(Font.FontFamily, 12f, FontStyle.Bold),
                ForeColor = Theme.Accent,
                AutoSize = true,
                Left = 18,
                Top = 16
            };
            Controls.Add(title);

            string notes = (release.Body ?? "").Trim();
            if (notes.Length > 1800)
            {
                notes = notes.Substring(0, 1800) + "…";
            }
            if (string.IsNullOrWhiteSpace(notes)) notes = UiText.T("（该版本没有填写更新说明）", "No release notes.");
            _notes = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                Left = 18,
                Top = 52,
                Width = 544,
                Height = 250,
                Text = notes,
                BackColor = Color.FromArgb(248, 250, 252)
            };
            Controls.Add(_notes);

            _status = new Label
            {
                Text = string.IsNullOrEmpty(release.AssetUrl)
                    ? UiText.T("该版本没有可直接下载的安装包，请使用“打开发布页”。", "No installer available. Open the release page.")
                    : release.IsZip ? UiText.T("下载并校验后，解压覆盖免安装版。", "Verify and extract the ZIP to update.")
                    : UiText.T("点击“立即下载并安装”，无需打开 GitHub。", "Download the installer here."),
                AutoSize = false,
                Left = 18,
                Top = 312,
                Width = 544,
                Height = 20,
                ForeColor = Theme.Muted
            };
            Controls.Add(_status);

            _progress = new ProgressBar
            {
                Left = 18,
                Top = 336,
                Width = 544,
                Height = 18,
                Minimum = 0,
                Maximum = 100,
                Visible = false
            };
            Controls.Add(_progress);

            _download = new MainForm.SoftButton
            {
                Text = release.IsZip ? UiText.T("下载免安装版", "Download ZIP") : UiText.T("立即下载并安装", "Install update"),
                Left = 18,
                Top = 380,
                Width = 170,
                Height = 32,
                Enabled = !string.IsNullOrEmpty(release.AssetUrl)
            };
            _download.Click += (s, e) => StartDownload();
            Controls.Add(_download);

            _page = new MainForm.SoftButton
            {
                Text = UiText.T("打开发布页", "Release page"),
                Left = 200,
                Top = 380,
                Width = 140,
                Height = 32
            };
            _page.Click += (s, e) =>
            {
                OpenHttpsUrl(release.HtmlUrl);
            };
            Controls.Add(_page);

            _later = new MainForm.SoftButton
            {
                Text = UiText.T("稍后", "Later"),
                Left = 462,
                Top = 380,
                Width = 100,
                Height = 32,
                DialogResult = DialogResult.Cancel
            };
            Controls.Add(_later);

            CancelButton = _later;
            if (_download.Enabled) _download.BackColor = Theme.Accent;
            else { _download.Visible = false; _page.Left = 18; _page.BackColor = Theme.Accent; }
            Theme.Apply(this);
            FormClosing += (s, e) =>
            {
                if (_client != null && _client.IsBusy)
                {
                    try { _client.CancelAsync(); } catch { }
                }
            };
        }

        private void StartDownload()
        {
            if (string.IsNullOrEmpty(_release.AssetUrl)) return;
            Uri uri;
            if (!Uri.TryCreate(_release.AssetUrl, UriKind.Absolute, out uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, UiText.T("下载地址无效。", "Invalid URL."), UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "TapIsleUpdate", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string name = string.IsNullOrWhiteSpace(_release.AssetName) ? "TapIsle-update.exe" : _release.AssetName;
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                _target = Path.Combine(dir, name);

                _download.Enabled = false;
                _page.Enabled = false;
                _later.Enabled = false;
                _progress.Visible = true;
                _progress.Value = 0;
                _status.Text = UiText.T("正在下载更新…", "Downloading…");

                _client = new WebClient();
                _client.Headers.Add("User-Agent", "TapIsle/" + Protocol.Version);
                _client.DownloadProgressChanged += (s, e) =>
                {
                    _progress.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                    _status.Text = UiText.T("正在下载更新…", "Downloading…") + e.ProgressPercentage + "%";
                };
                _client.DownloadFileCompleted += OnDownloadCompleted;
                _client.DownloadFileAsync(uri, _target);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("开始下载失败：\n", "Download failed:\n") + ex.Message, UiText.T("检测更新", "Updates"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ResetButtons();
            }
        }

        internal static bool VerifyDownload(string path, string expected)
        {
            using (var file = File.OpenRead(path))
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""),
                    expected, StringComparison.OrdinalIgnoreCase);
        }

        private void OnDownloadCompleted(object sender, AsyncCompletedEventArgs e)
        {
            if (sender == _client) { _client.Dispose(); _client = null; }
            if (IsDisposed || Disposing) return;
            if (e.Cancelled)
            {
                ResetButtons();
                return;
            }
            if (e.Error != null)
            {
                MessageBox.Show(this,
                    UiText.T("下载更新失败：\n", "Download failed:\n") + e.Error.Message
                    + UiText.T("\n\n如果无法访问 GitHub，可以点“打开发布页”手动下载。", "\n\nIf GitHub is unavailable, try the release page."),
                    UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ResetButtons();
                return;
            }

            try
            {
                if (!VerifyDownload(_target, _release.Sha256))
                {
                    try { File.Delete(_target); } catch { }
                    ResetButtons();
                    _status.Text = UiText.T("更新文件校验失败，已阻止打开。", "Checksum mismatch. Update blocked.");
                    return;
                }
                if (_target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo(_target) { UseShellExecute = true });
                    InstallStarted = true;
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
                Process.Start("explorer.exe", "/select,\"" + _target + "\"");
                MessageBox.Show(this,
                    UiText.T("已下载到：\n", "Downloaded to:\n") + _target + UiText.T("\n\n请解压覆盖到程序目录完成更新。", "\n\nExtract into the app folder to update."),
                    UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.T("启动更新失败：\n", "Update failed:\n") + ex.Message + UiText.T("\n\n文件位置：\n", "\n\nFile location:\n") + _target,
                    UiText.T("检测更新", "Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ResetButtons();
            }
        }

        private void ResetButtons()
        {
            _download.Enabled = true;
            _page.Enabled = true;
            _later.Enabled = true;
            _progress.Visible = false;
            _status.Text = UiText.T("下载失败，可以重试或打开发布页。", "Download failed. Retry or open the release page.");
        }

        private static void OpenHttpsUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(uri.AbsoluteUri); } catch { }
        }
    }
}
