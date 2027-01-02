# Kaju Recorder

Kaju Recorder 2.1.3 is a Windows x64 desktop and VALORANT window recorder.

[Download the Windows ZIP](https://github.com/aayanshanand/kaju-recorder/releases/latest/download/Kaju-Recorder.zip) · [Website and interactive demo](https://aayanshanand.github.io/kaju-recorder/) · [Recording guide](GUIDE.txt)

## Start recording

1. Download **Kaju-Recorder.zip** from Releases. The automatic GitHub source archive does not contain the built app.
2. Extract the entire folder to a writable location and open **Kaju Recorder.exe**. The build is unsigned.
3. Start in Normal for the primary display or choose ValRec for game-only recording. Press **F9** to start and **F10** to save. X hides to tray by default. Settings lets you change this and choose separate Normal and ValRec recording folders.

ValRec requires approval for a local hardware check before entering. CPU, GPU, RAM and game drive information stays in the program folder. The three suggestions leave all combinations unlocked. Window capture never falls back to the full desktop. Switching away requests black video. Windows and the driver determine which fullscreen surfaces are available.

See [GUIDE.txt](GUIDE.txt) for recording controls and troubleshooting. Output targets are independent of monitor refresh rate. Quick Sync reports fresh input frames separately from the MP4 frame rate.

## Recording under load

Start with **ValRec, 720p30, 4 Mbps, GPU encoding on and microphone off**. Game audio can stay enabled. Performance boost sets 720p30 at 3 Mbps with GPU encoding. Balanced, High quality, Ultra quality and custom bitrate are available in both modes. The direct 30 FPS path uses separate capture, audio and video submission threads, with a bounded queue of converted frames. Short delays can be absorbed. A full queue thins densely spaced frames and preserves their elapsed time.

Settings lets you control local performance readings and SSD caching. When a hard drive is selected, the cache can stage clips in `H:\Kaju Recorder Cache` on a detected SSD. Kaju verifies the final copy before removing the cached recording. Keep any incomplete clips for recovery. The guide explains fresh FPS, file FPS, game presents and the sensor requirements.

## Build

Run Source/Build.cmd with Kaju closed on Windows with .NET Framework 4.8, Visual Studio C++ x64 build tools and the Windows 11 SDK. Keep KajuPace.dll and ScreenRecorderLib.dll beside the executable. Install FFmpeg on PATH or beside the executable for accelerated recording and playback checks. ValRec 720p30 tries D3D11 surface encoding first. The FFmpeg fallback uses h264_qsv on supported Intel systems. Other combinations remain selectable.

ScreenRecorderLib 7.0.1 is included under its [MIT license](ScreenRecorderLib-LICENSE.txt). The site uses locally hosted fonts with their license files in docs/.

Kaju Recorder is an independent project and is not affiliated with or endorsed by Riot Games.

## Update checks

Kaju Recorder checks for stable releases at startup and daily while idle. Click Update now to download, verify and install the release. The app restarts automatically. Settings and recordings stay in place. Versions through 1.7.0 need a manual upgrade because the package layout changed. Quit from the tray, back up settings.txt and extract the ZIP into a new folder. Keep the previous installation until you verify settings and recordings.

The website counts downloads of the Windows ZIP across public releases. Its interactive demo renders a fictional practice range in the browser. Preview and download use local browser APIs without requesting access to the screen or microphone.
