using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Toggle : CheckBox {
    public Toggle() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false;
        Cursor = Cursors.Hand;
    }
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int h = Height - 3, w = Width - 3;
        Color blue = Color.FromArgb(0, 103, 192);
        using (GraphicsPath p = new GraphicsPath()) {
            p.AddArc(1, 1, h, h, 90, 180);
            p.AddArc(1 + w - h, 1, h, h, 270, 180);
            p.CloseFigure();
            if (Checked) using (Brush b = new SolidBrush(blue)) g.FillPath(b, p);
            using (Pen pen = new Pen(Checked ? blue : Color.Gray, 1.5f)) g.DrawPath(pen, p);
        }
        int d = h - 8;
        int x = Checked ? 1 + w - d - 4 : 5;
        g.FillEllipse(Checked ? Brushes.White : Brushes.Gray, x, 5, d, d);
    }
}

class Ret0 : Form {
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppKey = @"Software\ret0";

    Color back, fore;
    Panel home, devices, settings;
    ListBox list = new ListBox();
    Button toggle = new Button();
    TcpListener server;
    UdpClient udp;
    TcpClient client;
    volatile bool running;
    volatile bool showCursor;

    Ret0() {
        bool dark = IsDark();
        back = dark ? Color.FromArgb(32, 32, 32) : Color.White;
        fore = dark ? Color.White : Color.Black;
        showCursor = Get("cursor", true);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "ret0";
        ClientSize = new Size(360, 600);
        BackColor = back;
        ForeColor = fore;
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        home = Page("ret0", "Telefonunuz ikinci ekranınız.", false);
        devices = Page("Cihazlar", "Bağlantı durumu", true);
        settings = Page("Ayarlar", "ret0 tercihleri", true);

        Tile("cihazlar.png", 15, delegate { Display(devices); });
        Tile("ayarlar.png", 130, delegate { Display(settings); });
        Tile("kaldir.png", 245, delegate { Uninstall(); });

        list.SetBounds(20, 120, 320, 390);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.BackColor = back;
        list.ForeColor = fore;
        toggle.SetBounds(20, 530, 320, 44);
        toggle.FlatStyle = FlatStyle.Flat;
        toggle.Text = "Başlat";
        toggle.Click += delegate { if (running) StopServer(); else StartServer(); };
        devices.Controls.Add(list);
        devices.Controls.Add(toggle);

        Setting("Windows ile başlat", 130, AutoRun(), delegate(bool on) { SetAutoRun(on); });
        Setting("Açılışta bağlantı bekle", 180, Get("auto", false), delegate(bool on) { Set("auto", on); });
        Setting("Fare imlecini göster", 230, showCursor, delegate(bool on) { showCursor = on; Set("cursor", on); });

        Display(home);
        ResumeLayout(false);
        PerformLayout();

        Shown += delegate { if (Get("auto", false)) StartServer(); };
        FormClosing += delegate { StopServer(); };
    }

    Panel Page(string title, string info, bool hasBack) {
        Panel p = new Panel();
        p.SetBounds(0, 0, 360, 600);
        Label t = new Label();
        t.Text = title;
        t.Font = new Font("Segoe UI", 28);
        t.SetBounds(14, 12, 250, 58);
        Label i = new Label();
        i.Text = info;
        i.Font = new Font("Segoe UI", 9);
        i.SetBounds(20, 72, 320, 22);
        p.Controls.Add(t);
        p.Controls.Add(i);
        if (hasBack) {
            Button b = new Button();
            b.Text = "Geri";
            b.FlatStyle = FlatStyle.Flat;
            b.SetBounds(270, 26, 70, 32);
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
        box.SetBounds(x, 425, 100, 160);
        box.Cursor = Cursors.Hand;
        box.Click += click;
        home.Controls.Add(box);
    }

    void Setting(string name, int y, bool value, Action<bool> changed) {
        Label l = new Label();
        l.Text = name;
        l.SetBounds(20, y, 250, 24);
        Toggle t = new Toggle();
        t.SetBounds(296, y, 44, 22);
        t.Checked = value;
        t.CheckedChanged += delegate { changed(t.Checked); };
        settings.Controls.Add(l);
        settings.Controls.Add(t);
    }

    static bool IsDark() {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return v is int && (int)v == 0;
    }

    static bool Get(string name, bool fallback) {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\" + AppKey, name, null);
        return v is int ? (int)v == 1 : fallback;
    }

    static void Set(string name, bool value) {
        Registry.SetValue(@"HKEY_CURRENT_USER\" + AppKey, name, value ? 1 : 0);
    }

    static bool AutoRun() {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue("ret0") != null;
    }

    static void SetAutoRun(bool on) {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (on) k.SetValue("ret0", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("ret0", false);
        }
    }

    void Uninstall() {
        if (MessageBox.Show(this, "ret0 bu bilgisayardan silinsin mi?", "ret0",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        SetAutoRun(false);
        Registry.CurrentUser.DeleteSubKeyTree(AppKey, false);
        ProcessStartInfo info = new ProcessStartInfo("cmd.exe",
            "/c ping 127.0.0.1 -n 3 >nul & del \"" + Application.ExecutablePath + "\"");
        info.CreateNoWindow = true;
        info.UseShellExecute = false;
        Process.Start(info);
        Close();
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
            server = new TcpListener(IPAddress.Any, 5000);
            server.Start();
            udp = new UdpClient(5001);
        } catch (SocketException e) {
            if (server != null) server.Stop();
            Write("Hata: " + e.Message);
            return;
        }
        running = true;
        toggle.Text = "Durdur";
        TcpListener l = server;
        UdpClient u = udp;
        Thread a = new Thread(delegate() { Discover(u); });
        Thread b = new Thread(delegate() { Serve(l); });
        a.IsBackground = b.IsBackground = true;
        a.Start();
        b.Start();
        Write("Telefon bekleniyor...");
    }

    void StopServer() {
        if (!running) return;
        running = false;
        server.Stop();
        udp.Close();
        if (client != null) client.Close();
        toggle.Text = "Başlat";
        Write("Durduruldu");
    }

    void Discover(UdpClient u) {
        while (true) {
            try {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                if (Encoding.ASCII.GetString(u.Receive(ref from)) != "ret0?") continue;
                byte[] name = Encoding.ASCII.GetBytes(Environment.MachineName);
                u.Send(name, name.Length, from);
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { if (!running) return; }
        }
    }

    void Serve(TcpListener l) {
        string allowed = "";
        while (running) {
            try {
                using (TcpClient c = l.AcceptTcpClient()) {
                    client = c;
                    string ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
                    if (ip != allowed) {
                        DialogResult answer = (DialogResult)Invoke((Func<DialogResult>)delegate {
                            return MessageBox.Show(this, ip + " ekranınızı görmek istiyor. İzin verilsin mi?",
                                "ret0", MessageBoxButtons.YesNo);
                        });
                        if (answer != DialogResult.Yes) continue;
                        allowed = ip;
                    }
                    Write("Bağlandı: " + ip);
                    NetworkStream net = c.GetStream();
                    do {
                        byte[] data = Frame();
                        byte[] len = BitConverter.GetBytes(data.Length);
                        Array.Reverse(len);
                        net.Write(len, 0, 4);
                        net.Write(data, 0, data.Length);
                    } while (running && net.ReadByte() != -1);
                    Write("Bağlantı kesildi");
                }
            } catch (Exception e) {
                if (running) Write("Bağlantı kesildi: " + e.Message);
            }
        }
    }

    byte[] Frame() {
        Screen screen = Screen.PrimaryScreen;
        foreach (Screen s in Screen.AllScreens) if (!s.Primary) screen = s;
        Rectangle r = screen.Bounds;
        using (Bitmap bmp = new Bitmap(r.Width, r.Height))
        using (Graphics g = Graphics.FromImage(bmp))
        using (MemoryStream ms = new MemoryStream()) {
            g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            if (showCursor) {
                Point p = Cursor.Position;
                g.FillEllipse(Brushes.White, p.X - r.X - 6, p.Y - r.Y - 6, 12, 12);
                g.DrawEllipse(Pens.Black, p.X - r.X - 6, p.Y - r.Y - 6, 12, 12);
            }
            bmp.Save(ms, ImageFormat.Jpeg);
            return ms.ToArray();
        }
    }

    [STAThread]
    static void Main() {
        SetProcessDPIAware();
        Application.Run(new Ret0());
    }
}
