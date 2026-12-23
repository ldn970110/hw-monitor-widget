// VPN 偵測：只看 Windows 的網路介面與路由表，不會送出任何封包。
// 瀏覽器外掛型 VPN 和系統 Proxy 不會建立網路介面，所以偵測不到。
using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace HwMonitor
{
    static class Vpn
    {
        // 左邊比對介面的名稱與描述，右邊是顯示名稱
        static readonly string[,] Brands =
        {
            { "Proton", "Proton VPN" }, { "Nord(Lynx|VPN)", "NordVPN" }, { "Tailscale", "Tailscale" }, { "ZeroTier", "ZeroTier" },
            { "Cloudflare|\\bWARP\\b", "Cloudflare WARP" }, { "Mullvad", "Mullvad VPN" }, { "Surfshark", "Surfshark" }, { "ExpressVPN", "ExpressVPN" },
            { "Forti", "FortiClient" }, { "AnyConnect|Cisco Secure", "Cisco VPN" }, { "PANGP|GlobalProtect", "GlobalProtect" },
            { "Juniper|Pulse Secure|Ivanti", "Ivanti VPN" }, { "Check Point", "Check Point VPN" }, { "SonicWall", "SonicWall VPN" },
            { "^VPN Client Adapter|SoftEther", "SoftEther VPN" }, { "Radmin VPN", "Radmin VPN" }, { "Hamachi", "Hamachi" },
            { "OpenVPN|TAP-Windows|TAP-Win32", "OpenVPN" }
        };
        const string NotVpn = "Teredo|ISATAP|6to4|IP-HTTPS|Hyper-V|vEthernet|VirtualBox|VMware|Wi-Fi Direct|Bluetooth";
        const NetworkInterfaceType PropVirtual = (NetworkInterfaceType)53;      // WireGuard、Wintun 等使用的類型

        /// <summary>是 VPN 時傳回顯示名稱，否則傳回 null。不檢查是否已連線。</summary>
        public static string Identify(string name, string description, NetworkInterfaceType type, ICollection<string> rasVpns)
        {
            string text = name + "\n" + description;
            if (Regex.IsMatch(text, NotVpn, RegexOptions.IgnoreCase)) return null;
            for (int i = 0; i < Brands.GetLength(0); i++)
                if (Regex.IsMatch(text, Brands[i, 0], RegexOptions.IgnoreCase | RegexOptions.Multiline)) return Brands[i, 1];
            if (type == PropVirtual || type == NetworkInterfaceType.Tunnel) return name;
            // Windows 內建 VPN 和 PPPoE 寬頻撥接都是 Ppp，要另外問系統才分得出來
            if (type == NetworkInterfaceType.Ppp && rasVpns.Contains(name)) return name;
            return null;
        }

        /// <summary>填入目前連線中的 VPN；有多個時，優先顯示接管全部流量的那一個。</summary>
        public static void Read(Snapshot s, NetworkInterface[] all, ICollection<string> rasVpns)
        {
            int best = InternetInterface();
            foreach (NetworkInterface n in all)
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                string name = Identify(n.Name, n.Description, n.NetworkInterfaceType, rasVpns);
                if (name == null) continue;
                bool full = best != 0 && IndexOf(n) == best;
                if (s.VpnName != null && !full) continue;
                s.VpnName = name;
                s.VpnFull = full;
                if (full) return;
            }
        }

        static int IndexOf(NetworkInterface n)
        {
            try { return n.GetIPProperties().GetIPv4Properties().Index; }
            catch (NetworkInformationException) { return -1; }      // 沒有 IPv4
        }

        // 查路由表：連到一般網際網路位址時會走哪個介面（8.8.8.8 只用來查表，不會連線）
        static int InternetInterface()
        {
            int index;
            return GetBestInterface(0x08080808, out index) == 0 ? index : 0;
        }

        /// <summary>目前連線中的 Windows 內建 VPN 名稱，不含 PPPoE。</summary>
        public static HashSet<string> RasConnections()
        {
            HashSet<string> names = new HashSet<string>();
            int size = Marshal.SizeOf(typeof(RASCONN)), bytes = size * 8, count;
            RASCONN[] list = new RASCONN[8];
            list[0].dwSize = size;
            if (RasEnumConnections(list, ref bytes, out count) != 0) return names;
            for (int i = 0; i < count && i < list.Length; i++)
                if (string.Equals(list[i].szDeviceType, "vpn", StringComparison.OrdinalIgnoreCase)) names.Add(list[i].szEntryName);
            return names;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        internal struct RASCONN
        {
            public int dwSize;
            public IntPtr hrasconn;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string szEntryName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)] public string szDeviceType;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)] public string szDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPhonebook;
            public int dwSubEntry;
            public Guid guidEntry;
            public int dwFlags;
            public long luid;
            public Guid guidCorrelationId;
        }
        [DllImport("rasapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RasEnumConnectionsW")]
        internal static extern int RasEnumConnections([In, Out] RASCONN[] list, ref int bytes, out int count);
        [DllImport("iphlpapi.dll")]
        static extern int GetBestInterface(uint address, out int index);
    }
}
