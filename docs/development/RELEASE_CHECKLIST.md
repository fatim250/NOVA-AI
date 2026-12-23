# RELEASE_CHECKLIST — NOVA Windows Release Gate

Do **not** tag a release or trigger `workflow_dispatch` with `publish_release: true` until every applicable item below is checked with recorded evidence. Never overwrite an existing release tag (such as `v5.0.0`).

---

## 1. Pre-Release Governance & Documentation
- [ ] Active version metadata matches target tag across `Nova.Core.csproj`, `WindowsNotchPro.csproj`, `WindowsNotchPro/app.manifest`, `NovaUpdater.csproj`, `NovaUpdater/app.manifest`, `NovaUpdateService.cs`, `package.json`, `server.ts`, `src/utils/novaPhase3Engine.ts`, `build_windows_exe.bat`, `installer/NOVA-Setup.iss`, and `.github/workflows/build-windows-release.yml`.
- [ ] `RELEASE_NOTES_v<version>.md` exists; previous release notes remain untouched.
- [ ] `CHANGELOG.md` updated (move `[Unreleased]` items under the new version heading only when actually publishing).
- [ ] `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `TEST_REPORT.md`, and `docs/development/CHANGE_IMPACT_LOG.md` updated accurately.
- [ ] `python3 scripts/validate-project-docs.py` passes with 0 errors.

## 2. Automated Builds & Tests
- [ ] `npm ci` (or `npm install`), `npm test`, `npm run lint`, and `npm run build` pass.
- [ ] `dotnet build Nova.Core\Nova.Core.csproj -c Release` succeeds with 0 errors.
- [ ] `dotnet test tests\Nova.Core.Tests\Nova.Core.Tests.csproj -c Release` succeeds with 0 failures (TRX verified).
- [ ] `dotnet build WindowsNotchPro\WindowsNotchPro.csproj -c Release` produces `NOVA.exe`.
- [ ] `dotnet build NovaUpdater\NovaUpdater.csproj -c Release` produces `NovaUpdater.exe`.

## 3. Security Verification
- [ ] Zero API keys in URL query strings (`?key=`, `&key=`, `api_key=`).
- [ ] Zero plaintext secrets in source, configs, release packages, or logs.
- [ ] `NovaToolActionGate` blocks unknown tools, missing module permissions, and model bypass flags (including `bypassConfirm`/`bypass_confirm`).
- [ ] Level-3 actions require explicit user confirmation in both text and voice paths.
- [ ] Authenticode signing status accurately recorded (`signed=true` vs `signed=false` in manifest).

## 4. Migration & Data Safety
- [ ] Legacy v4.5 / v4.6 migration fixture tests pass (backup created, plaintext stripped, DPAPI blobs preserved, idempotency confirmed, rollback verified).
- [ ] No existing user settings, encrypted keys, vault data, or memories are wiped on upgrade or uninstall.

## 5. Packaging & Asset Verification
- [ ] Inno Setup (`iscc`) builds `NOVA-Setup-v<version>-win-x64.exe` successfully.
- [ ] Portable archive `NOVA-v<version>-win-x64.zip` contains `NOVA.exe`, `NovaUpdater.exe`, icon, license, docs, release notes, and web assets (zero `.pdb` / `.obj` artifacts).
- [ ] SHA-256 sidecars generated for **both** `.zip` and `.exe`:
  - `NOVA-v<version>-win-x64.zip.sha256`
  - `NOVA-Setup-v<version>-win-x64.exe.sha256`
- [ ] `release-manifest.json` lists all exact filenames, sizes, URLs, and hashes.
- [ ] Workflow asset verification asserts all 5 advertised files exist and are non-empty.

## 6. Windows 10/11 Runtime, Upgrade & Rollback Verification
- [ ] Fresh install of `NOVA-Setup-v<version>-win-x64.exe` launches cleanly as standard user (`asInvoker`).
- [ ] Upgrade install over last known good release (`v5.0.0`) preserves `%LocalAppData%\NOVA` settings and encrypted API keys.
- [ ] Voice checks on Windows: normal mic + Gemini key, missing key, mic unavailable/denied, speaker unavailable, mid-session unplug, rapid start/stop, shutdown during session, non-Gemini provider prompt, no `Win + H`, no duplicate SAPI reply.
- [ ] Level-3 confirmation modal works for destructive text & voice tool requests and logs honest audit status.
- [ ] Rollback procedure confirmed: last known good release tag and assets remain intact and downloadable on GitHub.

## 7. Explicit Release Authorization
- [ ] Target release tag does **not** already exist on GitHub.
- [ ] Explicit human approval recorded before pushing tag `v<version>` or triggering `workflow_dispatch` with `publish_release: true`.
- [ ] Post-publish check confirms all 5 downloadable assets match their SHA-256 checksums on the GitHub Release page.
