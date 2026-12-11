using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AvMuxer
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(17, 19, 24);
        public static readonly Color Surface = Color.FromArgb(27, 30, 38);
        public static readonly Color SurfaceHover = Color.FromArgb(34, 38, 47);
        public static readonly Color Border = Color.FromArgb(47, 52, 64);
        public static readonly Color Text = Color.FromArgb(233, 236, 243);
        public static readonly Color Muted = Color.FromArgb(146, 154, 170);
        public static readonly Color Accent = Color.FromArgb(64, 132, 247);
        public static readonly Color AccentHover = Color.FromArgb(96, 156, 250);
        public static readonly Color AccentDown = Color.FromArgb(46, 108, 214);
        public static readonly Color Success = Color.FromArgb(66, 211, 146);
        public static readonly Color Warning = Color.FromArgb(247, 190, 82);
        public static readonly Color Error = Color.FromArgb(247, 118, 118);
        public static readonly Color Track = Color.FromArgb(40, 45, 56);

        public static readonly string UiFont = "Microsoft YaHei UI";

        public static Font CreateFont(float size)
        {
            return new System.Drawing.Font(UiFont, size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static Font CreateFont(float size, FontStyle style)
        {
            return new System.Drawing.Font(UiFont, size, style, GraphicsUnit.Point);
        }

        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            if (diameter <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }

            var arc = new RectangleF(rect.X, rect.Y, diameter, diameter);
            path.AddArc(arc, 180, 90);
            arc.X = rect.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = rect.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = rect.X;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Button CreateButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                Font = CreateFont(9.5f),
                Height = 36,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand,
                TabStop = false,
                AutoSize = false
            };

            Size textSize = TextRenderer.MeasureText(text, button.Font);
            button.Width = textSize.Width + 34;

            if (primary)
            {
                button.BackColor = Accent;
                button.ForeColor = Color.White;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = AccentHover;
                button.FlatAppearance.MouseDownBackColor = AccentDown;
            }
            else
            {
                button.BackColor = Surface;
                button.ForeColor = Text;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = Border;
                button.FlatAppearance.MouseOverBackColor = SurfaceHover;
                button.FlatAppearance.MouseDownBackColor = Surface;
            }

            return button;
        }

        public static void EnableDarkTitleBar(IntPtr handle)
        {
            try
            {
                int enabled = 1;
                int result = Native.DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
                if (result != 0)
                {
                    Native.DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
                }
            }
            catch
            {
            }
        }
    }

    internal static class Native
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
    }

    /// <summary>
    /// 细长的进度条，跟随深色主题。
    /// </summary>
    internal sealed class FlatBar : Control
    {
        private double _value;

        public double Value
        {
            get { return _value; }
            set
            {
                double clamped = value < 0 ? 0 : (value > 1 ? 1 : value);
                if (Math.Abs(clamped - _value) < 0.0005)
                {
                    return;
                }

                _value = clamped;
                Invalidate();
            }
        }

        public FlatBar()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = Theme.Background;
            Height = 8;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float radius = Height / 2f;
            var trackRect = new RectangleF(0, 0, Width, Height);
            using (GraphicsPath track = Theme.RoundedRect(trackRect, radius))
            using (var brush = new SolidBrush(Theme.Track))
            {
                g.FillPath(brush, track);
            }

            if (_value <= 0)
            {
                return;
            }

            float filledWidth = Math.Max(Height, (float)(Width * _value));
            var fillRect = new RectangleF(0, 0, Math.Min(filledWidth, Width), Height);
            using (GraphicsPath fill = Theme.RoundedRect(fillRect, radius))
            using (var brush = new LinearGradientBrush(
                new RectangleF(0, 0, Math.Max(1, Width), Height),
                Theme.Accent,
                Color.FromArgb(139, 108, 247),
                LinearGradientMode.Horizontal))
            {
                g.FillPath(brush, fill);
            }
        }
    }

    /// <summary>
    /// 拖拽区域：虚线边框 + 提示文字，支持点击选择文件。
    /// </summary>
    internal sealed class DropZone : Panel
    {
        private bool _hot;
        private bool _dragging;
        private bool _busy;
        private readonly Font _titleFont = Theme.CreateFont(12.5f, FontStyle.Bold);
        private readonly Font _subtitleFont = Theme.CreateFont(9f);

        public event EventHandler BrowseRequested;
        public event EventHandler<FilesEventArgs> DropFiles;

        public bool Busy
        {
            get { return _busy; }
            set
            {
                if (_busy != value)
                {
                    _busy = value;
                    Invalidate();
                }
            }
        }

        public DropZone()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = Theme.Background;
            AllowDrop = true;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = g.DpiX / 96f;

            var bounds = new RectangleF(1.5f * scale, 1.5f * scale, Width - 3f * scale, Height - 3f * scale);
            float radius = 14f * scale;

            using (GraphicsPath path = Theme.RoundedRect(bounds, radius))
            {
                Color fill = _dragging
                    ? Color.FromArgb(28, Theme.Accent)
                    : (_hot ? Theme.SurfaceHover : Theme.Surface);

                using (var brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                }

                Color borderColor = _dragging || _hot ? Theme.Accent : Theme.Border;
                using (var pen = new Pen(borderColor, 1.3f * scale))
                {
                    pen.DashStyle = _dragging ? DashStyle.Solid : DashStyle.Dash;
                    pen.DashPattern = new float[] { 3f, 2.4f };
                    g.DrawPath(pen, path);
                }
            }

            float iconSize = 40f * scale;
            float iconTop = 24f * scale;
            var iconRect = new RectangleF((Width - iconSize) / 2f, iconTop, iconSize, iconSize);

            using (var iconBrush = new SolidBrush(Color.FromArgb(_dragging ? 60 : 34, Theme.Accent)))
            {
                g.FillEllipse(iconBrush, iconRect);
            }

            using (var pen = new Pen(Theme.Accent, 2.1f * scale))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = iconRect.X + iconRect.Width / 2f;
                float cy = iconRect.Y + iconRect.Height / 2f;
                float arm = 8f * scale;
                g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
                g.DrawLine(pen, cx, cy - arm, cx, cy + arm);
            }

            string title = _busy ? "正在处理，也可以继续拖入文件排队" : "拖入音视频文件，自动配对合成";
            string subtitle = _busy
                ? "完成后会自动处理队列中的下一个文件"
                : "支持无后缀 / 后缀不对的文件 · 完整视频可选轨/拆分 · 自动选最佳画质与音质";

            int titleTop = (int)(iconRect.Bottom + 10f * scale);
            Rectangle titleRect = new Rectangle(0, titleTop, Width, (int)(26f * scale));
            TextRenderer.DrawText(
                g,
                title,
                _titleFont,
                titleRect,
                _dragging ? Color.White : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            Rectangle subtitleRect = new Rectangle((int)(18f * scale), titleRect.Bottom + 2, Width - (int)(36f * scale), (int)(44f * scale));
            TextRenderer.DrawText(
                g,
                subtitle,
                _subtitleFont,
                subtitleRect,
                Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _titleFont.Dispose();
                _subtitleFont.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hot = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hot = false;
            _dragging = false;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            EventHandler handler = BrowseRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            if (drgevent.Data.GetDataPresent(DataFormats.FileDrop))
            {
                drgevent.Effect = DragDropEffects.Copy;
                _dragging = true;
                Invalidate();
            }
            else
            {
                drgevent.Effect = DragDropEffects.None;
            }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _dragging = false;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            base.OnDragDrop(drgevent);
            _dragging = false;
            Invalidate();

            string[] files = drgevent.Data.GetDataPresent(DataFormats.FileDrop)
                ? drgevent.Data.GetData(DataFormats.FileDrop) as string[]
                : null;

            if (files != null && files.Length > 0)
            {
                EventHandler<FilesEventArgs> handler = DropFiles;
                if (handler != null)
                {
                    handler(this, new FilesEventArgs(files));
                }
            }
        }
    }

    internal sealed class FilesEventArgs : EventArgs
    {
        public readonly string[] Files;

        public FilesEventArgs(string[] files)
        {
            Files = files;
        }
    }
}
