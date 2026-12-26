using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace WxxyClient
{
    internal static class Palette
    {
        public static readonly Color Black = Color.FromArgb(0, 0, 0);
        public static readonly Color White = Color.FromArgb(255, 255, 255);
        public static readonly Color Pink = Color.FromArgb(255, 51, 102);
        public static readonly Color Mint = Color.FromArgb(0, 212, 170);
        public static readonly Color Yellow = Color.FromArgb(255, 204, 0);
        public static readonly Color Ochre = Color.FromArgb(180, 87, 0);

        // 柔和的中性色：用于新版设置窗口的背景、卡片与描边
        public static readonly Color Canvas = Color.FromArgb(246, 247, 249);
        public static readonly Color Card = Color.FromArgb(255, 255, 255);
        public static readonly Color Line = Color.FromArgb(226, 228, 233);
        public static readonly Color LineStrong = Color.FromArgb(206, 209, 216);
        public static readonly Color Ink = Color.FromArgb(24, 24, 27);
        public static readonly Color Muted = Color.FromArgb(113, 113, 122);
        public static readonly Color Accent = Color.FromArgb(24, 24, 27);
        public static readonly Color Green = Color.FromArgb(16, 163, 127);
        public static readonly Color Amber = Color.FromArgb(217, 145, 0);
        public static readonly Color Red = Color.FromArgb(220, 60, 80);
        public static readonly Color Gray = Color.FromArgb(156, 163, 175);
    }

    /// <summary>
    /// 极简扁平按钮：纯黑描边、直角、零阴影；hover 反色、按下变信号粉，只做 200ms 颜色过渡。
    /// </summary>
    public class FlatButton : Control
    {
        public enum ButtonStyle { Primary, Secondary, OnDark }

        private ButtonStyle _style = ButtonStyle.Primary;
        private bool _hover;
        private bool _pressed;
        private Timer _timer;
        private int _elapsed;
        private const int AnimMs = 200;

        private Color _curBack = Palette.Black;
        private Color _curFore = Palette.White;
        private Color _curBorder = Palette.Black;
        private Color _fromBack, _fromFore, _fromBorder;
        private Color _toBack, _toFore, _toBorder;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            SnapToState();
        }

        public ButtonStyle Style
        {
            get { return _style; }
            set
            {
                if (_style == value) return;
                _style = value;
                SnapToState();
            }
        }

        private void TargetColors(out Color back, out Color fore, out Color border)
        {
            if (!Enabled)
            {
                back = Palette.Canvas;
                fore = Palette.Gray;
                border = Palette.Line;
                return;
            }
            if (_pressed)
            {
                back = _style == ButtonStyle.Primary ? Color.FromArgb(63, 63, 70) : Color.FromArgb(228, 230, 235);
                fore = _style == ButtonStyle.Primary ? Palette.White : Palette.Ink;
                border = _style == ButtonStyle.Primary ? back : Palette.LineStrong;
                return;
            }
            switch (_style)
            {
                case ButtonStyle.Primary:
                    if (_hover) { back = Color.FromArgb(52, 52, 58); fore = Palette.White; border = back; }
                    else { back = Palette.Accent; fore = Palette.White; border = back; }
                    break;
                case ButtonStyle.Secondary:
                    if (_hover) { back = Color.FromArgb(240, 241, 244); fore = Palette.Ink; border = Palette.LineStrong; }
                    else { back = Palette.White; fore = Palette.Ink; border = Palette.LineStrong; }
                    break;
                default:
                    if (_hover) { back = Palette.White; fore = Palette.Black; border = Palette.White; }
                    else { back = Palette.Black; fore = Palette.White; border = Palette.White; }
                    break;
            }
        }

        private void SnapToState()
        {
            if (_timer != null) _timer.Stop();
            Color back, fore, border;
            TargetColors(out back, out fore, out border);
            _curBack = back; _curFore = fore; _curBorder = border;
            _toBack = back; _toFore = fore; _toBorder = border;
            Invalidate();
        }

        private void RefreshState(bool animate)
        {
            Color back, fore, border;
            TargetColors(out back, out fore, out border);
            if (_curBack == back && _curFore == fore && _curBorder == border && (_timer == null || !_timer.Enabled))
                return;
            if (!animate)
            {
                SnapToState();
                return;
            }
            _fromBack = _curBack; _fromFore = _curFore; _fromBorder = _curBorder;
            _toBack = back; _toFore = fore; _toBorder = border;
            _elapsed = 0;
            if (_timer == null)
            {
                _timer = new Timer();
                _timer.Interval = 16;
                _timer.Tick += AnimTick;
            }
            _timer.Stop();
            _timer.Start();
        }

        private void AnimTick(object sender, EventArgs e)
        {
            _elapsed += 16;
            float t = _elapsed / (float)AnimMs;
            if (t > 1f) t = 1f;
            _curBack = Lerp(_fromBack, _toBack, t);
            _curFore = Lerp(_fromFore, _toFore, t);
            _curBorder = Lerp(_fromBorder, _toBorder, t);
            Invalidate();
            if (t >= 1f) _timer.Stop();
        }

        private static Color Lerp(Color a, Color b, float t)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(r, g, bl);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            RefreshState(true);
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            RefreshState(true);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                RefreshState(true);
                Focus();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _pressed)
            {
                _pressed = false;
                RefreshState(true);
            }
            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Space || k == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                if (!_pressed) { _pressed = true; RefreshState(true); }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && _pressed)
            {
                _pressed = false;
                RefreshState(true);
                OnClick(EventArgs.Empty);
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { SnapToState(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBack = Parent != null ? Parent.BackColor : Palette.Canvas;
            g.Clear(parentBack);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = StatusPanel.RoundedRect(r, 7f * s))
            {
                using (SolidBrush b = new SolidBrush(_curBack)) g.FillPath(b, path);
                using (Pen p = new Pen(_curBorder, Math.Max(1f, s))) g.DrawPath(p, path);
            }
            int padX = Math.Max(4, (int)Math.Round(6f * s));
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(padX, 0, Math.Max(0, Width - padX * 2), Height), _curFore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (Focused && Enabled)
            {
                int inset = Math.Max(3, (int)Math.Round(4f * s));
                ControlPaint.DrawFocusRectangle(g, new Rectangle(inset, inset,
                    Math.Max(0, Width - inset * 2), Math.Max(0, Height - inset * 2)), _curFore, _curBack);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _timer != null)
            {
                try { _timer.Stop(); _timer.Dispose(); } catch { }
                _timer = null;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 直角方形开关：位置表示开/关，颜色遵循黑白结构，hover 反色、按下变信号粉。
    /// </summary>
    public class FlatSwitch : Control
    {
        private bool _checked;
        private bool _hover;
        private bool _pressed;

        public event EventHandler CheckedChanged;

        public FlatSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(44, 24);
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); Focus(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _pressed) { _pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Space || k == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                if (!_pressed) { _pressed = true; Invalidate(); }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && _pressed)
            {
                _pressed = false;
                Invalidate();
                OnClick(EventArgs.Empty);
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Palette.Card);

            Color track, knob;
            if (!Enabled) { track = Palette.Line; knob = Palette.White; }
            else if (_checked) { track = _hover ? Color.FromArgb(52, 52, 58) : Palette.Accent; knob = Palette.White; }
            else { track = _hover ? Palette.LineStrong : Color.FromArgb(214, 216, 222); knob = Palette.White; }

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = StatusPanel.RoundedRect(r, r.Height / 2f))
            using (SolidBrush b = new SolidBrush(track))
            {
                g.FillPath(b, path);
            }
            float pad = Math.Max(2f, 3f * s);
            float knobSize = Math.Max(6f, Height - 2f * pad);
            float kx = _checked ? Width - pad - knobSize : pad;
            using (SolidBrush b = new SolidBrush(knob))
            {
                g.FillEllipse(b, kx, pad, knobSize, knobSize);
            }
            if (Focused && Enabled)
            {
                using (Pen p = new Pen(Palette.Gray, 1f))
                using (GraphicsPath path = StatusPanel.RoundedRect(r, r.Height / 2f))
                {
                    g.DrawPath(p, path);
                }
            }
        }
    }

    /// <summary>
    /// 紧凑状态卡片：白色圆角卡片 + 彩色状态圆点 + 中文状态标题 + 一行浅色元数据（IP / 最后检测 / 上次登录）。
    /// </summary>
    public class StatusPanel : Panel
    {
        private string _title = "未接入校园网";
        private string _detail = "等待启动";
        private string _ip = "-";
        private string _lastCheck = "-";
        private string _lastLogin = "-";
        private Color _dot = Palette.Gray;

        private Font _titleFont, _detailFont, _metaFont;
        private float _fontScale = -1f;

        public StatusPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.Canvas;
        }

        public void SetStatus(MonitorStatus st, bool paused)
        {
            string title;
            Color dot;
            string state = st == null ? "" : (st.State == null ? "" : st.State);

            switch (state)
            {
                case "Online": title = "已在线"; dot = Palette.Green; break;
                case "NeedLogin": title = "需要登录"; dot = Palette.Amber; break;
                case "LoggingIn": title = "正在登录"; dot = Palette.Amber; break;
                case "Error": title = "异常"; dot = Palette.Red; break;
                case "Paused": title = "已暂停"; dot = Palette.Gray; break;
                case "Idle": title = "未接入校园网"; dot = Palette.Gray; break;
                default: title = "未配置"; dot = Palette.Gray; break;
            }
            if (paused && state != "LoggingIn")
            {
                title = "已暂停"; dot = Palette.Gray;
            }

            string detail = st == null || st.Detail == null ? "" : st.Detail;
            string ip = st == null || string.IsNullOrEmpty(st.Ip) ? "-" : st.Ip;
            string lastCheck = st == null || st.LastCheck == DateTime.MinValue ? "-" : st.LastCheck.ToString("HH:mm:ss");
            string lastLogin = "-";
            if (st != null && st.LastLogin != DateTime.MinValue)
            {
                lastLogin = st.LastLogin.ToString("HH:mm:ss");
                if (st.LastLoginSeconds > 0)
                    lastLogin = lastLogin + "（" + st.LastLoginSeconds.ToString("0.0") + "s）";
            }

            if (title == _title && detail == _detail &&
                ip == _ip && lastCheck == _lastCheck && lastLogin == _lastLogin &&
                dot.ToArgb() == _dot.ToArgb())
            {
                return;
            }
            _title = title; _dot = dot;
            _detail = detail; _ip = ip; _lastCheck = lastCheck; _lastLogin = lastLogin;
            Invalidate();
        }

        private void EnsureFonts(float s)
        {
            if (_titleFont != null && Math.Abs(_fontScale - s) < 0.001f) return;
            DisposeFonts();
            _fontScale = s;
            _titleFont = new Font("Microsoft YaHei UI", 22f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _detailFont = new Font("Microsoft YaHei UI", 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _metaFont = new Font("Microsoft YaHei UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private void DisposeFonts()
        {
            if (_titleFont != null) { _titleFont.Dispose(); _titleFont = null; }
            if (_detailFont != null) { _detailFont.Dispose(); _detailFont = null; }
            if (_metaFont != null) { _metaFont.Dispose(); _metaFont = null; }
            _fontScale = -1f;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        internal static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0f || r.Width <= d || r.Height <= d)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);

            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            EnsureFonts(s);

            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = RoundedRect(card, 10f * s))
            using (SolidBrush b = new SolidBrush(Palette.Card))
            using (Pen p = new Pen(Palette.Line, Math.Max(1f, s)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }

            float padX = 16f * s;
            float dotSize = 12f * s;
            float dotY = 18f * s;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(40, _dot)))
            {
                g.FillEllipse(halo, padX - 4f * s, dotY - 4f * s, dotSize + 8f * s, dotSize + 8f * s);
            }
            using (SolidBrush b = new SolidBrush(_dot))
            {
                g.FillEllipse(b, padX, dotY, dotSize, dotSize);
            }

            float textX = padX + dotSize + 10f * s;
            float textW = Math.Max(10f, Width - textX - padX);
            DrawText(g, _title, _titleFont, Palette.Ink, new RectangleF(textX, 8f * s, textW, 32f * s), StringAlignment.Near);
            DrawText(g, _detail, _detailFont, Palette.Muted, new RectangleF(textX, 40f * s, textW, 20f * s), StringAlignment.Near);

            using (Pen p = new Pen(Palette.Line, 1f))
            {
                g.DrawLine(p, padX, 68f * s, Width - padX, 68f * s);
            }
            string meta = "IP " + _ip + "    最后检测 " + _lastCheck + "    上次登录 " + _lastLogin;
            DrawText(g, meta, _metaFont, Palette.Muted, new RectangleF(padX, 70f * s, Math.Max(10f, Width - padX * 2f), 24f * s), StringAlignment.Near);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color,
            RectangleF rect, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", font, b, rect, sf);
            }
        }
    }
}
