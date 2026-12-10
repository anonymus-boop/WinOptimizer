// Checks the tweak table. Usage: SelfTest.exe            -> exit 0 if OK
//                                SelfTest.exe shot.png   -> also renders the window to a PNG
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

static class SelfTest
{
    [STAThread]
    static int Main(string[] args)
    {
        var problems = Tweaks.Validate();
        foreach (var p in problems) Console.WriteLine("FAIL " + p);
        if (problems.Count > 0) return 1;
        Console.WriteLine("OK " + Tweaks.All.Length + " tweaks");

        if (args.Length > 0)
        {
            Application.EnableVisualStyles();
            var f = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
            f.Show();
            Application.DoEvents();
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(args[0], ImageFormat.Png);
            }
            f.Close();
            Console.WriteLine("Saved " + args[0]);
        }
        return 0;
    }
}
