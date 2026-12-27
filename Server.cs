using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Rotator {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public short spec, driver, size, extra;
        public int fields, x, y, orientation, fixedOutput;
        public short color, duplex, yres, tt, collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
        public short logPixels;
        public int bits, width, height, flags, frequency, icm, intent, media, dither, r1, r2, panW, panH;
    }

    [DllImport("user32.dll")]
    static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll")]
    static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr wnd, int flags, IntPtr param);

    public static void Set(Screen screen, bool portrait) {
        if (screen.Primary) return;
        DEVMODE dm = new DEVMODE();
        dm.size = (short)Marshal.SizeOf(typeof(DEVMODE));
        if (!EnumDisplaySettings(screen.DeviceName, -1, ref dm)) return;
        if ((dm.height > dm.width) == portrait) return;
        int w = dm.width;
        dm.width = dm.height;
        dm.height = w;
        dm.orientation = portrait ? 1 : 0;
        dm.fields = 0x80 | 0x80000 | 0x100000;
        ChangeDisplaySettingsEx(screen.DeviceName, ref dm, IntPtr.Zero, 1, IntPtr.Zero);
    }
}

class Toggle : CheckBox {
    public Toggle() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false;
    }
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int h = Height - 3, w = Width - 3, d = h - 8;
        Color blue = Color.FromArgb(0, 103, 192);
        using (GraphicsPath p = new GraphicsPath()) {
            p.AddArc(1, 1, h, h, 90, 180);
            p.AddArc(1 + w - h, 1, h, h, 270, 180);
            p.CloseFigure();
            if (Checked) using (Brush b = new SolidBrush(blue)) g.FillPath(b, p);
            using (Pen pen = new Pen(Checked ? blue : Color.Gray, 1.5f)) g.DrawPath(pen, p);
        }
        g.FillEllipse(Checked ? Brushes.White : Brushes.Gray, Checked ? w - d - 3 : 5, 5, d, d);
    }
}

class Ret0 : Form {
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppKey = @"Software\ret0";
    static readonly string Dir = Path.Combine(Path.GetTempPath(), "ret0");

    float f;
    Color back, fore;
    Panel home, devices, settings;
    ListBox list = new ListBox();
    Button toggle = new Button();
    NotifyIcon tray = new NotifyIcon();
    TcpListener server;
    TcpClient client;
    object gate = new object();
    volatile int session;
    bool running;
    bool quitting;
    volatile bool showCursor;

    Ret0() {
        object theme = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        bool dark = theme is int && (int)theme == 0;
        back = dark ? Color.FromArgb(32, 32, 32) : Color.White;
        fore = dark ? Color.White : Color.Black;
        object saved = Registry.GetValue(@"HKEY_CURRENT_USER\" + AppKey, "cursor", 1);
        showCursor = !(saved is int) || (int)saved == 1;
        using (Graphics g = CreateGraphics())
            f = Math.Min(g.DpiX / 96f, (Screen.PrimaryScreen.WorkingArea.Height - 60) / 600f);

        AutoScaleMode = AutoScaleMode.None;
        Text = "ret0";
        ClientSize = R(0, 0, 360, 600).Size;
        BackColor = back;
        ForeColor = fore;
        Font = F(14);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        home = Page("ret0", "Telefonunuz ikinci ekranınız.", false);
        devices = Page("Cihazlar", "Bağlantı durumu", true);
        settings = Page("Ayarlar", "ret0 tercihleri", true);

        Tile("cihazlar.png", 15, delegate { Display(devices); });
        Tile("ayarlar.png", 130, delegate { Display(settings); });
        Tile("kaldir.png", 245, delegate { Uninstall(); });

        toggle.Bounds = R(20, 110, 320, 44);
        toggle.FlatStyle = FlatStyle.Flat;
        toggle.Text = "Başlat";
        toggle.Click += delegate { if (running) StopServer(); else StartServer(); };
        list.IntegralHeight = false;
        list.HorizontalScrollbar = true;
        list.Bounds = R(20, 170, 320, 410);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.BackColor = back;
        list.ForeColor = fore;
        devices.Controls.Add(toggle);
        devices.Controls.Add(list);

        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            Setting("Windows ile başlat", 130, k != null && k.GetValue("ret0") != null, SetAutoRun);
        Setting("Fare imlecini göster", 180, showCursor, delegate(bool on) {
            showCursor = on;
            Registry.SetValue(@"HKEY_CURRENT_USER\" + AppKey, "cursor", on ? 1 : 0);
        });

        tray.Icon = SystemIcons.Application;
        tray.Text = "ret0";
        tray.Visible = true;
        tray.DoubleClick += delegate { Restore(); };
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Aç", null, delegate { Restore(); });
        menu.Items.Add("Çıkış", null, delegate { quitting = true; Close(); });
        tray.ContextMenuStrip = menu;

        Display(home);
        Shown += delegate { StartServer(); };
        FormClosing += delegate(object s, FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing && !quitting) {
                e.Cancel = true;
                Hide();
                return;
            }
            StopServer();
            tray.Visible = false;
        };
    }

    void Restore() {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    Rectangle R(int x, int y, int w, int h) {
        return new Rectangle((int)(x * f), (int)(y * f), (int)(w * f), (int)(h * f));
    }

    Font F(float px) {
        return new Font("Segoe UI", px * f, GraphicsUnit.Pixel);
    }

    Panel Page(string title, string info, bool hasBack) {
        Panel p = new Panel();
        p.Bounds = R(0, 0, 360, 600);
        Label t = new Label();
        t.Text = title;
        t.Font = F(38);
        t.Bounds = R(14, 12, 250, 58);
        Label i = new Label();
        i.Text = info;
        i.Font = F(12);
        i.Bounds = R(20, 72, 320, 22);
        p.Controls.Add(t);
        p.Controls.Add(i);
        if (hasBack) {
            Button b = new Button();
            b.Text = "Geri";
            b.FlatStyle = FlatStyle.Flat;
            b.Bounds = R(270, 26, 70, 32);
            b.Click += delegate { Display(home); };
            p.Controls.Add(b);
        }
        Controls.Add(p);
        return p;
    }

    void Display(Panel page) {
        home.Visible = page == home;
        devices.Visible = page == devices;
        settings.Visible = page == settings;
    }

    void Tile(string file, int x, EventHandler click) {
        PictureBox box = new PictureBox();
        box.Image = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream(file));
        box.SizeMode = PictureBoxSizeMode.Zoom;
        box.Bounds = R(x, 425, 100, 160);
        box.Cursor = Cursors.Hand;
        box.Click += click;
        home.Controls.Add(box);
    }

    void Setting(string name, int y, bool value, Action<bool> changed) {
        Label l = new Label();
        l.Text = name;
        l.Bounds = R(20, y, 250, 24);
        Toggle t = new Toggle();
        t.Bounds = R(296, y, 44, 22);
        t.Checked = value;
        t.CheckedChanged += delegate { changed(t.Checked); };
        settings.Controls.Add(l);
        settings.Controls.Add(t);
    }

    static void SetAutoRun(bool on) {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (on) k.SetValue("ret0", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("ret0", false);
        }
    }

    static void ExtractAdb() {
        Directory.CreateDirectory(Dir);
        Assembly a = Assembly.GetExecutingAssembly();
        foreach (string name in a.GetManifestResourceNames()) {
            if (name.EndsWith(".png")) continue;
            string path = Path.Combine(Dir, name);
            using (Stream s = a.GetManifestResourceStream(name)) {
                if (File.Exists(path) && new FileInfo(path).Length == s.Length) continue;
                using (FileStream o = File.Create(path)) s.CopyTo(o);
            }
        }
    }

    static string Adb(string args, bool read) {
        ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Dir, "adb.exe"), args);
        i.UseShellExecute = false;
        i.CreateNoWindow = true;
        i.RedirectStandardOutput = read;
        using (Process p = Process.Start(i)) {
            string output = read ? p.StandardOutput.ReadToEnd() : "";
            p.WaitForExit(10000);
            return output;
        }
    }

    void Usb(int id) {
        string last = "";
        while (id == session) {
            try {
                lock (gate) {
                    if (id != session) return;
                    Adb("start-server", false);
                    string d = Adb("devices", true);
                    bool ok = d.Contains("\tdevice");
                    if (ok) Adb("reverse tcp:5000 tcp:5000", false);
                    string state = ok ? "Telefon USB ile bağlı"
                        : d.Contains("\tunauthorized") ? "Telefonda USB izni verin"
                        : "Telefon bulunamadı";
                    if (state != last) Write(last = state);
                }
            } catch (Exception e) { Write("ADB hatası: " + e.Message); }
            Thread.Sleep(2000);
        }
    }

    void Write(string text) {
        try {
            BeginInvoke((Action)delegate {
                list.Items.Add(text);
                list.TopIndex = list.Items.Count - 1;
            });
        } catch (InvalidOperationException) { }
    }

    void StartServer() {
        try {
            ExtractAdb();
            server = new TcpListener(IPAddress.Loopback, 5000);
            server.Start();
        } catch (Exception e) {
            Write("Hata: " + e.Message);
            return;
        }
        running = true;
        toggle.Text = "Durdur";
        if (Screen.AllScreens.Length < 2) Write("İkinci ekran yok, ana ekran yansıtılıyor");
        int id = ++session;
        TcpListener l = server;
        Thread a = new Thread(delegate() { Usb(id); });
        Thread b = new Thread(delegate() { Serve(l, id); });
        a.IsBackground = b.IsBackground = true;
        a.Start();
        b.Start();
    }

    void StopServer() {
        if (!running) return;
        running = false;
        session++;
        server.Stop();
        if (client != null) client.Close();
        lock (gate) {
            try { Adb("kill-server", false); } catch (Exception) { }
        }
        toggle.Text = "Başlat";
        Write("Durduruldu");
    }

    static Screen Target() {
        Screen screen = Screen.PrimaryScreen;
        foreach (Screen s in Screen.AllScreens) if (!s.Primary) screen = s;
        return screen;
    }

    void Serve(TcpListener l, int id) {
        while (id == session) {
            try {
                using (TcpClient c = l.AcceptTcpClient()) {
                    client = c;
                    c.NoDelay = true;
                    NetworkStream net = c.GetStream();
                    int waiting = 0, last = 0;
                    while (id == session) {
                        byte[] data = Frame();
                        byte[] len = BitConverter.GetBytes(data.Length);
                        Array.Reverse(len);
                        net.Write(len, 0, 4);
                        net.Write(data, 0, data.Length);
                        if (++waiting >= 2) {
                            int side = net.ReadByte();
                            if (side == -1) break;
                            waiting--;
                            if (side != last) {
                                last = side;
                                Rotator.Set(Target(), side == 2);
                                Thread.Sleep(500);
                            }
                        }
                    }
                }
            } catch (Exception) { Thread.Sleep(200); }
        }
    }

    byte[] Frame() {
        Rectangle r = Target().Bounds;
        double scale = Math.Min(1.0, 1280.0 / Math.Max(r.Width, r.Height));
        int w = (int)(r.Width * scale), h = (int)(r.Height * scale);
        using (Bitmap full = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb))
        using (Bitmap small = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        using (MemoryStream ms = new MemoryStream()) {
            using (Graphics g = Graphics.FromImage(full)) {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                if (showCursor) {
                    Point p = Cursor.Position;
                    g.FillEllipse(Brushes.White, p.X - r.X - 7, p.Y - r.Y - 7, 14, 14);
                    g.DrawEllipse(Pens.Black, p.X - r.X - 7, p.Y - r.Y - 7, 14, 14);
                }
            }
            using (Graphics g = Graphics.FromImage(small)) {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(full, 0, 0, w, h);
            }
            EncoderParameters q = new EncoderParameters(1);
            q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 55L);
            small.Save(ms, ImageCodecInfo.GetImageEncoders()[1], q);
            return ms.ToArray();
        }
    }

    void Uninstall() {
        if (MessageBox.Show(this, "ret0 bu bilgisayardan silinsin mi?", "ret0",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        StopServer();
        SetAutoRun(false);
        Registry.CurrentUser.DeleteSubKeyTree(AppKey, false);
        ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & del \""
            + Application.ExecutablePath + "\" & rmdir /s /q \"" + Dir + "\"");
        i.UseShellExecute = false;
        i.CreateNoWindow = true;
        Process.Start(i);
        quitting = true;
        Close();
    }

    [STAThread]
    static void Main() {
        bool first;
        using (Mutex m = new Mutex(true, "ret0-tek", out first)) {
            if (!first) {
                MessageBox.Show("ret0 zaten çalışıyor. Saatin yanındaki simgeye bakın.", "ret0");
                return;
            }
            SetProcessDPIAware();
            Application.Run(new Ret0());
        }
    }
}

