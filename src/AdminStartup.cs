// 開機時以系統管理員啟動：用工作排程器在登入時執行，才不會每次都跳出 UAC。
// 執行檔會複製到 Program Files。那裡只有系統管理員能寫入，
// 避免別的程式偷換 OneDrive 裡的檔案，藉此取得管理員權限。
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace HwMonitor
{
    static class AdminStartup
    {
        public const string EnableArg = "--admin-startup-on", DisableArg = "--admin-startup-off";
        const string TaskName = "HwMonitorWidget";

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HwMonitor"); } }
        static string Exe { get { return Path.Combine(Dir, "HwMonitor.exe"); } }
        static string Marker { get { return Path.Combine(Dir, "admin-startup"); } }   // 一般權限不一定查得到排程，所以用檔案記錄狀態
        static string Self { get { return Assembly.GetExecutingAssembly().Location; } }

        public static bool IsEnabled { get { return File.Exists(Marker); } }

        /// <summary>跳出 UAC，由提升權限後的自己完成設定。使用者按「否」時傳回 null。</summary>
        public static bool? RequestChange(bool on)
        {
            ProcessStartInfo p = new ProcessStartInfo(Self, on ? EnableArg : DisableArg);
            p.Verb = "runas";
            p.UseShellExecute = true;
            try
            {
                using (Process child = Process.Start(p)) { child.WaitForExit(); return child.ExitCode == 0; }
            }
            catch (Win32Exception) { return null; }
        }

        /// <summary>以下兩個方法必須在系統管理員權限下執行。</summary>
        public static bool Enable()
        {
            string xml = Path.Combine(Dir, "task.xml");
            try
            {
                Directory.CreateDirectory(Dir);
                if (!string.Equals(Self, Exe, StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(Self, Exe, true);
                    string settings = Settings.FilePath;      // 沿用目前的位置與大小
                    if (File.Exists(settings)) File.Copy(settings, Path.Combine(Dir, Path.GetFileName(settings)), true);
                }
                using (WindowsIdentity me = WindowsIdentity.GetCurrent())
                    File.WriteAllText(xml, TaskXml(me.User.Value, Exe), Encoding.Unicode);
                bool ok = Schtasks("/Create /F /TN " + TaskName + " /XML \"" + xml + "\"");
                if (ok) File.WriteAllText(Marker, "");
                return ok;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally { try { File.Delete(xml); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        public static bool Disable()
        {
            if (!Schtasks("/Delete /F /TN " + TaskName) && Schtasks("/Query /TN " + TaskName)) return false;
            try { File.Delete(Marker); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            // 如果執行中的就是這一份，檔案會刪不掉；留著無妨，它已經不會自動啟動
            if (string.Equals(Self, Exe, StringComparison.OrdinalIgnoreCase)) return true;
            try { Directory.Delete(Dir, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return true;
        }

        public static void RunNow() { Schtasks("/Run /TN " + TaskName); }

        // 排程預設「用電池時不啟動、改用電池就停止、三天後強制結束」，三項都要關掉
        internal static string TaskXml(string sid, string exe)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
                + "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exe) + "</Command><Arguments>--restart</Arguments></Exec></Actions>"
                + "</Task>";
        }

        static bool Schtasks(string args)
        {
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
            p.UseShellExecute = false;
            p.CreateNoWindow = true;
            using (Process child = Process.Start(p)) { child.WaitForExit(); return child.ExitCode == 0; }
        }
    }
}
