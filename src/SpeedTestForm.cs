using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using APanel = AntdUI.Panel;

namespace WxxyClient
{
    /// <summary>
    /// 一键下载测速窗口：并行探测镜像后 4 连接下载 5 秒 / 最多 80 MB，显示 Mbps 与 MB/s。
    /// </summary>
    public class SpeedTestForm : Form
    {
        private float _scale = 1f;
        private APanel _panelResult;
        private Label _lblTitle;
        private Label _lblHint;
        private Label _lblCaption;
        private Label _lblSpeed;
        private Label _lblUnit;
        private Label _lblSub;
        private Label _lblInfo1;
        private Label _lblInfo2;
        private Label _lblInfo3;
        private Label _lblStatus;
        private FlatProgressBar _progress;
        private FlatButton _btnTest;
        private FlatButton _btnClose;
        private System.Windows.Forms.Timer _uiTimer;
        private SpeedTestState _state;
        private Thread _worker;
        private readonly Logger _log;

        public SpeedTestForm(Logger log)
        {
            _log = log;
            _scale = GetDpiScale();
            InitializeUi();
        }

        private static float GetDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float s = g.DpiX / 96f;
                    return s > 0f ? s : 1f;
                }
            }
            catch { return 1f; }
        }

        private int S(float logical)
        {
            return (int)Math.Round(logical * _scale);
        }

        private static Font UIFont(float size, FontStyle style)
        {
            return UiFonts.Get(size, style);
        }

        private void InitializeUi()
        {
            Text = "一键测速";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Palette.Canvas;
            Font = UIFont(11.5F, FontStyle.Regular);
            ClientSize = new Size(S(560), S(396));
            KeyPreview = true;
            try { Icon = AppIcon.GetAppIcon(); } catch { }

            _lblTitle = CreateAutoLabel("一键测速", 18F, FontStyle.Bold, Palette.Ink, Palette.Canvas);
            Controls.Add(_lblTitle);
            _lblTitle.Location = new Point(S(28), S(20));

            _lblHint = CreateAutoLabel("下载测速 · 最多 5 秒 / 80 MB", 10F, FontStyle.Regular, Palette.Muted, Palette.Canvas);
            Controls.Add(_lblHint);
            _lblHint.Location = new Point(S(560 - 28) - _lblHint.Width,
                S(20) + Math.Max(0, (_lblTitle.Height - _lblHint.Height) / 2));

            // Apple 官网标志性深色产品卡片（#1d1d1f，18px 圆角，白字 + Sky Link Blue #2997ff）
            _panelResult = new APanel();
            _panelResult.Location = new Point(S(28), S(66));
            _panelResult.Size = new Size(S(504), S(168));
            _panelResult.Back = Palette.DarkTile;
            _panelResult.BackColor = Palette.Canvas;
            _panelResult.Radius = 18;
            _panelResult.Shadow = 0;
            _panelResult.BorderWidth = 0;
            Controls.Add(_panelResult);

            _lblCaption = CreateAutoLabel("下载速度", 10.5F, FontStyle.Regular, Palette.BodyMutedOnDark, Palette.DarkTile);
            _lblCaption.Location = new Point(S(24), S(18));
            _panelResult.Controls.Add(_lblCaption);

            _lblSpeed = CreateAutoLabel("—", 38F, FontStyle.Bold, Palette.BodyOnDark, Palette.DarkTile);
            _lblSpeed.Location = new Point(S(22), S(40));
            _panelResult.Controls.Add(_lblSpeed);

            _lblUnit = CreateAutoLabel("Mbps", 13.5F, FontStyle.Bold, Palette.SkyBlue, Palette.DarkTile);
            _panelResult.Controls.Add(_lblUnit);

            _lblSub = CreateAutoLabel("≈ — MB/s", 11.5F, FontStyle.Regular, Palette.BodyMutedOnDark, Palette.DarkTile);
            _lblSub.Location = new Point(S(24), S(124));
            _panelResult.Controls.Add(_lblSub);

            _lblInfo1 = CreateAutoLabel("节点  —", 10.5F, FontStyle.Regular, Palette.BodyOnDark, Palette.DarkTile);
            _lblInfo1.Location = new Point(S(310), S(38));
            _panelResult.Controls.Add(_lblInfo1);

            _lblInfo2 = CreateAutoLabel("延迟  —", 10.5F, FontStyle.Regular, Palette.BodyMutedOnDark, Palette.DarkTile);
            _lblInfo2.Location = new Point(S(310), S(74));
            _panelResult.Controls.Add(_lblInfo2);

            _lblInfo3 = CreateAutoLabel("已用  0.0 MB", 10.5F, FontStyle.Regular, Palette.BodyMutedOnDark, Palette.DarkTile);
            _lblInfo3.Location = new Point(S(310), S(110));
            _panelResult.Controls.Add(_lblInfo3);

            _progress = new FlatProgressBar();
            _progress.Location = new Point(S(28), S(250));
            _progress.Size = new Size(S(504), S(8));
            Controls.Add(_progress);

            _lblStatus = CreateAutoLabel("准备测速…", 10.5F, FontStyle.Regular, Palette.Muted, Palette.Canvas);
            _lblStatus.Location = new Point(S(28), S(268));
            Controls.Add(_lblStatus);

            _btnTest = new FlatButton();
            _btnTest.Style = FlatButton.ButtonStyle.Primary;
            _btnTest.Text = "开始测速";
            _btnTest.Font = UIFont(11F, FontStyle.Regular);
            _btnTest.Location = new Point(S(268), S(320));
            _btnTest.Size = new Size(S(144), S(42));
            _btnTest.Click += BtnTest_Click;
            Controls.Add(_btnTest);

            _btnClose = new FlatButton();
            _btnClose.Style = FlatButton.ButtonStyle.Secondary;
            _btnClose.Text = "关闭";
            _btnClose.Font = UIFont(11F, FontStyle.Regular);
            _btnClose.Location = new Point(S(424), S(320));
            _btnClose.Size = new Size(S(108), S(42));
            _btnClose.Click += BtnClose_Click;
            Controls.Add(_btnClose);

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 150;
            _uiTimer.Tick += UiTimer_Tick;

            UpdateSpeedDisplay(null, null);
        }

        private Label CreateAutoLabel(string text, float size, FontStyle style, Color fore, Color back)
        {
            Label l = new Label();
            l.AutoSize = true;
            l.Text = text;
            l.UseMnemonic = false;
            l.Font = UIFont(size, style);
            l.ForeColor = fore;
            l.BackColor = back;
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                if (Environment.OSVersion.Version.Build >= 22000)
                {
                    int dark = 0;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    int corner = 2;
                    DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
                    int captionColor = (Palette.Canvas.B << 16) | (Palette.Canvas.G << 8) | Palette.Canvas.R;
                    DwmSetWindowAttribute(Handle, 35, ref captionColor, sizeof(int));
                    int textColor = (Palette.Ink.B << 16) | (Palette.Ink.G << 8) | Palette.Ink.R;
                    DwmSetWindowAttribute(Handle, 36, ref textColor, sizeof(int));
                }
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartTest();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                CancelIfRunning();
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        private void StartTest()
        {
            if (_worker != null && _worker.IsAlive) return;
            _state = new SpeedTestState();
            _btnTest.Enabled = true;
            _btnTest.Style = FlatButton.ButtonStyle.Secondary;
            _btnTest.Text = "取消测速";
            _progress.Value = 0.08;
            _lblStatus.Text = "正在选择最快测速节点…";
            _lblInfo1.Text = "节点  —";
            _lblInfo2.Text = "延迟  —";
            _lblInfo3.Text = "已用  0.0 MB";
            UpdateSpeedDisplay(null, null);
            _worker = new Thread(delegate() { SpeedTester.Run(_state); });
            _worker.IsBackground = true;
            _worker.Start();
            _uiTimer.Start();
        }

        private void CancelIfRunning()
        {
            try
            {
                if (_state != null && _worker != null && _worker.IsAlive && _state.Stage != "done" && _state.Stage != "failed")
                {
                    _state.Cancel();
                }
            }
            catch { }
        }

        private void BtnTest_Click(object sender, EventArgs e)
        {
            if (_state != null && _worker != null && _worker.IsAlive && _state.Stage != "done" && _state.Stage != "failed")
            {
                _state.Cancel();
                _btnTest.Enabled = false;
                _lblStatus.Text = "正在取消测速…";
                return;
            }
            StartTest();
        }

        private void BtnClose_Click(object sender, EventArgs e)
        {
            CancelIfRunning();
            Close();
        }

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            SpeedTestState st = _state;
            if (st == null) return;
            string stage = st.Stage;

            if (stage == "probing")
            {
                _progress.Value = st.CancelRequested ? 0 : 0.08;
                _lblStatus.Text = st.CancelRequested ? "正在取消测速…" : "正在选择最快测速节点…";
                return;
            }

            if (stage == "testing")
            {
                double elapsed = (DateTime.Now - st.StartedAt).TotalMilliseconds;
                if (elapsed < 0) elapsed = 0;
                if (elapsed > SpeedTestState.DurationMs) elapsed = SpeedTestState.DurationMs;
                long bytes = Interlocked.Read(ref st.Bytes);
                double sec = elapsed / 1000.0;
                _progress.Value = elapsed / SpeedTestState.DurationMs;
                double mbps = 0, mbpsBytes = 0;
                if (sec >= 0.15)
                {
                    mbps = bytes * 8.0 / sec / 1000000.0;
                    mbpsBytes = bytes / sec / 1048576.0;
                }
                UpdateSpeedDisplay(mbps > 0 ? (double?)mbps : null, mbpsBytes > 0 ? (double?)mbpsBytes : null);
                _lblInfo1.Text = "节点  " + (string.IsNullOrEmpty(st.MirrorName) ? "—" : st.MirrorName);
                _lblInfo2.Text = "延迟  " + st.LatencyMs.ToString("0") + " ms";
                _lblInfo3.Text = "已用  " + (bytes / 1048576.0).ToString("0.0") + " MB";
                _lblStatus.Text = st.CancelRequested
                    ? "正在取消测速…"
                    : "正在测速 " + (elapsed / 1000.0).ToString("0.0") + " / " + (SpeedTestState.DurationMs / 1000.0).ToString("0.0") + " 秒";
                return;
            }

            if (stage == "done")
            {
                _uiTimer.Stop();
                _progress.Value = 1;
                UpdateSpeedDisplay(st.Mbps, st.MBps);
                _lblInfo1.Text = "节点  " + st.MirrorName;
                _lblInfo2.Text = "延迟  " + st.LatencyMs.ToString("0") + " ms";
                _lblInfo3.Text = "已用  " + st.UsedMB.ToString("0.0") + " MB";
                _lblStatus.Text = "测速完成 · 用时 " + st.Seconds.ToString("0.0") + " 秒";
                _btnTest.Style = FlatButton.ButtonStyle.Primary;
                _btnTest.Text = "重新测速";
                _btnTest.Enabled = true;
                if (_log != null)
                {
                    _log.Write("SPEED", "测速完成：节点=" + st.MirrorName +
                        " 下载=" + st.Mbps.ToString("0.0") + " Mbps（" + st.MBps.ToString("0.0") + " MB/s）" +
                        " 延迟=" + st.LatencyMs.ToString("0") + "ms" +
                        " 用时=" + st.Seconds.ToString("0.0") + "s" +
                        " 流量=" + st.UsedMB.ToString("0.0") + "MB");
                }
                return;
            }

            if (stage == "failed")
            {
                _uiTimer.Stop();
                _progress.Value = 0;
                UpdateSpeedDisplay(null, null);
                _lblInfo1.Text = "节点  —";
                _lblInfo2.Text = "延迟  —";
                _lblInfo3.Text = "已用  0.0 MB";
                bool cancelled = st.Error == "已取消测速";
                _lblStatus.Text = cancelled ? "已取消测速" : "测速失败：" + (string.IsNullOrEmpty(st.Error) ? "未知原因" : st.Error);
                _btnTest.Style = FlatButton.ButtonStyle.Primary;
                _btnTest.Text = cancelled ? "开始测速" : "重新测速";
                _btnTest.Enabled = true;
                if (_log != null) _log.Write("SPEED", cancelled ? "测速已取消" : ("测速失败：" + st.Error));
            }
        }

        private void UpdateSpeedDisplay(double? mbps, double? mbpsBytes)
        {
            if (mbps.HasValue)
            {
                _lblSpeed.Text = mbps.Value.ToString("0.0");
                _lblUnit.Visible = true;
                _lblUnit.Location = new Point(
                    S(24) + _lblSpeed.Width + S(8),
                    S(34) + _lblSpeed.Height - _lblUnit.Height - S(10));
                _lblSub.Text = mbpsBytes.HasValue ? "≈ " + mbpsBytes.Value.ToString("0.0") + " MB/s" : "≈ — MB/s";
            }
            else
            {
                _lblSpeed.Text = "—";
                _lblUnit.Visible = false;
                _lblSub.Text = "≈ — MB/s";
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            // 测速窗口常从托盘单独打开；每次读完立即归还下载缓冲区所在的工作集
            MemoryTrim.Run();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CancelIfRunning();
            if (_uiTimer != null) _uiTimer.Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // 直接 Dispose（例如主程序退出）时也中止后台测速连接
                try { if (_state != null) _state.Cancel(); } catch { }
                if (_uiTimer != null)
                {
                    try { _uiTimer.Stop(); _uiTimer.Dispose(); } catch { }
                    _uiTimer = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}