using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public static class Shell
{
    // Runs one cmd.exe line. True = it worked; text = everything it printed.
    public static int Runs;   // how many times a program was started; the tests use it to prove the ON tags start none

    public static bool Run(string cmd, out string text)
    {
        Runs++;
        try
        {
            var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = oem, StandardErrorEncoding = oem
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                text = (err.Result + " " + output).Trim();
                // Not errors: the service is already running (1056), already stopped (1062) or not on this PC (1060).
                bool fine = p.ExitCode == 0 || cmd.StartsWith("sc ") && (p.ExitCode == 1056 || p.ExitCode == 1060 || p.ExitCode == 1062);
                // PowerShell can exit 0 after an error, so stderr counts as a failure too.
                return fine && err.Result.Trim() == "";
            }
        }
        catch (Exception ex) { text = ex.Message; return false; }
    }
}

// Remembers what each setting was before the first Apply, as the commands that put it back.
public static class Backup
{
    // HKLM is writable by admins only, so no other program can plant commands that Undo would run as admin.
    // shortcut: one backup per PC, store it per user if several accounts on one PC use the app.
    public static RegistryKey Root = Registry.LocalMachine;
    public const string Key = @"SOFTWARE\WinOptimizer", UndoKey = Key + @"\Undo";
    static string[] apps;

    public static string[] Load(string tweak)
    {
        using (var k = Root.OpenSubKey(UndoKey)) return k == null ? null : k.GetValue(tweak) as string[];
    }

    // Keeps the oldest backup: applying twice must not save the tweaked value as "yours".
    public static void Save(Tweak t)
    {
        if (Load(t.Name) != null) return;
        var undo = Capture(t);
        using (var k = Root.CreateSubKey(UndoKey)) k.SetValue(t.Name, undo, RegistryValueKind.MultiString);
    }

    public static void Forget(string tweak)
    {
        using (var k = Root.CreateSubKey(UndoKey)) k.DeleteValue(tweak, false);
    }

    // Figures from before the first Apply: RAM and boot for the PC check, and (since v1.5.0) a second line for the ping test.
    public static string Before
    {
        get { using (var k = Root.OpenSubKey(Key)) return k == null ? null : k.GetValue("Before") as string; }
        set { using (var k = Root.CreateSubKey(Key)) k.SetValue("Before", value); }
    }

    // Reads the current settings and returns the commands that would restore them. Changes nothing.
    public static string[] Capture(Tweak t)
    {
        if (t.Package != null && !Installed(t.Package)) return new[] { "echo It was not installed before - nothing to undo." };

        var undo = new List<string>();
        foreach (var cmd in t.Apply)
        {
            Match m;
            if ((m = Regex.Match(cmd, "^reg add \"([^\"]+)\" /v \"([^\"]+)\"")).Success)
                undo.Add(RegistryUndo(m.Groups[1].Value, m.Groups[2].Value));
            else if ((m = Regex.Match(cmd, "^sc config (\\w+) start=")).Success)
                undo.AddRange(ServiceUndo(m.Groups[1].Value));
            else if ((m = Regex.Match(cmd, "^powercfg -set(ac|dc)valueindex scheme_current (\\S+) (\\S+) ")).Success)
                undo.Add(PowerValueUndo(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value));
            else if (cmd == "powercfg -setactive scheme_current")
                undo.Add(cmd);
            else if (cmd.StartsWith("powercfg -setactive "))
            {
                var plan = ActivePlan();
                undo.Add("powercfg -setactive " + plan);
                if (plan != Tweaks.OUR_PLAN) undo.Add("powercfg -delete " + Tweaks.OUR_PLAN);
            }
            else if (cmd == "powercfg -h off")
                undo.Add(IsPwrHibernateAllowed() ? "powercfg -h on" : "echo Hibernation was already off - nothing to undo.");
            else if (cmd == Tweaks.AutoInstall)
                undo.Add(Tweaks.AutoRemove);
            else if (cmd.Contains("Set-DnsClientServerAddress"))
                undo.AddRange(DnsUndo());
        }
        return undo.Count > 0 ? undo.ToArray() : t.Undo;
    }

    // Does this PC already have the tweak, whoever set it?
    public static bool IsOn(Tweak t)
    {
        try
        {
            if (t.Package != null) return !InstalledNow(t.Package);
            var states = t.Apply.Select(cmd => IsOn(cmd)).ToList();
            return states.Contains(true) && !states.Contains(false);
        }
        catch (Exception) { return false; }   // only decides a label
    }

    public static void ForgetApps() { apps = null; }   // the list of installed apps may have changed

    // Is this PC set the way the command would set it? null = the command does not tell.
    public static bool? IsOn(string cmd)
    {
        Match m;
        if ((m = Regex.Match(cmd, "^reg add \"([^\"]+)\" /v \"([^\"]+)\" /t (REG_\\w+) /d (.*) /f$")).Success)
        {
            var value = Registry.GetValue(m.Groups[1].Value.Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\").Replace("HKCU\\", "HKEY_CURRENT_USER\\"), m.Groups[2].Value, null);
            var data = m.Groups[4].Value;
            return m.Groups[3].Value == "REG_DWORD"
                ? value is int && unchecked((uint)(int)value) == Convert.ToUInt32(data, data.StartsWith("0x") ? 16 : 10)
                : Equals(value, data.Substring(1, data.Length - 2).Replace("\\\"", "\""));
        }
        if ((m = Regex.Match(cmd, "^sc config (\\w+) start= disabled$")).Success)
        {
            var start = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + m.Groups[1].Value, "Start", null);
            return start == null || Equals(start, 4);   // null = this Windows does not have the service
        }
        if ((m = Regex.Match(cmd, "^powercfg -setactive ([0-9a-f-]{36})$")).Success)
            return ActivePlan() == m.Groups[1].Value;
        if ((m = Regex.Match(cmd, "^powercfg -set(ac|dc)valueindex scheme_current (\\S+) (\\S+) (\\d+)$")).Success)
            return PowerValue(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value).ToString() == m.Groups[4].Value;
        if (cmd == "powercfg -h off")
            return !IsPwrHibernateAllowed();
        if (cmd.Contains("Set-DnsClientServerAddress"))
            return DnsIsCloudflare();
        return null;
    }

    // The ON tags run every time the app opens, so these two read the registry: a hidden PowerShell at startup is what antivirus programs look for.
    static bool InstalledNow(string package)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
        {
            if (k == null) return true;   // unknown: do not claim it is gone
            var pattern = "^" + Regex.Escape(package).Replace("\\*", ".*") + "$";
            return k.GetSubKeyNames().Any(n => Regex.IsMatch(n.Split('_')[0], pattern, RegexOptions.IgnoreCase));   // names look like Name_1.0.0.0_x64__publisher
        }
    }

    // Does every connected Wi-Fi or Ethernet adapter use 1.1.1.1? null = there is no such adapter.
    static bool? DnsIsCloudflare()
    {
        var ids = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && Nic.All.Any(x => x.Id.Equals(n.Id, StringComparison.OrdinalIgnoreCase))).Select(n => n.Id).ToList();
        if (ids.Count == 0) return null;
        return ids.All(id =>
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + id))
                return k != null && Convert.ToString(k.GetValue("NameServer")).Split(',', ' ').Contains("1.1.1.1");
        });
    }

    static string RegistryUndo(string key, string name)
    {
        var hive = key.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser;
        using (var k = hive.OpenSubKey(key.Substring(5)))
        {
            var old = k == null ? null : k.GetValue(name);
            if (old == null) return Tweaks.Del(key, name);
            if (old is int) return Tweaks.Dword(key, name, unchecked((uint)(int)old).ToString());
            var s = old as string;
            if (s != null && s.IndexOfAny("\"%&\\\r\n".ToCharArray()) < 0) return Tweaks.Str(key, name, s);
            throw new InvalidOperationException("unexpected value in " + key + "\\" + name);
        }
    }

    static IEnumerable<string> ServiceUndo(string name)
    {
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
        {
            if (k == null) yield break;
            int start = Convert.ToInt32(k.GetValue("Start", 3));
            bool delayed = Convert.ToInt32(k.GetValue("DelayedAutostart", 0)) == 1;
            yield return "sc config " + name + " start= " + (start == 2 ? (delayed ? "delayed-auto" : "auto") : start == 4 ? "disabled" : "demand");
            using (var s = new ServiceController(name))
                if (s.Status == ServiceControllerStatus.Running) yield return "sc start " + name;
        }
    }

    static string ActivePlan()
    {
        return (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme", Tweaks.BALANCED);
    }

    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool IsPwrHibernateAllowed();
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);

    static uint PowerValue(string acdc, string group, string setting)
    {
        Guid p = new Guid(ActivePlan()), g = new Guid(group), s = new Guid(setting);
        uint value;
        uint error = acdc == "ac" ? PowerReadACValueIndex(IntPtr.Zero, ref p, ref g, ref s, out value) : PowerReadDCValueIndex(IntPtr.Zero, ref p, ref g, ref s, out value);
        if (error != 0) throw new InvalidOperationException("this PC does not have that power setting");
        return value;
    }

    static string PowerValueUndo(string acdc, string group, string setting)
    {
        // The plan may be gone by then (Ultimate Performance undone first); then there is nothing left to restore.
        return Tweaks.Ps("powercfg -set" + acdc + "valueindex " + ActivePlan() + " " + group + " " + setting + " " + PowerValue(acdc, group, setting) + " 2>$null; exit 0");
    }

    public static IEnumerable<string> DnsUndo()
    {
        string ids;
        if (!Shell.Run(Tweaks.Ps(Tweaks.DnsAdapters + " | ForEach-Object InterfaceGuid"), out ids)) throw new InvalidOperationException(ids);
        foreach (var id in ids.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var servers = new List<string>();
            foreach (var ip in new[] { "Tcpip", "Tcpip6" })   // empty = automatic (from the router)
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ip + @"\Parameters\Interfaces\" + id))
                {
                    IPAddress a;
                    var list = k == null ? "" : Convert.ToString(k.GetValue("NameServer"));
                    servers.AddRange(list.Split(',', ' ').Where(x => IPAddress.TryParse(x, out a)));
                }
            yield return Tweaks.Ps("Get-NetAdapter -Physical | Where-Object InterfaceGuid -eq '" + id + "' | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ResetServerAddresses" +
                (servers.Count == 0 ? "" : "; Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ServerAddresses ('" + string.Join("','", servers) + "')") + " }; Clear-DnsClientCache");
        }
    }

    static bool Installed(string package)
    {
        var found = apps;   // a copy, because ForgetApps can run on another thread
        if (found == null)
        {
            string text;
            bool listed = Shell.Run(Tweaks.Ps("Get-AppxPackage -AllUsers | ForEach-Object Name"), out text);
            apps = found = listed ? text.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
        }
        if (found.Length == 0) return true;   // could not list them
        var pattern = "^" + Regex.Escape(package).Replace("\\*", ".*") + "$";
        return found.Any(a => Regex.IsMatch(a.Trim(), pattern, RegexOptions.IgnoreCase));
    }
}
