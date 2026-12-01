# Windows Notch v3.4.2 (Windows x64)

## What's New in v3.4.2
- **Live Voice Assistant (`🎤 Voice Live`)**: Added the native **Voice Live** microphone button right on the bottom Jango bar (matching the interactive preview). Uses Windows WinRT `SpeechRecognizer` for continuous hands-free speech commands and live spoken captions, with automatic echo-loop suppression and seamless fallback to Windows Voice Typing (`Win+H`).
- **Instant Native Jango Voice Talk-Back**: Replaced slow PowerShell TTS spawning with direct zero-latency COM `SAPI.SpVoice` speech synthesis. Direct voice prompts, Ask Jango commands, and Jango pokes now always speak back immediately even while music is playing.
- **Automatic Live Captions & Synchronized Karaoke Lyrics (Auto ON)**:
  - **Live Captions & Synced Lyrics** now start **ON automatically** by default (`CC Captions: ON` button in the Media tab + Control tab toggle).
  - Automatically fetches real timestamped LRC karaoke lyrics (via LRCLIB) for the active Chrome, YouTube, Spotify, Edge, or VLC track, displaying a 3-line highlighted karaoke view in the Media tab and streaming the current lyric/caption line directly in the compact floating pill.
  - Added a one-click **`Win Live Captions`** (`Win+Ctrl+L`) button in the Media tab for Windows 11 system-wide audio captions.
- **Live Media Timeline Sync & Seeking**: Fixed Chrome/YouTube SMTC timestamps freezing at `0:00` by interpolating elapsed playback time from `LastUpdatedTime` at 1-second precision and enabling slider seek support.

## Installation
1. Download **`WindowsNotch-v3.4.2-win-x64.zip`** below.
2. Extract the zip and double-click **`WindowsNotch.exe`**.
3. Your existing settings, Shelf items, and To-dos under `%APPDATA%\WindowsNotch` are preserved automatically (with `LiveCaptionsEnabled` enabled automatically).
