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
        public static readonly Color Background = Color.FromArgb(241, 246, 252);
        public static readonly Color Surface = Color.White;
        public static readonly Color Input = Color.White;
        public static readonly Color Border = Color.FromArgb(226, 232, 240);
        public static readonly Color Text = Color.FromArgb(20, 35, 61);
        public static readonly Color Muted = Color.FromArgb(80, 104, 133);
        public static readonly Color Accent = Color.FromArgb(34, 99, 236);
        public static readonly Color Danger = Color.FromArgb(220, 38, 38);

        // Acrylic-style palette: soft gradient backdrop with frosted white cards.
        public static readonly Color BackdropTop = Color.FromArgb(220, 235, 255);
        public static readonly Color BackdropBottom = Color.FromArgb(245, 250, 255);
        public static readonly Color BackdropTopStrong = Color.FromArgb(221, 235, 255);
        public static readonly Color BackdropBottomStrong = Color.FromArgb(225, 242, 255);
        public static readonly Color CardTopStrong = Color.FromArgb(247, 252, 255);
        public static readonly Color CardBorderStrong = Color.FromArgb(190, 213, 241);
        public static readonly Color ChromeStrong = Color.FromArgb(232, 241, 255);
        public static bool StrongGlass;
        public static readonly Color CardTop = Color.FromArgb(253, 254, 255);
        public static readonly Color CardBottom = Color.FromArgb(253, 254, 255);
        public static readonly Color CardBorder = Color.FromArgb(226, 234, 245);
        public static readonly Color Chrome = Color.FromArgb(255, 255, 255);
        public static readonly Color ChromeBorder = Color.FromArgb(224, 234, 246);
        public static readonly Color NavActive = Color.FromArgb(213, 230, 255);
        public static readonly Color NavActiveStrong = Color.FromArgb(199, 221, 255);
        public static readonly Color ButtonFace = Color.FromArgb(235, 242, 253);
        public static readonly Color ButtonBorder = Color.FromArgb(218, 230, 244);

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
            }
            else if (root is Label label)
            {
                if (label.ForeColor != Danger) label.ForeColor = Text;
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
                textBox.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (root is ComboBox combo)
            {
                combo.BackColor = Input;
                combo.ForeColor = Text;
            }
            else if (root is Button button)
            {
                button.BackColor = Color.FromArgb(241, 245, 249);
                button.ForeColor = Text;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Border;
            }
            else if (root is Panel panel && panel.BackColor != Color.Transparent)
            {
                panel.BackColor = Surface;
            }

            foreach (Control child in root.Controls) Apply(child);
        }
    }
}
