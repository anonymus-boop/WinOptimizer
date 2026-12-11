using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Measures ping, jitter (how much the ping jumps around) and lost packets, to the router and to the internet.
public static class PingTest
{
    const int Count = 30;

    public static List<Finding> Run()
    {
        Finding router = null, internet = null;
        Parallel.Invoke(delegate { router = Router(); }, delegate { internet = Internet(); });
        var found = new List<Finding> { internet };
        if (router != null) found.Insert(0, router);
        var before = (Backup.Before ?? "").Split('\n');
        if (before.Length > 1) found.Add(new Finding(Level.Info, "Internet, before your first Apply", before[1]));
        return found;
    }

    public static Finding Internet()
    {
        return Judge("Internet", Times(IPAddress.Parse("1.1.1.1")), "If your router is OK, the problem is outside your home.");
    }

    static Finding Router()
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && Nic.All.Any(x => x.Id.Equals(n.Id, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        return address == null ? null : Judge("Your router", Times(address), "Try Ethernet, or sit closer to the router.");
    }

    // Round trips in ms, -1 = lost.
    static List<long> Times(IPAddress address)
    {
        var times = new List<long>();
        using (var ping = new Ping())
            while (times.Count < Count && !(times.Count == 5 && times.All(t => t < 0)))   // nobody there: stop early
            {
                try
                {
                    var reply = ping.Send(address, 1000);
                    times.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : -1);
                }
                catch (PingException) { times.Add(-1); }   // no connection at all
                Thread.Sleep(100);
            }
        return times;
    }

    public static Finding Judge(string name, List<long> times, string advice)
    {
        var ok = times.Where(t => t >= 0).ToList();
        if (ok.Count == 0) return new Finding(Level.Info, name, "No answer. You're offline, or something on the way blocks pings.");
        double jitter = ok.Count < 2 ? 0 : ok.Skip(1).Zip(ok, (a, b) => Math.Abs(a - b)).Average();
        int lost = times.Count - ok.Count;
        var text = "Ping " + ok.Average().ToString("0") + " ms, jitter " + jitter.ToString("0.0") + " ms, " + 100 * lost / times.Count + "% lost";
        return lost > 1 || jitter > 10   // one lost ping can be chance
            ? new Finding(Level.Fix, name, text + ". " + advice)
            : new Finding(Level.Ok, name, text);
    }
}
