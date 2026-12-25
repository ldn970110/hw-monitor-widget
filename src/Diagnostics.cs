// 匯出診斷資訊：某台電腦讀不到數值時，用來看是哪一步失敗。
// 只寫硬體與感測器資料，不含網路名稱、IP、使用者名稱。
using System;
using System.IO;
using System.Text;
using System.Threading;

namespace HwMonitor
{
    static class Diagnostics
    {
        public static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "diagnostics." + Environment.MachineName + ".txt"); } }

        /// <summary>寫入檔案並傳回路徑。約需 3 秒，請在背景執行。</summary>
        public static string Export()
        {
            StringBuilder o = new StringBuilder();
            o.AppendLine("Hardware Monitor diagnostics " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            o.AppendLine("Windows build " + Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild", "?") + ", administrator " + Sampler.IsElevated());
            HardwareInfo h = HardwareInfo.Load();
            o.AppendLine("CPU " + h.Cpu + " | RAM " + h.Ram);
            o.AppendLine();
            GpuSensors.Describe(o);
            LibreHwMonitor.Describe(o);
            o.AppendLine();
            using (Sampler sampler = new Sampler())
                for (int i = 0; i < 3; i++)
                {
                    Thread.Sleep(1000);
                    Snapshot s = sampler.Sample();
                    o.AppendLine("Sample " + (i + 1) + ": hybrid CPU " + s.Hybrid + ", " + s.Cores + "C/" + s.Threads + "T, load " + s.PLoad + " / " + s.ELoad + ", GHz " + s.PGhz + " / " + s.EGhz + ", C3 " + s.C3);
                    o.AppendLine("  CPU temp " + s.Temp1 + " (" + s.TempSource + "), CPU W " + s.CpuWatts + ", GPU " + s.GpuName + ", temp " + s.GpuTemp + ", load " + s.GpuLoad + ", memory " + s.GpuMemUsedGb + " / " + s.GpuMemTotalGb + ", W " + s.GpuWatts + ", skipped " + s.GpuSkipped);
                    o.AppendLine("  fans " + s.Fan1 + " / " + s.Fan2 + ", fans need admin " + s.FansNeedAdmin + ", network " + s.NetKind + " " + s.NetSpeed / 1000000 + " Mbps, battery " + (s.Battery != null));
                }
            File.WriteAllText(FilePath, o.ToString(), Encoding.UTF8);
            return FilePath;
        }
    }
}
