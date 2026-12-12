# NOVA-AI v4.2.0 — Personal Messaging Intelligence & DM Assistant (Windows x64)

## What's New in v4.2.0

### Personal Messaging Intelligence & DM Assistant
- **Modular Provider-Independent Messaging Architecture** across both `WindowsNotch`, `WindowsNotchPro`, the Express backend, and the Web Simulator:
  - `IMessagingProvider`, `MessagingConnectionManager`, `MessagingInboxService`, `ConversationContextService`, `ReplyIntelligenceService`, `MessageDraftService`, and `MessageApprovalService`.
- **Official Meta API Connectors (Zero Password Collection)**:
  - **Instagram Professional (Business / Creator)** via `graph.instagram.com/v21.0` (`Authorization: Bearer` header, real `created_time` timestamps).
  - **Facebook Page Messenger** via `graph.facebook.com/v21.0`.
  - **WhatsApp Business Cloud API** via `graph.facebook.com/v21.0`.
  - Explicitly rejects unsupported personal Instagram/WhatsApp/Messenger official API connections and guides users to safe alternatives.
- **Authorized Visible Window / Selected Text Assistant**:
  - Uses native Windows UI Automation (`WindowsUiAutomationService`) on Windows for explicitly authorized visible messaging windows, with clean selected-text fallback.
- **Grounded Inbox Queries**:
  - Ask *"Who last messaged me?"*, view unread messages, search by contact, and inspect real conversation context without confusing your own outgoing replies for incoming messages.
- **AI Reply Intelligence (9 Tone Styles & 8 Operations)**:
  - Powered by Google Gemini (`gemini-4-hydrogen`) with prompt-injection isolation (`<untrusted_context source="message">`).
  - Strictly separates **Observed Facts** from **Possible Interpretations**.
  - Supports Friendly, Casual, Professional, Respectful, Short, Detailed, Warm, Apologetic, and Neutral styles, plus Explain, Summarize, Draft, Shorten, Make Natural, Change Tone, Translate, and Alternatives.
- **Payload-Bound Approval & Send Gate**:
  - Never auto-sends messages. Editing the message text, recipient, conversation, or platform immediately invalidates prior approval.
  - Enforces `PRIVATE` mode blocking and one-click Disconnect & Revoke.

### Included Release Packages
- `NOVA-WindowsNotch-v4.2.0-win-x64.zip` + `.sha256`
- `NOVA-WindowsNotchPro-v4.2.0-win-x64.zip` + `.sha256`
- `release-manifest.json` (verified by the built-in `NovaUpdater.exe` Update Center)
