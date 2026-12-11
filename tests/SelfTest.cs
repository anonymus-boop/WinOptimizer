// Usage: SelfTest.exe                       -> exit 0 if everything passes
//        SelfTest.exe tweaks.png check.png  -> also renders the two main screens to PNGs
// Changes no real settings: the Undo test uses its own throw-away key under HKEY_CURRENT_USER.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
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
        foreach (var p in Tweaks.Validate()) Check(p, false);
        GpuPreference();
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

    static void GpuPreference()
    {
        Check("gpu on", MainForm.GpuPreference(null, true) == "GpuPreference=2;");
        Check("gpu on keeps other settings", MainForm.GpuPreference("SwapEffectUpgradeEnable=1;GpuPreference=1;", true) == "SwapEffectUpgradeEnable=1;GpuPreference=2;");
        Check("gpu off keeps other settings", MainForm.GpuPreference("SwapEffectUpgradeEnable=1;GpuPreference=2;", false) == "SwapEffectUpgradeEnable=1;");
        Check("gpu off", MainForm.GpuPreference("GpuPreference=2;", false) == "");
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
            Registry.CurrentUser.DeleteSubKeyTree(Backup.Key, false);
            Backup.Root = Registry.LocalMachine;
        }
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
