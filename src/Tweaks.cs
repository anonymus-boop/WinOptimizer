// Every tweak = plain cmd.exe lines to apply and to undo. Edit this file to add your own.
// Rules (checked by tests\SelfTest.cs): unique names, Apply and Undo not empty,
// no % or & in commands (cmd.exe would expand/split them), balanced double quotes.
using System.Collections.Generic;

public class Tweak
{
    public string Group, Name, Desc;
    public bool Recommended;
    public string[] Apply, Undo;

    public Tweak(string group, string name, bool recommended, string desc, string[] apply, string[] undo)
    {
        Group = group; Name = name; Recommended = recommended; Desc = desc; Apply = apply; Undo = undo;
    }
}

public static class Tweaks
{
    const string MM = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    const string GAMES = MM + @"\Tasks\Games";
    const string ULTIMATE = "e9a42b02-d5df-448d-aa00-03f14749eb61";   // Windows' hidden Ultimate Performance template
    const string OUR_PLAN = "77777777-7777-4777-8777-777777777777";   // fixed id so re-applying never makes duplicates
    const string BALANCED = "381b4222-f694-41f0-9685-ff5bb260df2e";
    const string TCPIP_IFS = @"HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    const string CDM = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    public const string RestorePoint = "powershell -NoProfile -ExecutionPolicy Bypass -Command \"Enable-ComputerRestore -Drive ($env:SystemDrive + '\\'); Checkpoint-Computer -Description 'WinOptimizer' -RestorePointType MODIFY_SETTINGS\"";

    static string Dword(string key, string name, string value) { return "reg add \"" + key + "\" /v \"" + name + "\" /t REG_DWORD /d " + value + " /f"; }
    static string Str(string key, string name, string value) { return "reg add \"" + key + "\" /v \"" + name + "\" /t REG_SZ /d \"" + value + "\" /f"; }
    static string Del(string key, string name) { return "reg delete \"" + key + "\" /v \"" + name + "\" /f"; }
    static string Ps(string script) { return "powershell -NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\""; }
    static string[] L(params string[] lines) { return lines; }

    public static readonly Tweak[] All =
    {
        // ---------- Power ----------
        new Tweak("Power", "Ultimate Performance power plan", true,
            "Max CPU clocks, no core parking. Best on desktops / plugged-in laptops (uses more power).",
            L("powercfg -duplicatescheme " + ULTIMATE + " " + OUR_PLAN, "powercfg -setactive " + OUR_PLAN),
            L("powercfg -setactive " + BALANCED, "powercfg -delete " + OUR_PLAN)),
        new Tweak("Power", "Disable power throttling", true,
            "Stops Windows from slowing down apps it thinks are in the background.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", "1")),
            L(Del(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff"))),

        // ---------- Gaming & GPU ----------
        new Tweak("Gaming & GPU", "Game Mode on", true,
            "Windows gives the game priority and pauses updates/driver installs while you play.",
            L(Dword(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", "1"), Dword(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", "1")),
            L(Del(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled"), Del(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode"))),
        new Tweak("Gaming & GPU", "Hardware-accelerated GPU scheduling", true,
            "GPU manages its own memory: lower latency, a bit more FPS. Needs GTX 1000 / RX 5000 / Intel Arc or newer. Restart.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", "2")),
            L(Del(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"))),
        new Tweak("Gaming & GPU", "Disable Game DVR background recording", true,
            "Xbox Game Bar stops secretly recording gameplay, which costs FPS and RAM.",
            L(Dword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", "0"), Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "0")),
            L(Dword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", "1"), Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"))),
        new Tweak("Gaming & GPU", "Give games CPU & GPU priority", true,
            "Windows' multimedia scheduler runs game threads at high priority and keeps less CPU reserved for background tasks.",
            L(Dword(GAMES, "GPU Priority", "8"), Dword(GAMES, "Priority", "6"), Str(GAMES, "Scheduling Category", "High"),
              Str(GAMES, "SFIO Priority", "High"), Dword(MM, "SystemResponsiveness", "10")),
            L(Dword(GAMES, "Priority", "2"), Str(GAMES, "Scheduling Category", "Medium"), Str(GAMES, "SFIO Priority", "Normal"),
              Dword(MM, "SystemResponsiveness", "20"))),

        // ---------- Latency & input ----------
        new Tweak("Latency & input", "Boost the app in front", true,
            "Gives the active window (your game) longer, higher-priority CPU time slices. Snappier feel.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "38")),
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "2"))),
        new Tweak("Latency & input", "Turn off mouse acceleration", true,
            "1:1 mouse movement for consistent aim. Sign out or restart to apply.",
            L(Str(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0")),
            L(Str(@"HKCU\Control Panel\Mouse", "MouseSpeed", "1"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "6"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "10"))),
        new Tweak("Latency & input", "Disable Nagle's algorithm (TCP)", true,
            "Sends small network packets right away instead of bundling them. Helps games that use TCP.",
            L(Ps("Get-ChildItem '" + TCPIP_IFS + "' | ForEach-Object { Set-ItemProperty -Path $_.PSPath -Name TcpAckFrequency -Value 1 -Type DWord; Set-ItemProperty -Path $_.PSPath -Name TCPNoDelay -Value 1 -Type DWord }")),
            L(Ps("Get-ChildItem '" + TCPIP_IFS + "' | ForEach-Object { Remove-ItemProperty -Path $_.PSPath -Name TcpAckFrequency,TCPNoDelay -ErrorAction SilentlyContinue }"))),

        // ---------- Network ----------
        new Tweak("Network", "Cloudflare DNS 1.1.1.1", true,
            "Faster, private website lookups (browser feels quicker). Does not change in-game ping itself.",
            L(Ps("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ServerAddresses ('1.1.1.1','1.0.0.1','2606:4700:4700::1111','2606:4700:4700::1001') }; Clear-DnsClientCache")),
            L(Ps("Get-NetAdapter -Physical | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ResetServerAddresses }; Clear-DnsClientCache"))),
        new Tweak("Network", "Remove network throttling", true,
            "Windows limits network packets while media plays; this turns that limit off.",
            L(Dword(MM, "NetworkThrottlingIndex", "0xffffffff")),
            L(Dword(MM, "NetworkThrottlingIndex", "10"))),
        new Tweak("Network", "Stop uploading updates to other PCs", true,
            "Delivery Optimization stops using your upload to share Windows updates. Less background traffic = less jitter.",
            L(Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", "0")),
            L(Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode"))),

        // ---------- RAM & background ----------
        new Tweak("RAM & background", "Turn off background apps", true,
            "Store apps stop running when closed. Saves RAM/CPU. Their notifications (e.g. Phone Link) may stop.",
            L(Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", "1"),
              Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", "0")),
            L(Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled"),
              Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle"))),
        new Tweak("RAM & background", "Disable Widgets (news feed)", true,
            "Widgets and its hidden Edge browser often use 200-500 MB of RAM.",
            L(Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", "0")),
            L(Del(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"))),
        new Tweak("RAM & background", "Stop Edge running in the background", true,
            "Edge no longer stays loaded after you close it. Edge will say 'managed by your organization' - that's normal.",
            L(Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", "0"), Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", "0")),
            L(Del(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled"), Del(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled"))),
        new Tweak("RAM & background", "Disable telemetry services", true,
            "Stops Windows' data-collection services that run all the time in the background.",
            L("sc config DiagTrack start= disabled", "sc stop DiagTrack", "sc config dmwappushservice start= disabled", "sc stop dmwappushservice",
              Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", "0")),
            L("sc config DiagTrack start= auto", "sc start DiagTrack", "sc config dmwappushservice start= demand",
              Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"))),
        new Tweak("RAM & background", "No ads, tips or auto-installed apps", true,
            "Stops Windows silently installing promoted apps and showing tips/suggestions.",
            L(Dword(CDM, "SilentInstalledAppsEnabled", "0"), Dword(CDM, "SystemPaneSuggestionsEnabled", "0"), Dword(CDM, "SubscribedContent-338389Enabled", "0")),
            L(Dword(CDM, "SilentInstalledAppsEnabled", "1"), Dword(CDM, "SystemPaneSuggestionsEnabled", "1"), Dword(CDM, "SubscribedContent-338389Enabled", "1"))),
        new Tweak("RAM & background", "Disable SysMain (Superfetch)", false,
            "Only if Windows is on an SSD. Less RAM/disk use; apps may open slightly slower the first time.",
            L("sc config SysMain start= disabled", "sc stop SysMain"),
            L("sc config SysMain start= auto", "sc start SysMain")),
        new Tweak("RAM & background", "Disable search indexing", false,
            "Frees RAM and disk. Searching files from the Start menu becomes slower.",
            L("sc config WSearch start= disabled", "sc stop WSearch"),
            L("sc config WSearch start= delayed-auto", "sc start WSearch")),

        // ---------- Boot & speed ----------
        new Tweak("Boot & speed", "Disable Fast Startup (resets CPU uptime)", true,
            "Real shutdown every time: Task Manager uptime resets on boot and fewer weird bugs. Cold boot ~2-5 s slower.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", "0")),
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", "1"))),
        new Tweak("Boot & speed", "Snappier menus and animations", true,
            "Menus open instantly, no minimize/taskbar animations. Sign out or restart to apply.",
            L(Str(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0"), Str(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
              Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", "0")),
            L(Str(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "400"), Str(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "1"),
              Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", "1"))),
    };

    // Returns problems found in the table; empty list = OK. Used by tests\SelfTest.cs.
    public static List<string> Validate()
    {
        var problems = new List<string>();
        var names = new HashSet<string>();
        var cmds = new List<string> { RestorePoint };
        foreach (var t in All)
        {
            if (!names.Add(t.Name)) problems.Add("Duplicate name: " + t.Name);
            if (string.IsNullOrEmpty(t.Desc)) problems.Add("No description: " + t.Name);
            if (t.Apply == null || t.Apply.Length == 0) problems.Add("No Apply: " + t.Name);
            if (t.Undo == null || t.Undo.Length == 0) problems.Add("No Undo: " + t.Name);
            if (t.Apply != null) cmds.AddRange(t.Apply);
            if (t.Undo != null) cmds.AddRange(t.Undo);
        }
        foreach (var c in cmds)
        {
            if (c.Split('"').Length % 2 == 0) problems.Add("Unbalanced quotes: " + c);
            if (c.IndexOf('%') >= 0 || c.IndexOf('&') >= 0) problems.Add("Contains % or &: " + c);
        }
        return problems;
    }
}
