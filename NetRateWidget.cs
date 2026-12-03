using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace NetRateWidget {
    struct Counts {
        public readonly long Down, Up;
        public Counts(long down, long up) { Down = down; Up = up; }
    }

    sealed class Meter {
        Dictionary<string, Counts> previous = new Dictionary<string, Counts>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        double last;
        public int AdapterCount { get { return previous.Count; } }
        public static Counts Rate(Dictionary<string, Counts> old, Dictionary<string, Counts> now, double sec) {
            if (sec <= 0 || sec > 10) return new Counts();
            double down = 0, up = 0;
            foreach (var item in now) {
                Counts before;
                if (!old.TryGetValue(item.Key, out before)) continue;
                if (item.Value.Down >= before.Down) down += item.Value.Down - before.Down;
                if (item.Value.Up >= before.Up) up += item.Value.Up - before.Up;
            }
            return new Counts((long)(down / sec), (long)(up / sec));
        }
        public Counts Tick() {
            var next = new Dictionary<string, Counts>();
            try {
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()) {
                    try {
                        if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                        var type = adapter.NetworkInterfaceType;
                        if (type != NetworkInterfaceType.Ethernet && type != NetworkInterfaceType.Wireless80211 &&
                            type != NetworkInterfaceType.GigabitEthernet && type != NetworkInterfaceType.FastEthernetFx &&
                            type != NetworkInterfaceType.FastEthernetT && type != NetworkInterfaceType.Wman &&
                            type != NetworkInterfaceType.Wwanpp && type != NetworkInterfaceType.Wwanpp2) continue;
                        string d = adapter.Description;
                        string[] virtualNames = { "virtual", "hyper-v", "vmware", "virtualbox", "wintun", "wireguard", "tap-windows", "loopback", "tailscale", "zerotier" };
                        if (Array.Exists(virtualNames, term => d.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        var stat = adapter.GetIPStatistics();
                        next[adapter.Id] = new Counts(stat.BytesReceived, stat.BytesSent);
                    } catch (NetworkInformationException) {}
                }
            } catch (NetworkInformationException) {}
            double now = clock.Elapsed.TotalSeconds;
            var result = Rate(previous, next, now - last);
            previous = next; last = now;
            return result;
        }
        public static string Format(long rate) {
            double n = rate;
            string[] units = {"B/s", "KB/s", "MB/s"};
            int i = 0;
            while (n >= 1000 && i < units.Length - 1) { n /= 1000; i++; }
            if(i == 1 && n >= 999.95) n = 999.9;
            return n.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[i];
        }
    }

    static class Startup {
        static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "NetRateWidget.lnk");
        public static bool Enabled { get { return File.Exists(FilePath); } }
        public static void Toggle() {
            if (Enabled) { File.Delete(FilePath); return; }
            object shell = null, link = null;
            try {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[]{ FilePath });
                var t = link.GetType();
                string exe = Assembly.GetExecutingAssembly().Location;
                t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[]{exe});
                t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[]{Path.GetDirectoryName(exe)});
                t.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[]{"实时网速小挂件"});
                t.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            } finally {
                if (link != null) Marshal.FinalReleaseComObject(link);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    static class Glyph {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        public static string Short(long bytes) {
            const string units="BKM";
            long value=Math.Max(0,bytes); int index=0;
            while(value>=1000 && index+1<units.Length) { value/=1000; index++; }
            return value.ToString(CultureInfo.InvariantCulture)+units[index];
        }
        public static int Theme() {
            if(Forms.SystemInformation.HighContrast) return 2;
            try {
                object value=Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme",1);
                return value is int && (int)value==0 ? 1 : 0;
            } catch { return 0; }
        }
        static readonly Gdi.Color[] Light = {
            Gdi.Color.FromArgb(52,66,85), Gdi.Color.FromArgb(7,87,161), Gdi.Color.FromArgb(105,28,159)
        };
        static readonly Gdi.Color[] Dark = {
            Gdi.Color.FromArgb(201,210,223), Gdi.Color.FromArgb(115,186,255), Gdi.Color.FromArgb(221,162,255)
        };
        internal static Gdi.Color ColorFor(char unit,int theme) {
            int index=unit=='B'?0:(unit=='K'?1:2);
            return theme==2?Gdi.SystemColors.WindowText:(theme==1?Dark[index]:Light[index]);
        }
        // Build digit outlines once. Every digit uses the same baseline and cell.
        sealed class DigitAtlas {
            internal readonly Gdi.Drawing2D.GraphicsPath[] Paths=new Gdi.Drawing2D.GraphicsPath[10];
            internal readonly Gdi.RectangleF[] Bounds=new Gdi.RectangleF[10];
            internal readonly float MinY, MaxY, Width;
            static Gdi.FontFamily PickFont() {
                try {return new Gdi.FontFamily("Segoe UI Semibold");}
                catch(ArgumentException){return new Gdi.FontFamily("Segoe UI");}
            }
            internal DigitAtlas() {
                float top=float.PositiveInfinity, bottom=float.NegativeInfinity, width=0;
                using(var font=PickFont())
                for(int i=0;i<10;i++) {
                    var p=new Gdi.Drawing2D.GraphicsPath();
                    p.AddString(i.ToString(CultureInfo.InvariantCulture),font,(int)Gdi.FontStyle.Regular,32,
                        new Gdi.PointF(0,0),Gdi.StringFormat.GenericTypographic);
                    Paths[i]=p; var b=Bounds[i]=p.GetBounds();
                    top=Math.Min(top,b.Top); bottom=Math.Max(bottom,b.Bottom); width=Math.Max(width,b.Width);
                }
                MinY=top; MaxY=bottom; Width=width;
            }
        }
        static readonly DigitAtlas Digits=new DigitAtlas();
        static void Number(Gdi.Graphics g,string value,Gdi.Color color) {
            // Use exactly the same size for all normal one- to three-digit speeds.
            // Exceptionally large MB/s values keep all digits and fit the available width.
            float cell=value.Length<=3?10.4f:30f/value.Length;
            float xScale=(cell-0.45f)/Digits.Width, yScale=18.5f/(Digits.MaxY-Digits.MinY);
            if(value.Length>3) yScale*=Math.Max(0.6f,cell/10f);
            float y=14.65f-(Digits.MaxY+Digits.MinY)*0.5f*yScale;
            float x=16-value.Length*cell*0.5f+cell*0.5f;
            using(var brush=new Gdi.SolidBrush(color))
            for(int i=0;i<value.Length;i++) {
                int digit=value[i]-'0';
                var bounds=Digits.Bounds[digit];
                var state=g.Save();
                g.TranslateTransform(x+i*cell-(bounds.X+bounds.Width*0.5f)*xScale,y);
                g.ScaleTransform(xScale,yScale);
                g.FillPath(brush,Digits.Paths[digit]);
                g.Restore(state);
            }
        }
        public static string InkRows(string label,int size) {
            using (var bmp=Draw(label,size,0)) {
                int top=size,bottom=-1;
                for(int y=0;y<size;y++) for(int x=0;x<size;x++) {
                    if(bmp.GetPixel(x,y).A<80) continue;
                    top=Math.Min(top,y); bottom=Math.Max(bottom,y);
                }
                return top.ToString()+":"+bottom.ToString();
            }
        }
        public static Gdi.Bitmap Draw(string label,int side,int theme) {
            var b=new Gdi.Bitmap(side,side,Gdi.Imaging.PixelFormat.Format32bppArgb);
            using(var g=Gdi.Graphics.FromImage(b))
            {
                g.SmoothingMode=Gdi.Drawing2D.SmoothingMode.AntiAlias;
                g.ScaleTransform(side/32f,side/32f);
                Number(g,label.Substring(0,label.Length-1),ColorFor(label[label.Length-1],theme));
            }
            return b;
        }
        public static Gdi.Icon Icon(string text,int side,int theme) {
            using(var b=Draw(text,side,theme)) {
                IntPtr h=b.GetHicon();
                try { using(var wrap=Gdi.Icon.FromHandle(h)) return (Gdi.Icon)wrap.Clone(); }
                finally {DestroyIcon(h);}
            }
        }
        public static void Preview(string output) {
            using(var sheet=new Gdi.Bitmap(480,180))
            using(var g=Gdi.Graphics.FromImage(sheet))
            using(var light=new Gdi.SolidBrush(Gdi.Color.FromArgb(209,233,239)))
            using(var dark=new Gdi.SolidBrush(Gdi.Color.FromArgb(31,36,43))) {
                g.FillRectangle(light,0,0,480,90);
                g.FillRectangle(dark,0,90,480,90);
                string[] samples={"7K","99K","268K","3M","48M","125M"};
                for(int t=0;t<2;t++)
                for(int i=0;i<samples.Length;i++) {
                    using(var b=Draw(samples[i],24,t)) g.DrawImageUnscaled(b,28+i*80,10+t*90);
                    using(var b=Draw(samples[i],16,t)) g.DrawImageUnscaled(b,32+i*80,51+t*90);
                }
                sheet.Save(output,Gdi.Imaging.ImageFormat.Png);
            }
        }
    }

    sealed class TrayApp : Forms.ApplicationContext {
        readonly Meter meter = new Meter();
        readonly Forms.Timer timer = new Forms.Timer{Interval=1000};
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        readonly Forms.ToolStripMenuItem boot = new Forms.ToolStripMenuItem("登录时自动启动");
        readonly string report;
        Gdi.Icon current;
        string last;
        int ticks, lastTheme=-1, lastSize;
        public TrayApp(string reportFile) {
            report=reportFile;
            menu.Opening += delegate { boot.Checked=Startup.Enabled; };
            boot.Click += delegate {
                try { Startup.Toggle(); }
                catch (Exception) {
                    Forms.MessageBox.Show("未能修改自动启动，请检查启动文件夹的访问权限。","下载速度",
                        Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
                }
                boot.Checked=Startup.Enabled;
            };
            menu.Items.Add(boot);
            var legend=new Forms.ToolStripMenuItem("颜色对应的单位");
            legend.DropDownItems.Add("石板灰：B/s");
            legend.DropDownItems.Add("蓝色：KB/s");
            legend.DropDownItems.Add("紫色：MB/s");
            menu.Items.Add(legend);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(new Forms.ToolStripMenuItem("退出",null,delegate { ExitThread(); }));
            tray.ContextMenuStrip=menu;
            Paint(0);
            tray.Visible=true;
            meter.Tick();
            timer.Tick += delegate {
                long download = meter.Tick().Down;
                Paint(download);
                if(report!=null && ++ticks==3) {
                    File.WriteAllText(report, "updates="+ticks+"; adapters="+meter.AdapterCount+
                        "; label="+last+"; tooltip="+tray.Text+"; windowCount="+Forms.Application.OpenForms.Count+
                        "; size="+lastSize+"; theme="+lastTheme+"; registered="+Registered());
                }
            };
            timer.Start();
        }
        [StructLayout(LayoutKind.Sequential)] struct NotifyIdentity { public int Size; public IntPtr Handle; public int Id; public Guid Guid; }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
        [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NotifyIdentity ident,out Rect rect);
        string Registered() {
            try {
                const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
                var w = (Forms.NativeWindow)tray.GetType().GetField("window",flags).GetValue(tray);
                int id=(int)tray.GetType().GetField("id",flags).GetValue(tray);
                var ident=new NotifyIdentity{Size=Marshal.SizeOf(typeof(NotifyIdentity)),Handle=w.Handle,Id=id};
                Rect rect; int hr=Shell_NotifyIconGetRect(ref ident,out rect);
                return hr==0 ? "true:"+rect.Left+","+rect.Top+","+(rect.Right-rect.Left)+"x"+(rect.Bottom-rect.Top) : "0x"+hr.ToString("X8");
            } catch { return "unavailable"; }
        }
        void Paint(long rate) {
            string next=Glyph.Short(rate);
            int theme=Glyph.Theme();
            int side=Math.Max(16,Math.Min(64,Forms.SystemInformation.SmallIconSize.Width));
            if(next!=last || theme!=lastTheme || side!=lastSize) {
                Gdi.Icon icon=Glyph.Icon(next,side,theme);
                tray.Icon=icon;
                if(current!=null) current.Dispose();
                current=icon; last=next; lastTheme=theme; lastSize=side;
            }
            string tip="实时网速 · 下载 "+Meter.Format(rate);
            if(tray.Text!=tip) tray.Text=tip;
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                timer.Stop(); timer.Dispose(); tray.Visible=false; tray.Dispose(); menu.Dispose();
                if(current!=null) current.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    static class Program {
        static int Tests() {
            var a = new Dictionary<string,Counts>{{"one",new Counts(100,200)},{"two",new Counts(100,100)},{"gone",new Counts(1,1)}};
            var b = new Dictionary<string,Counts>{{"one",new Counts(2100,1200)},{"two",new Counts(1,0)},{"new",new Counts(1000000,1000000)}};
            Counts r=Meter.Rate(a,b,2);
            if(r.Down!=1000 || Meter.Rate(a,b,12).Down!=0 || Meter.Rate(a,b,0).Down!=0 ||
                Meter.Format(1)!="1 B/s" || Meter.Format(1260000)!="1.3 MB/s" ||
                Glyph.Short(0)!="0B" || Glyph.Short(999) !="999B" || Glyph.Short(1000)!="1K" ||
                Glyph.Short(999999)!="999K" || Glyph.Short(1000000)!="1M" || Glyph.Short(1000000000)!="1000M" || Meter.Format(999999)!="999.9 KB/s" || Meter.Format(1000000)!="1.0 MB/s") return 1;
            foreach(int pixels in new[]{16,20,24,32})
                foreach(string digit in new[]{"0","1","7","8","9"}) {
                    string a1=Glyph.InkRows(digit+"K",pixels);
                    if(a1!=Glyph.InkRows(digit+digit+"K",pixels) || a1!=Glyph.InkRows(digit+digit+digit+"K",pixels)) return 3;
                }
            using(var bitmap=Glyph.Draw("999K",24,0))
            using(var icon=Glyph.Icon("12M",24,1)) {
                if(bitmap.Width!=24 || icon.Width!=24 || bitmap.GetPixel(0,0).A!=0 || bitmap.GetPixel(23,23).A!=0) return 2;
            }
            return 0;
        }
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] static int Main(string[] args) {
            SetProcessDPIAware();
            if(args.Length==2 && args[0]=="--preview"){Glyph.Preview(args[1]);return 0;}
            if (args.Length == 1 && args[0] == "--test") return Tests();
            string report=args.Length==2 && args[0]=="--report"?args[1]:null;
            using(var mutex=new Mutex(false,@"Local\NetRateWidget-09D5A4E3")) {
                bool owned;
                try { owned=mutex.WaitOne(0,false); } catch(AbandonedMutexException) { owned=true; }
                if(!owned) return 0;
                try {
                    Forms.Application.EnableVisualStyles();
                    Forms.Application.SetCompatibleTextRenderingDefault(false);
                    using(var tray=new TrayApp(report)) Forms.Application.Run(tray);
                    return 0;
                } finally {mutex.ReleaseMutex();}
            }
        }
    }
}