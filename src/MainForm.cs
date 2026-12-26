using System;
using System.Drawing;
using System.Windows.Forms;
using AInput = AntdUI.Input;
using ASelect = AntdUI.Select;
using ASelectItem = AntdUI.SelectItem;
using APanel = AntdUI.Panel;

namespace WxxyClient
{
    public class MainForm : Form
    {
        private readonly TrayApp _app;
        private float _scale = 1f;
        private bool _uiReady;

        private Label _lblHeaderTitle;
        private Label _lblHeaderHint;
        private StatusPanel _statusPanel;
        private Panel _rule1;
        private Label _lblAccountTitle;
        private Label _lblAccountHint;
        private Label _lblOperator;
        private Label _lblAccount;
        private Label _lblPassword;
        private Label _lblAutoStart;
        private Label _lblNotify;
        private Label _lblLogTitle;
        private Label _lblSaved;

        private ASelect _cmbOperator;
        private AInput _txtAccount;
        private AInput _txtPassword;
        private FlatButton _btnShowPassword;
        private FlatButton _btnSave;
        private FlatButton _btnLogin;
        private FlatButton _btnPause;
        private FlatButton _btnExit;
        private FlatButton _btnSpeed;
        private FlatButton _btnOpenLog;
        private FlatSwitch _swAutoStart;
        private FlatSwitch _swNotify;
        private APanel _cardLog;
        private TextBox _txtLog;
        private Panel _rule2;

        private Timer _savedTimer;
        private long _lastLogVersion = -1;
        private bool _suppressAutoStart;

        private static readonly string[] OperatorSuffixes = new string[] { "@telecom", "@cmcc", "@unicom", "" };

        public MainForm(TrayApp app)
        {
            _app = app;
            _scale = GetDpiScale();
            InitializeUi();
            LayoutUi();
            LoadFromConfig();
            UpdateStatus(app.Status, app.Paused);
            RefreshLog(true);
            _uiReady = true;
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
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        private void InitializeUi()
        {
            Text = "校园网助手";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            ClientSize = new Size(S(800), S(800));
            BackColor = Palette.White;
            Font = UIFont(12F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            try { Icon = AppIcon.GetAppIcon(); } catch { }

            // ---------- 标题行 ----------
            _lblHeaderTitle = CreateAutoLabel("校园网助手", 19F, FontStyle.Bold, Palette.Black, Palette.White);
            Controls.Add(_lblHeaderTitle);

            _lblHeaderHint = CreateAutoLabel("关闭窗口会隐藏到托盘；右键托盘图标可再次打开或退出",
                12F, FontStyle.Regular, Palette.Black, Palette.White);
            Controls.Add(_lblHeaderHint);

            // ---------- 状态主视觉 + 薄荷数据块 ----------
            _statusPanel = new StatusPanel();
            _statusPanel.TabStop = false;
            Controls.Add(_statusPanel);

            // ---------- 账号配置 ----------
            _rule1 = CreateRule();
            Controls.Add(_rule1);

            _lblAccountTitle = CreateAutoLabel("账号配置", 17F, FontStyle.Bold, Palette.Black, Palette.White);
            Controls.Add(_lblAccountTitle);

            _lblAccountHint = CreateAutoLabel("保存后立即生效", 12F, FontStyle.Regular, Palette.Black, Palette.White);
            Controls.Add(_lblAccountHint);

            _lblOperator = CreateAutoLabel("运营商", 12F, FontStyle.Bold, Palette.Black, Palette.White);
            Controls.Add(_lblOperator);

            _lblAccount = CreateAutoLabel("学号", 12F, FontStyle.Bold, Palette.Black, Palette.White);
            Controls.Add(_lblAccount);

            _cmbOperator = new ASelect();
            _cmbOperator.Radius = 0;
            _cmbOperator.DropDownRadius = 0;
            _cmbOperator.BorderWidth = 2f * _scale;
            _cmbOperator.BorderColor = Palette.Black;
            _cmbOperator.BorderHover = Palette.Black;
            _cmbOperator.BorderActive = Palette.Black;
            _cmbOperator.BackColor = Palette.White;
            _cmbOperator.ForeColor = Palette.Black;
            _cmbOperator.Font = UIFont(14.5F, FontStyle.Bold);
            _cmbOperator.Items.Add(CreateOperatorItem("电信 @telecom", "@telecom"));
            _cmbOperator.Items.Add(CreateOperatorItem("移动 @cmcc", "@cmcc"));
            _cmbOperator.Items.Add(CreateOperatorItem("联通 @unicom", "@unicom"));
            _cmbOperator.Items.Add(CreateOperatorItem("校内（无后缀）", ""));
            _cmbOperator.SelectedIndex = 0;
            _cmbOperator.TabIndex = 0;
            Controls.Add(_cmbOperator);

            _txtAccount = CreateInput();
            _txtAccount.PlaceholderText = "请输入学号";
            _txtAccount.TabIndex = 1;
            Controls.Add(_txtAccount);

            _lblPassword = CreateAutoLabel("密码", 12F, FontStyle.Bold, Palette.Black, Palette.White);
            Controls.Add(_lblPassword);

            _txtPassword = CreateInput();
            _txtPassword.UseSystemPasswordChar = true;
            _txtPassword.PlaceholderText = "请输入密码";
            _txtPassword.TabIndex = 2;
            Controls.Add(_txtPassword);

            _btnShowPassword = CreateFlatButton("显示密码", FlatButton.ButtonStyle.Secondary, 12.5F, true, 3);
            _btnShowPassword.Click += BtnShowPassword_Click;
            Controls.Add(_btnShowPassword);

            _btnSave = CreateFlatButton("保存并应用", FlatButton.ButtonStyle.Primary, 14.5F, true, 4);
            _btnSave.Click += BtnSave_Click;
            Controls.Add(_btnSave);

            _btnLogin = CreateFlatButton("立即登录", FlatButton.ButtonStyle.Secondary, 14.5F, true, 5);
            _btnLogin.Click += delegate { _app.RequestLogin(); };
            Controls.Add(_btnLogin);

            _btnPause = CreateFlatButton("暂停自动登录", FlatButton.ButtonStyle.Secondary, 14.5F, true, 6);
            _btnPause.Click += delegate
            {
                _app.SetPaused(!_app.Paused);
                UpdateStatus(_app.Status, _app.Paused);
            };
            Controls.Add(_btnPause);

            _btnExit = CreateFlatButton("退出", FlatButton.ButtonStyle.Secondary, 14.5F, true, 7);
            _btnExit.Click += delegate { _app.ExitApp(); };
            Controls.Add(_btnExit);

            _btnSpeed = CreateFlatButton("一键测速", FlatButton.ButtonStyle.Secondary, 12F, true, 11);
            _btnSpeed.Click += delegate { _app.ShowSpeedTest(); };
            Controls.Add(_btnSpeed);

            _swAutoStart = new FlatSwitch();
            _swAutoStart.TabIndex = 8;
            _swAutoStart.CheckedChanged += SwAutoStart_CheckedChanged;
            Controls.Add(_swAutoStart);

            _lblAutoStart = CreateAutoLabel("登录 Windows 时自启", 13F, FontStyle.Regular, Palette.Black, Palette.White);
            Controls.Add(_lblAutoStart);

            _swNotify = new FlatSwitch();
            _swNotify.TabIndex = 9;
            _swNotify.CheckedChanged += delegate { };
            Controls.Add(_swNotify);

            _lblNotify = CreateAutoLabel("登录成功/失败时通知", 13F, FontStyle.Regular, Palette.Black, Palette.White);
            Controls.Add(_lblNotify);

            _lblSaved = new Label();
            _lblSaved.AutoSize = false;
            _lblSaved.Text = "已保存并应用";
            _lblSaved.Font = UIFont(12F, FontStyle.Bold);
            _lblSaved.BackColor = Palette.Yellow;
            _lblSaved.ForeColor = Palette.Black;
            _lblSaved.TextAlign = ContentAlignment.MiddleCenter;
            _lblSaved.UseMnemonic = false;
            _lblSaved.Visible = false;
            Controls.Add(_lblSaved);

            _savedTimer = new Timer();
            _savedTimer.Interval = 2400;
            _savedTimer.Tick += delegate
            {
                _savedTimer.Stop();
                _lblSaved.Visible = false;
            };

            // ---------- 运行日志 ----------
            _rule2 = CreateRule();
            Controls.Add(_rule2);

            _cardLog = CreateCard();
            Controls.Add(_cardLog);

            _lblLogTitle = CreateAutoLabel("运行日志", 17F, FontStyle.Bold, Palette.Black, Palette.White);
            _cardLog.Controls.Add(_lblLogTitle);

            _btnOpenLog = CreateFlatButton("打开日志", FlatButton.ButtonStyle.Secondary, 12F, true, 10);
            _btnOpenLog.Click += delegate { _app.OpenLog(); };
            _cardLog.Controls.Add(_btnOpenLog);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.WordWrap = true;
            _txtLog.ScrollBars = ScrollBars.None;
            _txtLog.BorderStyle = BorderStyle.None;
            _txtLog.BackColor = Palette.White;
            _txtLog.ForeColor = Palette.Black;
            _txtLog.Font = new Font("Consolas", 12F, FontStyle.Regular, GraphicsUnit.Point);
            _txtLog.TabStop = false;
            _cardLog.Controls.Add(_txtLog);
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

        private Panel CreateRule()
        {
            Panel p = new Panel();
            p.BackColor = Palette.Black;
            p.TabStop = false;
            return p;
        }

        private APanel CreateCard()
        {
            APanel p = new APanel();
            p.Back = Palette.White;
            p.Radius = 0;
            p.Shadow = 0;
            p.BorderWidth = 2f * _scale;
            p.BorderColor = Palette.Black;
            return p;
        }

        private FlatButton CreateFlatButton(string text, FlatButton.ButtonStyle style, float fontSize, bool bold, int tabIndex)
        {
            FlatButton b = new FlatButton();
            b.Style = style;
            b.Text = text;
            b.Font = UIFont(fontSize, bold ? FontStyle.Bold : FontStyle.Regular);
            b.TabIndex = tabIndex;
            return b;
        }

        private AInput CreateInput()
        {
            AInput input = new AInput();
            input.Radius = 0;
            input.BorderWidth = 2f * _scale;
            input.BorderColor = Palette.Black;
            input.BorderHover = Palette.Black;
            input.BorderActive = Palette.Black;
            input.BackColor = Palette.White;
            input.ForeColor = Palette.Black;
            input.PlaceholderColor = Color.FromArgb(128, 0, 0, 0);
            input.Font = UIFont(14.5F, FontStyle.Bold);
            return input;
        }

        private static ASelectItem CreateOperatorItem(string text, string value)
        {
            ASelectItem item = new ASelectItem(text, value);
            item.Fore = Palette.Black;
            item.BackActive = Palette.Yellow;
            return item;
        }

        private int _lastLineCapacity = -1;

        private void TrimMemory()
        {
            MemoryTrim.Run();
        }

        private void ScheduleTrimMemory()
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new MethodInvoker(TrimMemory));
            }
            catch { }
        }

        private void LayoutUi()
        {
            if (_statusPanel == null || _cardLog == null) return;
            int W = ClientSize.Width;
            int H = ClientSize.Height;
            if (W <= 0 || H <= 0) return;

            bool compactW = W < S(880);
            bool compactH = H < S(880);

            int margin = S(36);
            int maxContent = S(1080);
            int contentW = Math.Min(W - margin * 2, maxContent);
            if (contentW < S(400)) return;
            int left = (W - contentW) / 2;

            int titleY = compactH ? S(14) : S(22);
            int statusY = compactH ? S(54) : S(68);
            int statusH = S(160);
            int rule1Y = compactH ? S(226) : S(252);
            int acctTitleY = compactH ? S(238) : S(268);
            int label1Y = compactH ? S(280) : S(316);
            int input1Y = compactH ? S(308) : S(346);
            int inputH = compactH ? S(54) : S(58);
            int label2Y = compactH ? S(374) : S(420);
            int input2Y = compactH ? S(402) : S(448);
            int btnY = compactH ? S(470) : S(528);
            int btnH = compactH ? S(50) : S(56);
            int swY = compactH ? S(532) : S(602);
            int swW = S(56);
            int swH = S(30);
            int rule2Y = compactH ? S(576) : S(652);
            int logTop = compactH ? S(590) : S(672);
            int bottomMargin = compactH ? S(18) : S(24);

            // 标题行：标题 + 右侧一键测速 + 提示文字
            _lblHeaderTitle.Location = new Point(left, titleY);
            int speedW = S(120);
            int speedH = S(36);
            int speedX = left + contentW - speedW;
            _btnSpeed.SetBounds(speedX, titleY + Math.Max(0, (_lblHeaderTitle.Height - speedH) / 2), speedW, speedH);

            const string fullHint = "关闭窗口会隐藏到托盘；右键托盘图标可再次打开或退出";
            const string shortHint = "关闭窗口会隐藏到托盘";
            _lblHeaderHint.Text = fullHint;
            int hintX = speedX - S(14) - _lblHeaderHint.Width;
            int minHintX = left + _lblHeaderTitle.Width + S(14);
            if (hintX < minHintX)
            {
                _lblHeaderHint.Text = shortHint;
                hintX = speedX - S(14) - _lblHeaderHint.Width;
            }
            _lblHeaderHint.Visible = hintX >= minHintX;
            if (_lblHeaderHint.Visible)
            {
                _lblHeaderHint.Location = new Point(hintX,
                    titleY + Math.Max(0, (_lblHeaderTitle.Height - _lblHeaderHint.Height) / 2));
            }

            // 状态主视觉
            _statusPanel.SetBounds(left, statusY, contentW, statusH);

            // 分隔线 + 账号配置标题
            _rule1.SetBounds(left, rule1Y, contentW, Math.Max(2, S(2)));
            _lblAccountTitle.Location = new Point(left, acctTitleY);
            _lblAccountHint.Location = new Point(left + contentW - _lblAccountHint.Width,
                acctTitleY + Math.Max(0, (_lblAccountTitle.Height - _lblAccountHint.Height) / 2));

            // 第一行：运营商 / 学号
            int colGap = compactW ? S(24) : S(28);
            int colW = (contentW - colGap) / 2;
            _lblOperator.Location = new Point(left, label1Y);
            _lblAccount.Location = new Point(left + colW + colGap, label1Y);
            _cmbOperator.SetBounds(left, input1Y, colW, inputH);
            _txtAccount.SetBounds(left + colW + colGap, input1Y, colW, inputH);

            // 第二行：密码 + 显示密码
            _lblPassword.Location = new Point(left, label2Y);
            int showW = compactW ? S(132) : S(148);
            int pwGap = compactW ? S(14) : S(18);
            int pwW = contentW - showW - pwGap;
            _txtPassword.SetBounds(left, input2Y, pwW, inputH);
            _btnShowPassword.SetBounds(left + pwW + pwGap, input2Y, showW, inputH);

            // 操作按钮
            int saveW, loginW, pauseW, exitW, btnGap;
            if (compactW)
            {
                saveW = S(196); loginW = S(146); pauseW = S(200); exitW = S(104); btnGap = S(12);
            }
            else
            {
                saveW = S(218); loginW = S(164); pauseW = S(224); exitW = S(120); btnGap = S(16);
            }
            _btnSave.SetBounds(left, btnY, saveW, btnH);
            _btnLogin.SetBounds(left + saveW + btnGap, btnY, loginW, btnH);
            _btnPause.SetBounds(left + saveW + btnGap + loginW + btnGap, btnY, pauseW, btnH);
            _btnExit.SetBounds(left + contentW - exitW, btnY, exitW, btnH);

            // 开关与内联提示：宽度变窄时避免两块文字相撞
            _swAutoStart.SetBounds(left, swY, swW, swH);
            _lblAutoStart.Location = new Point(left + swW + S(12),
                swY + Math.Max(0, (swH - _lblAutoStart.Height) / 2));

            int savedW = S(150);
            int savedH = S(34);
            int savedX = left + contentW - savedW;
            int notifyW = swW + S(12) + _lblNotify.Width;
            int maxNotifyX = savedX - S(12) - notifyW;
            int minNotifyX = left + swW + S(12) + _lblAutoStart.Width + S(16);
            int notifyX = Math.Min(left + S(360), maxNotifyX);
            if (notifyX < minNotifyX) notifyX = minNotifyX;
            _swNotify.SetBounds(notifyX, swY, swW, swH);
            _lblNotify.Location = new Point(notifyX + swW + S(12),
                swY + Math.Max(0, (swH - _lblNotify.Height) / 2));
            _lblSaved.SetBounds(savedX, swY + (swH - savedH) / 2, savedW, savedH);

            // 运行日志
            _rule2.SetBounds(left, rule2Y, contentW, Math.Max(2, S(2)));
            int cardH = Math.Max(S(120), H - logTop - bottomMargin);
            _cardLog.SetBounds(left, logTop, contentW, cardH);

            int padX = S(18);
            int padTop = S(14);
            int openW = S(116);
            int openH = S(36);
            _btnOpenLog.SetBounds(contentW - padX - openW, padTop, openW, openH);
            _lblLogTitle.Location = new Point(padX, padTop + Math.Max(0, (openH - _lblLogTitle.Height) / 2));

            int txtTop = padTop + openH + S(10);
            int txtH = Math.Max(S(30), cardH - txtTop - S(16));
            _txtLog.SetBounds(padX, txtTop, contentW - padX * 2, txtH);

            UpdateLogCapacity();
        }

        private void UpdateLogCapacity()
        {
            if (_txtLog == null || _txtLog.ClientSize.Height <= 0) return;
            int lineH = Math.Max(1, (int)Math.Ceiling(_txtLog.Font.GetHeight()));
            int capacity = _txtLog.ClientSize.Height / lineH;
            if (capacity < 3) capacity = 3;
            if (capacity > 16) capacity = 16;
            if (capacity == _lastLineCapacity) return;
            _lastLineCapacity = capacity;
            _lastLogVersion = -1;
            RefreshLog(true);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            int frameW = Width - ClientSize.Width;
            int frameH = Height - ClientSize.Height;
            MinimumSize = new Size(S(800) + frameW, S(800) + frameH);
            LayoutUi();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_uiReady) LayoutUi();
            if (WindowState == FormWindowState.Minimized) ScheduleTrimMemory();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) ScheduleTrimMemory();
        }

        private void BtnShowPassword_Click(object sender, EventArgs e)
        {
            _txtPassword.UseSystemPasswordChar = !_txtPassword.UseSystemPasswordChar;
            _btnShowPassword.Text = _txtPassword.UseSystemPasswordChar ? "显示密码" : "隐藏密码";
        }

        private void LoadFromConfig()
        {
            AppConfig cfg = _app.Config;
            _txtAccount.Text = cfg.AccountId;
            int idx = Array.IndexOf(OperatorSuffixes, cfg.OperatorSuffix);
            if (idx < 0) idx = 0;
            _cmbOperator.SelectedIndex = idx;

            _swNotify.Checked = cfg.Notify == true;
            _suppressAutoStart = true;
            _swAutoStart.Checked = _app.AutoStartEnabled;
            _suppressAutoStart = false;
            UpdatePasswordHint();
        }

        private void UpdatePasswordHint()
        {
            string pwd = null;
            try { pwd = _app.Config.GetPassword(); } catch { }
            _txtPassword.PlaceholderText = string.IsNullOrEmpty(pwd) ? "请输入密码" : "留空表示不修改";
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            string account = _txtAccount.Text == null ? "" : _txtAccount.Text.Trim();
            if (string.IsNullOrEmpty(account))
            {
                MessageBox.Show(this, "请填写学号。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int idx = _cmbOperator.SelectedIndex;
            if (idx < 0 || idx >= OperatorSuffixes.Length) idx = 0;

            AppConfig cfg = _app.Config.Copy();
            cfg.AccountId = account;
            cfg.OperatorSuffix = OperatorSuffixes[idx];
            cfg.Notify = _swNotify.Checked;

            string typed = _txtPassword.Text;
            if (!string.IsNullOrEmpty(typed))
            {
                cfg.SetPassword(typed);
            }
            else if (string.IsNullOrEmpty(cfg.GetPassword()))
            {
                MessageBox.Show(this, "请填写校园网密码。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string error;
            if (!_app.ApplyConfig(cfg, out error))
            {
                MessageBox.Show(this, "保存失败：" + error, "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _txtPassword.Text = "";
            UpdatePasswordHint();
            UpdateStatus(_app.Status, _app.Paused);
            ShowSavedFeedback();
        }

        private void ShowSavedFeedback()
        {
            _lblSaved.Visible = true;
            _savedTimer.Stop();
            _savedTimer.Start();
        }

        private void SwAutoStart_CheckedChanged(object sender, EventArgs e)
        {
            if (_suppressAutoStart) return;
            bool enable = _swAutoStart.Checked;
            bool ok = _app.SetAutoStart(enable);
            if (!ok)
            {
                _suppressAutoStart = true;
                _swAutoStart.Checked = !enable;
                _suppressAutoStart = false;
            }
        }

        public void UpdateStatus(MonitorStatus st, bool paused)
        {
            _statusPanel.SetStatus(st, paused);
            string pauseText = paused ? "恢复自动登录" : "暂停自动登录";
            if (_btnPause.Text != pauseText) _btnPause.Text = pauseText;
        }

        public void SetAutoStartChecked(bool value)
        {
            _suppressAutoStart = true;
            _swAutoStart.Checked = value;
            _suppressAutoStart = false;
        }

        public void RefreshLog(bool force)
        {
            long version = _app.LogVersion;
            if (!force && version == _lastLogVersion) return;
            _lastLogVersion = version;

            // 从最新的日志往上取，按实际换行后的行数决定能完整放进当前日志区的条数，避免行尾/底部被裁
            string[] all = _app.LogTail(16);
            if (all == null || all.Length == 0)
            {
                _txtLog.Text = "";
                return;
            }
            int capacity = Math.Max(3, _lastLineCapacity);
            int maxWidth = Math.Max(10, _txtLog.ClientSize.Width - 2);
            int used = 0;
            int take = 0;
            for (int i = all.Length - 1; i >= 0; i--)
            {
                int rows = CountWrappedLines(all[i], maxWidth);
                if (take > 0 && used + rows > capacity) break;
                used += rows;
                take++;
                if (used >= capacity) break;
            }
            string[] show = new string[take];
            for (int i = 0; i < take; i++) show[i] = all[all.Length - take + i];
            _txtLog.Text = string.Join("\r\n", show);
        }

        private int CountWrappedLines(string text, int maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            int lineH = Math.Max(1, (int)Math.Ceiling(_txtLog.Font.GetHeight()));
            Size sz = TextRenderer.MeasureText(text, _txtLog.Font, new Size(maxWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
            int rows = (int)Math.Ceiling(sz.Height / (double)lineH);
            return Math.Max(1, rows);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            // 关闭窗口即销毁窗体（托盘仍在），下次打开按需重建；随后收缩工作集，降低常驻托盘时的内存占用
            TrimMemory();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _savedTimer != null)
            {
                try { _savedTimer.Stop(); _savedTimer.Dispose(); } catch { }
                _savedTimer = null;
            }
            base.Dispose(disposing);
        }
    }
}