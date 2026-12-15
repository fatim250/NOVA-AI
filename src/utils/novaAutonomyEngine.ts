export type AutonomyTaskStatus =
  | "Created"
  | "Understanding"
  | "Planning"
  | "Validating"
  | "Awaiting Approval"
  | "Ready"
  | "Executing"
  | "Running" // backward-compatible alias mapped cleanly in display/tests
  | "Verifying"
  | "Recovering"
  | "Paused"
  | "Completed"
  | "PartiallyCompleted"
  | "Failed"
  | "Cancelled";

export type PermissionLevel = 1 | 2 | 3;

export type AutonomyStepState =
  | "Pending"
  | "Awaiting Approval"
  | "Running"
  | "Verifying"
  | "Recovering"
  | "Paused"
  | "Completed"
  | "Failed"
  | "Skipped"
  | "Cancelled";

export type VerificationStatus = "Verified" | "Failed" | "Unknown" | "NotRequired";
export type VerificationEvidenceSource = "runtime_verifier" | "not_required" | "unverified";

export type VerificationStrategy =
  | "ProcessOrWindowCheck"
  | "DirectoryExistsCheck"
  | "FileMoveAuditCheck"
  | "TelemetrySnapshotCheck"
  | "None";

export interface StepRetryPolicy {
  maxRetries: number;
  retryOnTimeout: boolean;
  allowNonIdempotentRetry: boolean;
}

export interface InterpretedIntent {
  category:
    | "dev_environment"
    | "organize_downloads"
    | "system_health"
    | "clarification_needed"
    | "unsupported";
  objective: string;
  isFeasible: boolean;
  estimatedStepCount: number;
  missingInfoQuestion?: string;
}

export interface AutonomyPolicyOptions {
  maxStepsPerTask: number;
  maxRetriesPerRecoverableStep: number;
  maxToolDurationMs: number;
  maxTaskDurationMs: number;
  maxConcurrentTasks: number;
  approvalTimeoutMs: number;
  maxHistoryEntries: number;
  allowLevel1Auto: boolean;
  allowLevel2Auto: boolean;
  requireLevel3Approval: boolean;
}

export const DEFAULT_AUTONOMY_POLICY: AutonomyPolicyOptions = {
  maxStepsPerTask: 8,
  maxRetriesPerRecoverableStep: 2,
  maxToolDurationMs: 15_000,
  maxTaskDurationMs: 120_000,
  maxConcurrentTasks: 1,
  approvalTimeoutMs: 120_000,
  maxHistoryEntries: 30,
  allowLevel1Auto: true,
  allowLevel2Auto: true,
  requireLevel3Approval: true,
};

export interface ToolArgSchema {
  name: string;
  required?: boolean;
  type: "string" | "integer" | "https_url" | "safe_path";
  minInt?: number;
  maxInt?: number;
  maxLength?: number;
}

export interface RegisteredToolDefinition {
  name: string;
  description: string;
  permission: PermissionLevel;
  idempotent: boolean;
  defaultVerification: VerificationStrategy;
  defaultTimeoutMs: number;
  argsSchema: ToolArgSchema[];
}

export interface RecoveryAttemptRecord {
  attempt: number;
  reason: string;
  strategy: string;
  succeeded: boolean;
  timestampIso: string;
}

export interface StepExecutionResultRecord {
  stepId: string;
  toolName: string;
  target: string;
  succeeded: boolean;
  actualOutput: string;
  verificationStatus: VerificationStatus;
  verificationNote: string;
  verificationSource?: VerificationEvidenceSource;
  verifiedAtIso?: string;
  modelClaimsExcluded?: boolean;
  recoveryAttempts: RecoveryAttemptRecord[];
  durationMs: number;
  executedAtIso: string;
  errorCode?: string;
}

export interface AutonomyPlanStep {
  stepId: string;
  index: number;
  title: string;
  description: string;
  toolName: string;
  target: string;
  args: Record<string, string>;
  dependencies: string[];
  permission: PermissionLevel;
  expectedOutcome: string;
  verificationStrategy: VerificationStrategy;
  retryPolicy: StepRetryPolicy;
  optional?: boolean;
  state: AutonomyStepState;
  previewSummary: string;
  approvalPayloadHash?: string;
  approvedHash?: string;
  approvalPlanRevision?: number;
  approvalExpiresAtIso?: string;
  resultOutput?: string;
  verificationStatus?: VerificationStatus;
  verificationNote?: string;
  verificationSource?: VerificationEvidenceSource;
  verifiedAtIso?: string;
  modelClaimsExcluded?: boolean;
  errorMessage?: string;
  attempts: number;
  recoveryAttempts?: RecoveryAttemptRecord[];
}

export interface AutonomyApprovalRequest {
  taskId: string;
  stepId: string;
  planRevision: number;
  toolName: string;
  target: string;
  args: Record<string, string>;
  reason: string;
  previewSummary: string;
  permission: PermissionLevel;
  payloadHash: string;
  createdAtIso: string;
  expiresAtIso: string;
}

export interface AutonomyTaskRecord {
  taskId: string;
  goal: string;
  userRequest: string;
  interpretedIntent: InterpretedIntent;
  planRevision: number;
  status: AutonomyTaskStatus;
  currentStepIndex: number;
  steps: AutonomyPlanStep[];
  stepResults: StepExecutionResultRecord[];
  requiredPermissions: PermissionLevel[];
  createdAtIso: string;
  startedAtIso: string;
  completedAtIso?: string;
  finalReport: string;
  errorMessage?: string;
  failureReason?: string;
  resumable: boolean;
  pendingApproval: AutonomyApprovalRequest | null;
  contextSummary?: string;
  memoryHints?: string[];
}

export interface AutonomyToolResult {
  success: boolean;
  output: string;
  verified?: boolean;
  verificationStatus?: VerificationStatus;
  verificationNote?: string;
  recoverable?: boolean;
  errorCode?: string;
}

export type AutonomyToolExecutor = (
  step: AutonomyPlanStep,
  signal: AbortSignal
) => Promise<AutonomyToolResult>;

export type AutonomyStepVerifier = (
  step: AutonomyPlanStep,
  result: AutonomyToolResult,
  signal: AbortSignal
) => Promise<{ status: VerificationStatus; note: string }>;

export interface AutonomyTaskStorage {
  load(): AutonomyTaskRecord[];
  save(records: AutonomyTaskRecord[]): void;
}

const BLOCKED_SHELL_TOOLS = new Set([
  "shell",
  "run_shell",
  "exec",
  "cmd",
  "powershell",
  "pwsh",
  "bash",
  "sh",
  "eval",
  "raw_command",
]);

export const REGISTERED_TOOLS: Record<string, RegisteredToolDefinition> = {
  inspect_downloads: {
    name: "inspect_downloads",
    description: "Inspect loose top-level files in Downloads without modifying them.",
    permission: 1,
    idempotent: true,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "path", required: true, type: "safe_path", maxLength: 260 }],
  },
  read_system_status: {
    name: "read_system_status",
    description: "Read local system telemetry (CPU, memory, battery, active windows).",
    permission: 1,
    idempotent: true,
    defaultVerification: "TelemetrySnapshotCheck",
    defaultTimeoutMs: 8_000,
    argsSchema: [],
  },
  list_running_apps: {
    name: "list_running_apps",
    description: "List currently running desktop applications.",
    permission: 1,
    idempotent: true,
    defaultVerification: "TelemetrySnapshotCheck",
    defaultTimeoutMs: 8_000,
    argsSchema: [],
  },
  check_project_folder: {
    name: "check_project_folder",
    description: "Check whether the configured project folder exists and is accessible.",
    permission: 1,
    idempotent: true,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 8_000,
    argsSchema: [{ name: "path", required: true, type: "safe_path", maxLength: 260 }],
  },
  analyze_chat_draft: {
    name: "analyze_chat_draft",
    description: "Analyze conversation context and draft suggested replies without sending.",
    permission: 1,
    idempotent: true,
    defaultVerification: "None",
    defaultTimeoutMs: 15_000,
    argsSchema: [
      { name: "platform", required: true, type: "string", maxLength: 40 },
      { name: "contact", required: true, type: "string", maxLength: 80 },
    ],
  },
  launch_app: {
    name: "launch_app",
    description: "Launch or bring an installed Windows desktop application to foreground.",
    permission: 2,
    idempotent: true,
    defaultVerification: "ProcessOrWindowCheck",
    defaultTimeoutMs: 12_000,
    argsSchema: [{ name: "app", required: true, type: "string", maxLength: 80 }],
  },
  launch_browser_profile: {
    name: "launch_browser_profile",
    description: "Launch Chrome or Edge with a specific profile and HTTPS URL.",
    permission: 2,
    idempotent: true,
    defaultVerification: "ProcessOrWindowCheck",
    defaultTimeoutMs: 12_000,
    argsSchema: [
      { name: "browser", required: true, type: "string", maxLength: 24 },
      { name: "profile", required: true, type: "string", maxLength: 48 },
      { name: "url", required: true, type: "https_url", maxLength: 512 },
    ],
  },
  open_url: {
    name: "open_url",
    description: "Open a validated HTTPS URL in the default browser.",
    permission: 2,
    idempotent: true,
    defaultVerification: "None",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "url", required: true, type: "https_url", maxLength: 512 }],
  },
  open_folder: {
    name: "open_folder",
    description: "Open a safe user directory in File Explorer.",
    permission: 2,
    idempotent: true,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "path", required: true, type: "safe_path", maxLength: 260 }],
  },
  start_focus_timer: {
    name: "start_focus_timer",
    description: "Schedule a Pomodoro focus session or timed reminder.",
    permission: 2,
    idempotent: true,
    defaultVerification: "None",
    defaultTimeoutMs: 6_000,
    argsSchema: [
      { name: "label", required: false, type: "string", maxLength: 120 },
      { name: "minutes", required: true, type: "integer", minInt: 1, maxInt: 180 },
    ],
  },
  create_todo: {
    name: "create_todo",
    description: "Create a local to-do reminder.",
    permission: 2,
    idempotent: false,
    defaultVerification: "None",
    defaultTimeoutMs: 6_000,
    argsSchema: [{ name: "title", required: true, type: "string", maxLength: 160 }],
  },
  media_control: {
    name: "media_control",
    description: "Control local system media playback.",
    permission: 2,
    idempotent: true,
    defaultVerification: "None",
    defaultTimeoutMs: 6_000,
    argsSchema: [{ name: "action", required: true, type: "string", maxLength: 24 }],
  },
  create_document: {
    name: "create_document",
    description: "Create a non-overwriting document in a safe user directory.",
    permission: 2,
    idempotent: false,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [
      { name: "fileName", required: true, type: "string", maxLength: 120 },
      { name: "location", required: false, type: "safe_path", maxLength: 260 },
    ],
  },
  organize_downloads_move: {
    name: "organize_downloads_move",
    description: "Move loose Downloads files into category subfolders without overwriting.",
    permission: 3,
    idempotent: false,
    defaultVerification: "FileMoveAuditCheck",
    defaultTimeoutMs: 20_000,
    argsSchema: [
      { name: "path", required: true, type: "safe_path", maxLength: 260 },
      { name: "mode", required: false, type: "string", maxLength: 48 },
    ],
  },
  send_external_message: {
    name: "send_external_message",
    description: "Send a user-approved message to an external recipient.",
    permission: 3,
    idempotent: false,
    defaultVerification: "None",
    defaultTimeoutMs: 15_000,
    argsSchema: [
      { name: "recipient", required: true, type: "string", maxLength: 80 },
      { name: "message", required: true, type: "string", maxLength: 1000 },
    ],
  },
  send_authorized_message: {
    name: "send_authorized_message",
    description: "Send an explicitly approved message draft over an authorized channel (recipient + body hash bound).",
    permission: 3,
    idempotent: false,
    defaultVerification: "None",
    defaultTimeoutMs: 15_000,
    argsSchema: [
      { name: "platform", required: true, type: "string", maxLength: 48 },
      { name: "recipient", required: true, type: "string", maxLength: 80 },
      { name: "body", required: true, type: "string", maxLength: 1000 },
    ],
  },
  delete_to_recycle_bin: {
    name: "delete_to_recycle_bin",
    description: "Move a target file or folder to Windows Recycle Bin.",
    permission: 3,
    idempotent: false,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "path", required: true, type: "safe_path", maxLength: 260 }],
  },
  overwrite_file: {
    name: "overwrite_file",
    description: "Overwrite an existing file in a safe user folder.",
    permission: 3,
    idempotent: false,
    defaultVerification: "DirectoryExistsCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "path", required: true, type: "safe_path", maxLength: 260 }],
  },
  close_app: {
    name: "close_app",
    description: "Close a running non-critical desktop application.",
    permission: 3,
    idempotent: true,
    defaultVerification: "ProcessOrWindowCheck",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "app", required: true, type: "string", maxLength: 80 }],
  },
  power_action: {
    name: "power_action",
    description: "Perform a workstation power action.",
    permission: 3,
    idempotent: false,
    defaultVerification: "None",
    defaultTimeoutMs: 10_000,
    argsSchema: [{ name: "action", required: true, type: "string", maxLength: 32 }],
  },
};

const VALID_STATE_TRANSITIONS: Record<AutonomyTaskStatus, ReadonlySet<AutonomyTaskStatus>> = {
  Created: new Set(["Understanding", "Planning", "Validating", "Failed", "Cancelled"]),
  Understanding: new Set(["Planning", "Validating", "Paused", "Completed", "Failed", "Cancelled"]),
  Planning: new Set(["Validating", "Ready", "Executing", "Running", "Awaiting Approval", "Paused", "Failed", "Cancelled"]),
  Validating: new Set(["Ready", "Awaiting Approval", "Executing", "Running", "Paused", "Failed", "Cancelled"]),
  Ready: new Set(["Executing", "Running", "Awaiting Approval", "Paused", "Completed", "PartiallyCompleted", "Failed", "Cancelled"]),
  "Awaiting Approval": new Set(["Ready", "Executing", "Running", "Paused", "PartiallyCompleted", "Failed", "Cancelled"]),
  Executing: new Set(["Verifying", "Recovering", "Awaiting Approval", "Paused", "Completed", "PartiallyCompleted", "Failed", "Cancelled"]),
  Running: new Set(["Verifying", "Recovering", "Awaiting Approval", "Paused", "Completed", "PartiallyCompleted", "Failed", "Cancelled"]),
  Verifying: new Set(["Executing", "Running", "Recovering", "Awaiting Approval", "Paused", "Completed", "PartiallyCompleted", "Failed", "Cancelled"]),
  Recovering: new Set(["Executing", "Running", "Verifying", "Awaiting Approval", "Paused", "PartiallyCompleted", "Failed", "Cancelled"]),
  Paused: new Set(["Validating", "Ready", "Executing", "Running", "PartiallyCompleted", "Failed", "Cancelled"]),
  Completed: new Set(),
  PartiallyCompleted: new Set(),
  Failed: new Set(),
  Cancelled: new Set(),
};

export function isTerminalTaskStatus(status: AutonomyTaskStatus): boolean {
  return (
    status === "Completed" ||
    status === "PartiallyCompleted" ||
    status === "Failed" ||
    status === "Cancelled"
  );
}

export function canTransitionTaskStatus(
  from: AutonomyTaskStatus,
  to: AutonomyTaskStatus
): boolean {
  if (from === to) return !isTerminalTaskStatus(from);
  return VALID_STATE_TRANSITIONS[from]?.has(to) ?? false;
}

const SECRET_PATTERNS =
  /(AIza[0-9A-Za-z_\-]{20,}|sk-[0-9A-Za-z_\-]{16,}|Bearer\s+[0-9A-Za-z._\-]{12,}|(?:api[_-]?key|password|passphrase|secret|token)\s*[:=]\s*\S+)/gi;

export function redactAuditText(input: string): string {
  return (input ?? "").replace(SECRET_PATTERNS, "[REDACTED]");
}

/**
 * Deterministic canonical payload fingerprint binding approvals to:
 * ToolName + Target + CanonicalArgs (+ optional TaskId, StepId, PlanRevision for Phase 2 strict binding).
 */
export function computeCanonicalPayloadHash(
  toolName: string,
  target: string,
  args: Record<string, string>,
  binding?: { taskId?: string; stepId?: string; planRevision?: number }
): string {
  const sortedKeys = Object.keys(args).sort();
  const canonicalArgs: Record<string, string> = {};
  for (const k of sortedKeys) {
    canonicalArgs[k] = args[k] ?? "";
  }
  const bindingPrefix = binding
    ? `${binding.taskId ?? ""}|${binding.stepId ?? ""}|r${binding.planRevision ?? 1}|`
    : "";
  const raw = `${bindingPrefix}${toolName.trim().toLowerCase()}|${(target ?? "").trim()}|${JSON.stringify(
    canonicalArgs
  )}`;

  let h1 = 0x811c9dc5;
  let h2 = 5381;
  for (let i = 0; i < raw.length; i++) {
    const ch = raw.charCodeAt(i);
    h1 ^= ch;
    h1 = Math.imul(h1, 0x01000193) >>> 0;
    h2 = ((h2 << 5) + h2 + ch) >>> 0;
  }
  return `${h1.toString(16).padStart(8, "0")}${h2.toString(16).padStart(8, "0")}_${raw.length}`;
}

const PROTECTED_SYSTEM_PATH_RX =
  /(^|[\\/])(windows|system32|syswow64|program files|program files \(x86\)|programdata)([\\/]|$)/i;

export function validateToolArguments(
  toolName: string,
  target: string,
  args: Record<string, string>
): { valid: boolean; reason: string } {
  const cleanTool = (toolName ?? "").trim().toLowerCase();
  const def = REGISTERED_TOOLS[cleanTool];
  if (!def) {
    return { valid: false, reason: `Unregistered tool '${cleanTool}'.` };
  }

  if (target.includes("..")) {
    return { valid: false, reason: "Path traversal ('..') in target is prohibited." };
  }

  const allowedNames = new Set(def.argsSchema.map((s) => s.name.toLowerCase()));
  for (const key of Object.keys(args)) {
    if (!allowedNames.has(key.toLowerCase())) {
      return {
        valid: false,
        reason: `Unexpected argument '${key}' for registered tool '${def.name}'.`,
      };
    }
  }

  for (const schema of def.argsSchema) {
    const rawVal = args[schema.name];
    const value = rawVal !== undefined ? String(rawVal).trim() : "";

    if (schema.required && !value) {
      return {
        valid: false,
        reason: `Missing required argument '${schema.name}' for tool '${def.name}'.`,
      };
    }
    if (!value) continue;

    if (schema.maxLength && value.length > schema.maxLength) {
      return {
        valid: false,
        reason: `Argument '${schema.name}' exceeds max length (${schema.maxLength}).`,
      };
    }

    if (schema.type === "integer") {
      if (!/^-?\d+$/.test(value)) {
        return {
          valid: false,
          reason: `Argument '${schema.name}' must be an integer.`,
        };
      }
      const num = Number.parseInt(value, 10);
      if (schema.minInt !== undefined && num < schema.minInt) {
        return {
          valid: false,
          reason: `Argument '${schema.name}' must be >= ${schema.minInt}.`,
        };
      }
      if (schema.maxInt !== undefined && num > schema.maxInt) {
        return {
          valid: false,
          reason: `Argument '${schema.name}' must be <= ${schema.maxInt}.`,
        };
      }
    } else if (schema.type === "https_url") {
      try {
        const parsed = new URL(value);
        if (parsed.protocol !== "https:") {
          return {
            valid: false,
            reason: `Argument '${schema.name}' must use https:// protocol.`,
          };
        }
      } catch {
        return {
          valid: false,
          reason: `Argument '${schema.name}' is not a valid HTTPS URL.`,
        };
      }
    } else if (schema.type === "safe_path") {
      if (value.includes("..") || PROTECTED_SYSTEM_PATH_RX.test(value)) {
        return {
          valid: false,
          reason: `Argument '${schema.name}' targets a blocked or traversal path.`,
        };
      }
    }
  }

  return { valid: true, reason: "Arguments valid." };
}

export function evaluateToolPermission(
  toolName: string,
  target: string,
  args: Record<string, string>
): { allowed: boolean; level: PermissionLevel; reason: string } {
  const cleanTool = (toolName ?? "").trim().toLowerCase();
  if (!cleanTool) {
    return { allowed: false, level: 3, reason: "Tool name is empty." };
  }

  if (
    BLOCKED_SHELL_TOOLS.has(cleanTool) ||
    cleanTool.includes("shell") ||
    cleanTool.includes("powershell")
  ) {
    return {
      allowed: false,
      level: 3,
      reason: `Blocked by safety policy: unrestricted shell tool '${cleanTool}' is not permitted.`,
    };
  }

  const def = REGISTERED_TOOLS[cleanTool];
  if (!def) {
    return {
      allowed: false,
      level: 3,
      reason: `Blocked by safety policy: unregistered tool '${cleanTool}'.`,
    };
  }

  const argCheck = validateToolArguments(cleanTool, target, args);
  if (!argCheck.valid) {
    return {
      allowed: false,
      level: def.permission,
      reason: `Blocked by argument schema: ${argCheck.reason}`,
    };
  }

  return { allowed: true, level: def.permission, reason: "Tool validated." };
}

export function isStepApprovalValid(
  step: AutonomyPlanStep,
  context?: { taskId?: string; planRevision?: number; nowMs?: number }
): boolean {
  if (step.permission !== 3) return true;
  if (!step.approvedHash) return false;
  if (
    context?.planRevision !== undefined &&
    step.approvalPlanRevision !== undefined &&
    step.approvalPlanRevision !== context.planRevision
  ) {
    return false;
  }
  if (step.approvalExpiresAtIso) {
    const expiresMs = Date.parse(step.approvalExpiresAtIso);
    const now = context?.nowMs ?? Date.now();
    if (Number.isFinite(expiresMs) && now > expiresMs) {
      return false;
    }
  }
  const binding =
    context?.taskId !== undefined
      ? {
          taskId: context.taskId,
          stepId: step.stepId,
          planRevision: context.planRevision ?? 1,
        }
      : undefined;
  return (
    step.approvedHash === computeCanonicalPayloadHash(step.toolName, step.target, step.args, binding)
  );
}

export function canPlanAutonomousWorkflow(rawGoal: string): boolean {
  const lower = (rawGoal ?? "").trim().toLowerCase();
  if (!lower) return false;
  return /\b(prepare\s+(my\s+)?(programming|coding|dev|developer|development|work)\s+(workspace|environment)|setup\s+(my\s+)?(coding|dev|development)\s+(workspace|environment)|organize\s+(my\s+)?downloads(\s+folder)?|clean\s+up\s+(my\s+)?downloads|system\s+health\s+check|check\s+(my\s+)?pc\s+status)\b/.test(
    lower
  );
}

export function validateExecutionPlan(
  plan: AutonomyTaskRecord,
  maxSteps: number
): { valid: boolean; errors: string[] } {
  const errors: string[] = [];
  if (plan.steps.length === 0) {
    if (plan.interpretedIntent.missingInfoQuestion) {
      return { valid: true, errors: [] };
    }
    errors.push("Execution plan contains zero steps.");
    return { valid: false, errors };
  }
  if (plan.steps.length > maxSteps) {
    errors.push(`Step limit (${maxSteps}) exceeded by plan with ${plan.steps.length} steps.`);
  }

  const seenIds = new Set<string>();
  const idIndexMap = new Map<string, number>();
  plan.steps.forEach((s, idx) => {
    if (seenIds.has(s.stepId)) {
      errors.push(`Duplicate stepId '${s.stepId}'.`);
    }
    seenIds.add(s.stepId);
    idIndexMap.set(s.stepId, idx);
  });

  for (let i = 0; i < plan.steps.length; i++) {
    const step = plan.steps[i];
    const policyCheck = evaluateToolPermission(step.toolName, step.target, step.args);
    if (!policyCheck.allowed) {
      errors.push(`Step ${step.index} (${step.stepId}): ${policyCheck.reason}`);
    }
    for (const depId of step.dependencies) {
      const depIdx = idIndexMap.get(depId);
      if (depIdx === undefined) {
        errors.push(`Step '${step.stepId}' depends on unknown step '${depId}'.`);
      } else if (depIdx >= i) {
        errors.push(
          `Step '${step.stepId}' has cyclic or out-of-order dependency on '${depId}'.`
        );
      }
    }
  }

  return { valid: errors.length === 0, errors };
}

export function buildAutonomousPlan(
  goal: string,
  defaultBrowserProfile = "Profile 1",
  maxSteps = DEFAULT_AUTONOMY_POLICY.maxStepsPerTask
): AutonomyTaskRecord {
  const cleanGoal = (goal ?? "").trim();
  const lower = cleanGoal.toLowerCase();
  const nowIso = new Date().toISOString();
  const taskId = `task_${Math.random().toString(36).slice(2, 10)}`;
  const steps: AutonomyPlanStep[] = [];
  let intent: InterpretedIntent;

  if (/\b(programming|coding|dev|developer|development|work)\s+(workspace|environment)\b/.test(lower)) {
    const docsUrl = lower.includes("mdn")
      ? "https://developer.mozilla.org/"
      : lower.includes("dotnet") || lower.includes("c#")
      ? "https://learn.microsoft.com/en-us/dotnet/"
      : "https://github.com/";

    intent = {
      category: "dev_environment",
      objective: "Prepare development environment with running-app check, project folder, VS Code, docs, and focus session.",
      isFeasible: true,
      estimatedStepCount: 5,
    };

    steps.push(
      {
        stepId: "step_1",
        index: 1,
        title: "Check running desktop apps",
        description: "Inspect currently running applications before launching tools.",
        toolName: "list_running_apps",
        target: "Windows Desktop",
        args: {},
        dependencies: [],
        permission: 1,
        expectedOutcome: "Snapshot of currently open applications",
        verificationStrategy: "TelemetrySnapshotCheck",
        retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
        state: "Pending",
        previewSummary: "Check which development apps are already running",
        attempts: 0,
      },
      {
        stepId: "step_2",
        index: 2,
        title: "Inspect projects folder",
        description: "Verify configured local projects directory exists.",
        toolName: "check_project_folder",
        target: "Documents\\Projects",
        args: { path: "Documents\\Projects" },
        dependencies: [],
        permission: 1,
        expectedOutcome: "Projects directory confirmed readable",
        verificationStrategy: "DirectoryExistsCheck",
        retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
        state: "Pending",
        previewSummary: "Verify projects directory exists",
        attempts: 0,
      },
      {
        stepId: "step_3",
        index: 3,
        title: "Open Visual Studio Code",
        description: "Launch or focus Visual Studio Code for the active project.",
        toolName: "launch_app",
        target: "VS Code",
        args: { app: "VS Code" },
        dependencies: ["step_1", "step_2"],
        permission: 2,
        expectedOutcome: "VS Code process running and window focused",
        verificationStrategy: "ProcessOrWindowCheck",
        retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
        state: "Pending",
        previewSummary: "Launch or focus Visual Studio Code",
        attempts: 0,
      },
      {
        stepId: "step_4",
        index: 4,
        title: "Open documentation in browser",
        description: "Launch configured browser profile to developer documentation.",
        toolName: "launch_browser_profile",
        target: docsUrl,
        args: { browser: "Chrome", profile: defaultBrowserProfile, url: docsUrl },
        dependencies: ["step_1"],
        permission: 2,
        expectedOutcome: "Browser profile opened to documentation URL",
        verificationStrategy: "ProcessOrWindowCheck",
        retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
        optional: true,
        state: "Pending",
        previewSummary: `Open Chrome (${defaultBrowserProfile}) to ${docsUrl}`,
        attempts: 0,
      },
      {
        stepId: "step_5",
        index: 5,
        title: "Start 25-minute focus check-in",
        description: "Schedule a 25-minute Pomodoro focus timer.",
        toolName: "start_focus_timer",
        target: "Development focus block",
        args: { label: "Development workspace focus check-in", minutes: "25" },
        dependencies: ["step_3"],
        permission: 2,
        expectedOutcome: "Focus timer scheduled for 25 minutes",
        verificationStrategy: "None",
        retryPolicy: { maxRetries: 1, retryOnTimeout: false, allowNonIdempotentRetry: false },
        optional: true,
        state: "Pending",
        previewSummary: "Schedule 25-minute focus check-in",
        attempts: 0,
      }
    );
  } else if (/\b(organize|clean\s+up)\s+(my\s+)?downloads\b/.test(lower)) {
    intent = {
      category: "organize_downloads",
      objective: "Inspect Downloads folder and move loose files into non-overwriting category folders after user approval.",
      isFeasible: true,
      estimatedStepCount: 2,
    };
    steps.push(
      {
        stepId: "step_1",
        index: 1,
        title: "Inspect Downloads folder",
        description: "Scan loose top-level files in Downloads without changing anything.",
        toolName: "inspect_downloads",
        target: "Downloads",
        args: { path: "Downloads" },
        dependencies: [],
        permission: 1,
        expectedOutcome: "File inventory categorized by type",
        verificationStrategy: "DirectoryExistsCheck",
        retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
        state: "Pending",
        previewSummary: "Scan Downloads files and categorize without modifying anything",
        attempts: 0,
      },
      {
        stepId: "step_2",
        index: 2,
        title: "Move files into category subfolders",
        description: "Move categorized loose files into subfolders without overwriting existing files.",
        toolName: "organize_downloads_move",
        target: "Downloads",
        args: { path: "Downloads", mode: "non_overwriting_categories" },
        dependencies: ["step_1"],
        permission: 3,
        expectedOutcome: "Loose files organized into category subfolders with zero overwrites",
        verificationStrategy: "FileMoveAuditCheck",
        retryPolicy: { maxRetries: 0, retryOnTimeout: false, allowNonIdempotentRetry: false },
        state: "Pending",
        previewSummary:
          "Move loose Downloads files into Documents, Images, Archives, Installers, and Media (never overwrites existing files)",
        attempts: 0,
      }
    );
  } else if (/\b(send\s+(a\s+)?message|delete\s+(a\s+)?(file|folder))\b/.test(lower) && cleanGoal.split(/\s+/).length <= 4) {
    intent = {
      category: "clarification_needed",
      objective: cleanGoal,
      isFeasible: false,
      estimatedStepCount: 0,
      missingInfoQuestion: lower.includes("delete")
        ? "Which specific file or folder in Desktop, Documents, or Downloads would you like to move to the Recycle Bin?"
        : "Who should receive the message and what would you like it to say?",
    };
  } else {
    intent = {
      category: "system_health",
      objective: "Inspect local system health and running desktop windows.",
      isFeasible: true,
      estimatedStepCount: 1,
    };
    steps.push({
      stepId: "step_1",
      index: 1,
      title: "Inspect system status",
      description: "Read local workstation telemetry and open windows.",
      toolName: "read_system_status",
      target: "Windows Workstation",
      args: {},
      dependencies: [],
      permission: 1,
      expectedOutcome: "Fresh system status telemetry snapshot",
      verificationStrategy: "TelemetrySnapshotCheck",
      retryPolicy: { maxRetries: 1, retryOnTimeout: true, allowNonIdempotentRetry: false },
      state: "Pending",
      previewSummary: "Read battery, active windows, and local assistant health",
      attempts: 0,
    });
  }

  const trimmedSteps = steps.slice(0, Math.max(1, maxSteps));
  const requiredPerms = Array.from(new Set(trimmedSteps.map((s) => s.permission))).sort() as PermissionLevel[];

  return {
    taskId,
    goal: cleanGoal,
    userRequest: cleanGoal,
    interpretedIntent: intent,
    planRevision: 1,
    status: "Planning",
    currentStepIndex: 0,
    steps: trimmedSteps,
    stepResults: [],
    requiredPermissions: requiredPerms,
    createdAtIso: nowIso,
    startedAtIso: nowIso,
    finalReport: intent.missingInfoQuestion ?? "",
    resumable: false,
    pendingApproval: null,
  };
}

export class LocalStorageTaskStore implements AutonomyTaskStorage {
  constructor(private readonly key = "windows_notch_autonomy_history_v2", private readonly maxEntries = 30) {}

  load(): AutonomyTaskRecord[] {
    if (typeof window === "undefined" || !window.localStorage) return [];
    try {
      const raw = window.localStorage.getItem(this.key);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? parsed.slice(0, this.maxEntries) : [];
    } catch {
      return [];
    }
  }

  save(records: AutonomyTaskRecord[]): void {
    if (typeof window === "undefined" || !window.localStorage) return;
    try {
      const bounded = records.slice(0, this.maxEntries).map(sanitizeTaskForPersistence);
      window.localStorage.setItem(this.key, JSON.stringify(bounded));
    } catch {
      // Ignore storage quota errors cleanly
    }
  }
}

export class MemoryTaskStore implements AutonomyTaskStorage {
  private data: AutonomyTaskRecord[] = [];
  constructor(private readonly maxEntries = 30) {}

  load(): AutonomyTaskRecord[] {
    return this.data.map(cloneTask);
  }

  save(records: AutonomyTaskRecord[]): void {
    this.data = records.slice(0, this.maxEntries).map(sanitizeTaskForPersistence);
  }
}

function sanitizeTaskForPersistence(task: AutonomyTaskRecord): AutonomyTaskRecord {
  const copy = cloneTask(task);
  copy.goal = redactAuditText(copy.goal);
  copy.userRequest = redactAuditText(copy.userRequest);
  copy.finalReport = redactAuditText(copy.finalReport);
  if (copy.errorMessage) copy.errorMessage = redactAuditText(copy.errorMessage);
  if (copy.failureReason) copy.failureReason = redactAuditText(copy.failureReason);
  copy.pendingApproval = null;
  for (const s of copy.steps) {
    // Never persist approved Level 3 hashes to disk (forces fresh re-approval on resume)
    if (s.permission === 3) {
      s.approvedHash = undefined;
      s.approvalPayloadHash = undefined;
      s.approvalExpiresAtIso = undefined;
    }
    s.title = redactAuditText(s.title);
    s.description = redactAuditText(s.description);
    s.target = redactAuditText(s.target);
    s.previewSummary = redactAuditText(s.previewSummary);
    s.expectedOutcome = redactAuditText(s.expectedOutcome);
    for (const [k, v] of Object.entries(s.args)) {
      s.args[k] = redactAuditText(v);
    }
    if (s.resultOutput) s.resultOutput = redactAuditText(s.resultOutput);
    if (s.verificationNote) s.verificationNote = redactAuditText(s.verificationNote);
    if (s.errorMessage) s.errorMessage = redactAuditText(s.errorMessage);
    if (s.recoveryAttempts) {
      s.recoveryAttempts = s.recoveryAttempts.map((ra) => ({
        ...ra,
        reason: redactAuditText(ra.reason),
        strategy: redactAuditText(ra.strategy),
      }));
    }
  }
  for (const r of copy.stepResults) {
    r.target = redactAuditText(r.target);
    r.actualOutput = redactAuditText(r.actualOutput);
    r.verificationNote = redactAuditText(r.verificationNote);
    r.recoveryAttempts = r.recoveryAttempts.map((ra) => ({
      ...ra,
      reason: redactAuditText(ra.reason),
      strategy: redactAuditText(ra.strategy),
    }));
  }
  return copy;
}

export interface NovaAutonomyEngineCallbacks {
  executor: AutonomyToolExecutor;
  verifier?: AutonomyStepVerifier;
  recoveryHook?: (step: AutonomyPlanStep, errorCode: string | undefined) => Promise<boolean>;
  storage?: AutonomyTaskStorage;
  onTaskUpdated?: (snapshot: AutonomyTaskRecord) => void;
  onApprovalRequested?: (req: AutonomyApprovalRequest) => void;
  onAudit?: (category: string, summary: string) => void;
  policy?: Partial<AutonomyPolicyOptions>;
  nowFn?: () => number;
}

function cloneTask(task: AutonomyTaskRecord): AutonomyTaskRecord {
  return {
    ...task,
    interpretedIntent: { ...task.interpretedIntent },
    requiredPermissions: [...task.requiredPermissions],
    steps: task.steps.map((s) => ({
      ...s,
      args: { ...s.args },
      dependencies: [...s.dependencies],
      retryPolicy: { ...s.retryPolicy },
      recoveryAttempts: s.recoveryAttempts ? s.recoveryAttempts.map((r) => ({ ...r })) : undefined,
    })),
    stepResults: task.stepResults.map((r) => ({
      ...r,
      recoveryAttempts: r.recoveryAttempts.map((a) => ({ ...a })),
    })),
    pendingApproval: task.pendingApproval
      ? { ...task.pendingApproval, args: { ...task.pendingApproval.args } }
      : null,
  };
}

export class NovaAutonomyEngine {
  private readonly policy: AutonomyPolicyOptions;
  private readonly executor: AutonomyToolExecutor;
  private readonly verifier?: AutonomyStepVerifier;
  private readonly recoveryHook?: (
    step: AutonomyPlanStep,
    errorCode: string | undefined
  ) => Promise<boolean>;
  private readonly storage?: AutonomyTaskStorage;
  private readonly onTaskUpdated?: (snapshot: AutonomyTaskRecord) => void;
  private readonly onApprovalRequested?: (req: AutonomyApprovalRequest) => void;
  private readonly onAudit?: (category: string, summary: string) => void;
  private readonly nowFn: () => number;

  private activeController: AbortController | null = null;
  private pauseRequested = false;
  private activeTaskCount = 0;
  private currentTask: AutonomyTaskRecord | null = null;
  private history: AutonomyTaskRecord[] = [];
  private pendingApprovalResolver: ((approved: boolean) => void) | null = null;
  private pendingApprovalHash: string | null = null;
  private pendingApprovalExpiresMs = 0;

  constructor(callbacks: NovaAutonomyEngineCallbacks) {
    this.executor = callbacks.executor;
    this.verifier = callbacks.verifier;
    this.recoveryHook = callbacks.recoveryHook;
    this.storage = callbacks.storage;
    this.onTaskUpdated = callbacks.onTaskUpdated;
    this.onApprovalRequested = callbacks.onApprovalRequested;
    this.onAudit = callbacks.onAudit;
    this.nowFn = callbacks.nowFn ?? (() => Date.now());
    this.policy = { ...DEFAULT_AUTONOMY_POLICY, ...(callbacks.policy ?? {}) };

    if (this.storage) {
      this.history = this.storage.load().slice(0, this.policy.maxHistoryEntries);
    }
  }

  getCurrentTask(): AutonomyTaskRecord | null {
    return this.currentTask ? cloneTask(this.currentTask) : null;
  }

  getHistory(): AutonomyTaskRecord[] {
    return this.history.map(cloneTask);
  }

  discardTaskFromHistory(taskId: string): boolean {
    const before = this.history.length;
    this.history = this.history.filter((t) => t.taskId !== taskId);
    if (this.currentTask?.taskId === taskId && isTerminalTaskStatus(this.currentTask.status)) {
      this.currentTask = null;
    }
    if (this.history.length !== before) {
      this.persistHistory();
      return true;
    }
    return false;
  }

  async runGoal(
    goal: string,
    defaultBrowserProfile = "Profile 1",
    phase3Context?: { contextSummary?: string; memoryHints?: string[] }
  ): Promise<AutonomyTaskRecord> {
    const plan = buildAutonomousPlan(goal, defaultBrowserProfile, this.policy.maxStepsPerTask);
    if (phase3Context?.contextSummary) {
      plan.contextSummary = redactAuditText(phase3Context.contextSummary).slice(0, 600);
    }
    if (phase3Context?.memoryHints && phase3Context.memoryHints.length > 0) {
      plan.memoryHints = phase3Context.memoryHints.slice(0, 6).map((h) => redactAuditText(h).slice(0, 180));
    }
    return this.runPlan(plan);
  }

  async resumeTask(taskId: string): Promise<AutonomyTaskRecord> {
    const saved =
      this.history.find((t) => t.taskId === taskId) ??
      (this.currentTask?.taskId === taskId ? this.currentTask : undefined);
    if (!saved) {
      throw new Error(`Task '${taskId}' not found in task history.`);
    }
    if (!saved.resumable && saved.status !== "Paused") {
      throw new Error(`Task '${taskId}' is not resumable (status: ${saved.status}).`);
    }

    const resumed = cloneTask(saved);
    resumed.planRevision += 1;
    resumed.status = "Validating";
    resumed.completedAtIso = undefined;
    resumed.errorMessage = undefined;
    resumed.failureReason = undefined;
    resumed.pendingApproval = null;

    // Reset any non-completed steps back to Pending and clear any Level 3 approvals
    for (const step of resumed.steps) {
      if (step.state !== "Completed") {
        step.state = "Pending";
        step.errorMessage = undefined;
      }
      if (step.permission === 3) {
        step.approvedHash = undefined;
        step.approvalPayloadHash = undefined;
        step.approvalExpiresAtIso = undefined;
      }
    }

    this.audit("autonomy_resume", `Resuming ${resumed.taskId} at plan revision ${resumed.planRevision}`);
    return this.runPlan(resumed, { isResume: true });
  }

  async runPlan(
    plan: AutonomyTaskRecord,
    options?: { isResume?: boolean }
  ): Promise<AutonomyTaskRecord> {
    // Guard: reject re-executing already terminal tasks unless explicitly resumed via resumeTask()
    if (!options?.isResume && isTerminalTaskStatus(plan.status)) {
      throw new Error(
        `Cannot execute task '${plan.taskId}' because it is already in terminal state '${plan.status}'.`
      );
    }

    // Guard: enforce concurrent task limit cleanly
    if (this.activeTaskCount >= this.policy.maxConcurrentTasks) {
      const rejected = cloneTask(plan);
      rejected.status = "Failed";
      rejected.failureReason = `Concurrent task limit (${this.policy.maxConcurrentTasks}) reached. Cancel or wait for the active task.`;
      rejected.errorMessage = rejected.failureReason;
      rejected.finalReport = rejected.failureReason;
      rejected.completedAtIso = new Date(this.nowFn()).toISOString();
      this.recordHistory(rejected);
      return rejected;
    }

    const controller = new AbortController();
    this.pauseRequested = false;
    this.activeController = controller;
    this.activeTaskCount += 1;

    const task = cloneTask(plan);
    const taskDeadlineMs = this.nowFn() + this.policy.maxTaskDurationMs;
    this.currentTask = task;

    try {
      // Handle clarification-needed plans immediately without guessing
      if (task.interpretedIntent.missingInfoQuestion && task.steps.length === 0) {
        this.transitionStatus(task, "Failed");
        task.failureReason = task.interpretedIntent.missingInfoQuestion;
        task.errorMessage = task.failureReason;
        task.finalReport = task.interpretedIntent.missingInfoQuestion;
        task.completedAtIso = new Date(this.nowFn()).toISOString();
        this.recordHistory(task);
        this.emitUpdate(task);
        return cloneTask(task);
      }

      // 1. Validate plan before executing anything
      if (task.status === "Planning") {
        this.emitUpdate(task);
      }
      this.transitionStatus(task, "Validating");
      const validation = validateExecutionPlan(task, this.policy.maxStepsPerTask);
      if (!validation.valid) {
        const msg = validation.errors[0] || "Execution plan failed validation.";
        this.audit("autonomy_blocked", `${task.taskId}: ${msg}`);
        return this.finishFailed(task, msg, false);
      }

      this.transitionStatus(task, "Ready");
      this.audit(
        "autonomy_task",
        `Started ${task.taskId} (rev ${task.planRevision}): ${task.goal} (${task.steps.length} steps)`
      );
      this.emitUpdate(task);

      const executedStepIds = new Set<string>(
        task.steps.filter((s) => s.state === "Completed").map((s) => s.stepId)
      );
      const executedFingerprints = new Set<string>(
        task.steps
          .filter((s) => s.state === "Completed")
          .map((s) => computeCanonicalPayloadHash(s.toolName, s.target, s.args))
      );

      let completedCount = executedStepIds.size;
      let failedRequired = false;
      let failedOptionalCount = 0;

      for (let i = 0; i < task.steps.length; i++) {
        task.currentStepIndex = i;

        if (controller.signal.aborted) {
          return this.finishPausedOrCancelled(task, completedCount);
        }

        if (this.nowFn() > taskDeadlineMs) {
          return this.finishFailed(
            task,
            `Task exceeded maximum duration (${Math.round(this.policy.maxTaskDurationMs / 1000)}s).`,
            completedCount > 0
          );
        }

        const step = task.steps[i];

        // On resume: never re-run already completed steps!
        if (step.state === "Completed") {
          continue;
        }

        // Check dependencies before running this step
        const unmetDep = step.dependencies.find((depId) => {
          const depStep = task.steps.find((s) => s.stepId === depId);
          return (
            !depStep ||
            depStep.state !== "Completed" ||
            depStep.verificationStatus === "Failed"
          );
        });

        if (unmetDep) {
          step.state = "Skipped";
          step.errorMessage = `Skipped because prerequisite step '${unmetDep}' did not complete cleanly.`;
          this.emitUpdate(task);
          continue;
        }

        // Re-validate tool & arguments right before execution
        const policyRes = evaluateToolPermission(step.toolName, step.target, step.args);
        if (!policyRes.allowed) {
          step.state = "Failed";
          step.errorMessage = policyRes.reason;
          this.audit("autonomy_blocked", `${task.taskId}/${step.stepId}: ${policyRes.reason}`);
          return this.finishFailed(
            task,
            `Stopped safely at step ${step.index}: ${policyRes.reason}`,
            completedCount > 0
          );
        }

        // Duplicate-call & loop guard
        const baseFingerprint = computeCanonicalPayloadHash(step.toolName, step.target, step.args);
        if (executedStepIds.has(step.stepId) || executedFingerprints.has(baseFingerprint)) {
          step.state = "Skipped";
          step.resultOutput = "Skipped duplicate tool invocation to prevent loop.";
          this.emitUpdate(task);
          continue;
        }

        // Level 3 Consequential Approval Gate bound to exact TaskId + StepId + Target + Args + PlanRevision + Expiration
        if (policyRes.level === 3 && this.policy.requireLevel3Approval) {
          const strictBinding = {
            taskId: task.taskId,
            stepId: step.stepId,
            planRevision: task.planRevision,
          };

          if (
            !isStepApprovalValid(step, {
              taskId: task.taskId,
              planRevision: task.planRevision,
              nowMs: this.nowFn(),
            })
          ) {
            const payloadHash = computeCanonicalPayloadHash(
              step.toolName,
              step.target,
              step.args,
              strictBinding
            );
            const createdMs = this.nowFn();
            const expiresMs = createdMs + this.policy.approvalTimeoutMs;
            step.approvalPayloadHash = payloadHash;
            step.approvalPlanRevision = task.planRevision;
            step.approvalExpiresAtIso = new Date(expiresMs).toISOString();
            step.state = "Awaiting Approval";
            this.transitionStatus(task, "Awaiting Approval");

            const req: AutonomyApprovalRequest = {
              taskId: task.taskId,
              stepId: step.stepId,
              planRevision: task.planRevision,
              toolName: step.toolName,
              target: step.target,
              args: { ...step.args },
              reason: `Level 3 consequential tool '${step.toolName}' modifies user state and requires explicit confirmation.`,
              previewSummary: step.previewSummary,
              permission: policyRes.level,
              payloadHash,
              createdAtIso: new Date(createdMs).toISOString(),
              expiresAtIso: new Date(expiresMs).toISOString(),
            };

            const approvalPromise = this.waitForApproval(payloadHash, expiresMs, controller.signal);
            task.pendingApproval = req;
            this.emitUpdate(task);
            this.onApprovalRequested?.({ ...req, args: { ...req.args } });

            const { approved, expired } = await approvalPromise;
            task.pendingApproval = null;

            if (controller.signal.aborted) {
              return this.finishPausedOrCancelled(task, completedCount);
            }

            if (!approved) {
              step.state = expired ? "Failed" : "Cancelled";
              step.errorMessage = expired
                ? "Approval request expired before confirmation."
                : "User declined consequential action.";
              this.audit("autonomy_cancelled", `${task.taskId}: ${step.errorMessage}`);
              if (expired) {
                return completedCount > 0
                  ? this.finishPartiallyCompleted(task, completedCount, step.errorMessage)
                  : this.finishFailed(task, step.errorMessage, false);
              }
              return this.finishCancelled(
                task,
                completedCount,
                `Cancelled at step ${step.index} (${step.title}). No consequential change was made.`
              );
            }

            // Re-verify exact binding right before execution
            const freshHash = computeCanonicalPayloadHash(step.toolName, step.target, step.args, {
              taskId: task.taskId,
              stepId: step.stepId,
              planRevision: task.planRevision,
            });
            if (freshHash !== payloadHash) {
              step.state = "Failed";
              step.errorMessage = "Approval invalidated because target, arguments, or plan revision changed.";
              return this.finishFailed(task, step.errorMessage, completedCount > 0);
            }

            step.approvedHash = payloadHash;
          }
        }

        // Execute -> Observe -> Verify -> Controlled Recovery
        const toolDef = REGISTERED_TOOLS[step.toolName.toLowerCase()];
        const stepStartMs = this.nowFn();
        const maxRetriesAllowed = toolDef.idempotent
          ? Math.min(step.retryPolicy.maxRetries, this.policy.maxRetriesPerRecoverableStep)
          : step.retryPolicy.allowNonIdempotentRetry
          ? Math.min(step.retryPolicy.maxRetries, this.policy.maxRetriesPerRecoverableStep)
          : 0;
        const maxAttempts = 1 + Math.max(0, maxRetriesAllowed);

        const recoveryRecords: RecoveryAttemptRecord[] = [];
        let result: AutonomyToolResult | null = null;
        let verificationStatus: VerificationStatus = "Unknown";
        let verificationNote = "";
        let verificationSource: VerificationEvidenceSource = "unverified";
        let verifiedAtIso: string | undefined;

        for (let attempt = 1; attempt <= maxAttempts; attempt++) {
          if (controller.signal.aborted) {
            return this.finishPausedOrCancelled(task, completedCount);
          }

          step.attempts = attempt;
          step.state = attempt === 1 ? "Running" : "Recovering";
          this.transitionStatus(task, attempt === 1 ? "Running" : "Recovering");
          this.emitUpdate(task);

          const timeoutMs = Math.min(toolDef.defaultTimeoutMs, this.policy.maxToolDurationMs);
          result = await this.executeWithTimeout(step, timeoutMs, controller.signal);

          if (controller.signal.aborted) {
            return this.finishPausedOrCancelled(task, completedCount);
          }

          if (result.success) {
            step.state = "Verifying";
            this.transitionStatus(task, "Verifying");
            this.emitUpdate(task);

            const verified = await this.verifyStep(step, result, controller.signal);
            verificationStatus = verified.status;
            verificationNote = verified.note;
            verificationSource = verified.source;
            verifiedAtIso = new Date(this.nowFn()).toISOString();

            if (verificationStatus === "Failed") {
              result = {
                ...result,
                success: false,
                verificationStatus: "Failed",
                verificationNote,
                recoverable: toolDef.idempotent && attempt < maxAttempts,
                errorCode: "VERIFICATION_FAILED",
              };
            } else {
              break;
            }
          } else {
            verificationStatus = "Failed";
            verificationNote = result.output || "Tool execution failed.";
            verificationSource = "runtime_verifier";
            verifiedAtIso = new Date(this.nowFn()).toISOString();
          }

          // Decide whether controlled recovery is permitted
          const canRetryThisError =
            attempt < maxAttempts &&
            (result.errorCode === "TIMEOUT"
              ? step.retryPolicy.retryOnTimeout && toolDef.idempotent
              : Boolean(result.recoverable) && (toolDef.idempotent || step.retryPolicy.allowNonIdempotentRetry));

          if (!canRetryThisError) {
            break;
          }

          // Run controlled recovery strategy
          step.state = "Recovering";
          this.transitionStatus(task, "Recovering");
          this.emitUpdate(task);

          const strategy =
            result.errorCode === "APP_NOT_FOUND"
              ? "refresh_installed_app_index"
              : result.errorCode === "TIMEOUT"
              ? "cancel_and_retry_idempotent_step"
              : "bounded_retry_after_transient_error";

          const hookOk = this.recoveryHook ? await this.recoveryHook(step, result.errorCode) : true;
          recoveryRecords.push({
            attempt,
            reason: result.output || result.errorCode || "Transient error",
            strategy,
            succeeded: hookOk,
            timestampIso: new Date(this.nowFn()).toISOString(),
          });
        }

        const stepDurationMs = Math.max(0, this.nowFn() - stepStartMs);
        step.recoveryAttempts = recoveryRecords;

        const stepSucceeded = Boolean(result?.success) && verificationStatus !== "Failed";
        const resultRecord: StepExecutionResultRecord = {
          stepId: step.stepId,
          toolName: step.toolName,
          target: step.target,
          succeeded: stepSucceeded,
          actualOutput: result?.output ?? "No output returned.",
          verificationStatus,
          verificationNote: verificationNote || (stepSucceeded ? "Verified." : "Failed."),
          verificationSource,
          verifiedAtIso,
          modelClaimsExcluded: true,
          recoveryAttempts: recoveryRecords,
          durationMs: stepDurationMs,
          executedAtIso: new Date(this.nowFn()).toISOString(),
          errorCode: result?.errorCode,
        };
        task.stepResults.push(resultRecord);

        if (!stepSucceeded) {
          const err = resultRecord.verificationNote || resultRecord.actualOutput;
          step.state = "Failed";
          step.verificationStatus = "Failed";
          step.verificationSource = verificationSource;
          step.verifiedAtIso = verifiedAtIso;
          step.modelClaimsExcluded = true;
          step.errorMessage = err;
          this.audit("autonomy_failed", `${task.taskId}/${step.toolName}: ${err}`);

          if (step.optional) {
            failedOptionalCount += 1;
            this.emitUpdate(task);
            continue;
          }

          failedRequired = true;
          // If earlier steps already completed, mark dependent steps skipped and finish PartiallyCompleted or Failed honestly
          for (let j = i + 1; j < task.steps.length; j++) {
            const later = task.steps[j];
            if (later.dependencies.includes(step.stepId)) {
              later.state = "Skipped";
              later.errorMessage = `Skipped because prerequisite '${step.stepId}' failed.`;
            }
          }

          if (completedCount > 0) {
            return this.finishPartiallyCompleted(
              task,
              completedCount,
              `Partially completed (${completedCount}/${task.steps.length} steps). Stopped at step ${step.index} (${step.title}): ${err}`
            );
          }

          return this.finishFailed(
            task,
            `Failed at step ${step.index} (${step.title}): ${err}`,
            false
          );
        }

        step.state = "Completed";
        step.resultOutput = resultRecord.actualOutput;
        step.verificationStatus = verificationStatus;
        step.verificationNote = resultRecord.verificationNote;
        step.verificationSource = verificationSource;
        step.verifiedAtIso = verifiedAtIso;
        step.modelClaimsExcluded = true;
        executedStepIds.add(step.stepId);
        executedFingerprints.add(baseFingerprint);
        completedCount += 1;

        if (
          step.toolName === "inspect_downloads" &&
          i + 1 < task.steps.length &&
          task.steps[i + 1].toolName === "organize_downloads_move"
        ) {
          task.steps[i + 1].previewSummary = `${resultRecord.actualOutput} Approve moving loose files into category folders without overwriting?`;
        }

        this.audit(
          "autonomy_step",
          `${task.taskId}/${step.toolName} [${verificationStatus}]: ${resultRecord.actualOutput}`
        );
        this.emitUpdate(task);
      }

      if (!failedRequired && failedOptionalCount > 0) {
        return this.finishPartiallyCompleted(
          task,
          completedCount,
          `Partially completed ${completedCount}/${task.steps.length} step(s) for "${task.goal}" (${failedOptionalCount} optional step failed).`
        );
      }

      this.transitionStatus(task, "Completed");
      task.completedAtIso = new Date(this.nowFn()).toISOString();
      task.resumable = false;
      const unverifiedCount = task.steps.filter(
        (s) => s.state === "Completed" && s.verificationStatus === "Unknown"
      ).length;
      const verifySummary =
        unverifiedCount > 0
          ? ` (${unverifiedCount} step unverified)`
          : " (all required outcomes verified)";
      task.finalReport = `Completed ${completedCount}/${task.steps.length} step(s) for "${task.goal}"${verifySummary}.`;
      this.audit("autonomy_completed", `${task.taskId}: ${task.finalReport}`);
      this.recordHistory(task);
      this.emitUpdate(task);
      return cloneTask(task);
    } catch (err) {
      if (controller.signal.aborted) {
        return this.finishPausedOrCancelled(task, task.steps.filter((s) => s.state === "Completed").length);
      }
      const message = err instanceof Error ? err.message : String(err);
      this.audit("autonomy_error", `${task.taskId}: ${message}`);
      return this.finishFailed(
        task,
        `Task stopped with error: ${message}`,
        task.steps.some((s) => s.state === "Completed")
      );
    } finally {
      this.activeTaskCount = Math.max(0, this.activeTaskCount - 1);
      if (this.activeController === controller) {
        this.activeController = null;
      }
    }
  }

  /**
   * Mutates a pending step's target or args, bumps planRevision, and invalidates previous approvals.
   */
  mutatePendingStep(
    stepId: string,
    patch: { target?: string; args?: Record<string, string> }
  ): boolean {
    if (!this.currentTask) return false;
    const step = this.currentTask.steps.find((s) => s.stepId === stepId);
    if (!step) return false;
    if (patch.target !== undefined) step.target = patch.target;
    if (patch.args !== undefined) step.args = { ...step.args, ...patch.args };
    this.currentTask.planRevision += 1;
    step.approvedHash = undefined;
    step.approvalPayloadHash = undefined;
    step.approvalPlanRevision = undefined;
    this.emitUpdate(this.currentTask);
    return true;
  }

  respondToPendingApproval(approve: boolean, expectedPayloadHash?: string): boolean {
    if (!this.pendingApprovalResolver) return false;
    if (this.pendingApprovalExpiresMs > 0 && this.nowFn() > this.pendingApprovalExpiresMs) {
      const resolve = this.pendingApprovalResolver;
      this.pendingApprovalResolver = null;
      this.pendingApprovalHash = null;
      this.pendingApprovalExpiresMs = 0;
      resolve(false);
      return false;
    }
    if (expectedPayloadHash && expectedPayloadHash !== this.pendingApprovalHash) {
      return false;
    }
    const resolve = this.pendingApprovalResolver;
    this.pendingApprovalResolver = null;
    this.pendingApprovalHash = null;
    this.pendingApprovalExpiresMs = 0;
    resolve(approve);
    return true;
  }

  pauseActiveTask(): boolean {
    if (!this.activeController || !this.currentTask || isTerminalTaskStatus(this.currentTask.status)) {
      return false;
    }
    this.pauseRequested = true;
    const resolver = this.pendingApprovalResolver;
    this.pendingApprovalResolver = null;
    this.pendingApprovalHash = null;
    this.pendingApprovalExpiresMs = 0;
    if (resolver) resolver(false);

    this.activeController.abort();
    return true;
  }

  cancelActiveTask(): void {
    this.pauseRequested = false;
    const resolver = this.pendingApprovalResolver;
    this.pendingApprovalResolver = null;
    this.pendingApprovalHash = null;
    this.pendingApprovalExpiresMs = 0;
    if (resolver) resolver(false);

    if (this.activeController) {
      this.activeController.abort();
      this.activeController = null;
    }
  }

  private async executeWithTimeout(
    step: AutonomyPlanStep,
    timeoutMs: number,
    parentSignal: AbortSignal
  ): Promise<AutonomyToolResult> {
    const stepController = new AbortController();
    const onParentAbort = () => stepController.abort();
    parentSignal.addEventListener("abort", onParentAbort, { once: true });

    let timer: ReturnType<typeof setTimeout> | null = null;
    try {
      const timeoutPromise = new Promise<AutonomyToolResult>((resolve) => {
        timer = setTimeout(() => {
          stepController.abort();
          resolve({
            success: false,
            output: `Tool '${step.toolName}' timed out after ${timeoutMs}ms.`,
            recoverable: step.retryPolicy.retryOnTimeout,
            errorCode: "TIMEOUT",
          });
        }, timeoutMs);
      });

      const execPromise = this.executor(step, stepController.signal);
      return await Promise.race([execPromise, timeoutPromise]);
    } finally {
      if (timer) clearTimeout(timer);
      parentSignal.removeEventListener("abort", onParentAbort);
    }
  }

  private async verifyStep(
    step: AutonomyPlanStep,
    result: AutonomyToolResult,
    signal: AbortSignal
  ): Promise<{ status: VerificationStatus; note: string; source: VerificationEvidenceSource }> {
    if (this.verifier) {
      const v = await this.verifier(step, result, signal);
      return {
        status: v.status,
        note: v.note,
        source:
          v.status === "NotRequired"
            ? "not_required"
            : v.status === "Verified" || v.status === "Failed"
            ? "runtime_verifier"
            : "unverified",
      };
    }
    if (result.verificationStatus) {
      return {
        status: result.verificationStatus,
        note: result.verificationNote ?? "Verification status reported by runtime check.",
        source:
          result.verificationStatus === "NotRequired"
            ? "not_required"
            : result.verificationStatus === "Verified" || result.verificationStatus === "Failed"
            ? "runtime_verifier"
            : "unverified",
      };
    }
    if (result.verified === false) {
      return {
        status: "Failed",
        note: result.verificationNote ?? "Expected outcome verification failed.",
        source: "runtime_verifier",
      };
    }
    if (step.verificationStrategy === "None") {
      return {
        status: "NotRequired",
        note: result.verificationNote ?? "Verification not required for this action.",
        source: "not_required",
      };
    }
    const verified = result.verified === true || result.output.trim().length > 0;
    return {
      status: verified ? "Verified" : "Unknown",
      note: result.verificationNote ?? (verified ? "Runtime tool execution evidence verified." : "No runtime evidence observed."),
      source: verified ? "runtime_verifier" : "unverified",
    };
  }

  private waitForApproval(
    payloadHash: string,
    expiresMs: number,
    signal: AbortSignal
  ): Promise<{ approved: boolean; expired: boolean }> {
    return new Promise<{ approved: boolean; expired: boolean }>((resolve) => {
      if (signal.aborted) {
        resolve({ approved: false, expired: false });
        return;
      }

      const remainingMs = Math.max(1, expiresMs - this.nowFn());
      let expiryTimer: ReturnType<typeof setTimeout> | null = null;

      const cleanup = () => {
        if (expiryTimer) clearTimeout(expiryTimer);
        signal.removeEventListener("abort", onAbort);
      };

      const finish = (approved: boolean, expired: boolean) => {
        cleanup();
        resolve({ approved, expired });
      };

      const wrappedResolve = (approved: boolean) => {
        finish(approved, false);
      };

      const onAbort = () => {
        if (this.pendingApprovalResolver === wrappedResolve) {
          this.pendingApprovalResolver = null;
          this.pendingApprovalHash = null;
          this.pendingApprovalExpiresMs = 0;
        }
        finish(false, false);
      };

      expiryTimer = setTimeout(() => {
        if (this.pendingApprovalResolver === wrappedResolve) {
          this.pendingApprovalResolver = null;
          this.pendingApprovalHash = null;
          this.pendingApprovalExpiresMs = 0;
          finish(false, true);
        }
      }, remainingMs);

      this.pendingApprovalHash = payloadHash;
      this.pendingApprovalExpiresMs = expiresMs;
      this.pendingApprovalResolver = wrappedResolve;
      signal.addEventListener("abort", onAbort, { once: true });
    });
  }

  private transitionStatus(task: AutonomyTaskRecord, next: AutonomyTaskStatus): void {
    if (!canTransitionTaskStatus(task.status, next)) {
      throw new Error(`Invalid task state transition: ${task.status} -> ${next}`);
    }
    task.status = next;
  }

  private finishFailed(
    task: AutonomyTaskRecord,
    message: string,
    resumable: boolean
  ): AutonomyTaskRecord {
    task.pendingApproval = null;
    this.transitionStatus(task, "Failed");
    task.errorMessage = message;
    task.failureReason = message;
    task.finalReport = message;
    task.resumable = resumable;
    task.completedAtIso = new Date(this.nowFn()).toISOString();
    this.recordHistory(task);
    this.emitUpdate(task);
    return cloneTask(task);
  }

  private finishPartiallyCompleted(
    task: AutonomyTaskRecord,
    completedCount: number,
    message: string
  ): AutonomyTaskRecord {
    task.pendingApproval = null;
    this.transitionStatus(task, "PartiallyCompleted");
    task.failureReason = message;
    task.errorMessage = message;
    task.finalReport = message;
    task.resumable = completedCount < task.steps.length;
    task.completedAtIso = new Date(this.nowFn()).toISOString();
    this.audit("autonomy_partial", `${task.taskId}: ${message}`);
    this.recordHistory(task);
    this.emitUpdate(task);
    return cloneTask(task);
  }

  private finishPausedOrCancelled(
    task: AutonomyTaskRecord,
    completedCount: number,
    customReport?: string
  ): AutonomyTaskRecord {
    if (this.pauseRequested) {
      this.pauseRequested = false;
      return this.finishPaused(task, completedCount);
    }
    return this.finishCancelled(task, completedCount, customReport);
  }

  private finishPaused(
    task: AutonomyTaskRecord,
    completedCount: number
  ): AutonomyTaskRecord {
    for (const s of task.steps) {
      if (
        s.state === "Running" ||
        s.state === "Verifying" ||
        s.state === "Recovering" ||
        s.state === "Awaiting Approval"
      ) {
        s.state = "Paused";
        s.errorMessage = undefined;
      }
    }
    task.pendingApproval = null;
    this.transitionStatus(task, "Paused");
    task.resumable = true;
    task.completedAtIso = undefined;
    task.finalReport = `Task paused after ${completedCount}/${task.steps.length} completed step(s). Ready to inspect or resume.`;
    this.audit("autonomy_paused", `${task.taskId}: ${task.finalReport}`);
    this.recordHistory(task);
    this.emitUpdate(task);
    return cloneTask(task);
  }

  private finishCancelled(
    task: AutonomyTaskRecord,
    completedCount: number,
    customReport?: string
  ): AutonomyTaskRecord {
    for (const s of task.steps) {
      if (
        s.state === "Running" ||
        s.state === "Verifying" ||
        s.state === "Recovering" ||
        s.state === "Awaiting Approval" ||
        s.state === "Paused"
      ) {
        s.state = "Cancelled";
      }
    }
    task.pendingApproval = null;
    this.transitionStatus(task, "Cancelled");
    task.resumable = task.steps.some((s) => s.state !== "Completed");
    task.completedAtIso = new Date(this.nowFn()).toISOString();
    task.finalReport = customReport ?? `Task cancelled after ${completedCount} completed step(s).`;
    this.recordHistory(task);
    this.emitUpdate(task);
    return cloneTask(task);
  }

  private recordHistory(task: AutonomyTaskRecord): void {
    const sanitized = sanitizeTaskForPersistence(task);
    this.history = [sanitized, ...this.history.filter((t) => t.taskId !== sanitized.taskId)].slice(
      0,
      this.policy.maxHistoryEntries
    );
    this.persistHistory();
  }

  private persistHistory(): void {
    if (this.storage) {
      this.storage.save(this.history);
    }
  }

  private emitUpdate(task: AutonomyTaskRecord): void {
    this.onTaskUpdated?.(cloneTask(task));
  }

  private audit(category: string, summary: string): void {
    this.onAudit?.(category, redactAuditText(summary));
  }
}
