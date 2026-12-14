// Every tweak = plain cmd.exe lines to apply and to undo. Edit this file to add your own.
// Rules (checked by tests\SelfTest.cs): unique names, Apply and Undo not empty,
// no % or & in commands (cmd.exe would expand/split them), balanced double quotes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

public class Tweak
{
    public string Group, Name, Desc, Package;   // Package = Store app this tweak removes, else null
    public bool Recommended;
    public string[] Apply, Undo;

    public Tweak(string group, string name, bool recommended, string desc, string[] apply, string[] undo)
    {
        Group = group; Name = name; Recommended = recommended; Desc = desc; Apply = apply; Undo = undo;
    }

    public override string ToString() { return Name; }   // what a screen reader says for the row
}

public static class Tweaks
{
    const string MM = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    const string GAMES = MM + @"\Tasks\Games";
    const string ULTIMATE = "e9a42b02-d5df-448d-aa00-03f14749eb61";   // Windows' hidden Ultimate Performance template
    public const string OUR_PLAN = "77777777-7777-4777-8777-777777777777";   // fixed id so re-applying never makes duplicates
    public const string BALANCED = "381b4222-f694-41f0-9685-ff5bb260df2e";
    const string WIFI_POWER = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a";   // power plan: wireless adapter power saving
    const string TCPIP_IFS = @"HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    const string CDM = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    public const string RestorePoint = "powershell -NoProfile -ExecutionPolicy Bypass -Command \"Enable-ComputerRestore -Drive ($env:SystemDrive + '\\'); Checkpoint-Computer -Description 'WinOptimizer' -RestorePointType MODIFY_SETTINGS\"";

    // Real adapters that have DNS settings. Some do not, e.g. one handed over to a virtual machine.
    const string DnsCapable = "Get-NetAdapter -Physical | Where-Object { Get-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ErrorAction SilentlyContinue }";
    public const string DnsAdapters = DnsCapable + " | Where-Object Status -eq 'Up'";

    public static string Dword(string key, string name, string value) { return "reg add \"" + key + "\" /v \"" + name + "\" /t REG_DWORD /d " + value + " /f"; }
    public static string Str(string key, string name, string value) { return "reg add \"" + key + "\" /v \"" + name + "\" /t REG_SZ /d \"" + value + "\" /f"; }
    public static string Del(string key, string name) { return "reg delete \"" + key + "\" /v \"" + name + "\" /f"; }
    public static string Ps(string script) { return "powershell -NoProfile -ExecutionPolicy Bypass -Command \"$ProgressPreference = 'SilentlyContinue'; " + script + "\""; }
    static string[] L(params string[] lines) { return lines; }
    static string Nothing(string why) { return "echo " + why; }

    // Hides a tweak on PCs it can do nothing for (e.g. Ethernet tweaks without an Ethernet port).
    static Tweak IfAny(Tweak t) { return t.Apply.Length > 0 ? t : null; }

    static string[] NagleOff()
    {
        string path = TCPIP_IFS.Replace("HKLM:", "HKLM");
        using (var k = Registry.LocalMachine.OpenSubKey(path.Substring(5)))
            return k == null ? L() : k.GetSubKeyNames().SelectMany(n => L(Dword(path + "\\" + n, "TcpAckFrequency", "1"), Dword(path + "\\" + n, "TCPNoDelay", "1"))).ToArray();
    }

    // Windows keeps several settings in one string, e.g. "SwapEffectUpgradeEnable=1;GpuPreference=2;". A null value removes the setting.
    public static string DirectXSetting(string old, string name, string value)
    {
        var parts = (old ?? "").Split(';').Where(p => p != "" && !p.StartsWith(name + "=")).ToList();
        if (value != null && (old ?? "").Split(';').Contains(name + "=" + value)) return old;   // already set
        if (value != null) parts.Add(name + "=" + value);
        return string.Concat(parts.Select(p => p + ";"));
    }

    // The "Optimizations for windowed games" switch in Settings > System > Display > Graphics. Windows 11 only.
    static string[] WindowedGames(string value)
    {
        if (Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "0")) < 22000) return L();
        const string key = @"Software\Microsoft\DirectX\UserGpuPreferences", name = "DirectXUserGlobalSettings";
        using (var k = Registry.CurrentUser.OpenSubKey(key))
            return L(Str(@"HKCU\" + key, name, DirectXSetting(k == null ? null : k.GetValue(name) as string, "SwapEffectUpgradeEnable", value)));
    }

    // Removes a preinstalled Store app for all users and stops it coming back for new users.
    // Undo reinstalls it from the Microsoft Store via winget when the Store still has it.
    static Tweak App(string name, bool recommended, string desc, string package, string storeId)
    {
        return new Tweak("Remove apps", "Remove " + name, recommended, desc,
            L(Ps("Get-AppxPackage -AllUsers -Name '" + package + "' | Remove-AppxPackage -AllUsers; " +
                 "Get-AppxProvisionedPackage -Online | Where-Object DisplayName -like '" + package + "' | Remove-AppxProvisionedPackage -Online | Out-Null")),
            L(storeId == null ? Nothing("No automatic reinstall for " + name + " - look for it in the Microsoft Store.")
                              : "winget install --id " + storeId + " --source msstore --silent --accept-package-agreements --accept-source-agreements")) { Package = package };
    }

    // Automatic power: a copy of this exe, started at sign-in. Program Files keeps it safe from being replaced or deleted by accident.
    public static readonly string AutoExe = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\WinOptimizer\" + AutoPower.Name + ".exe";
    public static readonly string
        AutoInstall = Ps("Stop-Process -Name " + AutoPower.Name + " -Force -ErrorAction SilentlyContinue; Start-Sleep 1; " + CopyExe(AutoExe)),
        // The wait lets the helper notice its startup entry is gone, reset the power mode and quit by itself.
        AutoRemove = Ps("Start-Sleep 8; Stop-Process -Name " + AutoPower.Name + " -Force -ErrorAction SilentlyContinue; Start-Sleep 1; Remove-Item -LiteralPath '" + AutoExe + "' -Force -ErrorAction SilentlyContinue; exit 0");

    // PowerShell that puts a copy of this exe at a path in Program Files.
    public static string CopyExe(string to)
    {
        return "New-Item -ItemType Directory -Force '" + Path.GetDirectoryName(to) + "' | Out-Null; " +
            "Copy-Item -LiteralPath '" + Application.ExecutablePath.Replace("'", "''") + "' '" + to + "' -Force; Unblock-File '" + to + "'";
    }

    // Power plan settings that only count on battery, in seconds or percent.
    static string[] OnBattery(int screenOff, int sleep, int saverBelow)
    {
        return L("powercfg -setdcvalueindex scheme_current 7516b95f-f776-4464-8c53-06167f40cc99 3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e " + screenOff,
            "powercfg -setdcvalueindex scheme_current 238c9fa8-0aad-41ed-83f4-97be242c8f20 29f6c1db-86da-48c5-9fdb-f2b67b1f44da " + sleep,
            "powercfg -setdcvalueindex scheme_current de830923-a562-41af-a086-e3a2c6bad2da e69653ca-cf7f-4f05-aa73-cb833fa90ad4 " + saverBelow,
            "powercfg -setactive scheme_current");
    }

    public static readonly Tweak[] All = new[]
    {
        // ---------- Battery (laptops only) ----------
        IfAny(new Tweak("Battery", "Automatic power: fast only when charging and playing", true,
            "Charging + game: full speed. Charging: normal. On battery: saver. Starts after a restart.",
            AutoPower.Laptop ? L(Str(@"HKLM\" + AutoPower.RunKey, AutoPower.Name, "\\\"" + AutoExe + "\\\" --auto"), AutoInstall) : L(),
            L(Del(@"HKLM\" + AutoPower.RunKey, AutoPower.Name), AutoRemove))),
        IfAny(new Tweak("Battery", "Save battery when unplugged", true,
            "On battery: screen off after 5 minutes, sleep after 15, energy saver below 30%. Charging stays the same.",
            AutoPower.Laptop ? OnBattery(300, 900, 30) : L(),
            OnBattery(180, 600, 20))),

        // ---------- Power ----------
        new Tweak("Power", "Ultimate Performance power plan", !AutoPower.Laptop,
            "Max CPU clocks, no core parking. For desktops: on a laptop it drains the battery and blocks Automatic power.",
            L("powercfg -duplicatescheme " + ULTIMATE + " " + OUR_PLAN, "powercfg -setactive " + OUR_PLAN),
            L("powercfg -setactive " + BALANCED, "powercfg -delete " + OUR_PLAN)),
        new Tweak("Power", "Disable power throttling", !AutoPower.Laptop,
            "Stops Windows from slowing down apps it thinks are in the background. Uses more battery on laptops.",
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
        new Tweak("Gaming & GPU", "No Sticky Keys pop-up in games", true,
            "Pressing Shift 5 times (or holding it) no longer throws you out of the game with an accessibility pop-up.",
            L(Str(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "506"), Str(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "122"),
              Str(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "58")),
            L(Str(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "510"), Str(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "126"),
              Str(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "62"))),
        new Tweak("Gaming & GPU", "Turn off Memory Integrity (more FPS, less security)", false,
            "Often +5-10% FPS. Lowers protection against kernel malware; some anti-cheats (e.g. Valorant/FACEIT) may ask for it back. Restart.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", "0")),
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", "1"))),

        // ---------- Latency & input ----------
        IfAny(new Tweak("Latency & input", "Optimize windowed games", true,
            "Less delay in borderless and windowed DirectX 10/11 games. Restart the game.",
            WindowedGames("1"),
            WindowedGames(null))),
        new Tweak("Latency & input", "Boost the app in front", true,
            "Gives the active window (your game) longer, higher-priority CPU time slices. Snappier feel.",
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "38")),
            L(Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "2"))),
        new Tweak("Latency & input", "Turn off mouse acceleration", true,
            "1:1 mouse movement for consistent aim. Sign out or restart to apply.",
            L(Str(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0")),
            L(Str(@"HKCU\Control Panel\Mouse", "MouseSpeed", "1"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "6"), Str(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "10"))),
        IfAny(new Tweak("Latency & input", "Disable Nagle's algorithm (TCP)", true,
            "Sends small network packets right away instead of bundling them. Helps games that use TCP.",
            NagleOff(),
            L(Ps("Get-ChildItem '" + TCPIP_IFS + "' | ForEach-Object { Remove-ItemProperty -Path $_.PSPath -Name TcpAckFrequency,TCPNoDelay -ErrorAction SilentlyContinue }; exit 0")))),

        // ---------- Network ----------
        IfAny(new Tweak("Network", "Wi-Fi: power saving off", !AutoPower.Laptop,
            "Wi-Fi stays fully awake, for fewer ping spikes. Mostly helps laptops on battery (uses more of it). Restart.",
            Nic.All.Any(n => n.Wifi)
                ? L("powercfg -setacvalueindex scheme_current " + WIFI_POWER + " 0", "powercfg -setdcvalueindex scheme_current " + WIFI_POWER + " 0", "powercfg -setactive scheme_current")
                    .Concat(Nic.Set(true, false, "*PacketCoalescing=0", "MIMOPowerSaveMode=3", "uAPSDSupport=0")).ToArray()
                : L(),
            L("powercfg -setacvalueindex scheme_current " + WIFI_POWER + " 0", "powercfg -setdcvalueindex scheme_current " + WIFI_POWER + " 2", "powercfg -setactive scheme_current")
                .Concat(Nic.Set(true, true, "*PacketCoalescing=0", "MIMOPowerSaveMode=3", "uAPSDSupport=0")).ToArray())),
        IfAny(new Tweak("Network", "Ethernet: power saving off", true,
            "The network card no longer dozes (Energy Efficient / Green Ethernet): fewer small lag spikes and dropouts. Restart.",
            Nic.Set(false, false, "*EEE=0", "AdvancedEEE=0", "EEELinkAdvertisement=0", "EnableGreenEthernet=0", "EnableExtraPowerSaving=0", "PowerSavingMode=0", "*SelectiveSuspend=0"),
            Nic.Set(false, true, "*EEE=0", "AdvancedEEE=0", "EEELinkAdvertisement=0", "EnableGreenEthernet=0", "EnableExtraPowerSaving=0", "PowerSavingMode=0", "*SelectiveSuspend=0"))),
        IfAny(new Tweak("Network", "Ethernet: low-latency mode", false,
            "Handles every packet right away (interrupt moderation off). Uses more CPU, so weaker PCs can lose FPS. Restart.",
            Nic.Set(false, false, "*InterruptModeration=0"),
            Nic.Set(false, true, "*InterruptModeration=0"))),
        new Tweak("Network", "Cloudflare DNS 1.1.1.1", true,
            "Faster, private website lookups (browser feels quicker). Does not change in-game ping itself.",
            L(Ps(DnsAdapters + " | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ServerAddresses ('1.1.1.1','1.0.0.1','2606:4700:4700::1111','2606:4700:4700::1001') }; Clear-DnsClientCache")),
            L(Ps(DnsCapable + " | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ResetServerAddresses }; Clear-DnsClientCache"))),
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
        new Tweak("RAM & background", "Disable Recall (AI screenshots)", true,
            "Copilot+ PCs: stops Windows taking and analysing screenshots of everything you do. Saves RAM, CPU and disk.",
            L(Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", "1"), Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", "1")),
            L(Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"), Del(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"))),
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
        new Tweak("Boot & speed", "No web results in Start menu search", true,
            "Start search only looks on your PC: faster results, no Bing traffic in the background.",
            L(Dword(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", "1")),
            L(Del(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions"))),
        new Tweak("Boot & speed", "Turn off transparency effects", false,
            "Slightly less GPU/RAM use by the desktop. Taskbar and Start look solid instead of see-through.",
            L(Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", "0")),
            L(Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", "1"))),
        new Tweak("Boot & speed", "Turn off hibernation", false,
            "Deletes hiberfil.sys (frees several GB of disk). Laptops lose the Hibernate option; Sleep still works.",
            L("powercfg -h off"),
            L("powercfg -h on")),

        // ---------- Cleanup (one-time actions) ----------
        new Tweak("Cleanup", "Delete temporary files", true,
            "Clears your and Windows' Temp folders. Files in use are skipped.",
            L(Ps("Remove-Item -Path ($env:TEMP + '\\*'),($env:SystemRoot + '\\Temp\\*') -Recurse -Force -ErrorAction SilentlyContinue; exit 0")),
            L(Nothing("Temp files are not needed - nothing to undo."))),
        new Tweak("Cleanup", "Delete old Windows Update files", false,
            "Frees 1-10 GB. Takes 5-15 minutes; installed updates can no longer be uninstalled afterwards.",
            L("Dism /Online /Cleanup-Image /StartComponentCleanup /ResetBase"),
            L(Nothing("Old update files cannot be restored - nothing to undo."))),

        // ---------- Remove preinstalled apps (Store, Edge, Xbox, Photos, Calculator, Paint, Notepad, Camera are kept) ----------
        App("Clipchamp", true, "Video editor nobody asked for.", "Clipchamp.Clipchamp", "9P1J8S7CCWWT"),
        App("Microsoft News", true, "News feed app.", "Microsoft.BingNews", "9WZDNCRFHVFW"),
        App("MSN Weather", true, "Weather app.", "Microsoft.BingWeather", "9WZDNCRFJ3Q2"),
        App("Get Help", true, "Microsoft support chat app.", "Microsoft.GetHelp", "9PKDZBMV1H3T"),
        App("Tips", true, "Windows tips app.", "Microsoft.Getstarted", null),
        App("Solitaire Collection", true, "Card games with ads.", "Microsoft.MicrosoftSolitaireCollection", null),
        App("Feedback Hub", true, "Sends feedback to Microsoft.", "Microsoft.WindowsFeedbackHub", "9NBLGGH4R32N"),
        App("Maps", true, "Offline maps app (retired by Microsoft).", "Microsoft.WindowsMaps", null),
        App("Mail and Calendar", true, "Old mail app, replaced by Outlook.", "microsoft.windowscommunicationsapps", "9WZDNCRFHVQM"),
        App("Microsoft 365 (Office) hub", true, "Launcher/ad for Office. Installed Word/Excel stay.", "Microsoft.MicrosoftOfficeHub", "9WZDNCRD29V9"),
        App("Microsoft To Do", true, "Task list app.", "Microsoft.Todos", "9NBLGGH5R558"),
        App("Power Automate", true, "Office automation tool.", "Microsoft.PowerAutomateDesktop", "9NFTCH6J7FHV"),
        App("Copilot", true, "AI assistant app.", "Microsoft.Copilot", "9NHT9RB2F4HD"),
        App("Family Safety", true, "Parental controls app. Keep it if you use parental controls.", "MicrosoftCorporationII.MicrosoftFamily", "9PDJDJS743XF"),
        App("Movies & TV", true, "Old video player (Media Player stays).", "Microsoft.ZuneVideo", "9WZDNCRFJ3P2"),
        App("Mixed Reality Portal", true, "VR headset portal.", "Microsoft.MixedReality.Portal", "9NG1H8B3ZC7M"),
        App("3D Viewer", true, "3D model viewer (retired).", "Microsoft.Microsoft3DViewer", null),
        App("People", true, "Old contacts app (retired).", "Microsoft.People", null),
        App("Skype", true, "Skype was shut down by Microsoft in 2025.", "Microsoft.SkypeApp", null),
        App("Dev Home", true, "Developer dashboard (retired).", "Microsoft.Windows.DevHome", null),
        App("Candy Crush and other King games", true, "Pre-installed ad games.", "King.com.*", null),
        App("Outlook (new)", false, "Only if you don't use it for email.", "Microsoft.OutlookForWindows", "9NRX63209R7B"),
        App("Teams", false, "Only if you don't use Teams for school/work.", "MSTeams", "XP8BT8DW290MPQ"),
        App("Phone Link", false, "Only if you don't connect your phone to the PC.", "Microsoft.YourPhone", "9NMPJ99VJBWV"),
        App("Quick Assist", false, "Remote help tool. Scammers often ask people to open it.", "MicrosoftCorporationII.QuickAssist", "9P7BP5VNWKX5"),
    }.Where(t => t != null).ToArray();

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
