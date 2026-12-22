// CPU 與記憶體型號：開啟程式後在背景讀一次，之後不會再變。GPU 名稱由 GpuTemperature 一併提供。
using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HwMonitor
{
    public class HardwareInfo
    {
        public string Cpu = "", Ram = "";

        public static HardwareInfo Load()
        {
            HardwareInfo h = new HardwareInfo();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                if (k != null) h.Cpu = Clean(k.GetValue("ProcessorNameString") as string);
            h.Ram = Memory();
            return h;
        }

        // 例：DDR5-4800 x2（容量已經顯示在使用量那邊，不重複）
        static string Memory()
        {
            int sticks = 0, type = 0, speed = 0;
            try
            {
                using (ManagementObjectSearcher q = new ManagementObjectSearcher("SELECT SMBIOSMemoryType, ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
                    foreach (ManagementBaseObject m in q.Get())
                    {
                        type = Convert.ToInt32(m["SMBIOSMemoryType"] ?? 0);
                        speed = Convert.ToInt32(m["ConfiguredClockSpeed"] ?? 0);
                        sticks++;
                    }
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }

            string kind = type == 24 ? "DDR3" : type == 26 ? "DDR4" : type == 30 ? "LPDDR4" : type == 34 ? "DDR5" : type == 35 ? "LPDDR5" : "";
            if (kind == "") return speed > 0 ? speed + " MT/s x" + sticks : "";
            return kind + (speed > 0 ? "-" + speed : "") + " x" + sticks;
        }

        /// <summary>顯示卡只留型號，例：NVIDIA GeForce RTX 4050 Laptop GPU → RTX 4050 Laptop</summary>
        public static string ShortGpu(string s)
        {
            return Regex.Replace(Clean(s), @"^(NVIDIA|AMD|Intel) |\bGeForce |\bRadeon (?=RX)", "", RegexOptions.IgnoreCase);
        }

        /// <summary>去掉商標符號與贅字，只留下型號。</summary>
        public static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"\((R|TM|C)\)|^\d+th Gen |\bCPU\b|@.*$|\bNVIDIA (?=GeForce)|(?<=Laptop) GPU$|\d+-Core Processor|with Radeon.*$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }
}
