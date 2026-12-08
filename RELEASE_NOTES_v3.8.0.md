# Windows Notch v3.8.0 — Writing Copilot, Profile-Aware Browser Chat Copilot & Smart Undo

## Highlights

### 1. Real-Time Writing & Typo Correction Copilot (`Services/WritingAssistantService.cs`)
- **Selected-Text / Clipboard Fix (`Ctrl+Shift+G` or `"Fix my text"`)**: Captures your active selection safely via `Ctrl+C` while backing up and restoring your clipboard, corrects spelling, grammar, and phrasing with Gemini in your chosen tone (**Natural**, **Professional**, or **Witty/Casual**), and previews the result in a frosted **Notch Correction Card** (`Accept & Replace`, `Copy`, `Dismiss`). Text is only pasted back when you explicitly accept it.
- **Live Prompt-Bar Auto-Fix**: Detects common typos while typing in the Notch prompt bar and offers an instant **`Fix (Tab)`** pill.
- **Voice Dictation Clean-Up**: Automatically normalizes punctuation, capitalization, and common dictation typos before injecting text.

### 2. Intelligent Profile-Aware Browser & Chat Copilot (`Services/BrowserChatCopilot.cs`)
- **Multi-Step Profile Workflows**: Understands natural commands such as *"Open Chrome Profile 1, open Instagram, check my messages with Person1, analyze our conversation, and help me reply"*.
- **Safe Profile Launching (Zero Passwords Stored)**: Launches `chrome.exe` or `msedge.exe` directly via `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`) with a sanitized `--profile-directory` name and validated `https://` URL — never asking for or storing social login credentials.
- **Conversation Vibe Analysis & 3 Reply Options**: Reads visible thread context (via local Chrome CDP or Windows UI Automation) and returns a mood/vibe summary, response style, and 3 reply cards (**Playful / Flirty**, **Warm & Genuine**, **Short & Witty**).
- **Mandatory Human-in-the-Loop Send Gate**: Strictly enforced by `ChatSendGateStateMachine` — drafted replies are **never** auto-sent without your explicit confirmation (`Send` button or `"Yes, send it"`).

### 3. Universal Context-Aware Action Bar, Smart Undo & GPU Companion Sync
- **Context-Aware Action Bar**: Automatically adapts quick-action pills to your active foreground app (`VS Code`, `Chrome`/`Edge`, `Explorer`, `Word`/`Notepad`, `Instagram`/`WhatsApp`).
- **Smart Undo & Action Audit (`Services/AuditAndUndoService.cs`)**: Appends JSONL action entries to `%APPDATA%\WindowsNotch\audit.jsonl` and surfaces a one-click **`Undo`** pill for recent text replacements and file renames.
- **GPU Companion Sync**: Jango switches to heart-eyes during playful/flirty chat coaching, curious/surprised while analyzing threads, wears his Santa hat in December, and ducks cleanly on fullscreen or lock.
- **Local Preferences**: Persists `PreferredWritingTone`, `DefaultChromeProfile`, and `ChromeProfileAliases` locally in `%APPDATA%\WindowsNotch\settings.json`.

### 4. Preserved Weather & December Christmas Scenes (v3.7.0)
- All live Weather & December Christmas visuals across the Privacy Screen, Standby Clock, and Break Screen remain fully intact, along with `Control -> 🌦` and `Control -> 🎄` toggles and anti-freeze UI responsiveness guards.
