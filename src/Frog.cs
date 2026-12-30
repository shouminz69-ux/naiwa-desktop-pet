using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("奶蛙 · 鼠标跟随")]
[assembly: AssemblyDescription("本地桌面伙伴，视线跟随鼠标")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Gaze {
    internal static int Direction(double dx, double dy, int previous, double scale) {
        double near = scale * (previous < 0 ? 14 : 10);
        if (dx * dx + dy * dy < near * near) return -1;
        double a = (Math.Atan2(dx, -dy) * 180.0 / Math.PI + 360.0) % 360.0;
        if (previous >= 0 && Math.Abs((a - 22.5 * previous + 540.0) % 360.0 - 180.0) <= 13.5)
            return previous;
        return ((int)Math.Floor(a / 22.5 + .5)) % 16;
    }
    internal static int Next(int from, int target) {
        if (from < 0 || target < 0 || from == target) return target;
        int cw = (target - from + 16) % 16;
        if (cw == 8) return target;
        int step = Math.Abs(cw > 8 ? cw - 16 : cw) >= 5 ? 2 : 1;
        return (from + (cw <= 8 ? step : -step) + 16) % 16;
    }
}
sealed class Clip {
    internal readonly string Name;
    internal readonly int[] Frames, Times;
    internal Clip(string name, int row, int[] times, params int[] cols) {
        Name = name; Times = times; Frames = new int[times.Length];
        for (int i=0;i<times.Length;i++) Frames[i] = row*8 + (cols.Length==0 ? i : cols[i]);
    }
    internal int At(long ms) {
        for (int i=0;i<Times.Length;i++) { if (ms < Times[i]) return Frames[i]; ms -= Times[i]; }
        return -1;
    }
}
sealed class Frog : Form {
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct Blend { public byte op, flags, alpha, format; }
    [DllImport("user32.dll", SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,ref Point dst,ref Size size,IntPtr src,ref Point from,uint key,ref Blend blend,uint mode);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    const string PetName = "奶蛙 · 鼠标跟随";
    internal static readonly Clip[] Actions = {
        new Clip("捧肚大笑",11,new[]{130,140,220,190,130,250,175,230,155,195},7,2,3,4,2,5,4,6,2,7),
        new Clip("举手跳跃",4,new[]{145,125,215,125,210}),
        new Clip("笑着挥手",3,new[]{130,180,200,175,200,240},0,1,2,1,2,3),
        new Clip("抱头坐下",5,new[]{160,155,200,195,280,330,220,220}),
        new Clip("摊手歪头",6,new[]{140,160,190,255,255,185}),
        new Clip("挠头思考",7,new[]{230,210,280,230,310,185}),
        new Clip("探头检查",8,new[]{150,185,215,225,225,160})
    };
    readonly Bitmap[] frames = new Bitmap[96];
    readonly Dictionary<int,IntPtr> surfaces = new Dictionary<int,IntPtr>();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolStripMenuItem follow = new ToolStripMenuItem("视线跟随鼠标");
    readonly ToolStripMenuItem pin = new ToolStripMenuItem("始终置顶");
    readonly ToolStripMenuItem sizes = new ToolStripMenuItem("大小");
    readonly int[] zooms = {65,80,100,125,150,200};
    int zoom = 100, direction = -1, aim = -1, lastFrame = -1, speedFrame;
    long clipStart, dragStart, nextGaze, lastMove;
    bool down, dragging, shown, menuOpen, resizing, disposed;
    Point press, origin, lastDrag;
    Point lastPoint = new Point(Int32.MinValue,Int32.MinValue);
    Clip clip;
    internal int LastFrame { get { return lastFrame; } }
    internal Point Eyes { get { return new Point(Left + Width/2,Top + (int)Math.Round(Height*57.0/208)); } }
    internal bool HasFrame(int key) {return frames[key]!=null;}
    protected override bool ShowWithoutActivation {get {return true;}}
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle |= 0x00080000 | 0x00000080; return p; }
    }
    internal Frog() {
        Text=PetName; FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.Manual;
        TopMost=true; Cursor=Cursors.Hand; MaximizeBox=MinimizeBox=false;
        ReadFrames("current.png",false); ReadFrames("previous.png",true);
        BuildMenu();
        var area=Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        Bounds = new Rectangle(area.Right-350,area.Bottom-245,192,208);
        timer.Tick+=delegate { TickAt(System.Windows.Forms.Cursor.Position, clock.ElapsedMilliseconds); };
        timer.Interval=20;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
    }
    void ReadFrames(string name,bool previous) {
        using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var sheet=new Bitmap(data)) {
            int[] counts={6,8,8,4,5,8,6,6,6,8,8};
            for(int r=0;r<11;r++) {
                if(previous && r!=5) continue;
                for(int c=0;c<counts[r];c++)
                    frames[(previous?11:r)*8+c]=sheet.Clone(new Rectangle(c*192,r*208,192,208),PixelFormat.Format32bppArgb);
            }
        }
    }
    void BuildMenu() {
        menu.Font=SystemFonts.MenuFont; menu.ShowImageMargin=false; menu.ShowCheckMargin=true;
        follow.CheckOnClick=true; follow.Checked=true; follow.CheckedChanged+=delegate { ResetGaze(); };
        menu.Items.Add(follow);
        var actionMenu=new ToolStripMenuItem("播放动作");
        for(int i=0;i<Actions.Length;i++) {
            var act=Actions[i];
            var item=actionMenu.DropDownItems.Add(act.Name);
            item.Click+=delegate { Play(act); };
        }
        menu.Items.Add(actionMenu);
        menu.Items.Add(new ToolStripSeparator());
        foreach(int percent in zooms) {
            var sizeItem=new ToolStripMenuItem(percent+"%"){Checked=percent==zoom,Tag=percent};
            sizeItem.Click+=delegate { zoom=(int)sizeItem.Tag; ResizePet(false);
                foreach(ToolStripMenuItem other in sizes.DropDownItems) other.Checked=(int)other.Tag==zoom;
            };
            sizes.DropDownItems.Add(sizeItem);
        }
        menu.Items.Add(sizes);
        pin.CheckOnClick=true; pin.Checked=true; pin.CheckedChanged+=delegate {TopMost=pin.Checked;};
        menu.Items.Add(pin);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出奶蛙",null,delegate { Close(); });
        menu.Opening+=delegate {menuOpen=true;};
        menu.Closed+=delegate {menuOpen=false;lastPoint=new Point(Int32.MinValue,Int32.MinValue);};
    }
    protected override void OnShown(EventArgs e) {
        base.OnShown(e); shown=true; ResizePet(true);
        TickAt(System.Windows.Forms.Cursor.Position,clock.ElapsedMilliseconds); timer.Start();
    }
    void DisplayChanged(object sender,EventArgs args) {
        if(shown && IsHandleCreated && !IsDisposed) BeginInvoke((MethodInvoker)delegate {ResizePet(false);});
    }
    void ResetGaze() {
        lastPoint=new Point(Int32.MinValue,Int32.MinValue); aim=direction=-1; nextGaze=0;
    }
    internal void ResizePet(bool initial) {
        if(!shown||resizing||disposed)return;
        resizing=true;
        try {
            Rectangle a=Screen.FromRectangle(Bounds).WorkingArea;
            double factor=1;
            try {factor=Math.Max(96u,GetDpiForWindow(Handle))/96.0;} catch(EntryPointNotFoundException) {}
            double z=Math.Min(zoom*.01*factor,Math.Min(a.Width/192.0,a.Height/208.0));
            int w=(int)Math.Round(192*z), h=(int)Math.Round(208*z);
            int left=Left+(Width-w)/2, top=Bottom-h;
            if(initial) { left=a.Right-w-(int)Math.Round(160*factor); top=a.Bottom-h-12; }
            Bounds=new Rectangle(Math.Max(a.Left,Math.Min(left,a.Right-w)),Math.Max(a.Top,Math.Min(top,a.Bottom-h)),w,h);
            int cur=lastFrame; FlushSurfaces(); ResetGaze(); Present(cur<0 ? 0 : cur);
        } finally {resizing=false;}
    }
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        if(m.Msg==0x02E0 && shown && !resizing && !disposed && !down)
            BeginInvoke((MethodInvoker)delegate {ResizePet(false);});
    }
    void FlushSurfaces() {
        foreach(IntPtr b in surfaces.Values) DeleteObject(b);
        surfaces.Clear(); lastFrame=-1;
    }
    IntPtr Sprite(int key) {
        IntPtr b;
        if (surfaces.TryGetValue(key,out b)) return b;
        using(Bitmap image=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb)) {
            using(Graphics g=Graphics.FromImage(image)) {
                g.CompositingMode=CompositingMode.SourceCopy;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(frames[key],new Rectangle(0,0,Width,Height),0,0,192,208,GraphicsUnit.Pixel);
            }
            b=image.GetHbitmap(Color.FromArgb(0,0,0,0));
        }
        surfaces.Add(key,b);return b;
    }
    void Present(int key) {
        if(key==lastFrame || disposed)return;
        IntPtr bitmap=Sprite(key);
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero), old=SelectObject(dc,bitmap);
        try {
            Point dst=Location, from=Point.Empty; Size size=Size;
            Blend alpha=new Blend{alpha=255,format=1};
            if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref dst,ref size,dc,ref from,0,ref alpha,2))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            lastFrame=key;
        } finally { SelectObject(dc,old);DeleteDC(dc); }
    }
    internal void Play(Clip action) {
        clip=action;clipStart=clock.ElapsedMilliseconds;
        timer.Interval=20; ResetGaze();
    }
    internal void TickAt(Point p,long ms) {
        if(disposed||menuOpen)return;
        if(dragging) {
            Present(speedFrame+(int)((ms-dragStart)/105%8));
            return;
        }
        if(clip!=null) {
            int key=clip.At(ms-clipStart);
            if(key>=0){Present(key);return;}
            clip=null;ResetGaze();
        }
        if(p!=lastPoint){
            Point eye=Eyes;lastMove=ms;
            aim=follow.Checked?Gaze.Direction(p.X-eye.X,p.Y-eye.Y,aim,Height/208.0):-1;
            lastPoint=p;
        }
        if(direction!=aim && ms>=nextGaze) {direction=Gaze.Next(direction,aim);nextGaze=ms+18;}
        if(direction>=0) Present(72+direction);
        else {
            long t=ms%5350;
            Present(t<1990?0:t<2670?1:t<2740?2:t<2850?3:t<2980?4:t<3980?5:0);
        }
        int interval=ms-lastMove>850 && aim==direction ? 42 : 20;
        if(timer.Interval!=interval)timer.Interval=interval;
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left)return;
        press=lastDrag=System.Windows.Forms.Cursor.Position;origin=Location;down=true;dragging=false;Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(!down)return;
        Point now=System.Windows.Forms.Cursor.Position;
        int dx=now.X-press.X,dy=now.Y-press.Y;
        if(!dragging) {
            if(Math.Abs(dx)<5&&Math.Abs(dy)<5)return;
            dragging=true;clip=null;dragStart=clock.ElapsedMilliseconds;
            speedFrame=dx<0?16:8;timer.Interval=20;
        }
        if(Math.Abs(now.X-lastDrag.X)>2) speedFrame=now.X<lastDrag.X?16:8;
        lastDrag=now; Location=new Point(origin.X+dx,origin.Y+dy);
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if(e.Button==MouseButtons.Right) {menu.Show(System.Windows.Forms.Cursor.Position);return;}
        if(!down||e.Button!=MouseButtons.Left)return;
        bool didDrag=dragging; down=false;dragging=false;Capture=false;
        if(didDrag)ResizePet(false);
        else Play(Actions[0]);
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!Capture && down){down=false;dragging=false;ResetGaze();}
    }
    protected override void Dispose(bool disposing) {
        if(disposing&&!disposed) {
            disposed=true;shown=false;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            timer.Dispose(); menu.Dispose(); FlushSurfaces();
            foreach(Bitmap frame in frames)if(frame!=null)frame.Dispose();
        }
        base.Dispose(disposing);
    }
    [STAThread] static void Main() {
        bool first;
        using(var once=new Mutex(true,@"Local\NaiwaDesktopPet",out first)) {
            if(!first) { MessageBox.Show("奶蛙跟随版已经在桌面上了。右键点击奶蛙可以选择动作或退出。",PetName);return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var frog=new Frog())Application.Run(frog);
        }
    }
}
