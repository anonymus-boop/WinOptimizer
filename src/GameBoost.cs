using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// Closes the apps you pick before you play. Asks them to close like the X button does, so they can still offer to save.
public class GameBoost : Form
{
    public class App
    {
        public string Process, Title;
        public long Bytes;
        public override string ToString() { return Title + "   (" + Bytes / 1048576 + " MB)"; }
    }

    // Apps that hide next to the clock. Others are listed only when they have a window, so nobody closes something Windows needs.
    static readonly string[] TrayApps = { "battle.net", "discord", "dropbox", "eadesktop", "epicgameslauncher", "galaxyclient", "googledrivefs", "ms-teams", "onedrive",
        "signal", "skype", "slack", "spotify", "steam", "telegram", "ubisoftconnect", "upc", "viber", "whatsapp" };
    const string SettingsKey = @"Software\WinOptimizer";
    readonly CheckedListBox list = new CheckedListBox();
    readonly string[] saved = Saved();
    public string Result;

    // The desktop shortcut runs a copy in Program Files, so it still works after the download is moved or deleted.
    static readonly string Exe = Path.GetDirectoryName(Tweaks.AutoExe) + @"\GameBoost.exe";
    public static readonly string Shortcut = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) + @"\Game Boost.lnk",
        MakeShortcut = Tweaks.Ps(Tweaks.CopyExe(Exe) + "; $s = (New-Object -ComObject WScript.Shell).CreateShortcut('" + Shortcut + "'); $s.TargetPath = '" + Exe + "'; $s.Arguments = '--boost'; $s.Save()");

    public GameBoost(MainForm main)
    {
        Text = "Game Boost";
        Font = main.Font;
        BackColor = MainForm.Side;
        ForeColor = MainForm.Fg;
        ClientSize = new Size(main.P(540), main.P(500));
        Padding = new Padding(main.P(18));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        HandleCreated += delegate { MainForm.DarkTitleBar(Handle); };

        list.CheckOnClick = true;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = MainForm.Card;
        list.ForeColor = MainForm.Fg;
        list.IntegralHeight = false;
        list.Dock = DockStyle.Fill;
        list.AccessibleName = "Apps to close";

        const string howTo = "Tick the apps you don't need while playing. Your choice is remembered.\nKeep your game's launcher (Steam, Epic...) open.";
        var intro = new Label { Text = "Looking for your open apps...", Dock = DockStyle.Top, Height = main.P(52), ForeColor = MainForm.Muted };
        var close = main.MakeButton("Close ticked apps", true, CloseTicked);
        close.Enabled = false;
        Shown += async delegate
        {
            try
            {
                var found = await Task.Run(new Func<List<App>>(Find));
                foreach (var app in found) list.Items.Add(app, saved.Contains(app.Process));
                intro.Text = found.Count == 0 ? "No apps to close: everything open is a game or part of Windows." : howTo;
                close.Enabled = found.Count > 0;
            }
            catch (Exception ex) { intro.Text = "Could not list your apps: " + ex.Message; }
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = main.P(52), Padding = new Padding(0, main.P(14), 0, 0) };
        buttons.Controls.Add(close);
        buttons.Controls.Add(main.MakeButton("Add desktop shortcut", false, AddShortcut));
        buttons.Controls.Add(main.MakeButton("Cancel", false, delegate { Close(); }));
        Controls.Add(list);   // WinForms docks the first-added control last, so Fill goes first
        Controls.Add(buttons);
        Controls.Add(intro);
    }

    static string[] Saved()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey)) return (k == null ? null : k.GetValue("Boost") as string[]) ?? new string[0];
    }

    List<App> SaveTicked()
    {
        var apps = list.CheckedItems.Cast<App>().ToList();
        var notRunning = saved.Except(list.Items.Cast<App>().Select(a => a.Process));
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("Boost", apps.Select(a => a.Process).Concat(notRunning).ToArray(), RegistryValueKind.MultiString);
        return apps;
    }

    async void AddShortcut(object sender, EventArgs e)
    {
        SaveTicked();
        Enabled = false;
        string text = null;
        bool ok = await Task.Run(() => Shell.Run(MakeShortcut, out text));
        Enabled = true;
        MessageBox.Show(this, ok ? "\"Game Boost\" is now on your desktop. It closes the apps you ticked, without opening WinOptimizer." : "Could not add it: " + text, "Game Boost");
    }

    // What the desktop shortcut does. Says nothing unless there is a problem.
    public static void CloseSaved()
    {
        var saved = Saved();
        if (saved.Length == 0) { MessageBox.Show("First open WinOptimizer, click Game Boost and tick the apps to close.", "Game Boost"); return; }
        var apps = Find().Where(a => saved.Contains(a.Process)).ToList();
        MessageBox.Show(apps.Count == 0 ? "None of your chosen apps are open." : Finish(null, apps, AskToClose(apps.Select(a => a.Process), 6000)), "Game Boost");
    }

    async void CloseTicked(object sender, EventArgs e)
    {
        var apps = SaveTicked();
        if (apps.Count == 0) { Close(); return; }

        Enabled = false;
        Text = "Game Boost - closing apps...";
        Result = Finish(this, apps, await Task.Run(() => AskToClose(apps.Select(a => a.Process), 6000)));
        DialogResult = DialogResult.OK;
    }

    // Offers to force the ones that did not close, and returns what was closed.
    static string Finish(IWin32Window owner, List<App> apps, List<Process> left)
    {
        if (left.Count > 0 && MessageBox.Show(owner, string.Join(", ", apps.Where(a => Has(left, a)).Select(a => a.Title)) + " did not close. It may be hidden next to the clock, or waiting for you to save something.\n\n" +
                "Force it to close? Unsaved work in it will be lost.", "Game Boost", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
        {
            foreach (var p in left)
                try { p.Kill(); p.WaitForExit(2000); }
                catch (Exception ex) { if (!(ex is Win32Exception || ex is InvalidOperationException)) throw; }   // protected, or already gone
        }
        left = left.Where(IsRunning).ToList();

        var closed = apps.Where(a => !Has(left, a)).ToList();
        return "Game Boost: " + (closed.Count == 0 ? "nothing was closed." : "closed " + string.Join(", ", closed.Select(a => a.Title)) + " (they used about " + closed.Sum(a => a.Bytes) / 1048576 + " MB).");
    }

    static bool Has(List<Process> running, App app) { return running.Any(p => p.ProcessName.Equals(app.Process, StringComparison.OrdinalIgnoreCase)); }

    // Apps the user can see, biggest first. Leaves out games and everything that is part of Windows.
    public static List<App> Find()
    {
        var windows = VisibleWindows();
        var windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var apps = new List<App>();
        foreach (var same in Mine(Process.GetProcesses()).GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase))
        {
            if (!same.Any(p => windows.ContainsKey(p.Id)) && !TrayApps.Contains(same.Key, StringComparer.OrdinalIgnoreCase)) continue;
            var path = same.Select(p => AutoPower.PathOf(p.Id)).FirstOrDefault(x => x != null);
            if (path == null || path.StartsWith(windowsFolder, StringComparison.OrdinalIgnoreCase) || AutoPower.IsGame(path)) continue;
            string title;
            try { title = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (Exception) { title = null; }   // the name is only cosmetic
            apps.Add(new App { Process = same.Key, Title = string.IsNullOrWhiteSpace(title) ? same.Key : title.Trim(), Bytes = same.Sum(p => p.PrivateMemorySize64) });
        }
        return apps.OrderByDescending(a => a.Bytes).ToList();
    }

    // Returns the ones still running after the wait. Never forces anything.
    public static List<Process> AskToClose(IEnumerable<string> names, int waitMs)
    {
        var running = Mine(names.SelectMany(n => Process.GetProcessesByName(n))).ToList();
        var windows = VisibleWindows();
        foreach (var p in running.Where(p => windows.ContainsKey(p.Id)))
            foreach (var window in windows[p.Id]) PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);   // 0x10 = WM_CLOSE

        for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < waitMs && running.Any(IsRunning); ) Thread.Sleep(200);
        return running.Where(IsRunning).ToList();
    }

    // Only this user's programs, and never this app itself.
    static IEnumerable<Process> Mine(IEnumerable<Process> processes)
    {
        var me = Process.GetCurrentProcess();
        return processes.Where(p => p.SessionId == me.SessionId && p.Id != me.Id && p.ProcessName != AutoPower.Name);
    }

    static bool IsRunning(Process p)
    {
        try { return !p.HasExited; }
        catch (Win32Exception) { return false; }   // protected: not ours to close
    }

    // Visible titled windows, by process id.
    static Dictionary<int, List<IntPtr>> VisibleWindows()
    {
        var found = new Dictionary<int, List<IntPtr>>();
        EnumWindows(delegate(IntPtr window, IntPtr unused)
        {
            if (IsWindowVisible(window) && GetWindowTextLength(window) > 0)
            {
                int pid;
                GetWindowThreadProcessId(window, out pid);
                if (!found.ContainsKey(pid)) found[pid] = new List<IntPtr>();
                found[pid].Add(window);
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    delegate bool EnumProc(IntPtr window, IntPtr unused);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr unused);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
