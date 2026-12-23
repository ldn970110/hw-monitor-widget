// 選用：從執行中的 LibreHardwareMonitor 讀取 CPU 溫度與 CPU 風扇。
// 桌機的這兩項要靠核心驅動才讀得到，本程式不自帶驅動，所以借用它的網頁伺服器（只連本機）。
// 沒有執行 LibreHardwareMonitor 時不會發出任何連線。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace HwMonitor
{
    sealed class LibreHwMonitor
    {
        public sealed class Sensor
        {
            public string Id, Type, Name;
            public double Value;
        }

        const string Url = "http://127.0.0.1:8085/data.json";
        const int RetrySeconds = 15, StaleSeconds = 10;

        sealed class Reading { public double? CpuTemp; public int? CpuFan; public DateTime At; }
        volatile Reading last;
        int busy;
        DateTime retryAt = DateTime.MinValue;

        /// <summary>套用最近一次的結果，並在背景更新，不會卡住呼叫端。</summary>
        public void Read(Snapshot s)
        {
            Reading r = last;
            if (r != null && (DateTime.UtcNow - r.At).TotalSeconds < StaleSeconds)
            {
                if (r.CpuTemp != null) { s.Temp1 = r.CpuTemp; s.TempSource = "LHM"; }
                if (r.CpuFan != null) s.Fan1 = r.CpuFan;
            }
            if (DateTime.UtcNow < retryAt || Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<Sensor> all = IsRunning() ? Fetch(Url) : null;
                    if (all == null) { retryAt = DateTime.UtcNow.AddSeconds(RetrySeconds); return; }
                    Reading n = new Reading();
                    n.CpuTemp = PickCpuTemp(all); n.CpuFan = PickCpuFan(all); n.At = DateTime.UtcNow;
                    last = n;
                }
                catch (Exception e)
                {
                    if (!IsExpected(e)) throw;
                    retryAt = DateTime.UtcNow.AddSeconds(RetrySeconds);
                }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        // 網頁伺服器沒開、逾時、或回傳的不是預期的 JSON
        static bool IsExpected(Exception e)
        {
            return e is WebException || e is IOException || e is XmlException || e is FormatException || e is InvalidOperationException;
        }

        static bool IsRunning()
        {
            Process[] found = Process.GetProcessesByName("LibreHardwareMonitor");
            foreach (Process p in found) p.Dispose();
            return found.Length > 0;
        }

        public static List<Sensor> Fetch(string url)
        {
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
            q.Proxy = null;
            q.Timeout = q.ReadWriteTimeout = 3000;
            q.AllowAutoRedirect = false;
            using (WebResponse r = q.GetResponse())
            using (Stream body = r.GetResponseStream()) return Parse(body);
        }

        public static List<Sensor> Parse(Stream json)
        {
            XmlDocument doc = new XmlDocument();
            using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(json, XmlDictionaryReaderQuotas.Max)) doc.Load(reader);
            List<Sensor> all = new List<Sensor>();
            foreach (XmlNode n in doc.SelectNodes("//*[SensorId]"))
            {
                double? v = Number(Child(n, "RawValue")) ?? Number(Child(n, "Value"));
                if (v == null) continue;
                Sensor s = new Sensor();
                s.Id = Child(n, "SensorId"); s.Type = Child(n, "Type"); s.Name = Child(n, "Text"); s.Value = v.Value;
                all.Add(s);
            }
            return all;
        }

        static string Child(XmlNode n, string name)
        {
            XmlNode c = n.SelectSingleNode(name);
            return c == null ? "" : c.InnerText;
        }

        /// <summary>接受 53.25、"53.3 °C"、"53,3 °C"、"127.9 °F"；讀不到時是 "-" 或空字串。</summary>
        static double? Number(string text)
        {
            Match m = Regex.Match(text, @"^\s*(-?\d+(?:[.,]\d+)?(?:[eE][+-]?\d+)?)");
            if (!m.Success) return null;
            double v = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            return text.Contains("°F") ? (v - 32) / 1.8 : v;
        }

        // AMD 是 Tctl/Tdie，Intel 是 CPU Package；都沒有時取 CPU 的最高溫
        public static double? PickCpuTemp(List<Sensor> all)
        {
            double? best = null; int bestRank = int.MaxValue;
            foreach (Sensor s in all)
            {
                if (s.Type != "Temperature" || !IsCpu(s.Id) || s.Value <= 0 || s.Value >= 130) continue;
                if (s.Name.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) >= 0) continue;      // 離溫度上限還差幾度，不是溫度
                int rank = Array.IndexOf(TempNames, s.Name);
                if (rank < 0) rank = TempNames.Length;
                if (rank > bestRank || rank == bestRank && s.Value <= best) continue;
                best = s.Value; bestRank = rank;
            }
            return best;
        }

        static readonly string[] TempNames = { "Core (Tctl/Tdie)", "Core (Tdie)", "CPU Package", "Core (Tctl)", "Core Max" };

        static bool IsCpu(string id) { return id.StartsWith("/amdcpu/", StringComparison.Ordinal) || id.StartsWith("/intelcpu/", StringComparison.Ordinal); }

        // 名稱以 CPU 開頭才算，不去猜「Fan #1」是哪一顆；有多顆時優先取轉動中的
        public static int? PickCpuFan(List<Sensor> all)
        {
            int? best = null;
            foreach (Sensor s in all)
            {
                if (s.Type != "Fan" || !s.Name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase) || s.Value < 0 || s.Value >= 20000) continue;
                if (s.Name.IndexOf("Pump", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (best == null || best == 0) best = (int)Math.Round(s.Value);
            }
            return best;
        }

        /// <summary>診斷用：列出連線結果，以及所有 CPU 溫度與風扇的名稱。</summary>
        public static void Describe(StringBuilder o)
        {
            if (!IsRunning()) { o.AppendLine("LibreHardwareMonitor: not running"); return; }
            try
            {
                List<Sensor> all = Fetch(Url);
                o.AppendLine("LibreHardwareMonitor: " + all.Count + " sensors, picked CPU temp " + PickCpuTemp(all) + ", CPU fan " + PickCpuFan(all));
                foreach (Sensor s in all)
                    if (s.Type == "Fan" || s.Type == "Temperature" && IsCpu(s.Id)) o.AppendLine("  " + s.Id + " \"" + s.Name + "\" " + s.Value);
            }
            catch (Exception e)
            {
                if (!IsExpected(e)) throw;
                o.AppendLine("LibreHardwareMonitor: running, but its web server did not answer (" + e.Message + ")");
            }
        }
    }
}
