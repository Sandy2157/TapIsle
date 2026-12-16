using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TapIsle
{
    internal sealed class GlassPanel : Panel
    {
        public int Radius { get; set; } = 14;
        public Color FillTop { get; set; } = Theme.CardTop;
        public Color FillBottom { get; set; } = Theme.CardTop;
        public Color BorderColor { get; set; } = Theme.CardBorder;

        public GlassPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Padding = new Padding(18);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Draw the corners into the double buffer instead of changing HWND
            // regions on every layout pass.
            e.Graphics.Clear(Theme.StrongGlass ? Theme.BackdropTopStrong : Theme.Background);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 4 || Height <= 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = RoundRect(rect, Radius))
            using (Brush brush = Theme.StrongGlass
                ? (Brush)new LinearGradientBrush(new Rectangle(0, 0, 1, 720), FillTop, FillBottom, 90f) { WrapMode = WrapMode.TileFlipY }
                : new SolidBrush(FillTop))
            using (var pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(brush, path);
                if (Theme.StrongGlass)
                {
                    using (var light = new LinearGradientBrush(new Rectangle(0, 0, 1152, 720), Color.FromArgb(162, 255, 255, 255),
                        Color.FromArgb(0, 255, 255, 255), 18f))
                    {
                        light.WrapMode = WrapMode.TileFlipXY;
                        light.Blend = new Blend { Positions = new[] {0f, .38f, .65f, 1f}, Factors = new[] {.08f, .98f, .65f, 1f} };
                        e.Graphics.FillPath(light, path);
                    }
                    using (var rim = new Pen(Color.FromArgb(220, 255, 255, 255), 3))
                        e.Graphics.DrawPath(rim, path);
                }
                e.Graphics.DrawPath(pen, path);
                // subtle frosted highlight along the top edge
                using (var highlight = new Pen(Color.FromArgb(170, 255, 255, 255), 1f))
                    e.Graphics.DrawLine(highlight, rect.Left + Radius, rect.Top + 1, rect.Right - Radius, rect.Top + 1);
            }
        }

        private static GraphicsPath RoundRect(Rectangle bounds, int radius)
        {
            int d = Math.Min(Math.Min(bounds.Width, bounds.Height), Math.Max(2, radius * 2));
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
