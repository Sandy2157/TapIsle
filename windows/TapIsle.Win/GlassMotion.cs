using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TapIsle
{
    // One UI clock for moving controls. Sleeping controls don't keep a timer or a window alive.
    internal sealed class GlassSpring
    {
        private static readonly Timer clock = new Timer { Interval = 15 };
        private static readonly List<GlassSpring> active = new List<GlassSpring>();
        private readonly Control owner;
        private readonly Action repaint;
        private readonly float rate;
        private readonly bool lightweight;
        private bool CanMove => Enabled || (lightweight && !SystemInformation.HighContrast && SystemInformation.IsMenuAnimationEnabled);
        private long stamp;
        private float velocity;
        public float Value { get; private set; }
        public float Goal { get; private set; }
        public bool Moving => stamp != 0;
        public static bool Enabled => Theme.StrongGlass && !SystemInformation.HighContrast &&
            SystemInformation.IsMenuAnimationEnabled;

        static GlassSpring()
        {
            clock.Tick += (s,e) => {
                long now = Stopwatch.GetTimestamp();
                for(int i=active.Count-1;i>=0;i--) active[i].Advance(now);
                if(active.Count==0) clock.Stop();
            };
        }

        public GlassSpring(Control owner, float rate, Action repaint=null, bool lightweight=false)
        {
            this.owner=owner;
            this.rate=rate;
            this.lightweight=lightweight;
            this.repaint=repaint ?? owner.Invalidate;
        }

        public void Snap(float target)
        {
            Goal=Value=target;
            velocity=0;
            if(Moving) { active.Remove(this); stamp=0; }
        }

        public void To(float target)
        {
            if(!owner.IsHandleCreated || !owner.Visible || !CanMove){
                Snap(target);
                return;
            }
            if(target==Goal)return;
            Goal=target;
            if(!Moving){
                stamp=Stopwatch.GetTimestamp();
                active.Add(this);
                clock.Start();
            }
        }

        // Exact damped spring solution. Retarget from the current velocity on rapid clicks.
        private void Advance(long now)
        {
            if(owner.IsDisposed || !owner.IsHandleCreated || !owner.Visible || !CanMove){
                Snap(Goal);
                return;
            }
            double dt=(now-stamp)/(double)Stopwatch.Frequency;
            stamp=now;
            double decay=rate*.76, frequency=rate*.65;
            double phase=frequency*dt;
            double fall=Math.Exp(-decay*dt), c=fall*Math.Cos(phase), s=fall*Math.Sin(phase);
            double delta=Value-Goal, b=(velocity+decay*delta)/frequency;
            double next=c*delta+s*b;
            velocity=(float)(frequency*(b*c-delta*s)-decay*next);
            Value=Goal+(float)next;
            if(Math.Abs(next)<.001 && Math.Abs(velocity)<.04)Snap(Goal);
            repaint();
        }
    }

    internal sealed partial class MainForm
    {
        private sealed class RowSwitch
        {
            private object current;
            private GlassSpring thumb;
            public void Start(Control list,object item,bool on)
            {
                if(!GlassSpring.Enabled || !list.Visible)return;
                if(thumb==null)thumb=new GlassSpring(list,28,()=>
                    list.Invalidate(new Rectangle(0,0,list.Font.Height*6,list.Height)));
                if(current!=item || !thumb.Moving)thumb.Snap(on?0:1);
                current=item;
                thumb.To(on?1:0);
            }
            public float Position(object item,bool on)
            {
                return current==item && thumb!=null && thumb.Moving ? thumb.Value : on?1:0;
            }
        }

        private readonly RowSwitch hotkeySwitch=new RowSwitch(), ruleSwitch=new RowSwitch();

        private static void DrawGlassToggle(Graphics g,Rectangle track,float progress,bool muted)
        {
            int h=track.Height;
            float t=Math.Max(0,Math.Min(1,progress));
            var off=Color.FromArgb(190,201,200);
            Color tint=Theme.Mix(off,muted?InactiveInk:Color.FromArgb(2,122,106),t);
            using(var path=RoundedPath(track,h/2))Theme.PaintLens(g,track,path,tint,true,t,.18f);
            float stretch=h*.75f*t*(1-t);
            float x=track.X+2+(track.Width-h)*progress-stretch/2;
            var knob=new RectangleF(x,track.Y+2,h-4+stretch,h-4);
            using(var shadow=new SolidBrush(Color.FromArgb(52,29,82,74)))
                g.FillEllipse(shadow,knob.X,knob.Y+1,knob.Width,knob.Height);
            g.FillEllipse(Brushes.White,knob);
        }

        // The four buttons remain keyboard and accessibility targets. During motion one
        // buffered surface draws their contents and the entire lens, including the gaps.
        private sealed class GlassSidebar : Panel
        {
            private sealed class MotionLayer : Control
            {
                private readonly GlassSidebar rail;
                public MotionLayer(GlassSidebar rail)
                {
                    this.rail=rail;
                    SetStyle(ControlStyles.Selectable,false);
                    SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint |
                        ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer,true);
                    Visible=false;
                    TabStop=false;
                }
                protected override void WndProc(ref Message m)
                {
                    if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;} // HTTRANSPARENT
                    base.WndProc(ref m);
                }
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;
                    g.Clear(rail.BackColor);
                    Rectangle lens=rail.Lens(g,0,Top);
                    if(rail.sliding && !lens.IsEmpty)
                        rail.preview=rail.NearestButton(Top+lens.Top+lens.Height*.5f);
                    foreach(Control c in rail.Controls) {
                        if(!(c is SoftButton b) || !b.Visible)continue;
                        var box=b.Bounds;
                        box.Offset(0,-Top);
                        box.Inflate(-1,-1);
                        bool hot=rail.sliding ? b==rail.preview : b==rail.selected;
                        b.PaintContent(g,box,hot ? Theme.Accent : Theme.Muted);
                    }
                }
            }

            private readonly GlassSpring position,tail,pressure,edge;
            private readonly MotionLayer layer;
            private Control selected;
            private SoftButton preview;
            private bool tracking, sliding;
            private Point anchor;
            private float focus=.5f;
            private int first,last;
            public GlassSidebar()
            {
                DoubleBuffered=true;
                position=new GlassSpring(this,64,Frame,true);
                tail=new GlassSpring(this,32,Frame,true);
                pressure=new GlassSpring(this,29,Frame,true);
                edge=new GlassSpring(this,52,Frame,true);
                layer=new MotionLayer(this);
                Controls.Add(layer);
            }
            private void MeasureRail()
            {
                first=last=selected.Top;
                foreach(Control c in Controls)if(c is SoftButton && c.Visible && c.Enabled){
                    first=Math.Min(first,c.Top);
                    last=Math.Max(last,c.Top);
                }
                layer.SetBounds(0,first-4,Width,last-first+selected.Height+8);
            }
            private void Frame()
            {
                if(IsDisposed || selected==null)return;
                if(sliding || position.Moving || tail.Moving || pressure.Moving || edge.Moving) {
                    if(!layer.Visible){
                        MeasureRail();
                        layer.BringToFront();
                        layer.Visible=true;
                    }
                    layer.Invalidate();
                } else {
                    layer.Visible=false;
                    Invalidate(layer.Bounds,true);
                }
            }
            public void Press(SoftButton button,Point point)
            {
                if(selected==null || tracking)return;
                anchor=point;
                MeasureRail();
                tracking=true;
                preview=button;
                Capture=true;
                if(!Capture)Cancel();
            }
            private void Track(Point point)
            {
                if(!sliding && Math.Abs(point.Y-anchor.Y)<SystemInformation.DragSize.Height/2)return;
                if(!sliding){
                    if(!layer.Visible)Snap(selected.Top);
                    preview=selected as SoftButton;
                    sliding=true;
                }
                int y=Math.Max(first,Math.Min(last,point.Y-selected.Height/2));
                focus=Math.Min(.94f,Math.Max(.06f,(point.X-selected.Left)/(float)selected.Width));
                position.To(y);
                tail.To(y);
                edge.To((float)Math.Tanh((point.Y-selected.Height*.5f-y)/(selected.Height*.7f)));
                pressure.To(1);
                Frame();
            }
            private SoftButton NearestButton(float center)
            {
                SoftButton nearest=null;
                float distance=float.MaxValue;
                foreach(Control c in Controls){
                    if(!(c is SoftButton button) || !button.Visible || !button.Enabled)continue;
                    float d=Math.Abs(button.Top+button.Height*.5f-center);
                    if(d<distance || (d==distance && button==preview)){
                        nearest=button;
                        distance=d;
                    }
                }
                return nearest;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if(tracking)Track(e.Location);
            }
            private void Cancel()
            {
                tracking=sliding=false;
                preview=null;
                position.To(selected.Top);
                tail.To(selected.Top);
                pressure.To(0);
                edge.To(0);
                Frame();
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if(!Capture && tracking)Cancel();
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if(tracking && e.Button==MouseButtons.Left){
                    // Commit the last painted lens, even if capture took the cursor outside
                    // the rail. A late mouse-up must not retarget an unseen spring frame.
                    var target=preview;
                    bool commit=target!=null && target.Visible && target.Enabled &&
                        (sliding || target.Bounds.Contains(e.Location));
                    tracking=false;
                    Capture=false;
                    try { if(commit)target.PerformClick(); }
                    finally { Cancel(); }
                }
                base.OnMouseUp(e);
            }
            private void Snap(int y)
            {
                position.Snap(y);
                tail.Snap(y);
                pressure.Snap(0);
                edge.Snap(0);
            }
            public void Follow(Control item,bool animate)
            {
                if(selected==item && !animate && layer.Visible)return;
                if(selected==null || (!sliding && (!animate || !Theme.StrongGlass)))Snap(item.Top);
                else {
                    if(!layer.Visible)Snap(selected.Top);
                    position.To(item.Top);
                    tail.To(item.Top);
                }
                selected=item;
                Frame();
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Lens(e.Graphics,0,0);
            }
            private static GraphicsPath Capsule(Rectangle box,float bend,float squeeze)
            {
                float radius=Math.Min(box.Width,box.Height)*.5f;
                float upper=Math.Min(box.Width*.5f,radius*(1+.22f*bend+.38f*Math.Min(0,squeeze)));
                float lower=Math.Min(box.Width*.5f,radius*(1-.22f*bend-.38f*Math.Max(0,squeeze)));
                float l=box.Left,r=box.Right,t=box.Top,b=box.Bottom,cy=(t+b)*.5f;
                var path=new GraphicsPath();
                path.AddLine(l+upper,t,r-upper,t);
                path.AddBezier(r-upper,t,r-.42f*upper,t,r,t+.45f*radius,r,cy);
                path.AddBezier(r,cy,r,b-.45f*radius,r-.42f*lower,b,r-lower,b);
                path.AddLine(r-lower,b,l+lower,b);
                path.AddBezier(l+lower,b,l+.42f*lower,b,l,b-.45f*radius,l,cy);
                path.AddBezier(l,cy,l,t+.45f*radius,l+.42f*upper,t,l+upper,t);
                path.CloseFigure();
                return path;
            }
            public Rectangle Lens(Graphics g,int left,int top)
            {
                if(selected==null || !selected.Visible || (!Theme.StrongGlass && !layer.Visible))return Rectangle.Empty;
                int h=selected.Height;
                float pressed=Math.Min(1,Math.Max(0,pressure.Value));
                float head=layer.Visible ? position.Value : selected.Top;
                // Keep the leading edge close to the pointer without jumping the trailing edge.
                head+=(position.Goal-head)*.33f*pressed;
                float squeeze=Math.Max(-1,Math.Min(1,edge.Value));
                float bend=layer.Visible ? (float)Math.Tanh((tail.Value-head)/(h*.65f)) : 0;
                float pull=bend*(1-Math.Abs(squeeze));
                int stretch=(int)Math.Round(h*(.54f*Math.Abs(pull)-.14f*Math.Abs(squeeze)));
                int inset=2+(int)Math.Round(h*(.13f*Math.Abs(pull)-.06f*Math.Abs(squeeze)));
                float y=head+pull*h*.22f-stretch*.5f;
                if(layer.Visible)y=Math.Max(first,Math.Min(last-stretch,y));
                var box=new Rectangle(selected.Left-left+inset,(int)Math.Round(y)-top+2,selected.Width-2*inset,h-4+stretch);
                if(box.Width<4 || box.Height<4 || !g.IsVisible(box))return Rectangle.Empty;
                var state=g.Save();
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var path=Capsule(box,pull,squeeze)){
                    var fill=Theme.Mix(Theme.NavActive,Theme.NavActiveStrong,pressed);
                    Theme.PaintLens(g,box,path,fill,false,.5f+(focus-.5f)*pressed,
                        Math.Min(1,pressed*.55f+Math.Abs(pull)*.44f));
                    if(pressed>.01f && !SystemInformation.HighContrast) {
                        float cx=box.Left+focus*box.Width,cy=box.Top+box.Height*(.44f-pull*.18f+squeeze*.1f);
                        float radius=h*.65f;
                        g.SetClip(path,CombineMode.Intersect);
                        using(var halo=new GraphicsPath()){
                            halo.AddEllipse(cx-radius,cy-radius,2*radius,2*radius);
                            using(var light=new PathGradientBrush(halo)){
                                light.CenterColor=Color.FromArgb((int)(233*pressed),Color.White);
                                light.SurroundColors=new[]{Color.FromArgb(0,Color.White)};
                                g.FillPath(light,halo);
                            }
                        }
                        using(var rim=new Pen(Color.FromArgb((int)(170*pressed),Color.White),1.4f))
                            g.DrawArc(rim,cx-h*.39f,cy-h*.36f,h*.78f,h*.78f,202,92);
                    }
                }
                g.Restore(state);
                return box;
            }
        }
    }
}
