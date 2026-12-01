# Windows Notch — Architecture, Setup & Privacy Guide (Release 1.20.1)

**Windows Notch** is a fluid Dynamic Island–style desktop assistant for Windows 10 and Windows 11 built with **.NET 8 WPF / C#** and native Win32 interop. It boots with a liquid droplet morph into a dark smoked-glass pill anchored at top-center, features **Jango** (a GPU-accelerated living 3D-style companion), and expands into a 9-tab control panel.

---

## 1. Local Data & Privacy Guarantees

All settings, shelf items, tasks, user profile, hobbies, recent conversations, and long-term notes are stored strictly locally under:

```text
%APPDATA%\WindowsNotch\
  ├── settings.json     (app preferences, power/break/standby config)
  ├── shelf.json        (persisted drag-and-drop file/folder/text shelf)
  ├── tasks.json        (natural-language to-do list & due timestamps)
  ├── memory.json       (profile, hobbies, recent chats, long-term notes)
  └── secrets.dpapi     (API keys sealed with Windows DPAPI CurrentUser scope)
```

- **Camera (Hand Gestures):** Frames are processed locally in memory (OpenCV/MediaPipe or built-in WebView2 engine). No camera frames are ever saved to disk or transmitted over the network. Camera handles are immediately released whenever Windows locks (`WTS_SESSION_LOCK`).
- **Microphone (Clap Controls):** Clap detection inspects short-window transient impulse energy in RAM only and discards audio immediately. No audio is ever recorded or uploaded. Listeners pause automatically on lock and suppress triggers during typing, music playback, or applause.
- **Lock Screen Isolation:** Windows Notch renders exclusively on the standard interactive desktop (`Default` desktop) and never draws over the secure Windows lock screen (`Winlogon`).
- **Confirm-Before-Send Messaging:** When the Voice Assistant drafts a chat reply, it reads the message aloud and waits for explicit user confirmation before dispatching.

---

## 2. Building on Windows 10 / 11 (x64)

### Prerequisites
- Windows 10 (1809+) or Windows 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Publish
```powershell
dotnet publish WindowsNotch\WindowsNotch.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o dist\WindowsNotch-1.20.1-win-x64
```

### Design-QA Automated Screenshot Mode
Generate clean UI verification captures for every notch state (`collapsed`, `peek`, `expanded`, every tab, `break`, `privacy`, and all 7 Jango moods):

```powershell
WindowsNotch.exe --design-qa --out "%USERPROFILE%\Pictures\WindowsNotch-QA"
```

### Smoke-Test Hook
```powershell
WindowsNotch.exe --smoke-test
```

---

## 3. Release 1.20.1 GPU Optimization Highlights

- Migrated Jango companion eyelids, irises, reflections, and bounce animations to hardware-composited WPF `BitmapCache` + `TranslateTransform` / `ScaleTransform` paths (`RenderOptions.ProcessRenderMode = RenderMode.Default`), eliminating per-frame software rasterization.
- Preserves identical visual silhouette and all 7 moods (`neutral`, `happy`, `sad`, `sleepy`, `surprised`, `love`, `angry`) with instant click/hover response and substantially reduced idle CPU usage.
- Supports automatic SHA-256 verified GitHub release installation while preserving `%APPDATA%\WindowsNotch` settings, shelf items, memory, tasks, and profile.

---

## 4. Cross-Platform Companion Implementations

While **Windows Notch (WPF / .NET 8)** is the primary Windows architecture, companion clients share the same protocol and interaction grammar:

- **Android Companion:** System overlay Dynamic Island pill, NotificationListenerService bridge, media controls, to-do reminders, Gemini chat, local clap trigger, and Windows Phone Link relay.
- **Linux Companion:** GTK4 / Layer-Shell floating notch, MPRIS2 media controller, X11/Wayland active window switcher, Gemini chat, to-dos, local clap detection, and auto-updater.
- **iOS Companion:** ActivityKit Dynamic Island / Live Activities integration, MusicKit controls, OLED privacy standby screen, to-do reminders, and foreground microphone clap detection within iOS sandboxing rules.
- **Web Showcase & Interactive Simulator:** Browser-based living Jango mascot and interactive desktop workspace (this web app).

---

## 5. Known Limitations

- Direct inline chat replies depend on the source messaging app exposing a Windows Notification Action Reply input (WhatsApp Desktop, Telegram Desktop, and Messenger support inline reply; Instagram web/desktop notifications gracefully fall back to copy-and-open).
- Fullscreen exclusive DirectX games automatically hide the notch when `Hide in Fullscreen` is enabled to prevent focus stealing or frame-pacing impact.
- Screen brightness adjustment on external monitors requires DDC/CI support; laptop internal panels use WMI `WmiMonitorBrightnessMethods`.
