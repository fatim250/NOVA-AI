# TEST_REPORT — Verification & Baseline Evidence

**Last Updated:** 2026-12-23  
**Active Version Metadata:** `5.0.1` (unreleased)  
**Last Verified Commit:** Unavailable in this Linux container (no `.git` directory). Latest user-reported GitHub commit: `bd6e25ce` (CI run `50762076333`, failed in `Build & Test Nova.Core`).  
**Related Docs:** [`PROJECT_STATUS.md`](PROJECT_STATUS.md) | [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) | [`docs/development/CHANGE_IMPACT_LOG.md`](docs/development/CHANGE_IMPACT_LOG.md)

---

## 1. Phase 0 Root-Cause Fix (CI Failure `50762076333`)

### Reported Compiler Errors
In `tests/Nova.Core.Tests/NovaVoiceTests.cs`:
- Line 348: `NovaToolActionGate` does not exist in the current context.
- Line 360: `NovaToolActionGate` does not exist in the current context.
- Line 369: `NovaToolActionGate` does not exist in the current context.

### Investigation & Applied Fixes
1. `NovaToolActionGate` is a `public static class` in `Nova.Core/Security/NovaToolActionGate.cs` under namespace `Nova.Core.Security`.
2. `tests/Nova.Core.Tests/Nova.Core.Tests.csproj` already referenced `..\..\Nova.Core\Nova.Core.csproj`.
3. Added missing `using Nova.Core.Security;` to `tests/Nova.Core.Tests/NovaVoiceTests.cs`. No tests removed or weakened.
4. Caught and fixed a latent runtime test/security gap: `NovaVoiceTests.cs` tested `["bypassConfirm"] = "true"`, which was absent from `NovaToolActionGate.ModelBypassArgNames`. Added `"bypassConfirm"` and `"bypass_confirm"`.

---

## 2. Exact Commands Executed & Results

### Executed in Linux Container (Reported Earlier in Phase 0/1)
| Check | Command | Exit Code | Status | Result |
|---|---|---|---|---|
| TypeScript & parity tests | `npm test` | `0` | `TESTED` | **56/56 passed, 0 failed** |
| TypeScript typecheck / lint | `npm run lint` (`tsc --noEmit`) | `0` | `TESTED` | Passed (0 errors) |
| Frontend production build | `npm run build` (`vite build`) | `0` | `TESTED` | Passed (2,101 modules transformed) |
| C# `Nova.Core` using/namespace audit | Python regex audit | `0` | `TESTED` | 72 public types indexed; 0 missing `using` in `tests/Nova.Core.Tests/` |
| C# brace balance check | Python check on touched `.cs` files | `0` | `TESTED` | `NovaVoiceTests.cs` (36/36), `NovaToolActionGate.cs` (38/38) |
| Documentation validator | `python3 scripts/validate-project-docs.py` | `0` | `TESTED` | Passed (`files=14`, `links=77`, `feature_statuses=117`, `phase_statuses=16`) |
| Phase 2 Milestone A C# lexer/type/using audit | Python C# lexer check | `0` | `TESTED` | 101 `Nova.Core` public types (0 duplicates; 0 collisions with `WindowsNotchPro`); `NovaIntelligenceContracts.cs` (`82/82` braces, `287/287` parens, `5/5` brackets); `NovaIntelligenceContractsTests.cs` (`12/12` braces, `153/153` parens, `15/15` brackets); 0 missing `using` directives |
| Phase 2 Milestone B C# lexer/security/using audit | Python C# lexer + CS1626 + security check | `0` | `TESTED` | 115 `Nova.Core` public types (0 duplicates); all 10 touched/new `.cs` files balanced; 0 missing `using` directives; 0 CS1626 (`yield` inside `try/catch`) risks; 0 `?key=`; 0 direct tool execution in router/adapters |
| Phase 2 Milestone C C# lexer/security/type audit | Python C# lexer + CS1626 + collision check | `0` | `TESTED` | 21 `Nova.Core` files, 124 unique public types (0 duplicates; 0 `WindowsNotchPro` collisions for all 8 new types); all 5 Milestone C `.cs` files balanced (`0` brace/paren/bracket delta, `0` duplicate `using`, `0` `?key=`, `0` direct tool exec); 10 checked files with `0` real CS1626 (`yield` in `try/catch`) errors (`try/finally` only); `5` xUnit `[Fact]` tests in `NovaConversationEngineTests.cs` |
| Phase 2 Milestone D + Signature Eyes + v5.0.1 audit | Python C# lexer + XML + version check + TS checks | `0` | `TESTED` | 22 `Nova.Core` files, 136 unique public types (0 duplicates; 0 `WindowsNotchPro` collisions for all 12 new types); `ControlledToolOrchestrator.cs`, `NovaToolOrchestratorTests.cs` (`5` `[Fact]` tests), and `NovaEyesControl.xaml.cs` balanced with `0` duplicate `using`, `0` `?key=`, `0` direct tool exec; `NovaEyesControl.xaml` XML valid; `52` total xUnit `[Fact]` tests across `tests/Nova.Core.Tests/`; all active version files & manifests confirmed `5.0.1` / `5.0.1.0`; `npm test` **56/56**, `tsc --noEmit` 0 errors, `vite build` succeeded |

### NOT Executed in Linux Container (Environment Limitations)
| Check | Status | Reason |
|---|---|---|
| `dotnet build Nova.Core\Nova.Core.csproj -c Release` | `BLOCKED` | `.NET 8` SDK not installed in Linux container |
| `dotnet test tests\Nova.Core.Tests\Nova.Core.Tests.csproj -c Release` | `BLOCKED` | `.NET 8` SDK not installed in Linux container |
| `dotnet build WindowsNotchPro\WindowsNotchPro.csproj -c Release` | `BLOCKED` | Windows SDK / `.NET 8` SDK unavailable |
| `dotnet build NovaUpdater\NovaUpdater.csproj -c Release` | `BLOCKED` | Windows SDK / `.NET 8` SDK unavailable |
| Inno Setup (`iscc`) installer compilation | `BLOCKED` | `iscc` not installed |
| Windows 10/11 runtime (WPF, DPAPI, WinMM mic, Level-3 modal, upgrade over `v5.0.0`) | `NOT_STARTED` | Requires Windows hardware |
| GitHub Actions push & CI run | `BLOCKED` | No `.git` repository or `gh` CLI in container |

---

## 3. Summary
- **Web / TS / Node:** `TESTED` (green).
- **`.NET 8` baseline:** Source fixes `IMPLEMENTED`; Windows CI confirmation `BLOCKED` pending branch push.
- **Native Windows runtime (`5.0.1`):** `NOT_STARTED`.
- **Do not treat `v5.0.1` as `VERIFIED` or publish a release** until Windows CI and manual Windows voice/installer checks pass.
