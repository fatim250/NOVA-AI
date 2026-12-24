# TEST_REPORT — Verification & Baseline Evidence

**Last Updated:** 2026-12-24  
**Active Version Metadata:** `5.0.1` (unreleased)  
**Last Verified Commit:** Remote failing commit `dcb44415` (CI run `51443134147`, stage `Build & Test Nova.Core (.NET 8)`); regression originated in `bd6e25ce` (run `50762076333`) and a second regression was introduced in `3606f635` (run `51438981946`). No `.git` directory in container.  
**Related Docs:** [`PROJECT_STATUS.md`](PROJECT_STATUS.md) | [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) | [`docs/development/CHANGE_IMPACT_LOG.md`](docs/development/CHANGE_IMPACT_LOG.md)

---

## 1. Root-Cause Investigation of Failed CI Runs (`50762076333`–`51443134147`)

### Environment & GitHub API Evidence
- GitHub API confirmed `Build NOVA v5.0.1 Windows Release (x64)` failed at **Step #8: `Build & Test Nova.Core (.NET 8)`** on `bd6e25ce` (`50762076333`), `2b100bfb` (`51432063575`), `e145c3ce` (`51434603833`), `3606f635` (`51438981946`), and `dcb44415` (`51443134147`). The preceding `v5.0.0` commit `00a7371c` (`50750915388`) succeeded.
- Raw GitHub Actions log download returned HTTP `403` (unauthenticated container); `.NET 8` SDK `8.0.428` was installed locally to `/tmp/dotnet` to reproduce the exact workflow commands (`dotnet build Nova.Core/Nova.Core.csproj -c Release` and `dotnet test tests/Nova.Core.Tests/Nova.Core.Tests.csproj -c Release`).

### Prior Phase 0 Fix (Still Present)
- `tests/Nova.Core.Tests/NovaVoiceTests.cs` (`using Nova.Core.Security;`) and `Nova.Core/Security/NovaToolActionGate.cs` (`"bypassConfirm"`, `"bypass_confirm"` in `ModelBypassArgNames`).

### Exact Failures Reproduced & Fixed (`54/56` → `55/56` → `56/56`)
1. **Failure #1 — Regression from `bd6e25ce` (`v5.0.1` voice hotfix):**
   - Test: `Nova.Core.Tests.NovaVoiceTests.MidSessionMicDisconnect_TransitionsToErrorDisposesAndAllowsRetry`
   - Location: `tests/Nova.Core.Tests/NovaVoiceTests.cs:248` (`Assert.Equal(1, firstPlayer.DisposeCount)` → Expected `1`, Actual `0`).
   - Root cause: `NovaVoiceSessionCoordinator.StartAsync` intentionally opens `_playerFactory()` before `_recorderFactory()`. The test shared one `idx` counter across both factories (`() => ++idx == 1 ? firstRecorder : secondRecorder`, `() => idx == 1 ? firstPlayer : secondPlayer`), so attempt 1 received `secondPlayer` (`idx == 0`) instead of `firstPlayer`.
   - Fix: Split into independent `recorderIdx` and `playerIdx` counters without altering any assertion.
2. **Failure #2 — Regression from `3606f635` (Phase 2 Milestone B/C):**
   - Test: `Nova.Core.Tests.NovaConversationEngineTests.StreamSendAsync_NormalCancelTimeoutErrorPartialAndDisposal`
   - Location: `tests/Nova.Core.Tests/NovaConversationEngineTests.cs:386` (`Assert.Equal(StreamingEventKind.Cancelled, ...)` → Expected `Cancelled`, Actual `Error`).
   - Root cause: `Nova.Core/Intelligence/NovaProviderRouting.cs:1053` prematurely set `sawTerminal = true;` inside `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)` before breaking out of the stream loop. The post-loop handler at line `1145` (`if (deferredError is not null && !sawTerminal)`) was therefore skipped, dropping the `Cancelled` event and causing `UnifiedConversationEngine.StreamSendAsync` (line `533`) to emit `StreamingEventKind.Error` (`IncompleteStream`).
   - Fix: Removed premature `sawTerminal = true;` on line `1053` so line `1145` emits `StreamingEventKind.Cancelled`, sets `sawTerminal = true`, and hits `yield break;` without falling back.
3. **Failure #3 (Cascading failure revealed after fixing #1) — Regression from `bd6e25ce`:**
   - Test: `Nova.Core.Tests.NovaVoiceTests.MidSessionMicDisconnect_TransitionsToErrorDisposesAndAllowsRetry`
   - Location: `tests/Nova.Core.Tests/NovaVoiceTests.cs:255` (`Assert.Equal(0, chunkCount)` → Expected `0`, Actual `1`).
   - Root cause: In `Nova.Core/Voice/NovaVoiceContracts.cs:473-480`, the `RecordingFailed` handler called `CleanupResources(epoch)` and `TryTransition(epoch, NovaVoiceState.Error, ...)` **without advancing `_epoch`**. Post-disconnect chunks emitted by the disposed recorder still satisfied `_tracker.IsCurrentEpoch(epoch)` and leaked into `MicAudioChunk`.
   - Fix: Added `TryAdvanceEpochAndSetState(..., notify: false)` and `RaiseStateChanged` to `NovaVoiceStateTracker`, updated `RecordingFailed` to atomically advance the epoch before `CleanupResources(errorEpoch)` and listener notification, and guarded `AudioChunkAvailable` to active streaming states (`Listening`, `Thinking`, `Speaking`).

### Non-Blocking Warnings Observed
- `tests/Nova.Core.Tests/NovaProviderRoutingTests.cs(307,9): warning xUnit2031` (style suggestion to use `Assert.Single(collection, predicate)`).
- Informational VSTest notice about `VSTEST_ARTIFACTS_DIRECTORY` with `Microsoft.NET.Test.Sdk` `17.11.1` on `.NET 8.0.428` (non-fatal).

---

## 2. Exact Commands Executed & Results

### Executed in Linux Container
| Check | Command | Exit Code | Status | Result |
|---|---|---|---|---|
| `.NET 8` `Nova.Core` Release build (before fix) | `/tmp/dotnet/dotnet build Nova.Core/Nova.Core.csproj -c Release --no-incremental` | `0` | `TESTED` | Build succeeded (`0` warnings, `0` errors) |
| `.NET 8` `Nova.Core.Tests` Release (before fix) | `/tmp/dotnet/dotnet test tests/Nova.Core.Tests/Nova.Core.Tests.csproj -c Release` | `1` | `REGRESSION` | **54 passed, 2 failed, 0 skipped (56 total)** — Failures #1 and #2 above |
| `.NET 8` `Nova.Core.Tests` Release (after #1 & #2) | `/tmp/dotnet/dotnet test tests/Nova.Core.Tests/Nova.Core.Tests.csproj -c Release` | `1` | `REGRESSION` | **55 passed, 1 failed, 0 skipped (56 total)** — Revealed Failure #3 above |
| `.NET 8` `Nova.Core` Release build (final) | `/tmp/dotnet/dotnet build Nova.Core/Nova.Core.csproj -c Release --no-incremental` | `0` | `TESTED` | **Build succeeded (`0` warnings, `0` errors)** |
| `.NET 8` `Nova.Core.Tests` Release (final) | `/tmp/dotnet/dotnet test tests/Nova.Core.Tests/Nova.Core.Tests.csproj -c Release --verbosity normal` | `0` | `TESTED` | **56 passed, 0 failed, 0 skipped (56 total; 1 non-blocking `xUnit2031` warning)** |
| TypeScript & parity tests (incl. UI Regression & Preview Parity) | `npm test` | `0` | `TESTED` | **58/58 passed, 0 failed** (`3364 ms`) |
| XAML XML / hex color / `StaticResource` & C# delimiter check | `python3` inline validator | `0` | `TESTED` | **`TOTAL_STATIC_ERRORS=0`** across 4 XAML files & 5 C# files (`NovaDesktopHostState`, `TrayIconService`, `NovaEyesControl`, `UnifiedWorkspaceWindow`, `MainWindow`) |
| TypeScript typecheck / lint | `npm run lint` (`tsc --noEmit`) | `0` | `TESTED` | Passed (`0` errors) |
| Frontend production build | `compile_applet` (`vite build`) | `0` | `TESTED` | Build succeeded |
| Documentation validator | `python3 scripts/validate-project-docs.py` | `0` | `TESTED` | Re-run after this update |

### NOT Executed in Linux Container (Remaining Blockers)
| Check | Status | Reason |
|---|---|---|
| Raw GitHub Actions log inspection (HTTP `403`) | `BLOCKED` | No GitHub auth token in container (reproduced in prior session with `.NET 8.0.428` SDK) |
| `dotnet build/publish WindowsNotchPro\WindowsNotchPro.csproj -c Release -r win-x64` | `BLOCKED` | Requires Windows runner / Windows Desktop WPF SDK |
| `dotnet build/publish NovaUpdater\NovaUpdater.csproj -c Release -r win-x64` | `BLOCKED` | Requires Windows runner / Windows Desktop SDK |
| Native Windows screenshots (Floating Notch, Workspace, Eyes, Chat, Tasks, Voice, Settings, Updates) & live 100%/125%/150%/200% DPI QA | `NOT_STARTED` | Requires Windows 10/11 desktop display server |
| Inno Setup (`iscc`) installer compilation | `BLOCKED` | `iscc` not installed |
| Windows 10/11 runtime (WPF, DPAPI, WinMM mic, Level-3 modal, upgrade over `v5.0.0`) | `NOT_STARTED` | Requires Windows hardware |
| Commit / push / GitHub Actions confirmation & release tag check | `BLOCKED` | No `.git` repo or `gh` CLI; no commits or releases authorized |

---

## 3. Preview vs Native Windows Desktop Parity Notes (`2026-12-24`)
- **Root Cause Confirmed:** The React web preview (`src/components/NovaCommandCenter.tsx`, rendered in the web app URL) showed the full 8-section workspace, while native Windows `NOVA.exe` (`WindowsNotchPro`) opened `MainWindow.xaml` (compact notch pill) and only exposed a 5-tab `UnifiedWorkspaceWindow.xaml` (`Tasks`, `Memory`, `Providers`, `Audit`, `Settings`) with zero `UnifiedConversationEngine` or `TrayIconService` wiring.
- **Native Parity Fix:** Added shared `WindowsNotchPro/Services/NovaDesktopHostState.cs` wrapping the single `UnifiedProviderRouter`, `UnifiedConversationEngine`, and `SettingsCredentialResolver`, upgraded `UnifiedWorkspaceWindow.xaml`/`.cs` to all 8 primary sections (`Home`, `Chat`, `Tasks`, `Memory`, `Skills`, `Voice`, `System`, `Updates`) plus `Providers`, `Audit`, and `Settings` wired to live host services with 4 `NovaEyesControl` instances (`WorkspaceNovaEyes`, `HomeHeroNovaEyes`, `ChatNovaEyes`, `VoiceHeroNovaEyes`), added `CollapsedWorkspaceBtn` on the Floating Notch pill, wired `TrayIconService`, and fixed `SetKeepAwake(!_keepAwakeActive)` for the tray menu.
- **Static Checks Passed (`TOTAL_STATIC_ERRORS=0`) & `npm test` `58/58` Passed.** Live WPF build, 100%/125%/150%/200% DPI visual verification, and native Windows screenshots remain `BLOCKED` / `NOT_STARTED` on Linux.

## 4. Summary
- **`.NET 8` `Nova.Core` & `Nova.Core.Tests`:** **`TESTED` (`0` build errors, `56/56` tests passing)** in prior `.NET 8.0.428` session.
- **Web / TS / Node + `WindowsNotchPro` static UI & parity suite:** **`TESTED` (`58/58` tests, `TOTAL_STATIC_ERRORS=0`, `0` lint errors, build succeeded)**.
- **WPF apps, live DPI/screenshots, Inno Setup installer, and Windows runtime (`5.0.1`):** `BLOCKED` / `NOT_STARTED` pending Windows CI push and hardware validation.
- **No commits pushed, version remains `5.0.1`, and no GitHub release published.**

