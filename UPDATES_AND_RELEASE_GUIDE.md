# NOVA-AI Built-In Update & Release Guide

> **v5.0.1 Hotfix Notice:** Unified **`NOVA.exe`** uses canonical product ID `"NOVA"` (`NOVA-v5.0.1-win-x64.zip` + `NOVA-Setup-v5.0.1-win-x64.exe` via `installer/NOVA-Setup.iss`). Release publishing runs only on `refs/tags/v*` or manual `workflow_dispatch` with `publish_release: true` and never overwrites existing tags like `v5.0.0`. `NovaUpdateSecurity.ValidateProductLineage` and `NovaUpdater.exe` explicitly block legacy `WindowsNotch` or `WindowsNotchPro` packages from overwriting unified `NOVA.exe`.

This guide documents how NOVA-AI's built-in in-application update system works and how maintainers publish compatible GitHub Releases for `fatim250/NOVA-AI`.

---

## 1. Architecture Overview

NOVA-AI uses a **three-part, out-of-process update architecture** so running applications never overwrite their own locked executables and can always roll back cleanly:

1. **In-App Update Service (`NovaUpdateService`)**
   - Present separately in `WindowsNotch/Services/NovaUpdateService.cs` (`WindowsNotch` / `WindowsNotch.exe`) and `WindowsNotchPro/Services/NovaUpdateService.cs` (`WindowsNotchPro` / `NOVA.exe`).
   - Strictly isolated by product identity: `WindowsNotch` rejects `NOVA.exe` / `WindowsNotchPro` packages and `WindowsNotchPro` rejects `WindowsNotch.exe` / `WindowsNotch` packages.
   - Queries the official GitHub Releases API:
     - **Stable channel**: `https://api.github.com/repos/fatim250/NOVA-AI/releases/latest`
     - **Prerelease channel**: `https://api.github.com/repos/fatim250/NOVA-AI/releases?per_page=10`
   - Caches release metadata for 5 minutes and respects GitHub rate limits (`403`/`429`, `X-RateLimit-Reset`).

2. **Trusted Release Manifest (`release-manifest.json`)**
   - Published as a separate release asset alongside the ZIP packages.
   - Describes both products independently with `product`, `version`, `channel`, `architecture`, `assetName`, `downloadUrl`, `fileSize`, `sha256`, `minSupportedVersion`, `executableName`, `authenticodeSigned`, and `updaterIncluded`.
   - Download URLs are validated against an HTTPS-only GitHub host allowlist (`github.com/fatim250/NOVA-AI/releases/download/...`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`). Arbitrary or non-HTTPS URLs are always rejected.

3. **Standalone Bootstrapper (`NovaUpdater.exe`)**
   - Built from `NovaUpdater/NovaUpdater.csproj` (zero-NuGet `.NET 8`, `asInvoker` least privilege).
   - Bundled inside **both** `NOVA-WindowsNotch-v<version>-win-x64.zip` and `NOVA-WindowsNotchPro-v<version>-win-x64.zip`.
   - Before installation begins, the running app copies `NovaUpdater.exe` into `%LOCALAPPDATA%\NOVA-AI\UpdaterTemp\` and launches the temporary copy with `--plan <update-plan.json>`. Because the bootstrapper runs outside the installation folder, **future releases can update `NovaUpdater.exe` itself** alongside the main application.

---

## 2. Update Lifecycle & Automatic Rollback

Every update progresses through explicit, observable states:

`Checking` → `UpToDate` / `UpdateAvailable` → `Downloading` → `Verifying` → `AwaitingInstallation` → `Installing` → `RestartRequired` → `Completed` (or `Failed` / `RollingBack`)

During installation, `NovaUpdater.exe` executes these atomic steps:

1. **Wait for Graceful Exit**: Waits up to 30 seconds for the running app PID to close cleanly after saving settings.
2. **Re-Verify Staged Binary**: Confirms the staged executable matches the expected product (`WindowsNotch.exe` or `NOVA.exe`) and SHA-256 hash.
3. **Create Full Backup**: Copies the existing installation directory to a timestamped backup folder and takes a read-only safety copy of `%APPDATA%\WindowsNotch\settings.json` (or `WindowsNotchPro\settings.json`).
4. **Swap Application Files**: Replaces only files inside the installation directory (with path confinement checks) and skips any stray user-data files.
5. **Post-Update Startup Verification**: Launches the newly installed app with `--post-update-verify <version>` and waits up to 25 seconds for the new version to write its startup verification sentinel.
6. **Commit or Automatic Rollback**:
   - **Verified startup**: Deletes staging and backup directories cleanly.
   - **Any copy, launch, or startup failure**: Restores the full installation backup automatically and relaunches the previous working version with `--post-update-rollback`.

### User Data Preservation Guarantee

User data is stored under `%APPDATA%\WindowsNotch` and `%APPDATA%\WindowsNotchPro` (outside the installation folder) and is **never deleted or overwritten** during an update:
- Preferences and update policies (`settings.json`)
- Windows DPAPI-encrypted AI provider credentials (`CryptProtectData`)
- Approved structured long-term memory
- Autonomy task history and audit logs
- Saved workflows and scheduled tasks

---

## 3. Security Verification Checks

Before any downloaded update is staged or installed:
- **HTTPS-only GitHub allowlist** for API, manifest, and asset downloads.
- **Disk space pre-check** requiring at least `3×` the package size plus 100 MB headroom on both staging and install drives.
- **Exact file size & constant-time SHA-256 verification** computed while streaming the download.
- **Path-traversal-proof ZIP extraction** blocking `..`, rooted paths, and symlinks escaping the staging root.
- **Win32 `WinVerifyTrust` Authenticode check** on the staged executable:
  - Tampered or invalid signatures are **always blocked**.
  - Unsigned builds are blocked when **Require Signed Updates** is enabled in Update Settings, or explicitly marked as SHA-256-verified unsigned builds when disabled.
- **Plain-text release notes rendering**: Release notes are sanitized and never executed as scripts or shell commands.

---

## 4. Publishing a New Release (Maintainer Workflow)

### Step 1: Bump Versions Consistently
Update the SemVer version (e.g. `4.2.0` for stable or `4.2.0-beta.1` for prerelease) in:
- `package.json` (`"version"`)
- `src/utils/novaPhase3Engine.ts` (`NOVA_APP_VERSION`)
- `WindowsNotch/WindowsNotch.csproj` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`) & `WindowsNotch/app.manifest`
- `WindowsNotchPro/WindowsNotchPro.csproj` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`) & `WindowsNotchPro/app.manifest`
- `NovaUpdater/NovaUpdater.csproj` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`)
- Create `RELEASE_NOTES_v<version>.md` at the repository root.

### Step 2: (Optional) Configure Authenticode Code Signing
In GitHub Repository **Settings → Secrets and variables → Actions**, add:
- `SIGNING_CERT_BASE64`: Base64-encoded `.pfx` code-signing certificate.
- `SIGNING_CERT_PASSWORD`: Password for the `.pfx` certificate.

When both secrets are present, `.github/workflows/build-windows-release.yml` automatically signs `NovaUpdater.exe`, `WindowsNotch.exe`, and `NOVA.exe` with SHA-256 + RFC 3161 timestamping and marks `"authenticodeSigned": true` in `release-manifest.json`. When omitted, builds publish cleanly with full SHA-256 manifest verification (`"authenticodeSigned": false`).

### Step 3: Tag & Push
```bash
# Stable release (detected automatically by stable channel)
git tag v4.2.0
git push origin v4.2.0

# Prerelease (detected automatically only when user opts into Prerelease channel)
git tag v4.2.0-beta.1
git push origin v4.2.0-beta.1
```

### Step 4: Verify Published Release Assets
The GitHub Actions workflow `.github/workflows/build-windows-release.yml` automatically builds, tests, packages, and publishes:
- `NOVA-WindowsNotch-v<version>-win-x64.zip` (contains `WindowsNotch.exe`, `NovaUpdater.exe`, `icon.ico`, `web/`, docs)
- `NOVA-WindowsNotch-v<version>-win-x64.zip.sha256`
- `NOVA-WindowsNotchPro-v<version>-win-x64.zip` (contains `NOVA.exe`, `NovaUpdater.exe`, `icon.ico`, docs)
- `NOVA-WindowsNotchPro-v<version>-win-x64.zip.sha256`
- `release-manifest.json`
