# WinOptimizer Implementation Plan

> Executed natively in one session (user said "do it"; no separate execution choice requested).

**Goal:** Portable single-exe Windows 10/11 optimizer with reversible gaming/RAM/latency/network/boot tweaks, on GitHub.
**Architecture:** Data table of tweaks (cmd lines for apply/undo) + WinForms checklist UI, compiled by the .NET Framework 4 `csc.exe` that ships with Windows.
**Tech Stack:** C# 5 (csc v4.0.30319), WinForms, cmd/reg/powercfg/sc/PowerShell, GitHub Actions `windows-latest`.
**Spec:** `docs/superpowers/specs/2026-12-10-win-optimizer-design.md`

## Global Constraints
- C# 5 only (no `$""`, no `?.`, no `=>` members): the built-in compiler is C# 5.
- Exe requires admin via manifest; no external dependencies.
- Every tweak has non-empty Apply and Undo.

## Review Focus
- Duplicate tweak names → selftest fails.
- A tweak with no Undo → selftest fails.
- Command with unbalanced `"` → selftest fails.
- Ultimate plan on Modern Standby laptops may refuse custom plans → logged, not a crash (each command's exit code logged).
- Long-running commands must not freeze the window → run on a background thread.

### Task 1: Tweak table + self-test
Files: `src/Tweaks.cs`, `tests/SelfTest.cs`
Produces: `class Tweak { string Group, Name, Desc; bool Recommended; string[] Apply, Undo; }`, `static Tweak[] Tweaks.All`.
Test: `SelfTest.exe` exits 0 when names unique, Apply/Undo non-empty, quotes balanced; `SelfTest.exe shot.png` also renders `MainForm` to PNG.

### Task 2: UI + build
Files: `src/MainForm.cs`, `src/Program.cs`, `src/app.manifest`, `build.cmd`
Verify: `build.cmd` prints no errors, produces `WinOptimizer.exe` and runs SelfTest → exit 0; screenshot shows grouped checklist.

### Task 3: GitHub
Files: `README.md`, `LICENSE`, `.gitignore`, `.github/workflows/release.yml`
Verify: repo pushed, release `v1.0.0` has `WinOptimizer.exe` attached.
