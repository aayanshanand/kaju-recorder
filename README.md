# Kaju Recorder

A portable VALORANT recorder for Windows 11 x64. Save H.264 MP4 clips locally with F9 and F10.

[Download the Windows ZIP](https://github.com/aayanshanand/kaju-recorder/releases/latest/download/Kaju-Recorder.zip) · [Website and interactive demo](https://aayanshanand.github.io/kaju-recorder/) · [Recording guide](GUIDE.txt)

## Start recording

1. Download **Kaju-Recorder.zip** from Releases. The automatic GitHub source archive does not contain the built app.
2. Extract the entire folder to a writable location and open **Kaju Recorder.exe**. The build is unsigned.
3. Open VALORANT, choose your save folder and press **F9** in game. Press **F10** to save. Check a practice clip before your first match.

Window mode captures only the game window. Optional Fullscreen mode captures the display while the game fills it and has focus. Notifications, overlays and brief transitions can appear. Switching away ends the clip.

Start with 720p at 50 fps on the Windows GPU path with the microphone off. Use Custom to enable Game first for automatic FPS reductions during CPU overload, or disable it for a fixed recording target. The full game frame scales to your selected output. In Custom, choose from 27 supported Valorant sizes and 16 recording rates. Closing the window hides Kaju in the system tray. Double-click to restore, or use Quit in the tray menu to save and exit. Use Hotkeys to change F9 (start), F10 (save), F8 (pause or resume), F7 (microphone) and F6 (show or hide) for every preset. Supported combinations depend on hardware. Use Hardware for the Windows path or install [FFmpeg](https://ffmpeg.org/download.html) with libx264 on PATH or next to the app to choose GPU resizing with two CPU encoding threads. FFmpeg mode supports game audio and disables the microphone. The ZIP does not include FFmpeg. Choose your resolution before starting a clip. After a display mode change, press F9 again. Actual frame rates vary. The optional fullscreen path has been tested with synthetic frames. Live match performance is unverified.

## Build

Run Source/Build.cmd with the app closed. Requires Visual Studio C++ x64 build tools with C++20, Windows SDK 10.0.26100 and .NET Framework 4.x. Keep both DLLs beside the resulting executable.

ScreenRecorderLib 7.0.1 is included under its [MIT license](ScreenRecorderLib-LICENSE.txt). The site uses locally hosted fonts with their license files in docs/.

Kaju Recorder is an independent project and is not affiliated with or endorsed by Riot Games.

## Update checks

Kaju Recorder 1.2.0 checks for stable releases at startup and daily while idle. Click Update now to download, verify and install the release. The app restarts automatically. Settings and recordings stay in place. Versions 1.0 and 1.1 need one manual upgrade. Close the app and extract the Windows ZIP over the existing program folder.

The website counts downloads of the Windows ZIP across public releases. Its interactive demo renders a fictional practice range in the browser. Preview and download use local browser APIs without requesting access to the screen or microphone.
