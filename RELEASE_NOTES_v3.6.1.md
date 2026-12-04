# Windows Notch v3.6.1 — Responsiveness & Freeze Fix

This patch resolves every Windows UI-thread freeze and "Not Responding" hang introduced in v3.6.0.

## What Was Fixed
- **Off-UI-Thread Offline Wake Word (`OfflineWakeWordService`)**: Moved Windows `System.Speech` engine loading, microphone binding (`SetInputToDefaultAudioDevice`), and teardown completely off the WPF UI thread onto serialized background tasks with clean microphone handoff during Gemini Live sessions.
- **Non-Blocking SAPI TTS (`SpeechAndGeminiService`)**: Moved `SAPI.SpVoice` COM initialization, voice selection, speech, and COM release onto a dedicated background STA worker thread so startup and voice talk-back never stall the window.
- **Non-Blocking Local Phone Link (`PhoneLinkService`)**: Removed synchronous network adapter scans (`GetAllNetworkInterfaces`) from startup and moved UDP/HTTP listener close off the UI thread during shutdown.
- **WinMM Audio Callback Deadlock Fix (`GeminiLiveService`)**: Removed `waveInAddBuffer` and `waveOutUnprepareHeader` calls from inside WinMM audio callbacks (`OnWaveInCallback` / `OnWaveOutCallback`) and routed buffer recycling and device open/close onto background threads.
- **Protected 1-Second System Tick & Async Window Enumeration**: Added re-entrancy protection and a 2.5s SMTC timeout guard to `OnSystemTick`, moved `GetOpenDesktopWindows` and `netsh.exe` Wi-Fi lookups off the UI thread, fixed `Process` handle disposal, cached decrypted DPAPI keys in memory, debounced live caption history disk writes, and throttled GPU eye animations to ~30fps.
