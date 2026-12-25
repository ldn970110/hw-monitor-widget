// 視窗、右鍵選單、系統匣圖示與程式進入點。
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

[assembly: AssemblyTitle("硬體監控")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace HwMonitor
{
    public class MainWindow : Window
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "HwMonitorWidget";
        static readonly double[] Scales = { 0.9, 1.0, 1.15, 1.3, 1.5 };

        readonly Panel panel = new Panel();
        readonly Settings settings = Settings.Load();
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly ManualResetEvent visible = new ManualResetEvent(true);   // 隱藏時暫停讀取
        volatile bool closing;

        public MainWindow()
        {
            Lang.Use(settings.Language);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            ShowActivated = false;
            Background = new SolidColorBrush(Color.FromRgb(0x0C, 0x10, 0x18));
            Content = panel;
            Topmost = settings.Topmost;
            panel.ShowHardware = settings.Hardware;
            ApplyScale(settings.Scale);

            WindowStartupLocation = WindowStartupLocation.Manual;
            Loaded += delegate { PlaceWindow(); };
            SourceInitialized += delegate { StyleNativeWindow(); };
            SizeChanged += delegate          // 面板變高時，不要超出螢幕底部
            {
                double bottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
                if (IsLoaded && Top + ActualHeight > bottom) Top = Math.Max(SystemParameters.VirtualScreenTop, bottom - ActualHeight);
            };
            MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { DragMove(); SavePosition(); }
            };
            IsVisibleChanged += delegate { if (IsVisible) visible.Set(); else visible.Reset(); };
            Closed += delegate { closing = true; visible.Set(); tray.Visible = false; tray.Dispose(); };

            BuildTray();
            ApplyLanguage();

            Thread t = new Thread(SampleLoop);
            t.IsBackground = true;
            t.Start();
        }

        void SampleLoop()
        {
            using (Sampler sampler = new Sampler())
            {
                Thread.Sleep(500);
                while (!closing)
                {
                    visible.WaitOne();
                    Stopwatch sw = Stopwatch.StartNew();
                    Snapshot s = sampler.Sample();
                    if (closing) return;
                    Dispatcher.BeginInvoke(new Action(delegate { panel.Update(s); }));
                    Thread.Sleep((int)Math.Max(100, 1000 - sw.ElapsedMilliseconds));
                }
            }
        }

        // ───────── 位置與外觀 ─────────
        void PlaceWindow()
        {
            Rect screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                   SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            bool saved = settings.X != null && settings.Y != null
                && screen.Contains(new Rect(settings.X.Value, settings.Y.Value, 60, 60));   // 外接螢幕拔掉時回到預設位置
            Left = saved ? settings.X.Value : SystemParameters.WorkArea.Right - ActualWidth - 16;
            Top = saved ? settings.Y.Value : SystemParameters.WorkArea.Top + 16;
        }

        void SavePosition() { settings.X = Left; settings.Y = Top; settings.Save(); }

        void ApplyScale(double k)
        {
            settings.Scale = k;
            panel.LayoutTransform = new ScaleTransform(k, k);
        }

        void StyleNativeWindow()
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            int round = 2;
            DwmSetWindowAttribute(h, 33, ref round, 4);                     // Windows 11 圓角
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80);            // 工具視窗：不出現在 Alt+Tab
        }

        // ───────── 選單 ─────────
        void ApplyLanguage()
        {
            Title = tray.Text = Lang.T("title");
            BuildMenu();
            Forms.ContextMenuStrip m = new Forms.ContextMenuStrip();
            m.Items.Add(Lang.T("showHide"), null, delegate { ToggleVisible(); });
            m.Items.Add(Lang.T("exit"), null, delegate { Close(); });
            if (tray.ContextMenuStrip != null) tray.ContextMenuStrip.Dispose();
            tray.ContextMenuStrip = m;
            panel.LanguageChanged();
        }

        MenuItem LanguageItem(string code, string name)
        {
            MenuItem i = Item(name, delegate
            {
                settings.Language = code;
                settings.Save();
                Lang.Use(code);
                Dispatcher.BeginInvoke(new Action(ApplyLanguage));       // 等選單關閉後再重建
            });
            i.IsChecked = settings.Language == code;
            return i;
        }

        void BuildMenu()
        {
            ContextMenu menu = new ContextMenu();

            MenuItem top = Item(Lang.T("topmost"), delegate(MenuItem m) { Topmost = settings.Topmost = m.IsChecked; settings.Save(); });
            top.IsCheckable = true; top.IsChecked = settings.Topmost;
            menu.Items.Add(top);

            MenuItem models = Item(Lang.T("models"), delegate(MenuItem m) { panel.ShowHardware = settings.Hardware = m.IsChecked; settings.Save(); });
            models.IsCheckable = true; models.IsChecked = settings.Hardware;
            menu.Items.Add(models);

            MenuItem size = new MenuItem(); size.Header = Lang.T("size");
            foreach (double k in Scales)
            {
                double scale = k;
                MenuItem i = Item((int)Math.Round(k * 100) + "%", delegate { ApplyScale(scale); settings.Save(); });
                i.Tag = scale;
                size.Items.Add(i);
            }
            menu.Items.Add(size);

            MenuItem language = new MenuItem(); language.Header = "語言 / Language";      // 固定雙語，切錯語言時也找得到
            language.Items.Add(LanguageItem("", Lang.T("followSystem")));
            language.Items.Add(new Separator());
            for (int n = 0; n < Lang.Codes.Length; n++) language.Items.Add(LanguageItem(Lang.Codes[n], Lang.Names[n]));
            menu.Items.Add(language);

            MenuItem auto = Item(Lang.T("autoStart"), delegate(MenuItem m) { SetAutoStart(m.IsChecked); });
            auto.IsCheckable = true;
            menu.Items.Add(auto);

            MenuItem adminAuto = Item(Lang.T("adminStart"), delegate(MenuItem m) { SetAdminStartup(m.IsChecked); });
            adminAuto.IsCheckable = true;
            if (AcerSensors.IsSupported() || AdminStartup.IsEnabled) menu.Items.Add(adminAuto);

            MenuItem admin = Item(Lang.T("restartAdmin"), delegate { Program.RestartElevated(); });
            if (!Sampler.IsElevated() && AcerSensors.IsSupported()) menu.Items.Add(admin);

            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Lang.T("diagnostics"), delegate { ExportDiagnostics(); }));
            menu.Items.Add(Item(Lang.T("hide"), delegate { Hide(); }));
            menu.Items.Add(Item(Lang.T("exit"), delegate { Close(); }));

            menu.Opened += delegate
            {
                adminAuto.IsChecked = AdminStartup.IsEnabled;
                auto.IsChecked = GetAutoStart();
                auto.IsEnabled = !adminAuto.IsChecked;       // 兩種擇一，避免一般權限的那份先搶著啟動
                foreach (MenuItem i in size.Items) i.IsChecked = (double)i.Tag == settings.Scale;
            };
            ContextMenu = menu;
        }

        static MenuItem Item(string text, Action<MenuItem> click)
        {
            MenuItem m = new MenuItem();
            m.Header = text;
            m.Click += delegate { click(m); };
            return m;
        }

        void BuildTray()
        {
            using (Gdi.Bitmap bmp = new Gdi.Bitmap(32, 32))
            {
                using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
                {
                    g.Clear(Gdi.Color.FromArgb(0x15, 0x1A, 0x22));
                    int[] heights = { 10, 20, 14 };
                    Gdi.Color[] colors = { Gdi.Color.FromArgb(0x5B, 0x9F, 0xD8), Gdi.Color.FromArgb(0x58, 0xB5, 0xA6), Gdi.Color.FromArgb(0x90, 0x80, 0xD0) };
                    for (int i = 0; i < 3; i++)
                        using (Gdi.SolidBrush b = new Gdi.SolidBrush(colors[i]))
                            g.FillRectangle(b, 5 + i * 8, 27 - heights[i], 6, heights[i]);
                }
                tray.Icon = Gdi.Icon.FromHandle(bmp.GetHicon());
            }
            tray.MouseClick += delegate(object o, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) ToggleVisible(); };
            tray.Visible = true;
        }

        void ToggleVisible()
        {
            if (IsVisible) Hide();
            else { Show(); Activate(); }
        }

        // ───────── 開機啟動（只在使用者勾選時寫入） ─────────
        static string RunCommand { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\""; } }

        static bool GetAutoStart()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, RunCommand, StringComparison.OrdinalIgnoreCase);
        }

        static void SetAutoStart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue(RunName, RunCommand); else k.DeleteValue(RunName, false);
        }

        void ExportDiagnostics()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string message;
                try { message = Diagnostics.Export(); }
                catch (IOException e) { message = e.Message; }
                catch (UnauthorizedAccessException e) { message = e.Message; }
                Dispatcher.BeginInvoke(new Action(delegate { MessageBox.Show(this, message, Title); }));
            });
        }

        void SetAdminStartup(bool on)
        {
            bool elevated = Sampler.IsElevated();
            ThreadPool.QueueUserWorkItem(delegate            // 等 UAC 時不要卡住畫面
            {
                bool? ok = elevated ? (on ? AdminStartup.Enable() : AdminStartup.Disable()) : AdminStartup.RequestChange(on);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (ok == null) return;                  // 在 UAC 按了「否」
                    if (ok == false) { MessageBox.Show(this, Lang.T("startFailed"), Title); return; }
                    if (on) SetAutoStart(false);
                    if (on && !elevated) Close();            // 管理員權限的那一份會接手
                }));
            });
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr h, int index, int value);
    }

    /// <summary>設定存在執行檔旁，檔名帶電腦名稱：資料夾透過 OneDrive 同步時，筆電和桌機各用各的。</summary>
    class Settings
    {
        public double? X, Y;
        public double Scale = 1.15;
        public bool Topmost = true, Hardware = true;
        public string Language = "";       // 空字串 = 跟隨系統

        public static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings." + Environment.MachineName + ".ini"); } }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] kv = line.Split(new char[] { '=' }, 2);
                    if (kv.Length != 2) continue;
                    double n;
                    bool number = double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out n);
                    if (kv[0] == "x" && number) s.X = n;
                    else if (kv[0] == "y" && number) s.Y = n;
                    else if (kv[0] == "scale" && number) s.Scale = Math.Max(0.5, Math.Min(3, n));
                    else if (kv[0] == "topmost") s.Topmost = kv[1] != "0";
                    else if (kv[0] == "language") s.Language = kv[1].Trim();
                    else if (kv[0] == "hardware") s.Hardware = kv[1] != "0";
                }
            }
            catch (IOException) { }
            return s;
        }

        public void Save()
        {
            string text = "scale=" + Scale.ToString(CultureInfo.InvariantCulture) + "\r\ntopmost=" + (Topmost ? "1" : "0")
                + "\r\nhardware=" + (Hardware ? "1" : "0") + "\r\nlanguage=" + Language + "\r\n";
            if (X != null && Y != null)
                text += "x=" + X.Value.ToString(CultureInfo.InvariantCulture) + "\r\ny=" + Y.Value.ToString(CultureInfo.InvariantCulture) + "\r\n";
            try { File.WriteAllText(FilePath, text); }
            catch (IOException) { }                      // OneDrive 同步中可能暫時鎖住，下次再存
            catch (UnauthorizedAccessException) { }
        }
    }

    static class Program
    {
        static Mutex single;

        [STAThread]
        static int Main(string[] args)
        {
            // 由 AdminStartup.RequestChange 以管理員權限叫起，做完設定就結束
            if (Array.IndexOf(args, AdminStartup.EnableArg) >= 0)
            {
                if (!AdminStartup.Enable()) return 1;
                AdminStartup.RunNow();
                return 0;
            }
            if (Array.IndexOf(args, AdminStartup.DisableArg) >= 0) return AdminStartup.Disable() ? 0 : 1;

            // 重新啟動時，等舊的那個結束再接手
            int wait = Array.IndexOf(args, "--restart") >= 0 ? 5000 : 0;
            single = new Mutex(false, "HwMonitorWidget.SingleInstance");
            try { if (!single.WaitOne(wait)) return 0; }
            catch (AbandonedMutexException) { }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            return app.Run(new MainWindow());
        }

        public static void RestartElevated()
        {
            ProcessStartInfo p = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--restart");
            p.Verb = "runas";
            p.UseShellExecute = true;
            try { Process.Start(p); }
            catch (Win32Exception) { return; }           // 使用者在 UAC 按了「否」
            Application.Current.MainWindow.Close();
        }
    }
}
