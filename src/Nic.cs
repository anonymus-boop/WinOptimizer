using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

// The PC's real Wi-Fi and Ethernet adapters (no VPN, Bluetooth or virtual ones).
public class Nic
{
    const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
    public static readonly List<Nic> All = Find();

    public string Id;       // same id as NetworkInterface.Id
    public bool Wifi;
    string key;

    static List<Nic> Find()
    {
        var found = new List<Nic>();
        using (var root = Registry.LocalMachine.OpenSubKey(ClassKey))
        {
            if (root == null) return found;
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Length != 4) continue;   // adapters are "0000", "0001"...; the other subkeys are not readable
                using (var k = root.OpenSubKey(name))
                {
                    if ((Convert.ToInt32(k.GetValue("Characteristics", 0)) & 4) == 0) continue;   // 4 = physical hardware
                    bool wifi = Equals(k.GetValue("*IfType"), 71);
                    if (wifi || Equals(k.GetValue("*PhysicalMediaType"), 14))
                        found.Add(new Nic { Id = Convert.ToString(k.GetValue("NetCfgInstanceId")), Wifi = wifi, key = ClassKey + "\\" + name });
                }
            }
        }
        return found;
    }

    // reg.exe lines for "option=value" driver settings, only for values the adapter's driver really offers.
    public static string[] Set(bool wifi, bool driverDefault, params string[] options)
    {
        var lines = new List<string>();
        foreach (var nic in All.Where(n => n.Wifi == wifi))
            foreach (var option in options)
            {
                var o = option.Split('=');
                using (var p = Registry.LocalMachine.OpenSubKey(nic.key + @"\Ndi\Params\" + o[0]))
                using (var values = p == null ? null : p.OpenSubKey("Enum"))
                    if (values != null && values.GetValue(o[1]) != null)
                        lines.Add(Tweaks.Str(@"HKLM\" + nic.key, o[0], driverDefault ? Convert.ToString(p.GetValue("default", o[1])) : o[1]));
            }
        return lines.ToArray();
    }

    // Windows numbers the speed choices: 5 and up are 1 Gbps or faster.
    public bool IsGigabit()
    {
        using (var k = Registry.LocalMachine.OpenSubKey(key + @"\Ndi\Params\*SpeedDuplex\Enum"))
        {
            int n;
            return k != null && k.GetValueNames().Any(v => int.TryParse(v, out n) && n >= 5);
        }
    }
}
