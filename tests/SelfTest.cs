// Usage: SelfTest.exe                                  -> exit 0 if everything passes
//        SelfTest.exe tweaks.png check.png boost.png   -> also renders the screens to PNGs
//        SelfTest.exe --apply-and-undo                 -> the real test, see ApplyAndUndo. Refuses to run outside GitHub
// Without that switch it changes no real settings: the Undo test uses its own throw-away key under HKEY_CURRENT_USER,
// and the Game Boost test only closes windows it opened itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class SelfTest
{
    const string TestKey = @"HKCU\Software\WinOptimizerSelfTest";
    static int failures;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--window")) { TestWindow(args[0] == "--window-stubborn"); return 0; }
        if (args.Contains("--auto")) { AutoPower.Run(); return 0; }   // started by ApplyAndUndo, as Automatic power's helper
        if (args.Contains("--apply-and-undo"))
        {
            ApplyAndUndo();
            Console.WriteLine(failures == 0 ? "OK everything was applied and undone" : failures + " FAILED");
            return failures == 0 ? 0 : 1;
        }

        foreach (var p in Tweaks.Validate()) Check(p, false);
        DirectXSetting();
        GameBoostAsksNicely();
        MemorySpeed();
        AutomaticPower();
        CaptureEveryTweak();
        UndoRestoresOldSettings();
        foreach (var f in PcCheck.Run()) Console.WriteLine("     [" + f.Level + "] " + f.Name + ": " + f.Desc);
        if (args.Length > 0) Screenshots(args);

        Console.WriteLine(failures == 0 ? "OK " + Tweaks.All.Length + " tweaks" : failures + " FAILED");
        return failures == 0 ? 0 : 1;
    }

    static void Check(string what, bool ok)
    {
        if (ok) return;
        failures++;
        Console.WriteLine("FAIL " + what);
    }

    static void DirectXSetting()
    {
        Check("setting added", Tweaks.DirectXSetting(null, "GpuPreference", "2") == "GpuPreference=2;");
        Check("adding keeps other settings", Tweaks.DirectXSetting("SwapEffectUpgradeEnable=1;GpuPreference=1;", "GpuPreference", "2") == "SwapEffectUpgradeEnable=1;GpuPreference=2;");
        Check("removing keeps other settings", Tweaks.DirectXSetting("SwapEffectUpgradeEnable=1;GpuPreference=2;", "GpuPreference", null) == "SwapEffectUpgradeEnable=1;");
        Check("setting removed", Tweaks.DirectXSetting("GpuPreference=2;", "GpuPreference", null) == "");
    }

    // A polite app closes; one that refuses (like an unsaved document) must be reported and left alone.
    static void GameBoostAsksNicely()
    {
        GameBoost.Find();   // must not crash on this PC's real apps
        using (var polite = Process.Start(Application.ExecutablePath, "--window"))
        using (var stubborn = Process.Start(Application.ExecutablePath, "--window-stubborn"))
        {
            for (int i = 0; i < 100 && (polite.MainWindowHandle == IntPtr.Zero || stubborn.MainWindowHandle == IntPtr.Zero); i++) { Thread.Sleep(100); polite.Refresh(); stubborn.Refresh(); }
            var left = GameBoost.AskToClose(new[] { polite.ProcessName }, 4000);
            Check("polite app closed", polite.HasExited);
            Check("stubborn app not forced", !stubborn.HasExited && left.Count == 1 && left[0].Id == stubborn.Id);
            foreach (var p in new[] { polite, stubborn }) if (!p.HasExited) p.Kill();
        }
    }

    static void TestWindow(bool stubborn)
    {
        var f = new Form { Text = "WinOptimizer self-test", StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        f.FormClosing += delegate(object o, FormClosingEventArgs e) { e.Cancel = stubborn; };
        Application.Run(f);
    }

    static void MemorySpeed()
    {
        Check("rated speed", PcCheck.RatedSpeed("CMK16GX4M2B3200C16") == 3200 && PcCheck.RatedSpeed("F5-6000J3038F16G") == 6000);
        Check("no rated speed", PcCheck.RatedSpeed("H58G66CK8BX147") == 0);
        Check("slow memory", PcCheck.TooSlow(2133, 3200));
        Check("fine memory", !PcCheck.TooSlow(3200, 3200) && !PcCheck.TooSlow(1600, 3200) && !PcCheck.TooSlow(3200, 0));
    }

    static void AutomaticPower()
    {
        Check("fast only when charging and playing", AutoPower.Mode(true, true) == AutoPower.Fast && AutoPower.Mode(true, false) == AutoPower.Normal);
        Check("saver on battery, even in a game", AutoPower.Mode(false, true) == AutoPower.Saver && AutoPower.Mode(false, false) == AutoPower.Saver);
        Check("games", AutoPower.InGameFolder(@"D:\SteamLibrary\steamapps\common\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe") && AutoPower.InGameFolder(@"C:\Program Files\Epic Games\Fortnite\Fortnite.exe"));
        Check("not games", !AutoPower.InGameFolder(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\EpicGamesLauncher.exe") && !AutoPower.InGameFolder(@"C:\Program Files (x86)\Steam\steam.exe"));
        AutoPower.GameInFront();   // must not crash, whatever is in front
    }

    // Reading the current settings must work for every tweak on this PC. Apps are left out: listing them needs admin.
    static void CaptureEveryTweak()
    {
        foreach (var t in Tweaks.All.Where(t => t.Package == null))
            try
            {
                var undo = Backup.Capture(t);
                Check("undo for " + t.Name, undo.Length > 0 && undo.All(c => c != "" && c.Split('"').Length % 2 == 1));
                foreach (var c in undo.Where(c => !c.StartsWith("reg "))) Console.WriteLine("     " + t.Name + " -> " + c);
            }
            catch (Exception ex) { Check("undo for " + t.Name + ": " + ex.Message, false); }
    }

    static void UndoRestoresOldSettings()
    {
        Backup.Root = Registry.CurrentUser;
        var t = new Tweak("Test", "Self test", false, "", new[] { Tweaks.Dword(TestKey, "number", "1"), Tweaks.Str(TestKey, "text", "new"), Tweaks.Dword(TestKey, "missing", "1") }, new[] { "echo default" });
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(TestKey.Substring(5))) { k.SetValue("number", -1); k.SetValue("text", "old"); }
            Backup.Save(t);
            Check("apply", t.Apply.All(Works));
            Backup.Save(t);   // applying twice must keep the first backup
            var undo = Backup.Load(t.Name);
            Check("undo runs", undo != null && undo.All(Works));
            using (var k = Registry.CurrentUser.OpenSubKey(TestKey.Substring(5)))
                Check("old settings are back", Equals(k.GetValue("number"), -1) && Equals(k.GetValue("text"), "old") && k.GetValue("missing") == null);
            Backup.Forget(t.Name);
            Check("backup forgotten", Backup.Load(t.Name) == null);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(TestKey.Substring(5), false);
            Registry.CurrentUser.DeleteSubKeyTree(Backup.UndoKey, false);   // not the key above it: that holds your Game Boost choices
            Backup.Root = Registry.LocalMachine;
        }
    }

    // Applies every tweak for real, checks that it took effect, undoes them like the app does, and checks that the PC is as it was.
    static void ApplyAndUndo()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") { Check("this test changes real settings, so it only runs on GitHub's throwaway PCs", false); return; }

        var applied = new List<Tweak>();
        var before = new Dictionary<Tweak, string[]>();
        Process helper = null;
        foreach (var t in Tweaks.All.Where(t => t.Name != "Delete old Windows Update files"))   // too slow, and cannot be undone
        {
            Console.WriteLine("APPLY " + t.Name);
            try { before[t] = Backup.Capture(t); Backup.Save(t); }
            catch (Exception ex) { Console.WriteLine("     skipped, as the app would: " + ex.Message); continue; }
            applied.Add(t);
            Check("apply " + t.Name, t.Apply.Count(c => !Works(c)) == 0);
            foreach (var c in t.Apply) TookEffect(c);
            if (t.Apply.Contains(Tweaks.AutoInstall)) helper = Process.Start(Tweaks.AutoExe, "--auto");
        }
        if (helper != null) Check("Automatic power's helper keeps running", !helper.WaitForExit(3000));

        foreach (var t in Enumerable.Reverse(applied).Where(t => t.Package == null))   // undoing app removal would download apps
        {
            Console.WriteLine("UNDO  " + t.Name);
            Check("undo " + t.Name, Backup.Load(t.Name).Count(c => !Works(c)) == 0);
            var after = Backup.Capture(t);
            for (int i = 0; i < 30 && !after.SequenceEqual(before[t]); i++) { Thread.Sleep(1000); after = Backup.Capture(t); }   // services need a moment to start
            Check(t.Name + " is not back as it was.\n     before: " + string.Join("\n             ", before[t]) + "\n     after:  " + string.Join("\n             ", after), after.SequenceEqual(before[t]));
        }
        if (helper != null) Check("Automatic power's helper quits by itself and is removed", helper.HasExited && helper.ExitCode == 0 && !File.Exists(Tweaks.AutoExe));
    }

    static void TookEffect(string cmd)
    {
        var m = Regex.Match(cmd, "^reg add \"([^\"]+)\" /v \"([^\"]+)\" /t (REG_\\w+) /d (.*) /f$");
        if (m.Success)
        {
            var value = Registry.GetValue(m.Groups[1].Value.Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\").Replace("HKCU\\", "HKEY_CURRENT_USER\\"), m.Groups[2].Value, null);
            var data = m.Groups[4].Value;
            Check("no effect: " + cmd, m.Groups[3].Value == "REG_DWORD"
                ? value is int && unchecked((uint)(int)value) == Convert.ToUInt32(data, data.StartsWith("0x") ? 16 : 10)
                : Equals(value, data.Substring(1, data.Length - 2).Replace("\\\"", "\"")));
        }
        if ((m = Regex.Match(cmd, "^sc config (\\w+) start= disabled$")).Success)
        {
            var start = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + m.Groups[1].Value, "Start", null);
            Check("no effect: " + cmd, start == null || Equals(start, 4));   // null = this Windows does not have the service
        }
        if (cmd.Contains("Set-DnsClientServerAddress"))
        {
            var dns = Backup.DnsUndo().ToList();
            Console.WriteLine("     " + dns.Count + " adapter(s) with DNS settings");
            Check("no effect: " + cmd, dns.All(c => c.Contains("'1.1.1.1'")));
        }
        if ((m = Regex.Match(cmd, "^powercfg -setactive ([0-9a-f-]{36})$")).Success)
            Check("no effect: " + cmd, Equals(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme", null), m.Groups[1].Value));
    }

    static bool Works(string cmd)
    {
        string text;
        bool ok = Shell.Run(cmd, out text);
        if (!ok) Console.WriteLine("     " + cmd + " -> " + text);
        return ok;
    }

    static void Screenshots(string[] files)
    {
        Application.EnableVisualStyles();
        using (var f = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) })
        {
            f.Show();
            Application.DoEvents();
            Save(f, files[0]);
            if (files.Length < 2) return;
            f.ShowGroup(MainForm.CheckGroup);
            for (int i = 0; i < 80; i++) { Application.DoEvents(); Thread.Sleep(100); }   // the check runs in the background
            Save(f, files[1]);
            if (files.Length < 3) return;
            using (var boost = new GameBoost(f) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) })
            {
                boost.Show();
                Application.DoEvents();
                Save(boost, files[2]);
            }
        }
    }

    static void Save(Form f, string file)
    {
        using (var bmp = new Bitmap(f.Width, f.Height))
        {
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(file, ImageFormat.Png);
        }
        Console.WriteLine("Saved " + file);
    }
}
