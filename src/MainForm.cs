using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

public class MainForm : Form
{
    readonly ListView list = new ListView();
    readonly TextBox log = new TextBox();
    readonly FlowLayoutPanel buttons = new FlowLayoutPanel();

    public MainForm()
    {
        Text = "WinOptimizer";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(960, 680);
        StartPosition = FormStartPosition.CenterScreen;

        var intro = new Label
        {
            Text = "Tick what you want, then click Apply. A System Restore point is made first, and every tweak can be undone.\r\n" +
                   "Restart the PC afterwards so everything takes effect.",
            AutoSize = true, Padding = new Padding(4, 8, 4, 8)
        };

        list.View = View.Details;
        list.CheckBoxes = true;
        list.FullRowSelect = true;
        list.Dock = DockStyle.Fill;
        list.Columns.Add("Tweak", 300);
        list.Columns.Add("What it does", 620);
        var groups = new Dictionary<string, ListViewGroup>();
        foreach (var t in Tweaks.All)
        {
            ListViewGroup g;
            if (!groups.TryGetValue(t.Group, out g)) { g = new ListViewGroup(t.Group); groups[t.Group] = g; list.Groups.Add(g); }
            var item = new ListViewItem(new[] { t.Name, t.Desc }, g) { Tag = t, Checked = t.Recommended, ToolTipText = t.Desc };
            list.Items.Add(item);
        }
        list.ShowItemToolTips = true;

        buttons.Dock = DockStyle.Fill;
        buttons.AutoSize = true;
        AddButton("Apply selected", delegate { Run(true); });
        AddButton("Undo selected", delegate { Run(false); });
        AddButton("Select recommended", delegate { foreach (ListViewItem i in list.Items) i.Checked = ((Tweak)i.Tag).Recommended; });
        AddButton("Select none", delegate { foreach (ListViewItem i in list.Items) i.Checked = false; });
        AddButton("Startup apps...", delegate { Process.Start("ms-settings:startupapps"); });
        AddButton("Restart PC", delegate
        {
            if (MessageBox.Show(this, "Restart now? Save your work first.", "WinOptimizer", MessageBoxButtons.YesNo) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
        });

        log.Multiline = true;
        log.ReadOnly = true;
        log.ScrollBars = ScrollBars.Vertical;
        log.Dock = DockStyle.Fill;
        log.Font = new Font("Consolas", 9f);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 160));
        layout.Controls.Add(intro, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(log, 0, 3);
        Controls.Add(layout);
    }

    void AddButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        b.Click += onClick;
        buttons.Controls.Add(b);
    }

    async void Run(bool apply)
    {
        var chosen = new List<Tweak>();
        foreach (ListViewItem i in list.CheckedItems) chosen.Add((Tweak)i.Tag);
        if (chosen.Count == 0) { MessageBox.Show(this, "Tick at least one tweak first.", "WinOptimizer"); return; }

        buttons.Enabled = false;
        list.Enabled = false;
        await Task.Run(delegate
        {
            if (apply)
            {
                Log("Creating a System Restore point (can take a minute; Windows allows one per 24 h)...");
                Exec(Tweaks.RestorePoint);
            }
            foreach (var t in chosen)
            {
                Log((apply ? "APPLY  " : "UNDO   ") + t.Name);
                foreach (var cmd in apply ? t.Apply : t.Undo) Exec(cmd);
            }
        });
        Log("Done. Restart your PC so everything takes effect.");
        buttons.Enabled = true;
        list.Enabled = true;
    }

    // Runs one cmd.exe line; logs only failures so the log stays readable.
    void Exec(string cmd)
    {
        try
        {
            var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = oem, StandardErrorEncoding = oem
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    Log("    ! exit " + p.ExitCode + ": " + (err.Result + " " + output).Trim().Replace("\r\n", " ") + "\r\n      (" + cmd + ")");
            }
        }
        catch (Exception ex) { Log("    ! " + ex.Message + " (" + cmd + ")"); }
    }

    void Log(string line)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(Log), line); return; }
        log.AppendText(line + "\r\n");
    }
}
