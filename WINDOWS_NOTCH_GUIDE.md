# NOVA-AI / Windows Notch — Architecture, Setup & Privacy Guide (v5.0.1)

> **v5.0.1 Hotfix Notice:** `WindowsNotch` and `WindowsNotchPro` are consolidated into one canonical Windows application: **`NOVA.exe`** (`%LocalAppData%\NOVA`, mutex `Local\NOVA_Unified_SingleInstance`, startup key `NOVA_Desktop`). v5.0.1 replaces `Win + H` Voice Typing on the Mic button with native `GeminiLiveVoiceService` + honest WinMM mic diagnostics + secure tool audit logging, building on v5.0.0's DPI clipping fix, compact smoked-glass pill, maximized-window Aurora Voice Orb tuck, and `UnifiedWorkspaceWindow`. Legacy `%AppData%\WindowsNotch` and `%LocalAppData%\WindowsNotchPro` data is backed up and migrated automatically on first launch. See [`docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md`](docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md), [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md), and [`RELEASE_NOTES_v5.0.1.md`](RELEASE_NOTES_v5.0.1.md).

**NOVA** is a privacy-controlled, context-aware Windows 10/11 desktop assistant built with **.NET 8 WPF / C#** and native Win32 interop. It preserves the smoked-glass Dynamic Island pill, **Jango** animated companion, 9-tab control panel, Weather & December Christmas screens, Phase 1/2 `NovaAutonomyEngine`, and adds Phase 3 Context Intelligence, 3-mode Privacy Controls, 6-Category Structured Memory, Multi-Model AI routing, and unified modular lifecycle management.

---

## 1. Local Data & Privacy Guarantees

All settings, structured memory, schedules, shelf items, and task history are stored locally under `%APPDATA%\WindowsNotch\` (or `%LOCALAPPDATA%\WindowsNotchPro\`):

```text
%APPDATA%\WindowsNotch\
  ├── settings.json           (app preferences, privacy mode, provider config, DPAPI-encrypted keys)
  ├── structured-memory.json  (6-category user-approved memory with expiration)
  ├── scheduled-tasks.json    (scheduled reminders & recurring autonomy workflows)
  ├── autonomy-history.json   (bounded, secret-redacted Phase 2/3 task history)
  ├── shelf.json              (persisted drag-and-drop file/folder/text shelf)
  ├── todos.json              (natural-language to-do list & due timestamps)
  └── audit.jsonl             (secret-redacted audit log)
```

- **Three Explicit Privacy Modes:** `Private Mode` (default — zero screen capture or notification reading), `Context Mode` (user-selected window capture only, active capture indicator + instant stop, zero permanent screenshot storage), and `Assistant Mode` (authorized context + approved memory + toggleable notification previews).
- **Zero-Secret Web Policy & Windows DPAPI:** Web simulator routes use server-side environment variables only (`GEMINI_API_KEY`, optional `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `DEEPSEEK_API_KEY`, `OPENROUTER_API_KEY`, `OLLAMA_BASE_URL`). Native WPF builds protect keys locally with Windows DPAPI (`CurrentUser` scope) and redact secrets from logs and history.
- **Lock Screen Isolation:** Renders exclusively on the standard interactive desktop (`Default` desktop) and immediately stops screen observation, camera, microphone, and overlays on Windows lock (`WTS_SESSION_LOCK`).
- **Confirm-Before-Send Messaging:** Message drafts bind approval to a canonical SHA-256 hash of platform + recipient + message body. Editing recipient or text invalidates approval immediately.

---

## 2. Building on Windows 10 / 11 (x64)

### Prerequisites
- Windows 10 (1809+) or Windows 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Publish Both Native Applications (v4.1.0)
```powershell
dotnet publish WindowsNotch\WindowsNotch.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o dist\WindowsNotch-v4.1.0-win-x64

dotnet publish WindowsNotchPro\WindowsNotchPro.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o dist\WindowsNotchPro-v4.1.0-win-x64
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
