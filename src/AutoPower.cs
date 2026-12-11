using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// The background helper ("WinOptimizerAuto.exe --auto"): full speed only while charging and playing.
// Sets Windows' own power mode (Settings > System > Power), which needs no admin rights.
public static class AutoPower
{
    public const string Name = "WinOptimizerAuto", RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public static readonly bool Laptop = (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0
        || Environment.GetEnvironmentVariable("WINOPTIMIZER_TEST_LAPTOP") == "1";   // lets GitHub's test PC try the laptop tweaks

    public static readonly Guid Fast = new Guid("ded574b5-45a0-4f42-8737-46345c09c238"),    // Best performance
        Normal = Guid.Empty,                                                                // Balanced
        Saver = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");                           // Best power efficiency

    static readonly string[] GameFolders = { @"\steamapps\common\", @"\xboxgames\", @"\epic games\", @"\riot games\", @"\gog galaxy\games\", @"\gog games\", @"\ea games\", @"\ubisoft game launcher\games\", @"\roblox\versions\" };
    static readonly string[] LauncherFolders = { @"\epic games\launcher\", @"\riot games\riot client\" };
    static string lastPath;
    static bool lastIsGame;

    public static Guid Mode(bool charging, bool playing) { return !charging ? Saver : playing ? Fast : Normal; }

    public static void Run()
    {
        bool first;
        using (new Mutex(true, Name, out first))
        {
            if (!first || !Enabled()) return;
            Guid? current = null;
            int game = 0;
            while (Enabled())   // Undo removes the startup entry, which ends this loop
            {
                bool charging = SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline;
                if (!charging) game = 0;
                else if (!IsRunning(game)) game = GameInFront();   // once found it counts until it closes, so alt-tab changes nothing

                var want = Mode(charging, game != 0);
                if (want != current && PowerSetActiveOverlayScheme(want) == 0) current = want;   // only on changes, so your own choice in Settings sticks until then
                Thread.Sleep(5000);
            }
            PowerSetActiveOverlayScheme(Normal);
        }
    }

    static bool Enabled()
    {
        using (var k = Registry.LocalMachine.OpenSubKey(RunKey)) return k != null && k.GetValue(Name) != null;
    }

    static bool IsRunning(int pid)
    {
        if (pid == 0) return false;
        try { Process.GetProcessById(pid).Dispose(); return true; }
        catch (ArgumentException) { return false; }
    }

    // Process id of the game the user is looking at, 0 = none.
    public static int GameInFront()
    {
        int pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        var path = PathOf(pid);
        if (path != lastPath) { lastPath = path; lastIsGame = path != null && IsGame(path); }
        return lastIsGame ? pid : 0;
    }

    public static bool IsGame(string path) { return InGameFolder(path) || KnownToWindows(path) || ChosenByUser(path); }

    public static bool InGameFolder(string path)
    {
        var p = path.ToLowerInvariant();
        return GameFolders.Any(p.Contains) && !LauncherFolders.Any(p.Contains);
    }

    // Windows keeps its own list of games it has seen, for Game Mode.
    static bool KnownToWindows(string path)
    {
        using (var list = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
        {
            if (list == null) return false;
            foreach (var name in list.GetSubKeyNames())
                using (var k = list.OpenSubKey(name))
                    if (k != null && path.Equals(k.GetValue("MatchedExeFullPath") as string, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    // Games added with the "Set game GPU" button.
    static bool ChosenByUser(string path)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
            return k != null && (k.GetValue(path) as string ?? "").Contains("GpuPreference=2;");
    }

    public static string PathOf(int pid)
    {
        var process = OpenProcess(0x1000, false, pid);   // 0x1000 = may only ask its name
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
}
