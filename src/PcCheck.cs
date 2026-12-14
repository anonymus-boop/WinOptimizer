using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public enum Level { Fix, Ok, Info }

public class Finding
{
    public string Name, Desc;
    public Level Level;
    public Finding(Level level, string name, string desc) { Level = level; Name = name; Desc = desc; }
    public override string ToString() { return Name + ": " + Desc; }
}

// Read-only look for problems no tweak can fix. Problems are listed first.
public static class PcCheck
{
    const string Storage = @"root\Microsoft\Windows\Storage";

    public static List<Finding> Run()
    {
        var found = new List<Finding>();
        Try(found, "Monitor", Monitors);
        Try(found, "Graphics", Graphics);
        Try(found, "Memory speed", Memory);
        Try(found, "Windows drive", Drive);
        Try(found, "Free disk space", Space);
        Try(found, "Ethernet speed", Ethernet);
        Try(found, "Right now", delegate { return new[] { new Finding(Level.Info, "Right now", Usage()) }; });
        Try(found, "Before your first Apply", delegate
        {
            var before = Backup.Before;
            return before == null ? new Finding[0] : new[] { new Finding(Level.Info, "Before your first Apply", before.Split('\n')[0]) };
        });
        return found.OrderBy(f => f.Level).ToList();
    }

    static void Try(List<Finding> found, string name, Func<IEnumerable<Finding>> check)
    {
        try { found.AddRange(check().ToList()); }
        catch (Exception ex) { found.Add(new Finding(Level.Info, name, "Could not check: " + ex.Message.Trim())); }
    }

    // ---------- checks ----------
    static IEnumerable<Finding> Monitors()
    {
        foreach (var screen in Screen.AllScreens)
        {
            DevMode now = new DevMode { Size = 220 }, mode = now;
            if (!EnumDisplaySettings(screen.DeviceName, -1, ref now)) continue;
            int best = now.Hz;
            for (int i = 0; EnumDisplaySettings(screen.DeviceName, i, ref mode); i++)
                if (mode.Width == now.Width && mode.Height == now.Height) best = Math.Max(best, mode.Hz);

            var name = "Monitor " + now.Width + " x " + now.Height;
            yield return best > now.Hz + 1   // 59 and 60 Hz are the same mode
                ? new Finding(Level.Fix, name, "Runs at " + now.Hz + " Hz but supports " + best + " Hz. Settings > System > Display > Advanced display.")
                : new Finding(Level.Ok, name, "Runs at its fastest, " + now.Hz + " Hz.");
        }
    }

    static IEnumerable<Finding> Memory()
    {
        var sticks = Query(@"root\cimv2", "SELECT FormFactor, PartNumber, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory").ToList();
        int now = sticks.Count == 0 ? 0 : sticks.Min(s => Convert.ToInt32(s["ConfiguredClockSpeed"]));
        if (now == 0) yield break;   // virtual machines report nothing

        // Only desktop sticks (form factor 8) can be sped up in the BIOS; laptop memory often reports a rating it cannot run at.
        int rated = sticks.Where(s => Convert.ToInt32(s["FormFactor"]) == 8)
            .Select(s => Math.Max(Convert.ToInt32(s["Speed"]), RatedSpeed(Convert.ToString(s["PartNumber"])))).DefaultIfEmpty(0).Min();
        yield return TooSlow(now, rated)
            ? new Finding(Level.Fix, "Memory speed", "Looks like " + now + " MT/s on memory rated for " + rated + ". Look for XMP or EXPO in your BIOS.")
            : new Finding(Level.Ok, "Memory speed", "Runs at " + now + " MT/s.");

        // Form factors 8 and 12 = removable sticks. A PC with one slot can't take a second one.
        if (sticks.Count == 1 && (Equals(sticks[0]["FormFactor"], (ushort)8) || Equals(sticks[0]["FormFactor"], (ushort)12)) &&
            Query(@"root\cimv2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(a => Convert.ToInt32(a["MemoryDevices"])) > 1)
            yield return new Finding(Level.Fix, "Memory sticks", "Only one stick. Adding a second, matching one can clearly raise FPS.");
    }

    static IEnumerable<Finding> Graphics()
    {
        foreach (var gpu in Query(@"root\cimv2", "SELECT Name, DriverDate, PNPDeviceID FROM Win32_VideoController"))
        {
            string name = Convert.ToString(gpu["Name"]), id = Convert.ToString(gpu["PNPDeviceID"]);
            if (!id.StartsWith("PCI\\") || gpu["DriverDate"] == null) continue;   // virtual screens
            var date = ManagementDateTimeConverter.ToDateTime((string)gpu["DriverDate"]);
            var text = "Driver is from " + date.ToString("MMMM yyyy", CultureInfo.InvariantCulture) + ".";
            var site = id.Contains("VEN_10DE") ? "nvidia.com/drivers" : id.Contains("VEN_1002") ? "amd.com/support" : id.Contains("VEN_8086") ? "intel.com/support" : "your PC maker's website";
            yield return date < DateTime.Now.AddYears(-1)
                ? new Finding(Level.Fix, name, text + " Look for a newer one at " + site + ".")
                : new Finding(Level.Ok, name, text);

            // shortcut: NVIDIA RTX 30 and newer in desktops only, add AMD and Intel once there is a reliable way to ask them.
            string info;
            int mb = 0;
            if (!AutoPower.Laptop && Regex.IsMatch(name, @"RTX [3-9]0\d\d") && Shell.Run(Environment.SystemDirectory + @"\nvidia-smi.exe -q -d MEMORY", out info)) mb = Bar1(info);
            if (mb > 256) yield return new Finding(Level.Ok, "Resizable BAR", "On.");
            else if (mb > 0) yield return new Finding(Level.Fix, "Resizable BAR", "Off. If your BIOS has it, turning it on can give a few percent more FPS in some games.");
        }
    }

    // How much graphics memory the CPU can reach at once, in MB: 256 without Resizable BAR, (nearly) all of it with. 0 = unknown.
    public static int Bar1(string nvidiaSmi)
    {
        var m = Regex.Match(nvidiaSmi, @"BAR1 Memory Usage\s+Total\s*:\s*(\d+) MiB");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    // Memory makers usually put the rated speed in the part number, e.g. CMK16GX4M2B3200C16.
    public static int RatedSpeed(string part)
    {
        var m = Regex.Match(part, @"(?<!\d)(2400|2666|2933|3000|3200|3466|3600|3733|4000|4400|4800|5200|5600|6000|6200|6400|6600|6800|7200|7600|8000)(?!\d)");
        return m.Success ? int.Parse(m.Value) : 0;
    }

    // Some BIOSes report half the real speed (1600 for 3200 MT/s), which is fine.
    public static bool TooSlow(int now, int rated)
    {
        return rated > now * 1.05 && Math.Abs(rated - now * 2) > rated * 0.05;
    }

    static IEnumerable<Finding> Drive()
    {
        char letter = Environment.SystemDirectory[0];
        var partition = Query(Storage, "SELECT DriveLetter, DiskNumber FROM MSFT_Partition").FirstOrDefault(p => char.ToUpperInvariant(Convert.ToChar(p["DriveLetter"])) == letter);
        if (partition == null) yield break;
        var number = Convert.ToString(partition["DiskNumber"]);
        var disk = Query(Storage, "SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk").FirstOrDefault(d => Convert.ToString(d["DeviceId"]) == number);
        int type = disk == null ? 0 : Convert.ToInt32(disk["MediaType"]);
        if (type == 3) yield return new Finding(Level.Fix, "Windows drive", "Windows is on a slow hard drive. Moving it to an SSD is the biggest speed-up this PC can get.");
        if (type == 4) yield return new Finding(Level.Ok, "Windows drive", "Windows is on an SSD.");
    }

    static IEnumerable<Finding> Space()
    {
        var drive = new DriveInfo(Environment.SystemDirectory.Substring(0, 1));
        double free = drive.AvailableFreeSpace / 1e9, percent = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
        var text = free.ToString("0") + " GB free on drive " + drive.Name.Substring(0, 2);
        yield return percent < 10 || free < 15
            ? new Finding(Level.Fix, "Free disk space", "Only " + text + ". A nearly full drive slows Windows down.")
            : new Finding(Level.Ok, "Free disk space", text + ".");
    }

    static IEnumerable<Finding> Ethernet()
    {
        foreach (var link in NetworkInterface.GetAllNetworkInterfaces())
        {
            var nic = Nic.All.FirstOrDefault(n => !n.Wifi && n.Id.Equals(link.Id, StringComparison.OrdinalIgnoreCase));
            if (nic == null || link.OperationalStatus != OperationalStatus.Up || link.Speed <= 0) continue;
            long mbps = link.Speed / 1000000;
            yield return mbps <= 100 && nic.IsGigabit()
                ? new Finding(Level.Fix, "Ethernet speed", "Runs at " + mbps + " Mbps but this PC can do 1000 or more. Try another cable, then check the router or switch.")
                : new Finding(Level.Ok, "Ethernet speed", "Connected at " + mbps + " Mbps.");
        }
    }

    // One line to compare before and after.
    public static string Usage()
    {
        var os = Query(@"root\cimv2", "SELECT TotalVisibleMemorySize, FreePhysicalMemory, LastBootUpTime FROM Win32_OperatingSystem").First();
        double total = Convert.ToDouble(os["TotalVisibleMemorySize"]) / 1048576, free = Convert.ToDouble(os["FreePhysicalMemory"]) / 1048576;
        var up = DateTime.Now - ManagementDateTimeConverter.ToDateTime((string)os["LastBootUpTime"]);
        return (total - free).ToString("0.0") + " of " + total.ToString("0.0") + " GB RAM in use, " + Process.GetProcesses().Length +
            " processes, on for " + (int)up.TotalHours + " h " + up.Minutes + " min" + BootTime();
    }

    static string BootTime()
    {
        try
        {
            var query = new EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true };
            using (var reader = new EventLogReader(query))
            using (var boot = reader.ReadEvent())
            {
                if (boot == null) return "";
                var ms = Regex.Match(boot.ToXml(), "Name=['\"]BootTime['\"]>(\\d+)<");
                return ms.Success ? ", last measured boot " + int.Parse(ms.Groups[1].Value) / 1000 + " s (" + boot.TimeCreated.Value.ToShortDateString() + ")" : "";
            }
        }
        catch (Exception) { return ""; }   // the log needs admin rights and is switched off on some PCs
    }

    static IEnumerable<ManagementObject> Query(string scope, string wql)
    {
        using (var search = new ManagementObjectSearcher(scope, wql)) return search.Get().Cast<ManagementObject>().ToList();
    }

    [StructLayout(LayoutKind.Explicit, Size = 220)]   // DEVMODEW, only the fields used here
    struct DevMode
    {
        [FieldOffset(68)] public short Size;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(184)] public int Hz;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    static extern bool EnumDisplaySettings(string device, int mode, ref DevMode result);
}
