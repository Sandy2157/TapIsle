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
            int radius = Theme.StrongGlass ? Math.Max(Radius, Font.Height) : Radius;
            using (var path = RoundRect(rect, radius))
            using (var pen = new Pen(BorderColor, 1f))
            {
                var g=e.Graphics;
                if (Theme.StrongGlass)
                {
                    // Coordinates follow the panel, including when a transparent child repaints a slice.
                    using (var wash = new LinearGradientBrush(rect, FillTop, FillBottom, 28f))
                    using (var light = new LinearGradientBrush(rect, Color.FromArgb(238, Color.White),
                        Color.FromArgb(75, Color.White), 74f))
                    using (var rim = new Pen(light, 4f) {Alignment=PenAlignment.Inset})
                    {
                        wash.InterpolationColors=new ColorBlend {
                            Positions=new[]{0f,.29f,.55f,.86f,1f},
                            Colors=new[]{FillTop,Color.FromArgb(255,255,254),Color.FromArgb(248,252,251),
                                FillBottom,Color.FromArgb(252,245,248)}
                        };
                        g.FillPath(wash,path);
                        g.DrawPath(rim,path);
                    }
                }
                else using(var brush=new SolidBrush(FillTop)) g.FillPath(brush,path);
                g.DrawPath(pen,path);
                using (var highlight = new Pen(Color.FromArgb(170, 255, 255, 255), 1f))
                    g.DrawLine(highlight, rect.Left + radius, rect.Top + 1, rect.Right - radius, rect.Top + 1);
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
