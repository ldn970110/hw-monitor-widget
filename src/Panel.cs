// 畫面層：把 Snapshot 畫成面板。寬度固定 312，由上往下排列各區塊；縮放交給 LayoutTransform。
// 每個區塊用自己的座標（分隔線 = 0，標題基線 = 20），高度依這台有的硬體決定，見 Layout()。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace HwMonitor
{
    public class Panel : FrameworkElement
    {
        const double W = 312;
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

        readonly List<double> pHistory = new List<double>(), eHistory = new List<double>(), gpuHistory = new List<double>(), ramHistory = new List<double>(), wattHistory = new List<double>();
        Snapshot s;
        DrawingContext dc;
        int count;
        double height = 40;
        bool showHardware = true;
        // 只要讀到過一次就保留該區塊，避免偶爾讀取失敗時版面跳動
        bool hasTemp1, hasTemp2, hasGpu, hasGpuLoad, hasFan1, hasFan2, hasPower, hasBattery;

        public void Update(Snapshot snapshot)
        {
            s = snapshot;
            hasTemp1 |= s.Temp1 != null;
            hasTemp2 |= s.GpuTemp != null;
            hasGpu |= s.GpuTemp != null || s.GpuName != null;
            hasGpuLoad |= s.GpuLoad != null || s.GpuSkipped;
            hasFan1 |= s.Fan1 != null || s.FansNeedAdmin;
            hasFan2 |= s.Fan2 != null || s.FansNeedAdmin;
            hasPower |= s.CpuWatts != null || s.GpuWatts != null;
            hasBattery |= s.Battery != null;
            double h = Layout(false);
            if (h != height) { height = h; InvalidateMeasure(); }

            Push(pHistory, s.PLoad ?? 0);
            Push(eHistory, s.ELoad ?? 0);
            Push(ramHistory, RamPercent);
            Push(gpuHistory, s.GpuLoad ?? 0);
            // 功率變化慢，每 5 秒記一點，整條約 5 分鐘
            if (count++ % 5 == 0 && s.Battery != null) Push(wattHistory, Math.Abs(s.Battery.Watts ?? 0));
            InvalidateVisual();
        }

        public bool ShowHardware
        {
            get { return showHardware; }
            set { showHardware = value; InvalidateVisual(); }
        }

        /// <summary>由上往下排列各區塊，傳回面板總高度；paint 為 false 時只計算高度。</summary>
        double Layout(bool paint)
        {
            double y = 3;
            y = Block(paint, y, HasCpuSensors ? 104 : 79, DrawCpu);
            y = Block(paint, y, 63, DrawMemory);
            if (hasGpu || hasFan2) y = Block(paint, y, (hasGpuLoad ? 63 : 20) + (HasGpuSensors ? 25 : 0), DrawGpu);
            y = Block(paint, y, 77, DrawNetwork);
            if (hasPower) y = Block(paint, y, 40, DrawPower);
            if (hasBattery) y = Block(paint, y, 103, DrawBattery);
            return y + 2;
        }

        // 每個區塊下方留 9，再接下一條分隔線
        double Block(bool paint, double y, double h, Action draw)
        {
            if (paint)
            {
                dc.PushTransform(new TranslateTransform(0, y));
                if (y > 3) dc.DrawRectangle(Line, null, new Rect(L, 0, R - L, 1));
                draw();
                dc.Pop();
            }
            return y + h + 9;
        }

        bool HasCpuSensors { get { return hasTemp1 || hasFan1; } }
        bool HasGpuSensors { get { return hasTemp2 || hasFan2; } }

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
            Layout(true);
        }

        void DrawCpu()
        {
            Text("CPU", L, 20, Sans, 12.5, Title);
            double c3 = TextRight(s.C3 == null ? "C3 —" : "C3 " + Pct(s.C3.Value), R, 20, Mono, 11, Blue);
            if (s.Hardware != null) Model(s.Hardware.Cpu, L + 34, 20, c3);
            if (s.Hybrid)
            {
                Core("P-CORE", L, Mid - Gap, s.PGhz, s.PLoad, Blue);
                Core("E-CORE", Mid + Gap, R, s.EGhz, s.ELoad, Teal);
            }
            else Core(s.Cores + "C / " + s.Threads + "T", L, R, s.PGhz, s.PLoad, Blue);

            Rect chart = Chart(50);
            if (s.Hybrid) Sparkline(eHistory, chart, 100, Teal);
            Sparkline(pHistory, chart, 100, Blue);
            Sensors(96, hasTemp1, s.Temp1, CpuHotAt, s.TempSource, hasFan1, s.Fan1);
        }

        void Core(string name, double x0, double x1, double? ghz, double? load, Brush color)
        {
            Text(name, x0, 37, Mono, 11, Label);
            string v = load == null ? "—" : F(ghz ?? 0, "0.0") + "G " + Pct(load.Value);
            TextRight(v, x1, 37, MonoBold, 12.5, load == null ? Dim : color);
            Bar(x0, x1, 41, 4.5, load ?? 0, color);
        }

        double RamPercent { get { return s.RamTotalGb > 0 ? s.RamUsedGb / s.RamTotalGb * 100 : 0; } }

        void DrawMemory()
        {
            Brush c = RamPercent >= 90 ? Red : Purple;
            Usage("RAM", s.Hardware == null ? null : s.Hardware.Ram, RamPercent, null, s.RamUsedGb, s.RamTotalGb, c);
            Sparkline(ramHistory, Chart(34), 100, c);
        }

        void DrawGpu()
        {
            string missing = s.GpuSkipped ? Lang.T("paused") : "—";
            if (hasGpuLoad)
            {
                Usage("GPU", s.GpuName, s.GpuLoad, missing, s.GpuMemUsedGb, s.GpuMemTotalGb, Green);
                Sparkline(gpuHistory, Chart(34), 100, Green);
            }
            else { Text("GPU", L, 20, Sans, 12.5, Title); Model(s.GpuName, L + 34, 20, R); }
            Sensors(hasGpuLoad ? 80 : 37, hasTemp2, s.GpuTemp, GpuHotAt, null, hasFan2, s.Fan2);
        }

        // 標題列（型號、已用 / 總量、百分比）加上長條
        void Usage(string name, string model, double? pct, string missing, double? used, double? total, Brush color)
        {
            Text(name, L, 20, Sans, 12.5, Title);
            double left = pct == null ? TextRight(missing, R, 20, Mono, 10.5, Dim) : TextRight(Pct(pct.Value), R, 20, MonoBold, 12.5, color);
            if (total != null) left = TextRight(F(used ?? 0, "0.0") + "/" + F(total.Value, "0.0") + " GB", left - 8, 20, Mono, 10.5, Dim);
            Model(model, L + 34, 20, left);
            Bar(L, R, 24.5, 4.5, pct ?? 0, color);
        }

        // 變色的溫度：兩者都從 80°C 變黃；GPU 的溫度上限通常比 CPU 低，所以較早變紅
        const double WarmAt = 80, CpuHotAt = 90, GpuHotAt = 85;

        // 溫度在左、風扇在右；只有一項時用整行寬度
        void Sensors(double y, bool hasTemp, double? c, double red, string source, bool hasFan, int? rpm)
        {
            if (hasTemp)
            {
                double x1 = hasFan ? Mid - Gap : R;
                Brush color = c >= red ? Red : c >= WarmAt ? Amber : Green;
                double x = Text("TEMP", L, y, Mono, 11, Label);
                if (c == null) TextRight("—", x1, y, Mono, 10.5, Dim);
                else
                {
                    if (source != null) Text(source, x + 6, y, Mono, 9, Dim);
                    TextRight(F(c.Value, "0.0") + "°C", x1, y, MonoBold, 12.5, color);
                }
                Bar(L, x1, y + 4, 4, c ?? 0, color);
            }
            if (hasFan)
            {
                Text("FAN", hasTemp ? Mid + Gap : L, y, Mono, 11, Label);
                if (rpm != null) TextRight(rpm.Value + " RPM", R, y, Mono, 11, rpm > 0 ? White : Dim);
                else TextRight(s.FansNeedAdmin ? Lang.T("needAdmin") : "—", R, y, Mono, 10.5, Dim);
            }
        }

        // 型號，寫在標題旁邊；放不下時以「…」結尾
        void Model(string name, double x, double baseline, double limit)
        {
            if (showHardware && !string.IsNullOrEmpty(name)) Text(name, x, baseline, Mono, 10.5, Dim, limit - 8 - x);
        }

        void DrawNetwork()
        {
            DrawVpn(Text(s.NetKind, L, 20, Sans, 12.5, Title) + 9);
            if (s.NetName == null) { Text(Lang.T("offline"), L, 38, Sans, 12, Dim); }
            else
            {
                TextRight(Speed(s.NetSpeed), R, 20, Mono, 11, NetBlue);
                Text(s.NetName, L, 38, Sans, 12, White, R - L);
            }
            Text("IP", L, 56, Mono, 10.5, Dim);
            TextRight(s.NetIp ?? "—", R, 56, MonoBold, 12.5, s.NetIp == null ? Dim : NetBlue);
            Traffic("↓ DOWN", L, Mid - Gap, s.NetDown);
            Traffic("↑ UP", Mid + Gap, R, s.NetUp);
        }

        // 只在連上 VPN 時顯示。綠色 = 全部流量走 VPN；黃色 = 只有部分
        void DrawVpn(double x)
        {
            if (s.VpnName == null) return;
            Brush c = s.VpnFull ? Green : Amber;
            dc.DrawEllipse(c, null, new Point(x + 2.5, 16), 2.5, 2.5);
            x += 9;
            string name = s.VpnName.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0 ? s.VpnName : "VPN " + s.VpnName;
            x = Text(name, x, 20, Mono, 10.5, c, (s.VpnFull ? R - 58 : R - 108) - x);
            if (!s.VpnFull) Text(Lang.T("split"), x + 6, 20, Mono, 10.5, Dim);
        }

        void Traffic(string name, double x0, double x1, double? bps)
        {
            Text(name, x0, 75, Mono, 10.5, Dim);
            string v = bps == null ? "—" : bps < 999500 ? F(bps.Value / 1e3, "0") + " Kbps"
                     : F(bps.Value / 1e6, bps < 99.95e6 ? "0.0" : "0") + " Mbps";
            TextRight(v, x1, 75, Mono, 10.5, bps >= 1e5 ? NetBlue : Label);
        }

        void DrawPower()
        {
            Text("POWER", L, 20, Sans, 12.5, Title);
            double total = (s.CpuWatts ?? 0) + (s.GpuWatts ?? 0);
            if (s.CpuWatts != null && s.GpuWatts != null)
            {
                double left = TextRight(F(total, "0.0") + " W", R, 20, MonoBold, 12.5, White);
                TextRight(Lang.T("total"), left - 5, 20, Mono, 10.5, Label);
            }
            Watts("CPU", L, Mid - Gap, s.CpuWatts, "—", Blue);
            Watts("GPU", Mid + Gap, R, s.GpuWatts, s.GpuSkipped ? Lang.T("paused") : "—", Green);
        }

        void Watts(string name, double x0, double x1, double? w, string missing, Brush color)
        {
            Text(name, x0, 38, Mono, 11, Label);
            if (w == null) TextRight(missing, x1, 38, Mono, 10.5, Dim);
            else TextRight(F(w.Value, "0.0") + " W", x1, 38, MonoBold, 12.5, color);
        }

        void DrawBattery()
        {
            BatteryReading b = s.Battery;
            Text("BATTERY", L, 20, Sans, 12.5, Title);
            if (b == null) { TextRight(Lang.T("noBattery"), R, 20, Mono, 10.5, Dim); return; }

            Brush level = b.Percent <= 10 ? Red : b.Percent <= 20 ? Amber : Green;
            TextRight(Pct(b.Percent), R, 20, MonoBold, 12.5, level);
            Bar(L, R, 24.5, 5.5, b.Percent, level);

            double w = b.Watts ?? 0;
            string sign = w > 0 ? "+" : w < 0 ? "−" : "";
            Text(b.Watts == null ? "— W" : sign + F(Math.Abs(w), "0.00") + " W", L, 49, MonoBold, 16, w > 0 ? Blue : Green);

            string prefix, time;
            Estimate(b, out prefix, out time);
            double left = TextRight(time, R, 49, MonoBold, 12.5, White);
            if (prefix != "") TextRight(prefix, left - 5, 49, Mono, 10.5, Label);

            string detail = b.Volts == null ? "—" : F(b.Volts.Value, "0.00") + "V";
            if (b.Volts != null && b.Watts != null)
                detail += " · " + F(Math.Abs(w) / b.Volts.Value * 1000, "0") + "mA";
            Text(detail, L, 67, Mono, 10.5, Label);
            TextRight(F(b.RemainingWh, "0.0") + "/" + F(b.FullWh, "0.0") + "Wh", R, 67, Mono, 10.5, Dim);

            Rect chart = Chart(74);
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

        /// <summary>畫出走勢圖的底框並傳回範圍。</summary>
        Rect Chart(double y)
        {
            Rect box = new Rect(L, y, R - L, 29);
            dc.DrawRoundedRectangle(Card, null, box, 3, 3);
            return box;
        }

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
