# Windows Notch v3.9.0 — Universal App Launcher, Chrome Local State Profiles & CDP/Vision DM Copilot

## Highlights

### 1. Universal Windows App & Chrome Profile Launcher (`Services/SafeAppManager.cs`)
- **4-Stage App Resolution**:
  1. Checks already-running processes (`Process.GetProcessesByName`) and focuses the existing window via Win32 `ShowWindow(SW_RESTORE)` + `SetForegroundWindow`.
  2. Resolves known desktop apps (`Chrome`, `Edge`, `Firefox`, `VS Code`, `Spotify`, `WhatsApp`, `Instagram`, `Discord`, `Telegram`, `Word`, `Excel`, `Explorer`, `Windows Terminal`, etc.) via Windows Registry `App Paths` (`HKCU` / `HKLM`) and standard install folders.
  3. Searches Start Menu `.lnk` shortcuts (`%ProgramData%` and `%APPDATA%`).
  4. Launches Microsoft Store / UWP apps cleanly via `explorer.exe shell:AppsFolder\<AUMID>`.
- **Exact Chrome & Edge `Local State` Profile Discovery**:
  - Reads `%LOCALAPPDATA%\Google\Chrome\User Data\Local State` (`profile.info_cache`) so both directory names (`Profile 1`, `Default`) and display names (`Work`, `Personal`) resolve to the exact `--profile-directory="<dir>"` flag.
  - Launches directly via `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`, never `cmd /c`) and adds `--remote-debugging-port=9222` when free so the DM copilot attaches cleanly without asking for or storing passwords.
  - Shows an actionable Notch error pill listing detected Chrome profiles if a requested profile is not found.

### 2. Multi-Step Browser & DM Chat Copilot (`Services/BrowserChatCopilot.cs` + `Services/CommandParser.cs`)
- **Chained Action Plan Routing**: Single prompts like *"Open Chrome Profile 1, open Instagram, check my messages with Person1, analyze our conversation, and help me reply / flirt naturally"* parse into `[LaunchBrowserProfile → OpenAndAnalyzeChat]` and execute end-to-end.
- **Primary CDP + Fallback UI Automation & Vision**: Attaches over local `ws://127.0.0.1:9222` to locate the contact and extract recent DM messages, falling back gracefully to `UIAutomationClient` + targeted window JPEG screenshot (`Win32Native.CaptureWindowJpegBytes`) sent to Gemini Vision when CDP is unavailable.
- **Mandatory Human-in-the-Loop Send Gate**: Never auto-sends. Displays the vibe summary, 3 tailored reply options, and **`Send`**, **`Edit`**, **`Regenerate`**, and **`Cancel`** buttons. Only after explicit confirmation does Notch deliver the reply via CDP composer input or window focus + `Ctrl+V` + `Enter`.

### 3. Preserved Features
- All existing Dynamic Island HUDs, Writing & Typo Copilot (`Ctrl+Shift+G`), Smart Undo (`audit.jsonl`), Weather & December Christmas privacy/standby/break screens (`Control → 🌦`, `Control → 🎄`), and Jango companion animations remain intact.
