using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PenChannelProbe;

// A foreground-only Win32 receiver independent of Inkboard and WPF.
// No global hook, input injection, device identifiers, text or pen positions in the log.
internal sealed class Probe : Form, IMessageFilter
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public uint Type, Id, Frame, Flags;
        public nint Device, Target;
        public Point Pixel, Metric, PixelRaw, MetricRaw;
        public uint Time, History, Input, KeyStates;
        public ulong PerformanceCount;
        public int ButtonChange;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PenInfo
    {
        public PointerInfo Pointer;
        public uint Flags, Mask, Pressure, Rotation;
        public int TiltX, TiltY;
    }
    [DllImport("user32.dll")]
    private static extern bool GetPointerPenInfo(uint id, out PenInfo pen);
    [DllImport("user32.dll")]
    private static extern bool GetPointerType(uint id, out uint type);

    private sealed class Counts
    {
        public int Press9, Press10, Press13, Press14, Release9, Release10, Release13, Release14, Other, Side, Tool, Right, Middle;
        public string Last = "等待动作";
        public override string ToString() =>
            $"F13={Press13}/{Release13} F14={Press14}/{Release14} F9={Press9}/{Release9} F10={Press10}/{Release10} other={Other} barrel={Side} tool={Tool} right={Right} middle={Middle} latest={Last}";
    }

    private readonly Counts[] _phases = [new(), new(), new()];
    private int _phase, _touches, _pressures, _max, _mouse, _lostFocus;
    private uint _flags;
    private readonly bool _test;
    private readonly bool _check = Environment.GetCommandLineArgs().Contains("--compare");
    private readonly bool _burst = Environment.GetCommandLineArgs().Contains("--burst");
    private readonly long?[] _lastDown = new long?[2];
    private readonly double?[] _interval = new double?[2];
    private readonly int[] _repeats = new int[2];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<string> _events = [];
    private readonly string _file;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private bool _saved = true, _dirty = true;

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var test = args.Contains("--self-test");
        using var view = new Probe(test);
        if (test && view._burst)
        {
            for (int i=0; i<6; i++)
                foreach (int key in new[] { 0x78, 0x79 })
                {
                    view.KeyPacket(key,true,false);
                    view.KeyPacket(key,true,true);
                    view.KeyPacket(key,false,true);
                }
            view.KeyPacket(0x41,true,false);
            using var snapshot = new Bitmap(view.Width,view.Height);
            view.DrawToBitmap(snapshot,new Rectangle(Point.Empty,snapshot.Size));
            snapshot.Save(Path.Combine(AppContext.BaseDirectory,"burst-test.png"));
            return view._phases[0] is { Press9:6, Release9:6, Press10:6, Release10:6, Other:0 } &&
                view._repeats.All(n=>n==6) && view._interval.All(d=>d.HasValue) ? 0 : 1;
        }
        if (test)
        {
            view.Choose(1);
            view.KeyPacket(0x7c,true,false);
            view.KeyPacket(0x7c,true,true);
            view.KeyPacket(0x7c,false,false);
            view.Choose(2);
            view.KeyPacket(0x7d,true,false);
            view.KeyPacket(0x7d,false,false);
            view.KeyPacket(0x41,true,false);
            view.KeyPacket(0x78,true,false);
            view.KeyPacket(0x78,true,true);
            view.KeyPacket(0x78,false,false);
            view.KeyPacket(0x79,true,false);
            view.KeyPacket(0x79,false,false);
            using var preview = new Bitmap(view.Width,view.Height);
            view.DrawToBitmap(preview, new Rectangle(Point.Empty,preview.Size));
            preview.Save(Path.Combine(AppContext.BaseDirectory, "self-test.png"));
            return view._phases[1] is {Press13:1, Release13:1, Press14:0} &&
                view._phases[2] is {Press14:1, Release14:1, Press13:0, Other:1, Press9:1, Press10:1, Release9:1, Release10:1} ? 0 : 1;
        }
        Application.AddMessageFilter(view);
        try { Application.Run(view); }
        finally { Application.RemoveMessageFilter(view); }
        return 0;
    }

    private Probe(bool test)
    {
        _test = test;
        Text = _burst ? "Inkboard  ·  Windows 连续手势直测" :
            _check ? "Inkboard  ·  普通功能键对照" : "Inkboard  ·  Windows 手势直测";
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        ResizeRedraw=true;
        BackColor=Color.FromArgb(245,248,251);
        var a=Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1200,800);
        ClientSize = new Size(Math.Min(880, a.Width-46), Math.Min(486,a.Height-85));
        MinimumSize = new Size(610,365);
        MaximizeBox=false;
        _file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio","PenTrial",$"Windows手势-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.txt");
        _timer.Tick += (_,_) => { if(_dirty) Save(); };
        Shown += (_,_) => { _timer.Start(); Note(_burst?"burst F9 F10":_check?"compare F9 F10":"test F13 F14"); Save(); };
        Activated += (_,_) => { Note("focused"); Invalidate(); };
        Deactivate += (_,_) => { _lostFocus++; Note("inactive"); Invalidate(); };
        FormClosed += (_,_) => { _timer.Stop(); Note("closed"); Save(); _timer.Dispose(); };
    }

    private void Note(string value)
    {
        if (_events.Count < 512) _events.Add($"{_clock.Elapsed.TotalSeconds:F3}s group={_phase} {value}");
        _dirty=true;
    }

    private void Save()
    {
        if (_test) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllLines(_file, new[] {
                _burst ? "Windows foreground burst. F9/F10 counts = down/up. No group selection." :
                    "Windows foreground test. Function key counts = down/up. Groups selected manually.",
                $"penDown={_touches} pressureSamples={_pressures} maxPressure={_max} left={_mouse} focusLoss={_lostFocus}",
            }.Concat(_burst ? new[] { $"total={_phases[0]}", $"repeats F9={_repeats[0]} F10={_repeats[1]}" } :
                new[] { $"before={_phases[0]}",$"doubleTap={_phases[1]}",$"squeeze={_phases[2]}" }).Concat(_events));
            _dirty=false;
        }
        catch(Exception e) when(e is UnauthorizedAccessException or IOException) { _saved=false; Invalidate(); }
    }

    private void Choose(int phase)
    {
        _phase=phase;
        Note("selected");
        Invalidate();
    }

    // Keyboard messages for this form only. Unknown characters and their scan codes are never retained.
    public bool PreFilterMessage(ref Message m)
    {
        if (m.HWnd != Handle || ActiveForm != this || m.Msg is not (0x100 or 0x101 or 0x104 or 0x105)) return false;
        var key=(int)m.WParam;
        KeyPacket(key,m.Msg is 0x100 or 0x104,(m.LParam.ToInt64() & (1L<<30))!=0);
        return key is 0x78 or 0x79 or 0x7c or 0x7d;
    }
    private void KeyPacket(int key, bool down, bool repeat)
    {
        if (_burst)
        {
            if (key is not (0x78 or 0x79)) return;
            int index = key - 0x78;
            if (down && repeat)
            {
                _repeats[index]++;
                _dirty = true;
                Invalidate();
                return;
            }
            if (down)
            {
                var now = Stopwatch.GetTimestamp();
                if (_lastDown[index] is long last)
                    _interval[index] = Stopwatch.GetElapsedTime(last,now).TotalMilliseconds;
                _lastDown[index] = now;
            }
        }
        if (down && repeat) return;
        var c=_phases[_phase];
        var name=key is >=0x70 and <=0x87 ? "F"+(key-0x6f) :
            key is 0x10 or 0x11 or 0x12 or 0x5b or 0x5c ? "修饰键" : "其它键";
        if(key==0x7c){if(down)c.Press13++;else c.Release13++;}
        else if(key==0x7d){if(down)c.Press14++;else c.Release14++;}
        else if(key==0x78){if(down)c.Press9++;else c.Release9++;}
        else if(key==0x79){if(down)c.Press10++;else c.Release10++;}
        else if(down)c.Other++;
        c.Last=name+(down?" 按下":" 松开");
        Note(c.Last);
        Invalidate();
    }

    private Rectangle PanelArea(int i)
    {
        int w=(ClientSize.Width-64)/2;
        int y=ClientSize.Height*27/100;
        return new Rectangle(24+(i-1)*(w+16),y,w,ClientSize.Height*53/100);
    }
    private Rectangle Done => new(ClientSize.Width-166,ClientSize.Height-65,140,46);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Left)
        {
            _mouse++;
            if (Done.Contains(e.Location)) { Close(); return; }
            if (_burst) return;
            if (_check && e.Y>ClientSize.Height*.8) Choose(0);
            for (int i=1;i<=2;i++) if(PanelArea(i).Contains(e.Location)) Choose(i);
        }
        else if(e.Button is MouseButtons.Right or MouseButtons.Middle)
        {
            var c=_phases[_phase];
            if(e.Button==MouseButtons.Right)c.Right++;else c.Middle++;
            c.Last=e.Button==MouseButtons.Right?"鼠标右键":"鼠标中键";
            Note(c.Last);
        }
        _dirty=true;
        Invalidate();
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg is 0x245 or 0x246 or 0x247 or 0x249 or 0x24a)
        {
            uint id=(uint)m.WParam.ToInt64() & 0xffff;
            if (GetPointerType(id,out uint type) && type==3 && GetPointerPenInfo(id,out var pen))
            {
                if (m.Msg==0x246) { _touches++; Note("pen down"); Invalidate(); }
                if ((pen.Mask&1)!=0 && (pen.Pointer.Flags&4)!=0)
                {
                    _pressures++;
                    _max=Math.Max(_max,(int)pen.Pressure);
                    _dirty=true;
                }
                if ((_flags^pen.Flags)!=0)
                {
                    var c=_phases[_phase];
                    if((pen.Flags&~_flags&1)!=0)c.Side++;
                    if(((_flags^pen.Flags)&6)!=0)c.Tool++;
                    c.Last=$"笔状态 {pen.Flags}";
                    Note(c.Last);
                    Invalidate();
                }
                _flags=m.Msg==0x24a?0:pen.Flags;
            }
        }
        base.WndProc(ref m); // allow Windows pointer-to-mouse promotion for standard tap navigation
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var h=ClientSize.Height;
        var w=ClientSize.Width;
        float scale=Math.Min(w/860f,h/470f);
        var dark=Color.FromArgb(27,42,58);
        var mute=Color.FromArgb(70,88,109);
        var accent=Color.FromArgb(10,105,85);
        void Label(string text,int x,int y,int width,float size,Color color,bool bold=false)
        {
            using var font=new Font("Microsoft YaHei UI",size*scale,bold ? FontStyle.Bold:FontStyle.Regular, GraphicsUnit.Pixel);
            TextRenderer.DrawText(e.Graphics,text,font,new Rectangle(x,y,width,(int)(size*scale*1.9)),color,
                TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis);
        }
        Label(_burst ? "Windows 连续手势直测" : _check ? "普通功能键对照" : "Windows 手势直测",24,(int)(h*.045),w-250,28,dark,true);
        Label(ActiveForm==this||_test?"●  正在接收":"○  点此窗口激活",w-201,(int)(h*.06),178,18,accent,true);
        Label(_burst ? "不用点框。按平时的速度连续双击笔身 4 次，再轻捏 4 次，看每侧有没有收到 4 次。" :
            _check ? "先在下方空白处用串流键盘按一个键作对照。再用笔点左框双击，点右框轻捏。" : "用笔点左框后双击笔身，再点右框后轻捏。每次动作后等一秒，最后点「完成」。",24,(int)(h*.16),w-46,18,mute);
        for(int i=1;i<=2;i++)
        {
            var area=PanelArea(i);
            e.Graphics.FillRectangle(Brushes.White,area);
            using var edge=new Pen(_phase==i?accent:Color.FromArgb(203,215,222),_phase==i?3:1);
            e.Graphics.DrawRectangle(edge,area);
            var c=_phases[i];
            int x=area.X+18, y=area.Y, l=area.Width-34;
            if (_burst)
            {
                var counts = _phases[0];
                int press = i==1 ? counts.Press9 : counts.Press10;
                int release = i==1 ? counts.Release9 : counts.Release10;
                string gap = _interval[i-1] is double ms ? $"最近两次间隔   {ms:F0} 毫秒" : "等待两次独立按下";
                Label(i==1 ? "双击笔身    ·    F9" : "轻捏    ·    F10",x,y+(int)(area.Height*.08),l,22,accent,true);
                Label($"收到 {press} 次", x,y+(int)(area.Height*.27),l,34,dark,true);
                Label($"松开 {release} 次    ·    自动重复 {_repeats[i-1]} 次",x,y+(int)(area.Height*.57),l,18,mute);
                Label(gap,x,y+(int)(area.Height*.75),l,18,mute);
                continue;
            }
            Label(i==1?(_check ? "1   双击笔身    ·    F9" : "1   双击笔身    ·    F13"):(_check ? "2   轻捏    ·    F10" : "2   轻捏    ·    F14"),x,y+(int)(area.Height*.08),l,22,accent,true);
            Label(_check ? $"F9   {c.Press9} 次      F10   {c.Press10} 次" : $"F13   {c.Press13} 次      F14   {c.Press14} 次",x,y+(int)(area.Height*.31),l,27,dark,true);
            Label($"其他键 {c.Other}    侧键 {c.Side}    工具变化 {c.Tool}",x,y+(int)(area.Height*.56),l,18,mute);
            Label(_phase==i ? "●  "+c.Last : c.Last,x,y+(int)(area.Height*.76),l,18,_phase==i?accent:mute);
        }
        Label(_saved ? (_burst ? $"仅当前窗口   ·   失去前台 {_lostFocus} 次   ·   间隔不等于传输延迟" :
            _check ? $"键盘对照   {_phases[0].Last}    ·    笔接触 {_touches} 次    ·    不保存文字" : $"仅本窗口  ·  笔接触 {_touches} 次  ·  本机保存计数，不记录输入文字") : "保存失败，请保留当前窗口",24,h-55,w-210,16,mute);
        using var action=new SolidBrush(accent);
        e.Graphics.FillRectangle(action,Done);
        Label("完  成",Done.Left+43,Done.Top+10,92,19,Color.White,true);
    }
}
