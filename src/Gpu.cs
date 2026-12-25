// 顯示卡：NVIDIA 直接問驅動內附的 NVML；其他廠牌用 D3DKMT（與工作管理員同一個來源）。
// 有內顯又有獨顯時，一律以獨顯為主。不能用溫度挑，因為待機時內顯常比獨顯還熱。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace HwMonitor
{
    sealed class GpuSensors : IDisposable
    {
        readonly DisplayAdapters adapters = new DisplayAdapters();
        readonly Nvml nvml = new Nvml();

        public void Read(Snapshot s, bool onBattery)
        {
            DisplayAdapters.Adapter main = adapters.Main;
            if (main != null) s.GpuName = HardwareInfo.ShortGpu(main.Name);

            // 用電池且內顯、獨顯同時啟用時不查，讓獨顯可以休眠
            s.GpuSkipped = adapters.Hybrid && onBattery;
            if (s.GpuSkipped) { nvml.Close(); return; }

            if (nvml.Read(s)) return;
            if (main != null) adapters.ReadSensors(main, s);
        }

        public void Dispose() { nvml.Close(); adapters.Dispose(); }

        /// <summary>診斷用：列出每張顯示卡與每個步驟的結果。</summary>
        public static void Describe(StringBuilder o)
        {
            using (DisplayAdapters d = new DisplayAdapters()) d.Describe(o);
            Nvml n = new Nvml();
            Snapshot s = new Snapshot();
            bool ok = n.Read(s);
            o.AppendLine("NVML: " + (ok ? "OK" : "failed") + " (" + n.LastStep + ")");
            if (ok) o.AppendLine("  " + s.GpuName + ", temp " + s.GpuTemp + ", power " + s.GpuWatts + ", fan " + s.Fan2 + ", load " + s.GpuLoad + ", memory " + s.GpuMemUsedGb + " / " + s.GpuMemTotalGb + " GB");
            n.Close();
        }
    }

    // ───────────────────────── 所有廠牌：D3DKMT ─────────────────────────
    sealed class DisplayAdapters : IDisposable
    {
        public sealed class Adapter
        {
            public uint Handle;
            public string Name = "";
            public int Flags;
            public ulong Memory;      // 專用顯示記憶體
            public string Luid;       // 效能計數器用這個名稱辨認顯示卡
        }

        const int SEGMENTSIZE = 3, REGISTRYINFO = 8, ADAPTERTYPE = 15, ADAPTERPERFDATA = 62;
        const int SOFTWARE_DEVICE = 1 << 2, HYBRID_DISCRETE = 1 << 4;
        readonly List<Adapter> list = new List<Adapter>();
        readonly int status;

        public readonly Adapter Main;
        public readonly bool Hybrid;

        public DisplayAdapters()
        {
            IntPtr buf = Marshal.AllocHGlobal(4 + 16 * 20);
            try
            {
                status = D3DKMTEnumAdapters(buf);
                if (status != 0) return;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    Adapter a = new Adapter();
                    a.Handle = (uint)Marshal.ReadInt32(buf, 4 + i * 20);
                    a.Luid = "luid_0x" + Marshal.ReadInt32(buf, 12 + i * 20).ToString("X8") + "_0x" + Marshal.ReadInt32(buf, 8 + i * 20).ToString("X8") + "_";
                    byte[] type = Query(a.Handle, ADAPTERTYPE, 4);
                    if (type == null) continue;
                    a.Flags = BitConverter.ToInt32(type, 0);
                    if ((a.Flags & SOFTWARE_DEVICE) != 0) continue;
                    byte[] info = Query(a.Handle, REGISTRYINFO, 2080);      // 開頭是 260 個 UTF-16 字元的名稱
                    if (info != null) a.Name = Encoding.Unicode.GetString(info, 0, 520).Split('\0')[0];
                    byte[] memory = Query(a.Handle, SEGMENTSIZE, 24);
                    if (memory != null) a.Memory = BitConverter.ToUInt64(memory, 0);
                    list.Add(a);
                    // 開「僅獨立顯卡」時獨顯仍帶有這個標記，但只剩一張顯卡且一直醒著，所以要兩張以上才算
                    if ((a.Flags & HYBRID_DISCRETE) != 0) Hybrid = true;
                }
                Hybrid &= list.Count > 1;
                Main = Pick(list);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>NVIDIA 優先，其次是專用記憶體最大的。</summary>
        public static Adapter Pick(List<Adapter> all)
        {
            Adapter best = null;
            foreach (Adapter a in all)
                if (best == null || IsNvidia(a) && !IsNvidia(best) || IsNvidia(a) == IsNvidia(best) && a.Memory > best.Memory) best = a;
            return best;
        }

        static bool IsNvidia(Adapter a) { return a.Name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0; }

        public void ReadSensors(Adapter a, Snapshot s)
        {
            ReadUsage(a, s);
            byte[] d = Query(a.Handle, ADAPTERPERFDATA, 64);
            if (d == null) return;
            double c = BitConverter.ToUInt32(d, 56) / 10.0;
            if (c > 0 && c < 130) s.GpuTemp = c;
            // 停轉時也是 0，分不出「停轉」和「不支援」，所以只有轉動時才回報
            int rpm = BitConverter.ToInt32(d, 48);
            if (rpm > 0 && rpm < 20000) s.Fan2 = rpm;
        }

        // 使用率與顯示記憶體：與工作管理員相同的效能計數器。第一次呼叫只有基準值，下一次才有使用率
        PdhQuery pdh;
        IntPtr engines, dedicated;

        void ReadUsage(Adapter a, Snapshot s)
        {
            if (pdh == null)
            {
                pdh = new PdhQuery();
                engines = pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
                dedicated = pdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            }
            if (!pdh.Collect()) return;
            s.GpuLoad = BusiestEngine(PdhQuery.Values(engines), a.Luid);
            if (a.Memory < 1UL << 30) return;      // 內顯只有一小塊保留區，顯示出來沒有意義
            foreach (KeyValuePair<string, double> kv in PdhQuery.Values(dedicated))
                if (kv.Key.StartsWith(a.Luid, StringComparison.OrdinalIgnoreCase))
                {
                    s.GpuMemUsedGb = (s.GpuMemUsedGb ?? 0) + kv.Value / 1073741824;
                    s.GpuMemTotalGb = a.Memory / 1073741824.0;
                }
        }

        /// <summary>名稱格式為 pid_1_luid_0x0_0x1_phys_0_eng_3_engtype_3D：同一個引擎把各程式相加，再取最忙的引擎。</summary>
        public static double? BusiestEngine(Dictionary<string, double> values, string luid)
        {
            Dictionary<string, double> engine = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> kv in values)
            {
                int at = kv.Key.IndexOf(luid, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                double sum;
                string name = kv.Key.Substring(at);
                engine.TryGetValue(name, out sum);
                engine[name] = sum + kv.Value;
            }
            double? max = null;
            foreach (double v in engine.Values) if (max == null || v > max) max = v;
            return max == null ? max : Math.Min(100, max.Value);
        }

        public void Dispose() { if (pdh != null) { pdh.Dispose(); pdh = null; } }

        public void Describe(StringBuilder o)
        {
            foreach (Adapter a in list) ReadUsage(a, new Snapshot());
            o.AppendLine("D3DKMT status " + status + ", hybrid " + Hybrid);
            foreach (Adapter a in list)
            {
                Snapshot s = new Snapshot();
                System.Threading.Thread.Sleep(500);      // 使用率要隔一段時間才算得準
                ReadSensors(a, s);
                o.AppendLine("  " + (a == Main ? "* " : "- ") + a.Name + ", flags 0x" + a.Flags.ToString("X") + ", memory " + a.Memory / 1048576 + " MB, temp " + s.GpuTemp + ", fan " + s.Fan2 + ", load " + s.GpuLoad + ", used " + s.GpuMemUsedGb + " GB");
            }
        }

        static byte[] Query(uint adapter, int type, int size)
        {
            IntPtr data = Marshal.AllocHGlobal(size);
            try
            {
                byte[] managed = new byte[size];
                Marshal.Copy(managed, 0, data, size);
                QUERYADAPTERINFO q = new QUERYADAPTERINFO();
                q.hAdapter = adapter; q.Type = type; q.pData = data; q.Size = (uint)size;
                if (D3DKMTQueryAdapterInfo(ref q) != 0) return null;
                Marshal.Copy(data, managed, 0, size);
                return managed;
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct QUERYADAPTERINFO { public uint hAdapter; public int Type; public IntPtr pData; public uint Size; }
        [DllImport("gdi32.dll")]
        static extern int D3DKMTEnumAdapters(IntPtr p);
        [DllImport("gdi32.dll")]
        static extern int D3DKMTQueryAdapterInfo(ref QUERYADAPTERINFO q);
    }

    // ───────────────────────── NVIDIA：NVML ─────────────────────────
    sealed class Nvml
    {
        const int RetrySeconds = 15;      // 開機時驅動可能還沒準備好，所以失敗後要再試
        bool open, missing, noFanRpm, noMemoryV2;
        DateTime retryAt = DateTime.MinValue;
        IntPtr device;
        string name;

        public string LastStep = "not tried";

        /// <summary>讀到溫度才算成功；失敗時不更動 s，由呼叫端改用其他來源。</summary>
        public bool Read(Snapshot s)
        {
            if (missing || !open && DateTime.UtcNow < retryAt) return false;
            try
            {
                if (!open && !Open()) { Fail(); return false; }

                uint value;
                int r = nvmlDeviceGetTemperature(device, 0, out value);
                if (r != 0) { LastStep = "temperature error " + r; Fail(); return false; }
                s.GpuName = name;
                s.GpuTemp = value;
                if (nvmlDeviceGetPowerUsage(device, out value) == 0) s.GpuWatts = value / 1000.0;
                UTILIZATION u;
                if (nvmlDeviceGetUtilizationRates(device, out u) == 0) s.GpuLoad = u.Gpu;
                ReadMemory(s);
                ReadFan(s);
                LastStep = "ok";
                return true;
            }
            catch (DllNotFoundException) { LastStep = "nvml.dll not found"; missing = true; return false; }      // 沒有 NVIDIA 驅動
            catch (EntryPointNotFoundException e) { LastStep = e.Message; missing = true; return false; }
        }

        // 有多張 NVIDIA 時，選記憶體最大的
        bool Open()
        {
            int r = nvmlInit_v2();
            if (r != 0) { LastStep = "init error " + r; return false; }
            open = true;
            uint count;
            r = nvmlDeviceGetCount_v2(out count);
            if (r != 0 || count == 0) { LastStep = "count error " + r + ", devices " + count; return false; }
            ulong most = 0; bool found = false;
            for (uint i = 0; i < count; i++)
            {
                IntPtr d; MEMORY m;
                r = nvmlDeviceGetHandleByIndex_v2(i, out d);
                if (r != 0) { LastStep = "handle error " + r; continue; }
                if (nvmlDeviceGetMemoryInfo(d, out m) != 0) m.Total = 0;
                if (found && m.Total <= most) continue;
                device = d; most = m.Total; found = true;
            }
            if (!found) return false;
            byte[] text = new byte[96];
            nvmlDeviceGetName(device, text, (uint)text.Length);
            name = HardwareInfo.ShortGpu(Encoding.ASCII.GetString(text).Split('\0')[0]);
            return true;
        }

        void ReadMemory(Snapshot s)
        {
            ulong used, total;
            MEMORY2 m = new MEMORY2();
            m.Version = (uint)Marshal.SizeOf(typeof(MEMORY2)) | 2u << 24;
            if (!noMemoryV2)
                try { noMemoryV2 = nvmlDeviceGetMemoryInfo_v2(device, ref m) != 0; }
                catch (EntryPointNotFoundException) { noMemoryV2 = true; }      // 較舊的驅動
            if (!noMemoryV2) { used = m.Used; total = m.Total; }
            else
            {
                MEMORY old;                                                    // 舊版的 Used 會多算驅動保留的部分
                if (nvmlDeviceGetMemoryInfo(device, out old) != 0) return;
                used = old.Used; total = old.Total;
            }
            s.GpuMemUsedGb = used / 1073741824.0;
            s.GpuMemTotalGb = total / 1073741824.0;
        }

        void ReadFan(Snapshot s)
        {
            if (noFanRpm) return;
            try
            {
                FANSPEED f = new FANSPEED();
                f.Version = (uint)Marshal.SizeOf(typeof(FANSPEED)) | 1u << 24;
                if (nvmlDeviceGetFanSpeedRPM(device, ref f) == 0) s.Fan2 = (int)f.Speed; else noFanRpm = true;   // 筆電通常不支援
            }
            catch (EntryPointNotFoundException) { noFanRpm = true; }      // 較舊的驅動
        }

        void Fail()
        {
            Close();
            retryAt = DateTime.UtcNow.AddSeconds(RetrySeconds);
        }

        public void Close() { if (open) { open = false; nvmlShutdown(); } }

        [StructLayout(LayoutKind.Sequential)] struct MEMORY { public ulong Total, Free, Used; }
        [StructLayout(LayoutKind.Sequential)] struct MEMORY2 { public uint Version; public ulong Total, Reserved, Free, Used; }
        [StructLayout(LayoutKind.Sequential)] struct UTILIZATION { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)] struct FANSPEED { public uint Version, Fan, Speed; }

        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlInit_v2();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlShutdown();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out MEMORY memory);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetMemoryInfo_v2(IntPtr device, ref MEMORY2 memory);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out UTILIZATION rates);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetName(IntPtr device, [Out] byte[] name, uint length);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint celsius);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetFanSpeedRPM(IntPtr device, ref FANSPEED speed);
    }
}
