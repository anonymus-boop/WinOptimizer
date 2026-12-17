using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;

[assembly: AssemblyTitle("WinOptimizer")]
[assembly: AssemblyDescription("Gaming and speed tweaks for Windows 10 and 11")]
[assembly: AssemblyCompany("anonymus-boop")]
[assembly: AssemblyProduct("WinOptimizer")]
[assembly: AssemblyCopyright("MIT License. github.com/anonymus-boop/WinOptimizer")]
[assembly: AssemblyVersion("1.5.2")]   // must match the release tag (v1.5.2): the update notice compares the two

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--auto")) { AutoPower.Run(); return; }
        if (args.Contains("--boost")) { Application.EnableVisualStyles(); GameBoost.CloseSaved(); return; }

        // Asked for here, not in the manifest: the --auto helper must start at sign-in without admin rights.
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { Verb = "runas" }); }
            catch (Win32Exception) { }   // the user answered No
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
