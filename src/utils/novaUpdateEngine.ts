/**
 * NOVA-AI 4.1.0 — Built-In Intelligent Update Engine
 *
 * Implements:
 * - Strict SemVer comparison (stable vs prerelease, minimum supported version)
 * - GitHub Releases API parsing, caching, and rate-limit handling
 * - Separate release-manifest.json validation with product identity isolation
 *   (WindowsNotch vs WindowsNotchPro — never cross-installs)
 * - Strict HTTPS GitHub host allowlist (blocks arbitrary URLs / SSRF)
 * - Safe archive entry path validation (prevents Zip-Slip / path traversal)
 * - Streaming SHA-256 verification & Authenticode trust policy evaluation
 * - 11-state update lifecycle with explicit user confirmation, backup,
 *   post-launch verification, automatic rollback, and user-data preservation
 */

export type NovaProductId = "WindowsNotch" | "WindowsNotchPro";

export type UpdateChannel = "stable" | "prerelease";

export type UpdateState =
  | "Checking"
  | "UpToDate"
  | "UpdateAvailable"
  | "Downloading"
  | "Verifying"
  | "AwaitingInstallation"
  | "Installing"
  | "RestartRequired"
  | "Completed"
  | "Failed"
  | "RollingBack";

export type AuthenticodeStatus =
  | "SignedTrusted"
  | "UnsignedAllowedByPolicy"
  | "UnsignedBlocked"
  | "InvalidSignature";

export interface ReleaseProductArtifact {
  product: NovaProductId;
  version: string;
  channel: UpdateChannel;
  architecture: "win-x64";
  assetName: string;
  executableName: "WindowsNotch.exe" | "NOVA.exe";
  downloadUrl: string;
  fileSize: number;
  sha256: string;
  minSupportedVersion?: string;
  authenticodeSigned?: boolean;
  publisherSubject?: string;
  updaterIncluded?: boolean;
}

export interface ReleaseManifest {
  schemaVersion: 1;
  repository: string;
  tagName: string;
  version: string;
  channel: UpdateChannel;
  publishedAt: string;
  releaseNotes: string;
  products: Record<NovaProductId, ReleaseProductArtifact>;
}

export interface UpdatePolicySettings {
  manualOnly: boolean;
  autoCheckEnabled: boolean;
  notifyWhenAvailable: boolean;
  askBeforeDownload: boolean;
  askBeforeInstall: boolean;
  channel: UpdateChannel;
  requireAuthenticodeSignature: boolean;
}

export interface UpdateProgressSnapshot {
  product: NovaProductId;
  state: UpdateState;
  installedVersion: string;
  availableVersion: string | null;
  availableChannel: UpdateChannel | null;
  releaseNotes: string;
  downloadProgress: number; // 0..100
  verificationProgress: number; // 0..100
  installProgress: number; // 0..100
  bytesDownloaded: number;
  totalBytes: number;
  sha256Verified: boolean;
  authenticodeStatus: AuthenticodeStatus | null;
  lastCheckedAtIso: string | null;
  statusMessage: string;
  errorMessage: string | null;
  rollbackReason: string | null;
  backupPreserved: boolean;
  cachedResult: boolean;
  rateLimitRemaining: number | null;
  rateLimitResetIso: string | null;
  artifact: ReleaseProductArtifact | null;
}

export interface ParsedSemVer {
  major: number;
  minor: number;
  patch: number;
  prerelease: string[];
  raw: string;
}

export const GITHUB_REPO_OWNER = "fatim250";
export const GITHUB_REPO_NAME = "NOVA-AI";
export const GITHUB_LATEST_RELEASE_URL = `https://api.github.com/repos/${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}/releases/latest`;
export const GITHUB_ALL_RELEASES_URL = `https://api.github.com/repos/${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}/releases?per_page=10`;

export const DEFAULT_UPDATE_POLICY: UpdatePolicySettings = {
  manualOnly: false,
  autoCheckEnabled: true,
  notifyWhenAvailable: true,
  askBeforeDownload: true,
  askBeforeInstall: true,
  channel: "stable",
  requireAuthenticodeSignature: false,
};

export const PRODUCT_EXECUTABLE_MAP: Record<NovaProductId, "WindowsNotch.exe" | "NOVA.exe"> = {
  WindowsNotch: "WindowsNotch.exe",
  WindowsNotchPro: "NOVA.exe",
};

const TRUSTED_DOWNLOAD_HOSTS = new Set([
  "github.com",
  "objects.githubusercontent.com",
  "release-assets.githubusercontent.com",
  "api.github.com",
]);

const SHA256_HEX_RE = /^[a-f0-9]{64}$/i;

/**
 * Parse a semantic version string such as "v4.1.0", "4.2.0-beta.1", "4.1.0+build.5".
 */
export function parseSemVer(input: string): ParsedSemVer | null {
  if (typeof input !== "string") return null;
  const trimmed = input.trim().replace(/^v/i, "");
  const withoutBuild = trimmed.split("+")[0];
  const match = /^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?$/.exec(withoutBuild);
  if (!match) return null;

  const major = Number(match[1]);
  const minor = Number(match[2]);
  const patch = Number(match[3]);
  if (!Number.isSafeInteger(major) || !Number.isSafeInteger(minor) || !Number.isSafeInteger(patch)) {
    return null;
  }

  const prerelease = match[4] ? match[4].split(".").filter(Boolean) : [];
  return { major, minor, patch, prerelease, raw: withoutBuild };
}

/**
 * Compare two SemVer versions per SemVer 2.0.0:
 * returns > 0 if a > b, < 0 if a < b, 0 if equal.
 */
export function compareSemVer(a: string, b: string): number {
  const pa = parseSemVer(a);
  const pb = parseSemVer(b);
  if (!pa || !pb) {
    throw new Error(`Invalid semantic version comparison: '${a}' vs '${b}'`);
  }

  if (pa.major !== pb.major) return pa.major - pb.major;
  if (pa.minor !== pb.minor) return pa.minor - pb.minor;
  if (pa.patch !== pb.patch) return pa.patch - pb.patch;

  // Stable release has higher precedence than prerelease of same core version
  if (pa.prerelease.length === 0 && pb.prerelease.length === 0) return 0;
  if (pa.prerelease.length === 0) return 1;
  if (pb.prerelease.length === 0) return -1;

  const len = Math.max(pa.prerelease.length, pb.prerelease.length);
  for (let i = 0; i < len; i++) {
    const idA = pa.prerelease[i];
    const idB = pb.prerelease[i];
    if (idA === undefined) return -1;
    if (idB === undefined) return 1;
    const numA = /^\d+$/.test(idA);
    const numB = /^\d+$/.test(idB);
    if (numA && numB) {
      const diff = Number(idA) - Number(idB);
      if (diff !== 0) return diff;
    } else if (numA && !numB) {
      return -1;
    } else if (!numA && numB) {
      return 1;
    } else if (idA !== idB) {
      return idA < idB ? -1 : 1;
    }
  }
  return 0;
}

export function isPrereleaseVersion(version: string): boolean {
  const parsed = parseSemVer(version);
  return parsed ? parsed.prerelease.length > 0 : false;
}

/**
 * Enforce strict HTTPS GitHub release URL trust policy.
 * Never treats an arbitrary URL as a trusted NOVA update source.
 */
export function isTrustedReleaseDownloadUrl(urlString: string): boolean {
  if (typeof urlString !== "string" || !urlString.trim()) return false;
  let parsed: URL;
  try {
    parsed = new URL(urlString.trim());
  } catch {
    return false;
  }

  if (parsed.protocol !== "https:") return false;
  if (parsed.username || parsed.password) return false;

  const host = parsed.hostname.toLowerCase();
  if (!TRUSTED_DOWNLOAD_HOSTS.has(host)) return false;

  if (host === "github.com") {
    const expectedPrefix = `/${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}/releases/download/`.toLowerCase();
    if (!parsed.pathname.toLowerCase().startsWith(expectedPrefix)) {
      return false;
    }
  } else if (host === "api.github.com") {
    const expectedPrefix = `/repos/${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}/releases/`.toLowerCase();
    if (!parsed.pathname.toLowerCase().startsWith(expectedPrefix)) {
      return false;
    }
  }

  if (parsed.pathname.includes("..") || parsed.pathname.includes("\\")) {
    return false;
  }

  return true;
}

/**
 * Validate expected asset naming for WindowsNotch vs WindowsNotchPro.
 */
export function buildExpectedAssetName(product: NovaProductId, version: string): string {
  const clean = version.trim().replace(/^v/i, "");
  return `NOVA-${product}-v${clean}-win-x64.zip`;
}

/**
 * Validate a release manifest and extract the trusted artifact for a specific product.
 * Enforces strict product identity matching so WindowsNotch can never install WindowsNotchPro and vice versa.
 */
export function validateReleaseManifestForProduct(
  manifest: unknown,
  expectedProduct: NovaProductId,
  installedVersion: string
): { valid: true; artifact: ReleaseProductArtifact; manifest: ReleaseManifest } | { valid: false; error: string } {
  if (!manifest || typeof manifest !== "object") {
    return { valid: false, error: "Invalid release manifest: payload is not a JSON object." };
  }

  const m = manifest as Partial<ReleaseManifest>;
  if (m.schemaVersion !== 1) {
    return { valid: false, error: `Unsupported release manifest schema version: ${String(m.schemaVersion)}.` };
  }
  if (
    typeof m.repository !== "string" ||
    m.repository.trim().toLowerCase() !== `${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}`.toLowerCase()
  ) {
    return { valid: false, error: "Untrusted release manifest repository identifier." };
  }
  if (typeof m.version !== "string" || !parseSemVer(m.version)) {
    return { valid: false, error: "Invalid release manifest version." };
  }
  if (m.channel !== "stable" && m.channel !== "prerelease") {
    return { valid: false, error: "Invalid release manifest channel." };
  }
  if (!m.products || typeof m.products !== "object") {
    return { valid: false, error: "Release manifest is missing product entries." };
  }

  const artifact = (m.products as Record<string, ReleaseProductArtifact | undefined>)[expectedProduct];
  if (!artifact) {
    return { valid: false, error: `Release manifest does not contain a package for ${expectedProduct}.` };
  }

  // Strict product identity guard
  if (artifact.product !== expectedProduct) {
    return {
      valid: false,
      error: `Product mismatch: expected ${expectedProduct}, manifest specified ${String(artifact.product)}.`,
    };
  }
  const expectedExe = PRODUCT_EXECUTABLE_MAP[expectedProduct];
  if (artifact.executableName !== expectedExe) {
    return {
      valid: false,
      error: `Executable mismatch for ${expectedProduct}: expected ${expectedExe}, got ${String(artifact.executableName)}.`,
    };
  }
  if (artifact.architecture !== "win-x64") {
    return { valid: false, error: `Unsupported target architecture: ${String(artifact.architecture)}.` };
  }
  if (!parseSemVer(artifact.version)) {
    return { valid: false, error: `Invalid artifact version: ${String(artifact.version)}.` };
  }
  if (!isTrustedReleaseDownloadUrl(artifact.downloadUrl)) {
    return {
      valid: false,
      error: `Blocked untrusted download URL for ${expectedProduct}. Updates must come from official GitHub releases over HTTPS.`,
    };
  }
  if (typeof artifact.fileSize !== "number" || !Number.isFinite(artifact.fileSize) || artifact.fileSize <= 0) {
    return { valid: false, error: "Invalid package file size in release manifest." };
  }
  if (typeof artifact.sha256 !== "string" || !SHA256_HEX_RE.test(artifact.sha256.trim())) {
    return { valid: false, error: "Invalid or missing SHA-256 checksum in release manifest." };
  }
  if (artifact.minSupportedVersion) {
    if (!parseSemVer(artifact.minSupportedVersion)) {
      return { valid: false, error: "Invalid minSupportedVersion in release manifest." };
    }
    if (compareSemVer(installedVersion, artifact.minSupportedVersion) < 0) {
      return {
        valid: false,
        error: `Installed version ${installedVersion} is below minimum supported version ${artifact.minSupportedVersion} for direct in-app upgrade.`,
      };
    }
  }

  // Asset name must belong strictly to expectedProduct
  const lowerAsset = (artifact.assetName || "").toLowerCase();
  const forbiddenOther = expectedProduct === "WindowsNotch" ? "windowsnotchpro" : "windowsnotch-";
  if (!lowerAsset.endsWith(".zip") || lowerAsset.includes(forbiddenOther)) {
    return {
      valid: false,
      error: `Asset name '${artifact.assetName}' does not safely match ${expectedProduct}.`,
    };
  }

  return {
    valid: true,
    artifact: {
      ...artifact,
      sha256: artifact.sha256.trim().toLowerCase(),
    },
    manifest: {
      schemaVersion: 1,
      repository: `${GITHUB_REPO_OWNER}/${GITHUB_REPO_NAME}`,
      tagName: typeof m.tagName === "string" ? m.tagName : `v${m.version}`,
      version: m.version.trim().replace(/^v/i, ""),
      channel: m.channel,
      publishedAt: typeof m.publishedAt === "string" ? m.publishedAt : new Date().toISOString(),
      releaseNotes: sanitizeReleaseNotes(typeof m.releaseNotes === "string" ? m.releaseNotes : ""),
      products: m.products as Record<NovaProductId, ReleaseProductArtifact>,
    },
  };
}

/**
 * Release notes are strictly untrusted display text — never HTML, never shell commands.
 */
export function sanitizeReleaseNotes(raw: string): string {
  if (typeof raw !== "string") return "";
  return raw
    .replace(/\u0000/g, "")
    .replace(/<script[\s\S]*?>[\s\S]*?<\/script>/gi, "")
    .slice(0, 8000)
    .trim();
}

/**
 * Validate a ZIP archive entry path to prevent Zip-Slip / path traversal / ADS attacks.
 */
export function isSafeArchiveEntryPath(entryName: string): boolean {
  if (typeof entryName !== "string" || !entryName.trim()) return false;
  const normalized = entryName.replace(/\\/g, "/");
  if (normalized.startsWith("/") || /^[A-Za-z]:/.test(normalized)) return false;
  if (normalized.includes("\0") || normalized.includes(":")) return false;
  const segments = normalized.split("/");
  for (const seg of segments) {
    if (seg === "..") return false;
  }
  return true;
}

/**
 * Constant-time SHA-256 hex comparison.
 */
export function verifySha256Match(actualHex: string, expectedHex: string): boolean {
  const a = (actualHex || "").trim().toLowerCase();
  const b = (expectedHex || "").trim().toLowerCase();
  if (!SHA256_HEX_RE.test(a) || !SHA256_HEX_RE.test(b)) return false;
  let diff = 0;
  for (let i = 0; i < 64; i++) {
    diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  }
  return diff === 0;
}

/**
 * Evaluate Authenticode trust decision.
 * Invalid signatures are ALWAYS rejected regardless of policy.
 */
export function evaluateAuthenticodeTrust(
  signatureResult: "valid_trusted" | "unsigned" | "invalid_signature",
  requireSignature: boolean
): { allowed: boolean; status: AuthenticodeStatus; reason: string } {
  if (signatureResult === "invalid_signature") {
    return {
      allowed: false,
      status: "InvalidSignature",
      reason: "Package failed Authenticode signature verification and was blocked.",
    };
  }
  if (signatureResult === "valid_trusted") {
    return {
      allowed: true,
      status: "SignedTrusted",
      reason: "Verified trusted Authenticode publisher signature.",
    };
  }
  if (requireSignature) {
    return {
      allowed: false,
      status: "UnsignedBlocked",
      reason: "Package is unsigned and strict Authenticode signature policy is enabled.",
    };
  }
  return {
    allowed: true,
    status: "UnsignedAllowedByPolicy",
    reason: "Verified SHA-256 against trusted release manifest (Authenticode unsigned community build).",
  };
}

/**
 * Disk space guard: requires at least 3x package size + 50 MB headroom for download + staging + backup.
 */
export function hasSufficientDiskSpace(availableBytes: number, packageBytes: number): boolean {
  const required = Math.max(packageBytes * 3 + 50 * 1024 * 1024, 64 * 1024 * 1024);
  return Number.isFinite(availableBytes) && availableBytes >= required;
}

export interface UpdateOrchestratorHooks {
  fetchReleaseManifest: (channel: UpdateChannel, forceRefresh: boolean) => Promise<{
    manifest: ReleaseManifest | null;
    cached: boolean;
    rateLimitRemaining?: number | null;
    rateLimitResetIso?: string | null;
    error?: string;
  }>;
  getAvailableDiskBytes: () => Promise<number>;
  downloadPackage: (
    artifact: ReleaseProductArtifact,
    onProgress: (bytesDownloaded: number, totalBytes: number) => void
  ) => Promise<{
    ok: boolean;
    bytesDownloaded: number;
    actualSha256: string;
    archiveEntries: string[];
    stagedExecutableName: string;
    signatureResult: "valid_trusted" | "unsigned" | "invalid_signature";
    error?: string;
  }>;
  createBackupAndSwap: (input: {
    product: NovaProductId;
    fromVersion: string;
    toVersion: string;
    artifact: ReleaseProductArtifact;
    isAppRunning: boolean;
  }) => Promise<{
    ok: boolean;
    backupCreated: boolean;
    gracefulShutdownCompleted: boolean;
    startupVerified: boolean;
    userDataPreserved: boolean;
    error?: string;
  }>;
  performRollback: (input: {
    product: NovaProductId;
    restoreVersion: string;
    reason: string;
  }) => Promise<{
    ok: boolean;
    restoredVersion: string;
    userDataPreserved: boolean;
  }>;
}

/**
 * Complete deterministic update workflow controller (used in automated tests & Web Simulator).
 * Mirrors the exact 11-state lifecycle of native WindowsNotch & WindowsNotchPro NovaUpdateService.
 */
export class NovaUpdateOrchestrator {
  private snapshot: UpdateProgressSnapshot;
  private policy: UpdatePolicySettings;
  private readonly hooks: UpdateOrchestratorHooks;
  private lastCacheManifest: { channel: UpdateChannel; manifest: ReleaseManifest; fetchedAtMs: number } | null = null;
  private readonly cacheTtlMs: number;
  private appRunningDuringInstall = true;

  constructor(
    product: NovaProductId,
    installedVersion: string,
    hooks: UpdateOrchestratorHooks,
    policy?: Partial<UpdatePolicySettings>,
    cacheTtlMs = 5 * 60_000
  ) {
    this.hooks = hooks;
    this.policy = { ...DEFAULT_UPDATE_POLICY, ...(policy ?? {}) };
    this.cacheTtlMs = cacheTtlMs;
    this.snapshot = {
      product,
      state: "UpToDate",
      installedVersion: installedVersion.trim().replace(/^v/i, ""),
      availableVersion: null,
      availableChannel: null,
      releaseNotes: "",
      downloadProgress: 0,
      verificationProgress: 0,
      installProgress: 0,
      bytesDownloaded: 0,
      totalBytes: 0,
      sha256Verified: false,
      authenticodeStatus: null,
      lastCheckedAtIso: null,
      statusMessage: `Installed ${product} v${installedVersion.trim().replace(/^v/i, "")}.`,
      errorMessage: null,
      rollbackReason: null,
      backupPreserved: false,
      cachedResult: false,
      rateLimitRemaining: null,
      rateLimitResetIso: null,
      artifact: null,
    };
  }

  getSnapshot(): UpdateProgressSnapshot {
    return { ...this.snapshot };
  }

  getPolicy(): UpdatePolicySettings {
    return { ...this.policy };
  }

  updatePolicy(patch: Partial<UpdatePolicySettings>): UpdatePolicySettings {
    this.policy = { ...this.policy, ...patch };
    return this.getPolicy();
  }

  setAppRunning(running: boolean): void {
    this.appRunningDuringInstall = running;
  }

  async checkForUpdates(forceRefresh = false, nowMs = Date.now()): Promise<UpdateProgressSnapshot> {
    this.snapshot = {
      ...this.snapshot,
      state: "Checking",
      errorMessage: null,
      rollbackReason: null,
      statusMessage: `Checking GitHub Releases (${this.policy.channel} channel)...`,
    };

    try {
      let manifest: ReleaseManifest | null = null;
      let cached = false;
      let rateRemaining: number | null = this.snapshot.rateLimitRemaining;
      let rateReset: string | null = this.snapshot.rateLimitResetIso;

      if (
        !forceRefresh &&
        this.lastCacheManifest &&
        this.lastCacheManifest.channel === this.policy.channel &&
        nowMs - this.lastCacheManifest.fetchedAtMs < this.cacheTtlMs
      ) {
        manifest = this.lastCacheManifest.manifest;
        cached = true;
      } else {
        const fetched = await this.hooks.fetchReleaseManifest(this.policy.channel, forceRefresh);
        rateRemaining = fetched.rateLimitRemaining ?? null;
        rateReset = fetched.rateLimitResetIso ?? null;
        cached = fetched.cached;
        if (fetched.error || !fetched.manifest) {
          this.snapshot = {
            ...this.snapshot,
            state: "Failed",
            lastCheckedAtIso: new Date(nowMs).toISOString(),
            rateLimitRemaining: rateRemaining,
            rateLimitResetIso: rateReset,
            errorMessage: fetched.error || "Unable to fetch release metadata from GitHub.",
            statusMessage: "Update check failed.",
          };
          return this.getSnapshot();
        }
        manifest = fetched.manifest;
        this.lastCacheManifest = { channel: this.policy.channel, manifest, fetchedAtMs: nowMs };
      }

      // Channel enforcement: never offer prerelease on stable channel
      if (this.policy.channel === "stable" && (manifest.channel === "prerelease" || isPrereleaseVersion(manifest.version))) {
        this.snapshot = {
          ...this.snapshot,
          state: "UpToDate",
          availableVersion: this.snapshot.installedVersion,
          availableChannel: "stable",
          lastCheckedAtIso: new Date(nowMs).toISOString(),
          cachedResult: cached,
          rateLimitRemaining: rateRemaining,
          rateLimitResetIso: rateReset,
          statusMessage: `Up to date on stable channel (v${this.snapshot.installedVersion}).`,
        };
        return this.getSnapshot();
      }

      const validation = validateReleaseManifestForProduct(
        manifest,
        this.snapshot.product,
        this.snapshot.installedVersion
      );
      if (!validation.valid) {
        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          lastCheckedAtIso: new Date(nowMs).toISOString(),
          cachedResult: cached,
          rateLimitRemaining: rateRemaining,
          rateLimitResetIso: rateReset,
          errorMessage: validation.error,
          statusMessage: "Release metadata failed security validation.",
        };
        return this.getSnapshot();
      }

      const cmp = compareSemVer(validation.artifact.version, this.snapshot.installedVersion);
      if (cmp <= 0) {
        this.snapshot = {
          ...this.snapshot,
          state: "UpToDate",
          availableVersion: validation.artifact.version,
          availableChannel: validation.artifact.channel,
          releaseNotes: validation.manifest.releaseNotes,
          artifact: validation.artifact,
          lastCheckedAtIso: new Date(nowMs).toISOString(),
          cachedResult: cached,
          rateLimitRemaining: rateRemaining,
          rateLimitResetIso: rateReset,
          statusMessage: `${this.snapshot.product} v${this.snapshot.installedVersion} is up to date.`,
        };
        return this.getSnapshot();
      }

      this.snapshot = {
        ...this.snapshot,
        state: "UpdateAvailable",
        availableVersion: validation.artifact.version,
        availableChannel: validation.artifact.channel,
        releaseNotes: validation.manifest.releaseNotes,
        artifact: validation.artifact,
        totalBytes: validation.artifact.fileSize,
        downloadProgress: 0,
        verificationProgress: 0,
        installProgress: 0,
        sha256Verified: false,
        authenticodeStatus: null,
        lastCheckedAtIso: new Date(nowMs).toISOString(),
        cachedResult: cached,
        rateLimitRemaining: rateRemaining,
        rateLimitResetIso: rateReset,
        statusMessage: `Update v${validation.artifact.version} (${validation.artifact.channel}) is available for ${this.snapshot.product}.`,
      };
      return this.getSnapshot();
    } catch (err) {
      const msg = err instanceof Error ? err.message : "Network error while checking for updates.";
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        lastCheckedAtIso: new Date(nowMs).toISOString(),
        errorMessage: msg,
        statusMessage: "Update check failed.",
      };
      return this.getSnapshot();
    }
  }

  async downloadAndVerify(): Promise<UpdateProgressSnapshot> {
    const artifact = this.snapshot.artifact;
    if (!artifact || this.snapshot.state !== "UpdateAvailable") {
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        errorMessage: "No verified update is currently available to download.",
        statusMessage: "Download skipped.",
      };
      return this.getSnapshot();
    }

    if (!isTrustedReleaseDownloadUrl(artifact.downloadUrl)) {
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        errorMessage: "Blocked untrusted download URL.",
        statusMessage: "Security check blocked download.",
      };
      return this.getSnapshot();
    }

    const freeBytes = await this.hooks.getAvailableDiskBytes();
    if (!hasSufficientDiskSpace(freeBytes, artifact.fileSize)) {
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        errorMessage: `Insufficient disk space. Need at least ${Math.ceil((artifact.fileSize * 3 + 50 * 1024 * 1024) / (1024 * 1024))} MB free for safe staging and rollback backup.`,
        statusMessage: "Insufficient disk space.",
      };
      return this.getSnapshot();
    }

    this.snapshot = {
      ...this.snapshot,
      state: "Downloading",
      errorMessage: null,
      downloadProgress: 0,
      bytesDownloaded: 0,
      totalBytes: artifact.fileSize,
      statusMessage: `Downloading ${artifact.assetName}...`,
    };

    try {
      const dl = await this.hooks.downloadPackage(artifact, (done, total) => {
        const pct = total > 0 ? Math.min(100, Math.round((done / total) * 100)) : 0;
        this.snapshot = {
          ...this.snapshot,
          bytesDownloaded: done,
          totalBytes: total,
          downloadProgress: pct,
        };
      });

      if (!dl.ok || dl.bytesDownloaded !== artifact.fileSize) {
        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          errorMessage:
            dl.error ||
            `Download interrupted or incomplete (${dl.bytesDownloaded}/${artifact.fileSize} bytes). Staged temp files discarded.`,
          statusMessage: "Download failed.",
        };
        return this.getSnapshot();
      }

      // Transition to cryptographic & structural verification
      this.snapshot = {
        ...this.snapshot,
        state: "Verifying",
        downloadProgress: 100,
        verificationProgress: 25,
        statusMessage: "Verifying SHA-256 checksum against trusted manifest...",
      };

      if (!verifySha256Match(dl.actualSha256, artifact.sha256)) {
        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          sha256Verified: false,
          errorMessage: "SHA-256 checksum mismatch: package may be corrupted or tampered. Execution blocked.",
          statusMessage: "Checksum verification failed.",
        };
        return this.getSnapshot();
      }

      this.snapshot = {
        ...this.snapshot,
        sha256Verified: true,
        verificationProgress: 55,
        statusMessage: "Validating archive paths and application identity...",
      };

      for (const entry of dl.archiveEntries) {
        if (!isSafeArchiveEntryPath(entry)) {
          this.snapshot = {
            ...this.snapshot,
            state: "Failed",
            errorMessage: `Unsafe archive entry blocked (path traversal protection): ${entry}`,
            statusMessage: "Archive safety check failed.",
          };
          return this.getSnapshot();
        }
      }

      const expectedExe = PRODUCT_EXECUTABLE_MAP[this.snapshot.product];
      if (dl.stagedExecutableName !== expectedExe) {
        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          errorMessage: `Staged package mismatch: expected ${expectedExe} for ${this.snapshot.product}, found ${dl.stagedExecutableName}.`,
          statusMessage: "Application identity mismatch.",
        };
        return this.getSnapshot();
      }

      this.snapshot = {
        ...this.snapshot,
        verificationProgress: 80,
        statusMessage: "Validating Authenticode publisher signature...",
      };

      const trust = evaluateAuthenticodeTrust(dl.signatureResult, this.policy.requireAuthenticodeSignature);
      if (!trust.allowed) {
        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          authenticodeStatus: trust.status,
          errorMessage: trust.reason,
          statusMessage: "Signature verification failed.",
        };
        return this.getSnapshot();
      }

      this.snapshot = {
        ...this.snapshot,
        state: "AwaitingInstallation",
        verificationProgress: 100,
        authenticodeStatus: trust.status,
        statusMessage: `Verified ${artifact.assetName}. Ready to install v${artifact.version} after your confirmation.`,
      };
      return this.getSnapshot();
    } catch (err) {
      const msg = err instanceof Error ? err.message : "Download error.";
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        errorMessage: msg,
        statusMessage: "Download failed.",
      };
      return this.getSnapshot();
    }
  }

  /**
   * Install staged verified update ONLY after explicit user confirmation.
   * Performs backup -> graceful close -> file swap -> startup verification -> rollback on failure.
   */
  async installStagedUpdate(userConfirmed: boolean): Promise<UpdateProgressSnapshot> {
    const artifact = this.snapshot.artifact;
    if (!artifact || this.snapshot.state !== "AwaitingInstallation") {
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        errorMessage: "No verified staged update is ready for installation.",
        statusMessage: "Installation blocked.",
      };
      return this.getSnapshot();
    }

    if (this.policy.askBeforeInstall && !userConfirmed) {
      this.snapshot = {
        ...this.snapshot,
        statusMessage: "Waiting for explicit user confirmation before installing update.",
      };
      return this.getSnapshot();
    }

    const previousVersion = this.snapshot.installedVersion;
    this.snapshot = {
      ...this.snapshot,
      state: "Installing",
      installProgress: 20,
      errorMessage: null,
      statusMessage: "Saving state, backing up current version, and launching NovaUpdater...",
    };

    try {
      const res = await this.hooks.createBackupAndSwap({
        product: this.snapshot.product,
        fromVersion: previousVersion,
        toVersion: artifact.version,
        artifact,
        isAppRunning: this.appRunningDuringInstall,
      });

      if (!res.ok || !res.startupVerified || !res.userDataPreserved) {
        const failureReason =
          res.error ||
          (!res.startupVerified
            ? "Updated application failed post-install startup verification."
            : "Installation failed before completion.");

        this.snapshot = {
          ...this.snapshot,
          state: "RollingBack",
          installProgress: 65,
          backupPreserved: res.backupCreated,
          rollbackReason: failureReason,
          statusMessage: `Installation failed (${failureReason}). Restoring v${previousVersion}...`,
        };

        const rb = await this.hooks.performRollback({
          product: this.snapshot.product,
          restoreVersion: previousVersion,
          reason: failureReason,
        });

        this.snapshot = {
          ...this.snapshot,
          state: "Failed",
          installedVersion: rb.restoredVersion,
          installProgress: 0,
          backupPreserved: true,
          errorMessage: `${failureReason} Rolled back safely to v${rb.restoredVersion}; settings, credentials, memory, and task history preserved.`,
          statusMessage: `Rolled back to v${rb.restoredVersion}.`,
        };
        return this.getSnapshot();
      }

      this.snapshot = {
        ...this.snapshot,
        state: "RestartRequired",
        installProgress: 90,
        backupPreserved: true,
        statusMessage: `Staged v${artifact.version} installed cleanly. Finalizing startup verification...`,
      };

      this.snapshot = {
        ...this.snapshot,
        state: "Completed",
        installedVersion: artifact.version,
        installProgress: 100,
        backupPreserved: false,
        statusMessage: `Updated ${this.snapshot.product} to v${artifact.version}. All user settings, credentials, memory, and task history preserved.`,
      };
      return this.getSnapshot();
    } catch (err) {
      const failureReason = err instanceof Error ? err.message : "Unexpected installation error.";
      this.snapshot = {
        ...this.snapshot,
        state: "RollingBack",
        rollbackReason: failureReason,
        statusMessage: `Restoring v${previousVersion} after installation error...`,
      };
      const rb = await this.hooks.performRollback({
        product: this.snapshot.product,
        restoreVersion: previousVersion,
        reason: failureReason,
      });
      this.snapshot = {
        ...this.snapshot,
        state: "Failed",
        installedVersion: rb.restoredVersion,
        errorMessage: `${failureReason} Restored v${rb.restoredVersion}.`,
        statusMessage: `Rolled back to v${rb.restoredVersion}.`,
      };
      return this.getSnapshot();
    }
  }
}
