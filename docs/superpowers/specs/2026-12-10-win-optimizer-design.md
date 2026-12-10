# WinOptimizer — design (short)

## Intent
A portable app you download and run on any Windows 10/11 PC (Home or Pro) to make it faster, with a focus on gaming:
less RAM eaten by background stuff, more GPU/CPU for games, lower latency and network jitter, faster usable boot,
and uptime that resets on every boot. Published on GitHub so the owner can edit it and others can download it.

## Goals
- One `.exe`, no install, nothing to install on the target PC.
- Checklist of tweaks, grouped, each with a one-line explanation. Recommended ones pre-checked.
- Every tweak reversible (Undo). A System Restore point is made before applying.
- Fast Startup off → Task Manager uptime resets each boot.

## Non-goals / anti-goals
- No "RAM cleaner" that empties the standby cache (makes PCs slower; it is snake oil).
- No registry "magic numbers" with no real effect (HPET, LargeSystemCache, etc.).
- Nothing that silently breaks Windows Update, Defender or the Store.

## Approaches
1. **C# WinForms compiled with the C# compiler built into Windows (chosen).** Single ~50 KB exe, builds with a
   `.cmd` on any Windows machine or GitHub Actions, no SDK needed.
2. PowerShell script + `.bat` launcher — easy to edit, but not an "app", and blocked by execution policy / AV more often.
3. Electron / .NET 8 app — big download or needs a runtime; no benefit here.

## Design
- `src/Tweaks.cs`: data table. Each tweak = group, name, description, recommended flag, apply commands, undo commands
  (plain `cmd` lines: `reg`, `powercfg`, `sc`, `powershell`).
- `src/MainForm.cs`: ListView with groups + checkboxes, Apply / Undo / Restore point / Startup apps buttons, log box.
  Commands run on a background thread.
- `src/app.manifest`: requires admin, DPI aware.
- Startup apps: opens Windows' own Settings → Apps → Startup page (built in, already reversible).
- `tests/SelfTest.cs`: validates the tweak table; can render the window to a PNG.
- `.github/workflows/release.yml`: on a `v*` tag, build + self-test + attach the exe to the GitHub Release.

## Left to the builder
Exact tweak list and values (kept to well-known, documented, reversible settings).
