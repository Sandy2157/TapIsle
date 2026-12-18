using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TapIsle
{
    internal static class Theme
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string appName, string idList);

        public static void DarkenScrollbars(Control root)
        {
            if (root == null) return;
            // Light theme uses the native scrollbar colours; no dark theme override.
            foreach (Control child in root.Controls) DarkenScrollbars(child);
        }
        public static Color Background => StrongGlass ? Color.FromArgb(246, 247, 247) : Color.FromArgb(241, 246, 252);
        public static Color Surface => StrongGlass ? Color.FromArgb(254, 254, 253) : Color.White;
        public static Color Input => StrongGlass ? Color.FromArgb(255, 255, 255) : Color.White;
        public static Color Border => StrongGlass ? Color.FromArgb(210, 219, 216) : Color.FromArgb(226, 232, 240);
        public static Color Text => StrongGlass ? Color.FromArgb(29, 42, 43) : Color.FromArgb(20, 35, 61);
        public static Color Muted => StrongGlass ? Color.FromArgb(82, 99, 98) : Color.FromArgb(80, 104, 133);
        public static Color Accent => StrongGlass ? Color.FromArgb(0, 116, 102) : Color.FromArgb(34, 99, 236);
        public static readonly Color Danger = Color.FromArgb(220, 38, 38);

        // Warm frosted surfaces and a restrained evergreen accent in enhanced mode.
        public static readonly Color BackdropTop = Color.FromArgb(220, 235, 255);
        public static readonly Color BackdropBottom = Color.FromArgb(245, 250, 255);
        public static readonly Color BackdropTopStrong = Color.FromArgb(237, 243, 240);
        public static readonly Color CardBottomStrong = Color.FromArgb(228, 250, 243);
        public static readonly Color CardTopStrong = Color.FromArgb(255, 252, 244);
        public static readonly Color CardBorderStrong = Color.FromArgb(210, 222, 216);
        public static readonly Color ChromeStrong = Color.FromArgb(252, 253, 252);
        public static bool StrongGlass;
        public static readonly Color CardTop = Color.FromArgb(253, 254, 255);
        public static readonly Color CardBottom = Color.FromArgb(253, 254, 255);
        public static Color CardBorder => StrongGlass ? Color.FromArgb(218, 226, 222) : Color.FromArgb(226, 234, 245);
        public static readonly Color Chrome = Color.FromArgb(255, 255, 255);
        public static Color ChromeBorder => StrongGlass ? Color.FromArgb(228, 235, 231) : Color.FromArgb(224, 234, 246);
        public static Color NavActive => StrongGlass ? Color.FromArgb(178, 241, 222) : Color.FromArgb(213, 230, 255);
        public static Color NavActiveStrong => StrongGlass ? Color.FromArgb(159, 235, 214) : Color.FromArgb(199, 221, 255);
        public static Color ButtonFace => StrongGlass ? Color.FromArgb(235, 242, 240) : Color.FromArgb(235, 242, 253);
        public static Color ButtonBorder => StrongGlass ? Color.FromArgb(204, 220, 213) : Color.FromArgb(218, 230, 244);

        public static Color Mix(Color a, Color b, float t)
        {
            t=Math.Max(0,Math.Min(1,t));
            return Color.FromArgb((int)(a.R+(b.R-a.R)*t+.5f),(int)(a.G+(b.G-a.G)*t+.5f),
                (int)(a.B+(b.B-a.B)*t+.5f));
        }

        public static void PaintLens(Graphics g, Rectangle bounds, GraphicsPath path, Color fill,
            bool tinted=false, float focus=.5f, float glint=0)
        {
            var top=Mix(fill,Color.White,tinted?.32f:.78f);
            var bottom=Mix(fill,Color.White,tinted?.04f:.15f);
            using(var wash=new LinearGradientBrush(bounds,top,bottom,82f))
            using(var rim=new LinearGradientBrush(bounds,Color.White,Color.FromArgb(100,Color.White),65f))
            using(var edge=new Pen(rim,2.5f){Alignment=PenAlignment.Inset})
            using(var outline=new Pen(Color.FromArgb(tinted?47:34,49,92,80)))
            {
                wash.InterpolationColors=new ColorBlend {
                    Positions=new[]{0f,.48f,.8f,1f},
                    Colors=new[]{top,fill,bottom,Mix(bottom,Color.White,.35f)}
                };
                g.FillPath(wash,path);
                if(glint>.002f)
                {
                    float center=Math.Max(.04f,Math.Min(.96f,focus));
                    var clear=Color.FromArgb(0,Color.White);
                    using(var gleam=new LinearGradientBrush(bounds,clear,Color.White,12f)){
                        gleam.InterpolationColors=new ColorBlend {
                            Positions=new[]{0f,center,1f},
                            Colors=new[]{clear,Color.FromArgb((int)(Math.Min(1,glint)*143),Color.White),clear}
                        };
                        g.FillPath(gleam,path);
                    }
                }
                g.DrawPath(edge,path);
                g.DrawPath(outline,path);
            }
        }

        public static void PaintBackdrop(Graphics g, Rectangle bounds)
        {
            if (bounds.IsEmpty) return;
            g.Clear(StrongGlass ? BackdropTopStrong : Background);
        }

        public static void Apply(Control root)
        {
            if (root == null) return;
            if (root is Form form)
            {
                form.BackColor = Background;
                form.ForeColor = Text;
                form.ShowIcon = false;
                form.HandleCreated += (sender,args) => AcrylicEffects.ApplyChrome(form,StrongGlass);
                if (form.IsHandleCreated) AcrylicEffects.ApplyChrome(form,StrongGlass);
            }
            else if (root is Label label)
            {
                if (label.ForeColor == SystemColors.ControlText) label.ForeColor = Text;
            }
            else if (root is CheckBox check)
            {
                check.ForeColor = Text;
                check.BackColor = Color.Transparent;
            }
            else if (root is TextBox textBox)
            {
                textBox.BackColor = Input;
                textBox.ForeColor = Text;
                if (!textBox.ReadOnly) textBox.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (root is ListView view)
            {
                view.BackColor = Surface;
                view.ForeColor = Text;
                view.BorderStyle = BorderStyle.FixedSingle;
                view.GridLines = false;
            }
            else if (root is ListBox list)
            {
                list.BackColor = Surface;
                list.ForeColor = Text;
                list.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (root is ComboBox combo)
            {
                combo.BackColor = Input;
                combo.ForeColor = Text;
            }
            else if (root is Button button)
            {
                bool primary = button.BackColor == Accent ||
                    (button.FindForm()?.AcceptButton == button && button.DialogResult != DialogResult.Cancel);
                bool danger = button.ForeColor == Danger;
                button.BackColor = primary ? Accent : danger ? Mix(Surface,Danger,.08f) : ButtonFace;
                button.ForeColor = primary ? Color.White : danger ? Danger : button.ForeColor == Accent ? Accent : Text;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Dark(Accent,.08f) : danger ? Mix(Surface,Danger,.15f) : NavActive;
                button.Cursor = Cursors.Hand;
            }
            else if (root is Panel panel && panel.BackColor != Color.Transparent)
            {
                panel.BackColor = Surface;
            }

            foreach (Control child in root.Controls) Apply(child);
        }
    }
}
