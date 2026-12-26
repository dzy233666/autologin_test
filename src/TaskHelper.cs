using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WxxyClient
{
    public static class TaskHelper
    {
        public const string TaskName = "i-wxxy-auto-login";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string LegacyRunName = "i-wxxy-auto-login";

        public static string SetupLogPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wxxy-setup.log"); }
        }

        public static bool IsInstalled()
        {
            try
            {
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                service.Connect();
                dynamic folder = service.GetFolder("\\");
                dynamic task = folder.GetTask(TaskName);
                string xml = task.Xml;
                return xml.IndexOf("WxxyClient.exe", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        public static bool Install()
        {
            try
            {
                RemoveLegacy();
                string exe = Application.ExecutablePath;
                string dir = Path.GetDirectoryName(exe);
                string user = WindowsIdentity.GetCurrent().Name;

                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                service.Connect();
                dynamic folder = service.GetFolder("\\");
                dynamic task = service.NewTask(0);

                task.RegistrationInfo.Description = "i-wxxy 校园网自动登录（托盘客户端，用户登录时启动）";
                task.Settings.DisallowStartIfOnBatteries = false;
                task.Settings.StopIfGoingOnBatteries = false;
                task.Settings.ExecutionTimeLimit = "PT0S";   // 不限运行时长
                task.Settings.MultipleInstances = 2;         // IgnoreNew
                task.Settings.StartWhenAvailable = false;

                task.Principal.UserId = user;
                task.Principal.LogonType = 3;                // InteractiveToken
                task.Principal.RunLevel = 0;                 // LeastPrivilege

                dynamic trigger = task.Triggers.Create(9);   // LogonTrigger
                trigger.UserId = user;
                trigger.Enabled = true;

                dynamic action = task.Actions.Create(0);     // ExecAction
                action.Path = exe;
                action.Arguments = "--tray";
                action.WorkingDirectory = dir;

                // 6 = create or update, 3 = interactive token
                folder.RegisterTaskDefinition(TaskName, task, 6, null, null, 3, null);
                LogSetup("install OK: " + exe + " --tray  user=" + user);
                return true;
            }
            catch (Exception ex)
            {
                LogSetup("install failed: " + ex);
                return false;
            }
        }

        public static bool Uninstall()
        {
            try
            {
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                service.Connect();
                dynamic folder = service.GetFolder("\\");
                folder.DeleteTask(TaskName, 0);
                LogSetup("uninstall OK");
                return true;
            }
            catch (Exception ex)
            {
                LogSetup("uninstall failed: " + ex.Message);
                return false;
            }
        }

        public static bool InstallElevated()
        {
            return RunElevated("--install-task");
        }

        public static bool UninstallElevated()
        {
            return RunElevated("--uninstall-task");
        }

        public static void RemoveLegacy()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(LegacyRunName, false);
                }
            }
            catch { }
            try
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "i-wxxy-auto-login.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch { }
        }

        private static bool RunElevated(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, arguments);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    if (!p.WaitForExit(120000)) return false;
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                LogSetup("elevate " + arguments + " failed: " + ex.Message);
                return false;
            }
        }

        public static void LogSetup(string message)
        {
            try
            {
                File.AppendAllText(SetupLogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
