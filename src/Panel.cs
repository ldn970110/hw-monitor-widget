// 畫面層：把 Snapshot 畫成面板。版面座標以 312 x 471（筆電、所有區塊都有）為基準，
// 沒有的硬體會隱藏，下面的區塊往上移；縮放交給 LayoutTransform。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace HwMonitor
{
    public class Panel : FrameworkElement
    {
        const double W = 312, FullHeight = 471, PowerHeight = 46;
        const double L = 12, R = W - 12;          // 左右邊界
        const double Mid = W / 2, Gap = 7;        // 兩欄中線與半個欄距
        const int HistoryLength = 60;

        static readonly Brush Bg = Hex("#0C1018"), Card = Hex("#151A22"), Track = Hex("#1A1F29"), Line = Hex("#1B212B");
        static readonly Brush Title = Hex("#8B919C"), Label = Hex("#79808C"), Dim = Hex("#666D79"), White = Hex("#D9DCE1");
        static readonly Brush Blue = Hex("#5B9FD8"), Teal = Hex("#58B5A6"), Purple = Hex("#9080D0"), Green = Hex("#62B878");
        static readonly Brush NetBlue = Hex("#6590D2"), Amber = Hex("#D9A648"), Red = Hex("#DE6A62");

        static readonly Typeface Sans = Face("Segoe UI, Microsoft JhengHei UI", FontWeights.Bold);
        static readonly Typeface Mono = Face("Cascadia Mono, Consolas, Microsoft JhengHei UI", FontWeights.Normal);
        static readonly Typeface MonoBold = Face("Cascadia Mono SemiBold, Cascadia Mono, Consolas, Microsoft JhengHei UI", FontWeights.SemiBold);

        Typeface cjk = Face(Lang.Font, FontWeights.Bold);   // 一般字重在小字時太細

        readonly List<double> pHistory = new List<double>(), eHistory = new List<double>(), ramHistory = new List<double>(), wattHistory = new List<double>();
        Snapshot s;
        DrawingContext dc;
        int count;
        double height = FullHeight;
        bool showHardware = true;
        // 只要讀到過一次就保留該區塊，避免偶爾讀取失敗時版面跳動
        bool hasTemp1, hasGpu, hasFan1, hasFan2, hasPower, hasBattery;

        public void Update(Snapshot snapshot)
        {
            s = snapshot;
            hasTemp1 |= s.Temp1 != null;
            hasGpu |= s.GpuTemp != null || s.GpuName != null;
            hasFan1 |= s.Fan1 != null || s.FansNeedAdmin;
            hasFan2 |= s.Fan2 != null || s.FansNeedAdmin;
            hasPower |= s.CpuWatts != null || s.GpuWatts != null;
            hasBattery |= s.Battery != null;
            UpdateHeight();

            Push(pHistory, s.PLoad ?? 0);
            Push(eHistory, s.ELoad ?? 0);
            Push(ramHistory, RamPercent);
            // 功率變化慢，每 5 秒記一點，整條約 5 分鐘
            if (count++ % 5 == 0 && s.Battery != null) Push(wattHistory, Math.Abs(s.Battery.Watts ?? 0));
            InvalidateVisual();
        }

        public bool ShowHardware
        {
            get { return showHardware; }
            set { showHardware = value; InvalidateVisual(); }
        }

        // 沒有溫度或風扇時往上收，下面的區塊跟著移動
        double ThermalShift { get { return !HasThermal ? -71 : !HasFans ? -19 : 0; } }

        void UpdateHeight()
        {
            double h = (hasBattery ? FullHeight : 361) + ThermalShift - (hasPower ? 0 : PowerHeight);
            if (h != height) { height = h; InvalidateMeasure(); }
        }

        bool HasFans { get { return hasFan1 || hasFan2; } }
        bool HasThermal { get { return hasTemp1 || hasGpu || HasFans; } }

        public void LanguageChanged()
        {
            cjk = Face(Lang.Font, FontWeights.Bold);
            InvalidateVisual();
        }

        static void Push(List<double> list, double v)
        {
            list.Add(v);
            if (list.Count > HistoryLength) list.RemoveAt(0);
        }

        protected override Size MeasureOverride(Size available) { return new Size(W, height); }

        protected override void OnRender(DrawingContext context)
        {
            dc = context;
            dc.DrawRectangle(Bg, null, new Rect(0, 0, W, height));
            if (s == null) { Text(Lang.T("loading"), L, 24, Mono, 11, Dim); return; }
            DrawCpu();
            DrawMemory();
            dc.PushTransform(new TranslateTransform(0, 22));
            if (HasThermal) DrawThermal();
            dc.PushTransform(new TranslateTransform(0, ThermalShift));
            DrawNetwork();
            if (hasPower) { Divider(289); DrawPower(); }
            double batteryShift = hasPower ? PowerHeight : 0;
            if (hasBattery) { Divider(289 + batteryShift); dc.PushTransform(new TranslateTransform(0, 19 + batteryShift)); DrawBattery(); dc.Pop(); }
            dc.Pop();
            dc.Pop();
        }

        void DrawCpu()
        {
            Text("CPU", L, 23, Sans, 12.5, Title);
            double c3 = TextRight(s.C3 == null ? "C3 —" : "C3 " + Pct(s.C3.Value), R, 23, Mono, 11, Blue);
            if (s.Hardware != null) Model(s.Hardware.Cpu, L + 34, 23, c3);
            if (s.Hybrid)
            {
                Core("P-CORE", L, Mid - Gap, s.PGhz, s.PLoad, Blue);
                Core("E-CORE", Mid + Gap, R, s.EGhz, s.ELoad, Teal);
            }
            else Core(s.Cores + "C / " + s.Threads + "T", L, R, s.PGhz, s.PLoad, Blue);

            Rect chart = new Rect(L, 53, R - L, 29);
            dc.DrawRoundedRectangle(Card, null, chart, 3, 3);
            if (s.Hybrid) Sparkline(eHistory, chart, 100, Teal);
            Sparkline(pHistory, chart, 100, Blue);
        }

        void Core(string name, double x0, double x1, double? ghz, double? load, Brush color)
        {
            Text(name, x0, 40, Mono, 11, Label);
            string v = load == null ? "—" : F(ghz ?? 0, "0.0") + "G " + Pct(load.Value);
            TextRight(v, x1, 40, MonoBold, 12.5, load == null ? Dim : color);
            Bar(x0, x1, 44, 4.5, load ?? 0, color);
        }

        void DrawThermal()
        {
            Text("THERM / FAN", L, 155, Sans, 12.5, Title);
            string missing = s.GpuSkipped ? Lang.T("paused") : "—";
            if (hasTemp1 && hasGpu)
            {
                // 標題列：溫度來源在 CPU 欄上方，顯示卡型號在 GPU 欄上方
                bool named = showHardware && !string.IsNullOrEmpty(s.GpuName);
                TextRight(s.TempSource, named ? Mid - Gap : R, 155, Mono, 10.5, Dim);
                if (named) Model(s.GpuName, Mid + Gap, 155, R + 8);
                Temperature("CPU", null, L, Mid - Gap, s.Temp1, CpuHotAt, "—");
                Temperature("GPU", null, Mid + Gap, R, s.GpuTemp, GpuHotAt, missing);
            }
            else if (hasGpu) Temperature("GPU", s.GpuName, L, R, s.GpuTemp, GpuHotAt, missing);   // 只有一項時用整行寬度
            else
            {
                TextRight(s.TempSource, R, 155, Mono, 10.5, Dim);
                Temperature("CPU", null, L, R, s.Temp1, CpuHotAt, "—");
            }
            if (hasFan1) Fan("CPU FAN", L, hasFan2 ? Mid - Gap : R, s.Fan1);
            if (hasFan2) Fan("GPU FAN", hasFan1 ? Mid + Gap : L, R, s.Fan2);
            Divider(HasFans ? 206 : 187);
        }

        double RamPercent { get { return s.RamTotalGb > 0 ? s.RamUsedGb / s.RamTotalGb * 100 : 0; } }

        void DrawMemory()
        {
            Brush c = RamPercent >= 90 ? Red : Purple;
            Text("RAM", L, 105, Sans, 12.5, Title);
            double left = TextRight(Pct(RamPercent), R, 105, MonoBold, 12.5, c);
            double usage = TextRight(F(s.RamUsedGb, "0.0") + "/" + F(s.RamTotalGb, "0.0") + " GB", left - 8, 105, Mono, 10.5, Dim);
            if (s.Hardware != null) Model(s.Hardware.Ram, L + 34, 105, usage);
            Bar(L, R, 109.5, 4.5, RamPercent, c);

            Rect chart = new Rect(L, 119, R - L, 29);
            dc.DrawRoundedRectangle(Card, null, chart, 3, 3);
            Sparkline(ramHistory, chart, 100, c);
            Divider(157);
        }

        // 變色的溫度：兩者都從 80°C 變黃；GPU 的溫度上限通常比 CPU 低，所以較早變紅
        const double WarmAt = 80, CpuHotAt = 90, GpuHotAt = 85;

        void Temperature(string name, string model, double x0, double x1, double? c, double red, string missing)
        {
            Brush color = c >= red ? Red : c >= WarmAt ? Amber : Green;
            Text(name, x0, 173, Mono, 11, Label);
            double left = c == null ? TextRight(missing, x1, 173, Mono, 10.5, Dim)
                                    : TextRight(F(c.Value, "0.0") + "°C", x1, 173, MonoBold, 12.5, color);
            Model(model, x0 + 34, 173, left);
            Bar(x0, x1, 177, 4, c ?? 0, color);
        }

        // 型號，寫在標題旁邊；放不下時以「…」結尾
        void Model(string name, double x, double baseline, double limit)
        {
            if (showHardware && !string.IsNullOrEmpty(name)) Text(name, x, baseline, Mono, 10.5, Dim, limit - 8 - x);
        }

        void Fan(string name, double x0, double x1, int? rpm)
        {
            Text(name, x0, 198, Mono, 10.5, Dim);
            string v = rpm != null ? rpm.Value + " RPM" : s.FansNeedAdmin ? Lang.T("needAdmin") : "—";
            TextRight(v, x1, 198, Mono, 10.5, rpm > 0 ? Label : Dim);
        }

        void DrawNetwork()
        {
            DrawVpn(Text(s.NetKind, L, 226, Sans, 12.5, Title) + 9);
            if (s.NetName == null) { Text(Lang.T("offline"), L, 244, Sans, 12, Dim); }
            else
            {
                TextRight(Speed(s.NetSpeed), R, 226, Mono, 11, NetBlue);
                Text(s.NetName, L, 244, Sans, 12, White, R - L);
            }
            Text("IP", L, 262, Mono, 10.5, Dim);
            TextRight(s.NetIp ?? "—", R, 262, MonoBold, 12.5, s.NetIp == null ? Dim : NetBlue);
            Traffic("↓ DOWN", L, Mid - Gap, s.NetDown);
            Traffic("↑ UP", Mid + Gap, R, s.NetUp);
        }

        // 只在連上 VPN 時顯示。綠色 = 全部流量走 VPN；黃色 = 只有部分
        void DrawVpn(double x)
        {
            if (s.VpnName == null) return;
            Brush c = s.VpnFull ? Green : Amber;
            dc.DrawEllipse(c, null, new Point(x + 2.5, 222), 2.5, 2.5);
            x += 9;
            string name = s.VpnName.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0 ? s.VpnName : "VPN " + s.VpnName;
            x = Text(name, x, 226, Mono, 10.5, c, (s.VpnFull ? R - 58 : R - 108) - x);
            if (!s.VpnFull) Text(Lang.T("split"), x + 6, 226, Mono, 10.5, Dim);
        }

        void Traffic(string name, double x0, double x1, double? bps)
        {
            Text(name, x0, 281, Mono, 10.5, Dim);
            string v = bps == null ? "—" : bps < 999500 ? F(bps.Value / 1e3, "0") + " Kbps"
                     : F(bps.Value / 1e6, bps < 99.95e6 ? "0.0" : "0") + " Mbps";
            TextRight(v, x1, 281, Mono, 10.5, bps >= 1e5 ? NetBlue : Label);
        }

        void DrawPower()
        {
            Text("POWER", L, 309, Sans, 12.5, Title);
            double total = (s.CpuWatts ?? 0) + (s.GpuWatts ?? 0);
            if (s.CpuWatts != null && s.GpuWatts != null)
            {
                double left = TextRight(F(total, "0.0") + " W", R, 309, MonoBold, 12.5, White);
                TextRight(Lang.T("total"), left - 5, 309, Mono, 10.5, Label);
            }
            Watts("CPU", L, Mid - Gap, s.CpuWatts, "—", Blue);
            Watts("GPU", Mid + Gap, R, s.GpuWatts, s.GpuSkipped ? Lang.T("paused") : "—", Green);
        }

        void Watts(string name, double x0, double x1, double? w, string missing, Brush color)
        {
            Text(name, x0, 327, Mono, 11, Label);
            if (w == null) TextRight(missing, x1, 327, Mono, 10.5, Dim);
            else TextRight(F(w.Value, "0.0") + " W", x1, 327, MonoBold, 12.5, color);
        }

        void DrawBattery()
        {
            BatteryReading b = s.Battery;
            Text("BATTERY", L, 290, Sans, 12.5, Title);
            if (b == null) { TextRight(Lang.T("noBattery"), R, 290, Mono, 10.5, Dim); return; }

            Brush level = b.Percent <= 10 ? Red : b.Percent <= 20 ? Amber : Green;
            TextRight(Pct(b.Percent), R, 290, MonoBold, 12.5, level);
            Bar(L, R, 294.5, 5.5, b.Percent, level);

            double w = b.Watts ?? 0;
            string sign = w > 0 ? "+" : w < 0 ? "−" : "";
            Text(b.Watts == null ? "— W" : sign + F(Math.Abs(w), "0.00") + " W", L, 319, MonoBold, 16, w > 0 ? Blue : Green);

            string prefix, time;
            Estimate(b, out prefix, out time);
            double left = TextRight(time, R, 319, MonoBold, 12.5, White);
            if (prefix != "") TextRight(prefix, left - 5, 319, Mono, 10.5, Label);

            string detail = b.Volts == null ? "—" : F(b.Volts.Value, "0.00") + "V";
            if (b.Volts != null && b.Watts != null)
                detail += " · " + F(Math.Abs(w) / b.Volts.Value * 1000, "0") + "mA";
            Text(detail, L, 337, Mono, 10.5, Label);
            TextRight(F(b.RemainingWh, "0.0") + "/" + F(b.FullWh, "0.0") + "Wh", R, 337, Mono, 10.5, Dim);

            Rect chart = new Rect(L, 344, R - L, 29);
            dc.DrawRoundedRectangle(Card, null, chart, 3, 3);
            double max = 10;                               // 低於 10W 時固定刻度，避免小波動看起來很誇張
            foreach (double v in wattHistory) max = Math.Max(max, v * 1.15);
            Sparkline(wattHistory, chart, max, w > 0 ? Blue : Green);
        }

        void Estimate(BatteryReading b, out string prefix, out string time)
        {
            prefix = ""; time = "—";
            double rate = s.SmoothedWatts ?? 0;
            if (rate < 0.05) { if (b.Online) time = Lang.T("pluggedIn"); return; }
            double hours = b.Charging ? (b.FullWh - b.RemainingWh) / rate : b.RemainingWh / rate;
            if (hours < 0 || hours > 99) return;
            prefix = b.Charging ? Lang.T("fullIn") : Lang.T("about");
            int minutes = (int)Math.Round(hours * 60);
            time = minutes / 60 + "h " + (minutes % 60).ToString("00") + "m";
        }

        // ───────── 繪圖小工具 ─────────
        void Bar(double x0, double x1, double y, double h, double pct, Brush color)
        {
            double w = x1 - x0, r = h / 2;
            dc.DrawRoundedRectangle(Track, null, new Rect(x0, y, w, h), r, r);
            double fill = w * Math.Max(0, Math.Min(100, pct)) / 100;
            if (fill >= 1) dc.DrawRoundedRectangle(color, null, new Rect(x0, y, Math.Max(h, fill), h), r, r);
        }

        void Divider(double y) { dc.DrawRectangle(Line, null, new Rect(L, y, R - L, 1)); }

        void Sparkline(List<double> data, Rect box, double max, Brush color)
        {
            if (data.Count == 0) return;
            const double pad = 4;
            double step = (box.Width - pad * 2) / (HistoryLength - 1);
            double right = box.Right - pad, bottom = box.Bottom - pad, height = box.Height - pad * 2;
            Point[] pts = new Point[data.Count];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = new Point(right - (pts.Length - 1 - i) * step, bottom - Math.Min(1, data[i] / max) * height);

            if (pts.Length > 1)
            {
                StreamGeometry line = new StreamGeometry(), area = new StreamGeometry();
                using (StreamGeometryContext g = line.Open()) { g.BeginFigure(pts[0], false, false); g.PolyLineTo(pts, true, true); }
                using (StreamGeometryContext g = area.Open())
                {
                    g.BeginFigure(new Point(pts[0].X, bottom), true, true);
                    g.PolyLineTo(pts, false, false);
                    g.LineTo(new Point(right, bottom), false, false);
                }
                dc.PushOpacity(0.10); dc.DrawGeometry(color, null, area); dc.Pop();
                Pen pen = new Pen(color, 1.2); pen.LineJoin = PenLineJoin.Round;
                dc.DrawGeometry(null, pen, line);
            }
            dc.DrawEllipse(color, null, pts[pts.Length - 1], 2, 2);
        }

        /// <summary>傳回文字右緣的 x，方便接著往右畫。</summary>
        double Text(string t, double x, double baseline, Typeface face, double size, Brush color, double maxWidth = 0)
        {
            FormattedText f = Format(t, face, size, color);
            if (maxWidth > 0) { f.MaxTextWidth = maxWidth; f.MaxLineCount = 1; f.Trimming = TextTrimming.CharacterEllipsis; }
            dc.DrawText(f, new Point(x, baseline - f.Baseline));
            return x + f.WidthIncludingTrailingWhitespace;
        }

        double TextRight(string t, double right, double baseline, Typeface face, double size, Brush color)
        {
            FormattedText f = Format(t, face, size, color);
            double x = right - f.WidthIncludingTrailingWhitespace;
            dc.DrawText(f, new Point(x, baseline - f.Baseline));
            return x;
        }

        FormattedText Format(string t, Typeface face, double size, Brush color)
        {
            if (t.Length > 0 && t[0] >= 0x2E80) face = cjk;
            return new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, color,
                                     VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        static string F(double v, string fmt) { return v.ToString(fmt, CultureInfo.InvariantCulture); }
        static string Pct(double v) { return F(v, "0") + "%"; }

        static string Speed(long bps)
        {
            if (bps <= 0) return "—";
            return bps >= 1000000000 ? F(bps / 1e9, "0.#") + " Gbps" : F(bps / 1e6, "0") + " Mbps";
        }

        static Brush Hex(string hex)
        {
            Brush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        static Typeface Face(string families, FontWeight weight)
        {
            return new Typeface(new FontFamily(families), FontStyles.Normal, weight, FontStretches.Normal);
        }
    }
}
