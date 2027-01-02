@echo off
setlocal
cd /d "%~dp0"
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSTOOLS=%%i"
if not defined VSTOOLS exit /b 1
call "%VSTOOLS%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /O2 /EHsc /MD /LD /DUNICODE /D_UNICODE Pace.cpp /link /out:"..\KajuPace.dll" windowsapp.lib dxgi.lib d3d11.lib mfplat.lib mf.lib mfreadwrite.lib mfuuid.lib ole32.lib user32.lib mmdevapi.lib strmiids.lib
if errorlevel 1 exit /b 1
cd ..
"%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:Source\Kaju.ico /resource:Source\Brand.png,Brand.png /resource:Source\Start.wav,Start.wav /resource:Source\Saved.wav,Saved.wav /out:"Kaju Recorder.exe" /r:ScreenRecorderLib.dll Source\KajuRecorder.cs Source\Controls.cs Source\Engine.cs Source\Stats.cs Source\Storage.cs Source\Telemetry.cs Source\Updates.cs Source\Package.cs /r:System.IO.Compression.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Management.dll
