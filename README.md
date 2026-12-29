# Kaju Recorder

A portable VALORANT recorder for Windows 11 x64. Save H.264 MP4 clips locally with F9 and F10.

[Download the Windows ZIP](https://github.com/aayanshanand/kaju-recorder/releases/latest/download/Kaju-Recorder.zip) · [Website and interactive demo](https://aayanshanand.github.io/kaju-recorder/) · [Recording guide](GUIDE.txt)

## Start recording

1. Download **Kaju-Recorder.zip** from Releases. The automatic GitHub source archive does not contain the built app.
2. Extract the entire folder to a writable location and open **Kaju Recorder.exe**. The build is unsigned.
3. Open VALORANT, choose your save folder and press **F9** in game. Press **F10** to save. Check a practice clip before your first match.

Window mode captures only the game window. Optional Fullscreen mode captures the display while the game fills it and has focus. Notifications, overlays and brief transitions can appear. Switching away ends the clip.

For GPU resizing use a 1920 × 1080 source, 720p at 60 fps and microphone off. Actual frame rates vary. The optional fullscreen path has been tested with synthetic frames. Live match performance is unverified.

## Build

Run Source/Build.cmd with the app closed. Requires Visual Studio C++ x64 build tools with C++20, Windows SDK 10.0.26100 and .NET Framework 4.x. Keep both DLLs beside the resulting executable.

ScreenRecorderLib 7.0.1 is included under its [MIT license](ScreenRecorderLib-LICENSE.txt). The site uses locally hosted fonts with their license files in docs/.

Kaju Recorder is an independent project and is not affiliated with or endorsed by Riot Games.

## Update checks

Kaju Recorder 1.1.0 checks GitHub Releases when it opens and once a day while idle. The status bar also has a manual check. View update opens the official release page. No files are installed automatically. Version 1.0 users need to download the new ZIP once.

The website counts downloads of the Windows ZIP across public releases. Its interactive demo renders a fictional practice range in the browser. Preview and download use local browser APIs without requesting access to the screen or microphone.
