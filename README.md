# WinOptimizer

A small, portable Windows 10 / 11 optimizer focused on gaming: less background RAM use, more CPU/GPU priority for games,
lower input and network latency, faster-feeling desktop, and a real shutdown so CPU uptime resets on every boot.

**One small `.exe` (about 200 KB), no install. Settings can be undone and most removed apps reinstalled (cleanup is permanent). A System Restore point is tried before applying.**

## Download

👉 **[Download WinOptimizer.exe from the latest release](../../releases/latest)**

1. Run `WinOptimizer.exe` and click **Yes** when Windows asks for admin rights.
2. If SmartScreen says "Windows protected your PC", click **More info → Run anyway** (the exe is not code-signed).
3. Recommended tweaks are already switched on, except removing apps: choose those yourself. Pick a category on the left to review them, click **Apply selected**, then **Restart PC**.
4. Changed your mind? Switch on just that tweak and click **Undo selected**.

### Windows says it's a virus?

WinOptimizer is open source but not code-signed (a certificate costs money), and it changes system settings, so Defender sometimes flags it by mistake.
Compare the file's SHA-256 with the one on the release page. If it matches, open **Windows Security > Virus & threat protection > Protection history**
and choose **Restore**, then report it at <https://www.microsoft.com/wdsi/filesubmission> as "Incorrectly detected". All the code is in [`src/`](src).

## What it does

| Group | Tweak | Why |
|---|---|---|
| Battery *(laptops)* | Automatic power | Full speed while charging and playing, normal while charging, power saving on battery |
| Battery *(laptops)* | Save battery when unplugged | On battery: screen off after 5 min, sleep after 15 min, energy saver below 30% |
| Power | Ultimate Performance power plan *(optional on laptops)* | Max CPU clocks, no core parking |
| Power | Disable power throttling *(optional on laptops)* | Windows stops slowing "background" apps |
| Gaming & GPU | Game Mode on | Game gets priority, updates paused while playing |
| Gaming & GPU | Hardware-accelerated GPU scheduling | Lower GPU latency, slightly more FPS |
| Gaming & GPU | Disable Game DVR background recording | Frees FPS and RAM |
| Gaming & GPU | Give games CPU & GPU priority | Multimedia scheduler favours games |
| Latency & input | Optimize windowed games *(Windows 11)* | Less delay in borderless and windowed DirectX 10/11 games |
| Latency & input | Boost the app in front | Longer CPU time slices for the active window |
| Latency & input | Turn off mouse acceleration | 1:1 aim |
| Latency & input | Disable Nagle's algorithm | Small packets sent immediately |
| Network | Cloudflare DNS 1.1.1.1 | Faster website lookups |
| Network | Wi-Fi: power saving off | Fewer ping spikes, mostly on laptops running on battery |
| Network | Ethernet: power saving off, *(optional)* low-latency mode | Fewer small lag spikes; low-latency mode costs some CPU |
| Network | Remove network throttling | No packet limit while media plays |
| Network | Stop uploading updates to other PCs | Less background traffic / jitter |
| RAM & background | Turn off background apps, Widgets, Edge background mode, telemetry, ads/auto-installed apps | Less RAM and CPU used when idle |
| RAM & background | *(optional)* Disable SysMain, search indexing | Less RAM/disk use, with trade-offs |
| Gaming & GPU | No Sticky Keys pop-up in games | Spamming Shift no longer kicks you out of the game |
| Gaming & GPU | *(optional)* Turn off Memory Integrity | Often +5-10% FPS, at the cost of kernel-malware protection |
| RAM & background | Disable Recall | No AI screenshots of everything you do (Copilot+ PCs) |
| Boot & speed | Disable Fast Startup | Real shutdown: uptime resets each boot, fewer odd bugs |
| Boot & speed | Snappier menus and animations | Desktop feels faster |
| Boot & speed | No web results in Start search | Faster, local-only search |
| Boot & speed | *(optional)* Transparency off, hibernation off | Less GPU use / several GB of disk back |
| Cleanup | Delete temp files, *(optional)* old Windows Update files | Free disk space |
| Remove apps | Clipchamp, News, Weather, Get Help, Tips, Solitaire, Feedback Hub, Maps, Mail & Calendar, Office hub, To Do, Power Automate, Copilot, Family, Movies & TV, Mixed Reality, 3D Viewer, People, Skype, Dev Home, Candy Crush; *(optional)* Outlook, Teams, Phone Link, Quick Assist | Less clutter, less background RAM. Undo reinstalls from the Microsoft Store, except Tips, Solitaire, Maps, 3D Viewer, People, Skype, Dev Home and Candy Crush (look for those in the Store yourself) |

The Microsoft Store, Edge, Xbox apps (needed for Game Pass / Game Bar), Photos, Calculator, Paint, Notepad, Camera, Snipping Tool and Media Player are never removed.

**PC check** finds problems no tweak can fix: a monitor below its top refresh rate, desktop memory below its rated speed,
Windows on a hard drive, a nearly full drive, a slow Ethernet link, an old graphics driver, a single memory stick, or Resizable BAR
being off (NVIDIA desktop cards). It also shows RAM use before and after.

**Ping test** measures ping, jitter and lost packets to your router and to 1.1.1.1, and compares with before your first Apply.

A green **ON** marks tweaks this PC already has.

**Game Boost...** closes the apps you pick before you play and remembers your choice. It asks them to close, so they can still offer to save,
and only force-closes one if you agree. **Add desktop shortcut** does the same with one double-click.

**Automatic power** runs a small helper (about 20 MB of RAM, no admin rights) from `C:\Program Files\WinOptimizer`. It recognizes games
from Steam, Xbox, Epic, Riot, GOG, EA, Ubisoft and Roblox folders, plus any game Windows already knows. If it misses one, add it with **Set game GPU...**.

**Set game GPU...** makes a game use the most powerful graphics card on PCs that have two. Choose the same game again to turn it off.

**Undo** puts back the settings you had before the first Apply. They are saved in `HKLM\SOFTWARE\WinOptimizer`.

**Startup apps...** opens Windows' own startup list: turning off apps there is the biggest win for "usable right after boot".

When it starts, the app asks GitHub whether there is a newer version. It sends nothing about you or your PC.

### What it deliberately does *not* do
- No "RAM cleaner". The memory Task Manager shows as used is mostly cache that Windows frees instantly when a game needs it;
  emptying it makes the PC slower.
- No placebo registry tweaks, nothing that breaks Windows Update, Defender or the Store.

## Build it yourself / edit it

All tweaks live in [`src/Tweaks.cs`](src/Tweaks.cs) as plain `cmd` commands (apply + undo). Add or change one, then run:

```
build.cmd
```

It uses the C# compiler that is already part of Windows (no Visual Studio needed) and runs a self-test.
To release, set the version in [`src/Program.cs`](src/Program.cs) and push the matching tag (like `v1.5.0`): GitHub Actions builds it,
applies and undoes the tweaks on a throwaway PC, and attaches the exe to a new release if that worked.

Design notes: [`docs/superpowers/specs/2026-12-10-win-optimizer-design.md`](docs/superpowers/specs/2026-12-10-win-optimizer-design.md)

## License

MIT
