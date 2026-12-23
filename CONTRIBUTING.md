# CONTRIBUTING

Thank you for contributing to NOVA. Every contribution must preserve working functionality, enforce fail-closed security, and keep project documentation honest and synchronized with code.

---

## 1. Branch & Commit Practices

- Work on a dedicated feature or hotfix branch (for example `baseline/v5.0.1-phase0`, `phase2/unified-intelligence-core`).
- Never push experimental changes directly to `main` expecting a release; ordinary branch pushes do **not** publish releases.
- Never overwrite or force-push an existing release tag (such as `v5.0.0`).
- Use clear, scoped commit messages referencing the phase or change ID (for example `fix(phase0): add Nova.Core.Security using in NovaVoiceTests`).

---

## 2. Coding Conventions

- **C# / .NET 8 (`Nova.Core`, `WindowsNotchPro`, `NovaUpdater`)**:
  - Keep `Nova.Core` zero-NuGet and cross-platform.
  - Keep nullable reference types enabled (`<Nullable>enable</Nullable>`).
  - Never put API keys or secrets in URLs, source code, or logs; route secrets through DPAPI and `NovaSecretRedactor`.
  - Route all AI-requested desktop actions through `NovaModuleRegistry` and `NovaToolActionGate`.
  - Marshal WPF UI updates via `Dispatcher` and guard against shutdown (`_isClosing`).
- **TypeScript / React (`src/`, `server.ts`)**:
  - Run `npm run lint` (`tsc --noEmit`) with zero errors.
  - Use Tailwind CSS and existing components; avoid unrelated UI redesigns while fixing core bugs.
  - Never add client-side API key input fields or claim native Windows execution inside the web simulator.

---

## 3. Testing Requirements

Run all relevant checks available on your platform before opening a PR:

```bash
# Web / TypeScript / Documentation (all platforms)
npm test
npm run lint
npm run build
python3 scripts/validate-project-docs.py

# Native .NET 8 (Windows 10/11 or Windows CI runner)
dotnet build Nova.Core\Nova.Core.csproj -c Release
dotnet test tests\Nova.Core.Tests\Nova.Core.Tests.csproj -c Release
dotnet build WindowsNotchPro\WindowsNotchPro.csproj -c Release
dotnet build NovaUpdater\NovaUpdater.csproj -c Release
```

- Never delete, skip, or weaken tests to make CI pass.
- Never weaken security checks (`NovaToolActionGate`, `NovaModuleRegistry`, `NovaUpdateSecurity`) to satisfy a test.
- Clearly distinguish automated test results from live Windows runtime checks.

---

## 4. Strict Status Taxonomy

Use **only** these values in `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `ROADMAP.md`, and `docs/development/PHASE_TRACKER.md`:

| Status | Meaning |
|---|---|
| `NOT_STARTED` | Work has not begun. |
| `PLANNED` | Scoped and approved for a future phase. |
| `IN_PROGRESS` | Actively being implemented or investigated. |
| `IMPLEMENTED` | Code exists in the repository (do **not** confuse with tested or verified). |
| `TESTED` | Relevant automated tests executed and passed. |
| `VERIFIED` | Required automated tests **and** specified runtime checks passed. |
| `BLOCKED` | A documented dependency, environment limit, or failure prevents completion. |
| `REGRESSION` | Previously working behavior has demonstrably broken. |

---

## 5. Required Documentation Updates

Whenever you make a meaningful change, update:

1. `docs/development/CHANGE_IMPACT_LOG.md` — add a Change ID entry with files, reason, affected features, regression risk, and test status.
2. `CHANGELOG.md` — record user-visible additions, changes, fixes, removals, or security updates under `[Unreleased]`.
3. `FEATURE_MATRIX.md` — when a feature's implementation, test, or runtime status changes.
4. `TEST_REPORT.md` — after running tests or CI verification.
5. `PROJECT_STATUS.md` — when the active phase, blockers, or overall health changes.
6. `DECISIONS.md` — when making a lasting architectural decision.

Before publishing any release, complete [`docs/development/RELEASE_CHECKLIST.md`](docs/development/RELEASE_CHECKLIST.md).
