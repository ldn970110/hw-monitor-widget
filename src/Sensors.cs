// 感測器層：所有硬體資料都在這裡讀取，不碰介面。
// 盡量直接呼叫 Windows API（PDH / 電池 IOCTL / D3DKMT），避免輪詢 WMI 造成額外耗電。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace HwMonitor
{
    /// <summary>某一瞬間的所有讀數。null 代表讀不到，介面會顯示「—」。</summary>
    public class Snapshot
    {
        public double? PLoad, PGhz, ELoad, EGhz, C3;
        public bool Hybrid;              // false = 沒有 P/E 之分，全部核心都算在 P 裡
        public int Cores, Threads;
        public double RamUsedGb, RamTotalGb;

        public string TempSource = "ACPI";
        public double? Temp1;
        public double? GpuTemp;
        public string GpuName;
        public double? CpuWatts, GpuWatts;   // 插電時也讀得到
        public bool GpuSkipped;          // 用電池且為雙顯卡時不查 GPU，避免把獨顯叫醒

        public bool FansNeedAdmin;       // Acer 機種：要管理員權限才讀得到風扇
        public int? Fan1, Fan2;          // CPU 風扇、GPU 風扇

        public string NetKind = "WI-FI";
        public string NetName;
        public string NetIp;
        public string VpnName;           // null = 沒有連 VPN
        public bool VpnFull;             // false = 只有部分流量走 VPN
        public long NetSpeed;            // 連線速率（理論上限）
        public double? NetDown, NetUp;   // 即時流量，bit/s

        public HardwareInfo Hardware;    // CPU 與記憶體型號，剛啟動還沒讀完時為 null
        public BatteryReading Battery;   // null = 沒有電池
        public double? SmoothedWatts;    // 平滑後的功率（絕對值），用來估計時間
    }

    public class BatteryReading
    {
        public bool Online, Charging, Discharging;
        public double RemainingWh, FullWh, DesignWh;
        public double? Volts;
        public double? Watts;            // 正 = 充電，負 = 放電
        public double Percent { get { return FullWh > 0 ? Math.Min(100, RemainingWh / FullWh * 100) : 0; } }
    }

    public sealed class Sampler : IDisposable
    {
        readonly CpuCounters cpu = new CpuCounters();
        readonly GpuTemperature gpu = new GpuTemperature();
        readonly AcerSensors acer;
        readonly NvidiaPower nvidia = new NvidiaPower();
        readonly bool fansNeedAdmin;
        readonly NetworkRate rate = new NetworkRate();
        NetworkInterface nic;
        volatile HardwareInfo hardware;
        int tick;
        double? smoothWatts;
        bool lastCharging, lastDischarging;
        Snapshot last = new Snapshot();

        public Sampler()
        {
            ThreadPool.QueueUserWorkItem(delegate { hardware = HardwareInfo.Load(); });
            if (IsElevated()) acer = AcerSensors.TryOpen();
            else fansNeedAdmin = AcerSensors.IsSupported();
        }

        public static bool IsElevated()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>每秒呼叫一次；變化慢的項目會沿用上一次的值。</summary>
        public Snapshot Sample()
        {
            Snapshot s = new Snapshot();
            s.FansNeedAdmin = fansNeedAdmin;
            s.Hardware = hardware;

            double? zone;
            cpu.Read(s, out zone);
            ReadMemory(s);
            s.Battery = BatteryDevice.Read();
            UpdateSmoothing(s);

            // 溫度與風扇：每 2 秒
            if (tick % 2 == 0)
            {
                s.Temp1 = zone;
                bool onBattery = s.Battery != null && !s.Battery.Online;
                gpu.Read(s, onBattery);
                s.GpuWatts = nvidia.Read(s.GpuSkipped);
                if (acer != null) acer.Read(s);
            }
            else
            {
                s.TempSource = last.TempSource;
                s.Temp1 = last.Temp1;
                s.GpuWatts = last.GpuWatts;
                s.GpuName = last.GpuName; s.GpuTemp = last.GpuTemp; s.GpuSkipped = last.GpuSkipped;
                s.Fan1 = last.Fan1; s.Fan2 = last.Fan2;
            }

            // 網路：每 5 秒
            if (tick % 5 == 0)
            {
                try { nic = NetworkInfo.Read(s); } catch (NetworkInformationException) { }
            }
            else
            {
                s.VpnName = last.VpnName; s.VpnFull = last.VpnFull;
                s.NetKind = last.NetKind; s.NetName = last.NetName; s.NetIp = last.NetIp; s.NetSpeed = last.NetSpeed;
            }

            rate.Read(s, nic);

            tick++;
            last = s;
            return s;
        }

        void UpdateSmoothing(Snapshot s)
        {
            BatteryReading b = s.Battery;
            if (b == null || b.Watts == null || b.Watts.Value == 0) { smoothWatts = null; return; }
            double w = Math.Abs(b.Watts.Value);
            if (smoothWatts == null || b.Charging != lastCharging || b.Discharging != lastDischarging) smoothWatts = w;
            else smoothWatts = smoothWatts * 0.95 + w * 0.05;   // 約 20 秒的平滑，避免剩餘時間亂跳
            lastCharging = b.Charging; lastDischarging = b.Discharging;
            s.SmoothedWatts = smoothWatts;
        }

        static void ReadMemory(Snapshot s)
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref m)) return;
            s.RamTotalGb = m.ullTotalPhys / 1073741824.0;
            s.RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        }

        public void Dispose()
        {
            cpu.Dispose();
            nvidia.Dispose();
            if (acer != null) acer.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    }

    // ───────────────────────── CPU 與 ACPI 溫度（效能計數器） ─────────────────────────
    sealed class CpuCounters : IDisposable
    {
        const uint FMT_DOUBLE_NOCAP = 0x00000200 | 0x00008000;
        const uint PDH_MORE_DATA = 0x800007D2;

        IntPtr query, load, freq, baseFreq, perf, c3, thermal, energy;
        int physicalCores;
        readonly HashSet<int> pCores = new HashSet<int>();
        readonly HashSet<int> eCores = new HashSet<int>();

        public CpuCounters()
        {
            FindCoreTypes();
            PdhOpenQuery(null, IntPtr.Zero, out query);
            load = Add(@"\Processor Information(*)\% Processor Utility");
            freq = Add(@"\Processor Information(*)\Actual Frequency");
            if (freq == IntPtr.Zero)      // 較舊的 Windows 10 沒有這個計數器，改用 基準頻率 x 效能百分比
            {
                baseFreq = Add(@"\Processor Information(*)\Processor Frequency");
                perf = Add(@"\Processor Information(*)\% Processor Performance");
            }
            c3 = Add(@"\Processor Information(_Total)\% C3 Time");
            thermal = Add(@"\Thermal Zone Information(*)\High Precision Temperature");
            energy = Add(@"\Energy Meter(*)\Power");       // CPU 內建的功率計量（RAPL），需要 Windows 11
            PdhCollectQueryData(query);   // 百分比類計數器需要前一筆才能算差值
        }

        IntPtr Add(string path)
        {
            IntPtr h;
            return PdhAddEnglishCounter(query, path, IntPtr.Zero, out h) == 0 ? h : IntPtr.Zero;
        }

        public void Read(Snapshot s, out double? zone)
        {
            zone = null;
            if (PdhCollectQueryData(query) != 0) return;

            Dictionary<string, double> loads = Values(load), freqs = Values(freq);
            if (freq == IntPtr.Zero)
            {
                Dictionary<string, double> p = Values(perf);
                double pct;
                foreach (KeyValuePair<string, double> kv in Values(baseFreq))
                    if (p.TryGetValue(kv.Key, out pct)) freqs[kv.Key] = kv.Value * pct / 100;
            }
            s.Hybrid = eCores.Count > 0;
            s.Cores = physicalCores;
            s.Threads = pCores.Count + eCores.Count;
            s.PLoad = Average(loads, pCores, 100);
            s.ELoad = Average(loads, eCores, 100);
            s.PGhz = Average(freqs, pCores, double.MaxValue) / 1000;
            s.EGhz = Average(freqs, eCores, double.MaxValue) / 1000;
            foreach (double v in Values(c3).Values) s.C3 = Math.Min(100, v);

            // 單位是 mW；PKG 是整顆 CPU（含內顯），其他項目只是其中一部分
            foreach (KeyValuePair<string, double> kv in Values(energy))
                if (kv.Key.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase) && kv.Value > 0)
                    s.CpuWatts = (s.CpuWatts ?? 0) + kv.Value / 1000;

            // 單位是 0.1 K；多個溫度區時取最高的
            foreach (double v in Values(thermal).Values)
            {
                double c = v / 10.0 - 273.15;
                if (c > 0 && c < 130 && (zone == null || c > zone)) zone = c;
            }
        }

        static double? Average(Dictionary<string, double> values, HashSet<int> cores, double cap)
        {
            double sum = 0; int n = 0;
            foreach (KeyValuePair<string, double> kv in values)
            {
                int comma = kv.Key.IndexOf(','), index;   // 名稱格式為「節點,邏輯處理器」
                if (comma < 0 || !int.TryParse(kv.Key.Substring(comma + 1), out index) || !cores.Contains(index)) continue;
                sum += Math.Min(cap, kv.Value); n++;
            }
            return n == 0 ? (double?)null : sum / n;
        }

        static Dictionary<string, double> Values(IntPtr counter)
        {
            Dictionary<string, double> result = new Dictionary<string, double>();
            if (counter == IntPtr.Zero) return result;
            uint size = 0, count = 0;
            if (PdhGetFormattedCounterArray(counter, FMT_DOUBLE_NOCAP, ref size, ref count, IntPtr.Zero) != PDH_MORE_DATA) return result;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, FMT_DOUBLE_NOCAP, ref size, ref count, buf) != 0) return result;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buf + i * 24;      // { LPWSTR name; DWORD status; double value }
                    uint status = (uint)Marshal.ReadInt32(item, 8);
                    if (status > 1) continue;        // 0 = VALID_DATA, 1 = NEW_DATA
                    result[Marshal.PtrToStringUni(Marshal.ReadIntPtr(item))] =
                        BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return result;
        }

        /// <summary>用 EfficiencyClass 區分 P-core / E-core（數字大的是效能核心）。</summary>
        void FindCoreTypes()
        {
            uint len = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
            IntPtr buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return;
                List<KeyValuePair<int, ulong>> cores = new List<KeyValuePair<int, ulong>>();
                int top = 0;
                for (int off = 0; off < len; off += Marshal.ReadInt32(buf, off + 4))
                {
                    int cls = Marshal.ReadByte(buf, off + 9);
                    cores.Add(new KeyValuePair<int, ulong>(cls, (ulong)Marshal.ReadInt64(buf, off + 32)));
                    top = Math.Max(top, cls);
                }
                physicalCores = cores.Count;
                foreach (KeyValuePair<int, ulong> c in cores)
                    for (int bit = 0; bit < 64; bit++)
                        if ((c.Value >> bit & 1) != 0) (c.Key == top ? pCores : eCores).Add(bit);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public void Dispose() { if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; } }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
        static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
        static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
        static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint fmt, ref uint size, ref uint count, IntPtr buf);
        [DllImport("pdh.dll")]
        static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buf, ref uint len);
    }

    // ───────────────────────── 電池（直接問電池驅動） ─────────────────────────
    static class BatteryDevice
    {
        const uint QUERY_TAG = 0x294040, QUERY_INFO = 0x294044, QUERY_STATUS = 0x29404C;
        static readonly Guid BatteryClass = new Guid("72631e54-78A4-11d0-bcf7-00aa00b7b32a");

        public static BatteryReading Read()
        {
            foreach (string path in InterfacePaths())
            {
                using (SafeFileHandle h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue;
                    int[] tag = new int[1];
                    if (!Ioctl(h, QUERY_TAG, new int[1], tag) || tag[0] == 0) continue;

                    int[] info = new int[9];
                    int[] status = new int[4];
                    if (!Ioctl(h, QUERY_INFO, new int[] { tag[0], 0, 0 }, info)) continue;
                    if (!Ioctl(h, QUERY_STATUS, new int[] { tag[0], 0, 0, 0, 0 }, status)) continue;

                    BatteryReading b = new BatteryReading();
                    b.Online = (status[0] & 1) != 0;
                    b.Discharging = (status[0] & 2) != 0;
                    b.Charging = (status[0] & 4) != 0;
                    b.DesignWh = info[3] / 1000.0;
                    b.FullWh = info[4] / 1000.0;
                    b.RemainingWh = status[1] / 1000.0;
                    if (status[2] > 0) b.Volts = status[2] / 1000.0;
                    if (status[3] != int.MinValue)      // 0x80000000 = 未知
                    {
                        double w = Math.Abs(status[3] / 1000.0);
                        b.Watts = b.Discharging ? -w : w;
                    }
                    return b;
                }
            }
            return null;
        }

        static string[] InterfacePaths()
        {
            Guid g = BatteryClass;
            uint len;
            if (CM_Get_Device_Interface_List_Size(out len, ref g, null, 0) != 0 || len <= 1) return new string[0];
            char[] buf = new char[len];
            if (CM_Get_Device_Interface_List(ref g, null, buf, len, 0) != 0) return new string[0];
            return new string(buf).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static bool Ioctl(SafeFileHandle h, uint code, int[] input, int[] output)
        {
            uint got;
            return DeviceIoControl(h, code, input, input.Length * 4, output, output.Length * 4, out got, IntPtr.Zero);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
        static extern int CM_Get_Device_Interface_List_Size(out uint len, ref Guid cls, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
        static extern int CM_Get_Device_Interface_List(ref Guid cls, string id, [Out] char[] buf, uint len, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, int[] inBuf, int inSize, [Out] int[] outBuf, int outSize, out uint got, IntPtr overlapped);
    }

    // ───────────────────────── GPU 溫度與風扇（與工作管理員同一個來源） ─────────────────────────
    sealed class GpuTemperature
    {
        const int REGISTRYINFO = 8, ADAPTERTYPE = 15, ADAPTERPERFDATA = 62;
        const int SOFTWARE_DEVICE = 1 << 2, HYBRID_DISCRETE = 1 << 4;
        readonly List<uint> adapters = new List<uint>();
        readonly List<string> names = new List<string>();
        readonly string mainName;        // 獨顯優先；讀不到溫度時也能顯示名稱
        readonly bool hybrid;

        public GpuTemperature()
        {
            IntPtr buf = Marshal.AllocHGlobal(4 + 16 * 20);
            try
            {
                if (D3DKMTEnumAdapters(buf) != 0) return;
                int n = Marshal.ReadInt32(buf);
                bool discrete = false;
                for (int i = 0; i < n; i++)
                {
                    uint handle = (uint)Marshal.ReadInt32(buf, 4 + i * 20);
                    byte[] type = Query(handle, ADAPTERTYPE, 4);
                    if (type == null) continue;
                    int flags = BitConverter.ToInt32(type, 0);
                    if ((flags & SOFTWARE_DEVICE) != 0) continue;
                    if ((flags & HYBRID_DISCRETE) != 0) discrete = true;
                    byte[] info = Query(handle, REGISTRYINFO, 2080);      // 開頭是 260 個 UTF-16 字元的名稱
                    string name = info == null ? null : HardwareInfo.ShortGpu(Encoding.Unicode.GetString(info, 0, 520).Split('\0')[0]);
                    if (mainName == null || (flags & HYBRID_DISCRETE) != 0) mainName = name;
                    adapters.Add(handle);
                    names.Add(name);
                }
                // 開「僅獨立顯卡」時獨顯仍帶有這個標記，但系統只剩一張顯卡且一直醒著，可以放心讀
                hybrid = discrete && adapters.Count > 1;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public void Read(Snapshot s, bool onBattery)
        {
            s.GpuName = mainName;
            s.GpuSkipped = hybrid && onBattery;
            if (s.GpuSkipped) return;
            for (int i = 0; i < adapters.Count; i++)
            {
                byte[] d = Query(adapters[i], ADAPTERPERFDATA, 64);
                if (d == null) continue;
                double c = BitConverter.ToUInt32(d, 56) / 10.0;
                if (c <= 0 || c >= 130 || (s.GpuTemp != null && c <= s.GpuTemp)) continue;
                s.GpuTemp = c;
                s.GpuName = names[i];
                // 停轉時也是 0，分不出「停轉」和「不支援」，所以只有轉動時才回報
                int rpm = BitConverter.ToInt32(d, 48);
                s.Fan2 = rpm > 0 && rpm < 20000 ? rpm : (int?)null;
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

    // ───────────────────────── NVIDIA 顯示卡功率（驅動內附的 NVML） ─────────────────────────
    sealed class NvidiaPower : IDisposable
    {
        bool open, unavailable;
        IntPtr device;

        /// <summary>skip 為 true 時會關閉連線，讓獨顯可以休眠。</summary>
        public double? Read(bool skip)
        {
            if (skip) { Dispose(); return null; }
            if (unavailable) return null;
            try
            {
                if (!open)
                {
                    if (nvmlInit_v2() != 0) { unavailable = true; return null; }
                    open = true;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out device) != 0) { Dispose(); unavailable = true; return null; }
                }
                uint milliwatts;
                return nvmlDeviceGetPowerUsage(device, out milliwatts) == 0 ? milliwatts / 1000.0 : (double?)null;
            }
            catch (DllNotFoundException) { unavailable = true; return null; }          // 沒有 NVIDIA 顯示卡
            catch (EntryPointNotFoundException) { unavailable = true; return null; }
        }

        public void Dispose() { if (open) { nvmlShutdown(); open = false; } }

        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlInit_v2();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlShutdown();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    }

    // ───────────────────────── Acer Nitro / Predator 韌體感測器（需系統管理員） ─────────────────────────
    // 只呼叫讀取用的 GetGamingSysInfo，不會更動風扇或效能設定。
    sealed class AcerSensors : IDisposable
    {
        const uint CPU_TEMP = 0x01, CPU_FAN = 0x02, GPU_FAN = 0x06;
        readonly ManagementObject device;
        AcerSensors(ManagementObject d) { device = d; }

        /// <summary>這台有沒有 Acer 的介面。只查類別定義，不需要管理員權限。</summary>
        public static bool IsSupported()
        {
            try
            {
                using (ManagementClass c = new ManagementClass(@"root\wmi", "AcerGamingFunction", null)) { c.Get(); return true; }
            }
            catch (ManagementException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static AcerSensors TryOpen()
        {
            try
            {
                using (ManagementObjectSearcher q = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM AcerGamingFunction"))
                    foreach (ManagementObject o in q.Get()) return new AcerSensors(o);
            }
            catch (ManagementException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        public void Read(Snapshot s)
        {
            int? t = Get(CPU_TEMP);
            if (t != null && t > 0 && t < 130) { s.Temp1 = t; s.TempSource = "ACER EC"; }
            s.Fan1 = Get(CPU_FAN);
            s.Fan2 = Get(GPU_FAN) ?? s.Fan2;
        }

        int? Get(uint sensor)
        {
            try
            {
                using (ManagementBaseObject p = device.GetMethodParameters("GetGamingSysInfo"))
                {
                    p["gmInput"] = 1u | sensor << 8;
                    using (ManagementBaseObject r = device.InvokeMethod("GetGamingSysInfo", p, null))
                    {
                        ulong v = Convert.ToUInt64(r["gmOutput"]);
                        if ((v & 0xFF) != 0) return null;      // 低 8 位元是錯誤碼
                        return (int)(v >> 8 & 0xFFFF);
                    }
                }
            }
            catch (ManagementException) { return null; }
            catch (COMException) { return null; }
        }

        public void Dispose() { device.Dispose(); }
    }

    // ───────────────────────── 網路 ─────────────────────────
    /// <summary>由網卡的累計位元組數算出即時速度。</summary>
    sealed class NetworkRate
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        string id;
        long received, sent;

        public void Read(Snapshot s, NetworkInterface nic)
        {
            if (nic == null) { id = null; return; }
            try
            {
                IPInterfaceStatistics now = nic.GetIPStatistics();
                double seconds = clock.Elapsed.TotalSeconds;
                clock.Restart();
                // 剛換網卡，或面板隱藏一陣子後再打開時，這一筆只當作起點
                if (nic.Id == id && seconds > 0 && seconds < 5)
                {
                    s.NetDown = Math.Max(0, now.BytesReceived - received) * 8 / seconds;
                    s.NetUp = Math.Max(0, now.BytesSent - sent) * 8 / seconds;
                }
                id = nic.Id; received = now.BytesReceived; sent = now.BytesSent;
            }
            catch (NetworkInformationException) { id = null; }
        }
    }

    static class NetworkInfo
    {
        /// <summary>填入目前使用中的網路，並傳回該網卡（未連線時為 null）。</summary>
        public static NetworkInterface Read(Snapshot s)
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            HashSet<string> rasVpns = Vpn.RasConnections();
            Vpn.Read(s, all, rasVpns);

            NetworkInterface pick = null, dialup = null;
            bool hasWifi = false;
            foreach (NetworkInterface n in all)
            {
                if (Vpn.Identify(n.Name, n.Description, n.NetworkInterfaceType, rasVpns) != null) continue;      // 這裡只找實體網路
                if (n.NetworkInterfaceType == NetworkInterfaceType.Ppp && n.OperationalStatus == OperationalStatus.Up) dialup = n;
                bool wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                hasWifi |= wifi;
                if (!wifi && n.NetworkInterfaceType != NetworkInterfaceType.Ethernet) continue;
                if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                if (pick == null || wifi) pick = n;
                if (wifi) break;
            }
            if (pick == null) pick = dialup;             // PPPoE 寬頻撥接：閘道在撥接介面上，不在網路卡上
            if (pick == null) { s.NetKind = hasWifi ? "WI-FI" : "ETHERNET"; return null; }

            s.NetKind = pick.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "WI-FI" : "ETHERNET";
            s.NetSpeed = pick.Speed;
            foreach (UnicastIPAddressInformation a in pick.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork) { s.NetIp = a.Address.ToString(); break; }
            s.NetName = NetworkName(new Guid(pick.Id)) ?? pick.Name;
            return pick;
        }

        // 直接查 SSID 需要開啟定位權限，所以改問 Windows 的網路清單。
        static string NetworkName(Guid adapter)
        {
            object manager = null;
            try
            {
                manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                foreach (INetworkConnection c in (IEnumerable)((INetworkListManager)manager).GetNetworkConnections())
                {
                    if (c.GetAdapterId() != adapter) continue;
                    return c.GetNetwork().GetName();
                }
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            finally { if (manager != null) Marshal.ReleaseComObject(manager); }
            return null;
        }

        // 只宣告用得到的方法；順序必須和系統的 netlistmgr.h 相同
        [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface INetworkListManager
        {
            [return: MarshalAs(UnmanagedType.IDispatch)] object GetNetworks(int flags);
            INetwork GetNetwork(Guid id);
            [return: MarshalAs(UnmanagedType.IDispatch)] object GetNetworkConnections();
        }
        [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface INetworkConnection
        {
            INetwork GetNetwork();
            bool IsConnectedToInternet { get; }
            bool IsConnected { get; }
            int GetConnectivity();
            Guid GetConnectionId();
            Guid GetAdapterId();
        }
        [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface INetwork
        {
            string GetName();
        }
    }
}
