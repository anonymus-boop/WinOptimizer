@echo off
rem Builds WinOptimizer.exe with the C# compiler that ships with Windows (no SDK needed), then runs the self-test.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/r:System.Windows.Forms.dll /r:System.Drawing.dll

"%CSC%" /nologo /target:winexe /optimize+ /out:WinOptimizer.exe /win32manifest:src\app.manifest %REFS% src\Tweaks.cs src\MainForm.cs src\Program.cs || exit /b 1
"%CSC%" /nologo /target:exe /out:SelfTest.exe %REFS% src\Tweaks.cs src\MainForm.cs tests\SelfTest.cs || exit /b 1
.\SelfTest.exe %* || exit /b 1
echo Built WinOptimizer.exe
