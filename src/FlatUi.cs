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
                back = Palette.White;
                fore = Palette.Black;
                border = Palette.Black;
                return;
            }
            if (_pressed)
            {
                back = Palette.Pink;
                fore = Palette.White;
                border = Palette.Pink;
                return;
            }
            switch (_style)
            {
                case ButtonStyle.Primary:
                    if (_hover) { back = Palette.White; fore = Palette.Black; border = Palette.Black; }
                    else { back = Palette.Black; fore = Palette.White; border = Palette.Black; }
                    break;
                case ButtonStyle.Secondary:
                    if (_hover) { back = Palette.Black; fore = Palette.White; border = Palette.Black; }
                    else { back = Palette.White; fore = Palette.Black; border = Palette.Black; }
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
            int bw = Math.Max(2, (int)Math.Round(2f * s));

            using (SolidBrush b = new SolidBrush(_curBorder))
            {
                g.FillRectangle(b, ClientRectangle);
            }
            if (Width > bw * 2 && Height > bw * 2)
            {
                using (SolidBrush b = new SolidBrush(_curBack))
                {
                    g.FillRectangle(b, bw, bw, Width - bw * 2, Height - bw * 2);
                }
            }
            int padX = Math.Max(4, (int)Math.Round(6f * s));
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(padX, bw, Math.Max(0, Width - padX * 2), Math.Max(0, Height - bw * 2)), _curFore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (Focused && Enabled)
            {
                int inset = bw + Math.Max(2, (int)Math.Round(3f * s));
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
            Color back, knob, border = Palette.Black;
            if (!Enabled)
            {
                back = Palette.White;
                knob = Palette.Black;
            }
            else if (_pressed)
            {
                back = Palette.Pink;
                knob = Palette.White;
            }
            else if (_hover)
            {
                back = _checked ? Palette.White : Palette.Black;
                knob = _checked ? Palette.Black : Palette.White;
            }
            else
            {
                back = _checked ? Palette.Black : Palette.White;
                knob = _checked ? Palette.White : Palette.Black;
            }

            using (SolidBrush b = new SolidBrush(border)) g.FillRectangle(b, ClientRectangle);
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            int bw = Math.Max(2, (int)Math.Round(2f * s));
            int pad = Math.Max(2, (int)Math.Round(4f * s));
            if (Width > bw * 2 && Height > bw * 2)
            {
                using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, bw, bw, Width - bw * 2, Height - bw * 2);
                int knobSize = Math.Max(6, Height - 2 * (bw + pad));
                int kx = _checked ? Width - bw - pad - knobSize : bw + pad;
                int ky = bw + pad;
                using (SolidBrush b = new SolidBrush(knob)) g.FillRectangle(b, kx, ky, knobSize, knobSize);
            }
            if (Focused && Enabled)
            {
                int inset = bw;
                ControlPaint.DrawFocusRectangle(g, new Rectangle(inset, inset,
                    Math.Max(0, Width - inset * 2), Math.Max(0, Height - inset * 2)), Palette.White, Palette.Black);
            }
        }
    }

    /// <summary>
    /// 白底状态主视觉 + 右侧薄荷青数据块：大号黑色状态词、彩色状态标签、黑字压在薄荷块上的数据。
    /// </summary>
    public class StatusPanel : Panel
    {
        private string _title = "未接入校园网";
        private string _tag = "OFFLINE";
        private string _detail = "等待启动";
        private string _ip = "-";
        private string _lastCheck = "-";
        private string _lastLogin = "-";
        private Color _tagBack = Palette.Black;
        private Color _tagFore = Palette.White;

        // 按 DPI 缓存的字体，避免每次重绘都新建 Font 资源
        private Font _tagFont, _titleFont, _detailFont, _labelFont, _valueFont;
        private float _fontScale = -1f;

        public StatusPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.White;
        }

        public void SetStatus(MonitorStatus st, bool paused)
        {
            string title, tag;
            Color tagBack, tagFore;
            string state = st == null ? "" : (st.State == null ? "" : st.State);

            switch (state)
            {
                case "Online":
                    title = "已在线"; tag = "ONLINE"; tagBack = Palette.Mint; tagFore = Palette.Black; break;
                case "NeedLogin":
                    title = "需要登录"; tag = "NEED LOGIN"; tagBack = Palette.Yellow; tagFore = Palette.Black; break;
                case "LoggingIn":
                    title = "正在登录"; tag = "LOGGING IN"; tagBack = Palette.Yellow; tagFore = Palette.Black; break;
                case "Error":
                    title = "异常"; tag = "ERROR"; tagBack = Palette.Ochre; tagFore = Palette.White; break;
                case "Paused":
                    title = "已暂停"; tag = "PAUSED"; tagBack = Palette.Black; tagFore = Palette.White; break;
                case "Idle":
                    title = "未接入校园网"; tag = "OFFLINE"; tagBack = Palette.Black; tagFore = Palette.White; break;
                default:
                    title = "未配置"; tag = "NOT SET"; tagBack = Palette.Black; tagFore = Palette.White; break;
            }
            if (paused && state != "LoggingIn")
            {
                title = "已暂停"; tag = "PAUSED"; tagBack = Palette.Black; tagFore = Palette.White;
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

            if (title == _title && tag == _tag && detail == _detail &&
                ip == _ip && lastCheck == _lastCheck && lastLogin == _lastLogin &&
                tagBack.ToArgb() == _tagBack.ToArgb() && tagFore.ToArgb() == _tagFore.ToArgb())
            {
                return;
            }
            _title = title; _tag = tag; _tagBack = tagBack; _tagFore = tagFore;
            _detail = detail; _ip = ip; _lastCheck = lastCheck; _lastLogin = lastLogin;
            Invalidate();
        }

        private void EnsureFonts(float s)
        {
            if (_tagFont != null && Math.Abs(_fontScale - s) < 0.001f) return;
            DisposeFonts();
            _fontScale = s;
            _tagFont = new Font("Microsoft YaHei UI", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _titleFont = new Font("Microsoft YaHei UI", 50f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _detailFont = new Font("Microsoft YaHei UI", 20f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _labelFont = new Font("Microsoft YaHei UI", 17f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _valueFont = new Font("Microsoft YaHei UI", 22f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private void DisposeFonts()
        {
            if (_tagFont != null) { _tagFont.Dispose(); _tagFont = null; }
            if (_titleFont != null) { _titleFont.Dispose(); _titleFont = null; }
            if (_detailFont != null) { _detailFont.Dispose(); _detailFont = null; }
            if (_labelFont != null) { _labelFont.Dispose(); _labelFont = null; }
            if (_valueFont != null) { _valueFont.Dispose(); _valueFont = null; }
            _fontScale = -1f;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Palette.White);

            // 只按屏幕 DPI 缩放，不随窗口宽度缩字号，避免拉窄时文字变小
            float s = g.DpiX / 96f;
            if (s <= 0f) s = 1f;
            float widthL = Width / s;
            float blockWL = Math.Max(320f, Math.Min(460f, widthL * 0.4f));
            float blockW = blockWL * s;
            float blockX = Width - blockW;
            float leftW = Math.Max(220f * s, blockX - 28f * s);

            using (SolidBrush mint = new SolidBrush(Palette.Mint))
            {
                g.FillRectangle(mint, blockX, 0f, blockW, Height);
            }

            EnsureFonts(s);
            {
                Font tagFont = _tagFont;
                Font titleFont = _titleFont;
                Font detailFont = _detailFont;
                Font labelFont = _labelFont;
                Font valueFont = _valueFont;
                // 状态标签
                float tagW;
                using (StringFormat measure = new StringFormat(StringFormat.GenericTypographic))
                {
                    measure.FormatFlags |= StringFormatFlags.NoWrap;
                    tagW = g.MeasureString(_tag, tagFont, 1000, measure).Width;
                }
                float tagRectW = tagW + 26f * s;
                RectangleF tagRect = new RectangleF(0f, 4f * s, tagRectW, 32f * s);
                using (SolidBrush b = new SolidBrush(_tagBack))
                {
                    g.FillRectangle(b, tagRect);
                }
                DrawText(g, _tag, tagFont, _tagFore, tagRect, StringAlignment.Center, false);

                // 状态大标题与说明
                DrawText(g, _title, titleFont, Palette.Black,
                    new RectangleF(0f, 40f * s, leftW, 68f * s), StringAlignment.Near, true);
                DrawText(g, _detail, detailFont, Palette.Black,
                    new RectangleF(0f, 110f * s, leftW, 30f * s), StringAlignment.Near, true);

                // 右侧数据列：17px 标签 + 22px 粗体数值，全部黑字压薄荷底
                float labelX = blockX + 20f * s;
                float rightEdge = Width - 20f * s;
                float valueX = blockX + 116f * s;
                float valueW = rightEdge - valueX;
                float rowH = 42f * s;
                float labelW = valueX - labelX - 6f * s;
                float rowY0 = 17f * s;

                DrawDataRow(g, labelFont, valueFont, "本机 IP", _ip, labelX, labelW, valueX, valueW, rowY0, rowH);
                DrawDataRow(g, labelFont, valueFont, "最后检测", _lastCheck, labelX, labelW, valueX, valueW, rowY0 + rowH, rowH);
                DrawDataRow(g, labelFont, valueFont, "上次登录", _lastLogin, labelX, labelW, valueX, valueW, rowY0 + rowH * 2f, rowH);
            }
        }

        private static void DrawDataRow(Graphics g, Font labelFont, Font valueFont, string label, string value,
            float labelX, float labelW, float valueX, float valueW, float y, float h)
        {
            DrawText(g, label, labelFont, Palette.Black, new RectangleF(labelX, y, labelW, h), StringAlignment.Near, true);
            DrawText(g, value, valueFont, Palette.Black, new RectangleF(valueX, y, valueW, h), StringAlignment.Far, true);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color,
            RectangleF rect, StringAlignment align, bool ellipsis)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
                g.DrawString(text ?? "", font, b, rect, sf);
            }
        }
    }
}