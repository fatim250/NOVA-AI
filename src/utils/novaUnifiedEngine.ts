export interface UnifiedModuleDescriptor {
  id: string;
  name: string;
  description: string;
  category: "Core" | "Assistant" | "Intelligence" | "Productivity" | "Utilities" | "Experience" | "Connectivity";
  isCore: boolean;
  defaultEnabled: boolean;
  requiredPermissions: string[];
  dependencies: string[];
  originEdition: "Shared Core" | "Both" | "WindowsNotch" | "WindowsNotchPro";
}

export interface UnifiedModuleState extends UnifiedModuleDescriptor {
  enabled: boolean;
  status: "enabled" | "disabled" | "dependency_missing";
}

export const NOVA_UNIFIED_PRODUCT_ID = "NOVA";
export const NOVA_UNIFIED_EXECUTABLE = "NOVA.exe";
export const NOVA_UNIFIED_DATA_DIR = "%LocalAppData%\\NOVA";
export const NOVA_UNIFIED_MUTEX = "Local\\NOVA_Unified_SingleInstance";
export const NOVA_UNIFIED_STARTUP_KEY = "NOVA_Desktop";

export const UNIFIED_MODULE_CATALOG: UnifiedModuleDescriptor[] = [
  {
    id: "ai_orchestrator",
    name: "AI Orchestration",
    description: "Core reasoning, multi-provider routing, and response planning.",
    category: "Core",
    isCore: true,
    defaultEnabled: true,
    requiredPermissions: ["network.ai_provider"],
    dependencies: [],
    originEdition: "Shared Core",
  },
  {
    id: "permissions_vault",
    name: "Permissions & Privacy Vault",
    description: "Central L1/L2/L3 payload-hash approval gate and DPAPI credential vault.",
    category: "Core",
    isCore: true,
    defaultEnabled: true,
    requiredPermissions: ["security.dpapi"],
    dependencies: [],
    originEdition: "Shared Core",
  },
  {
    id: "voice",
    name: "Voice & Live Audio",
    description: "Gemini Live bidirectional audio and wake-word pipeline.",
    category: "Assistant",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["audio.microphone", "network.ai_provider"],
    dependencies: ["ai_orchestrator"],
    originEdition: "Both",
  },
  {
    id: "context_awareness",
    name: "Context Intelligence",
    description: "Active window metadata and ephemeral screen awareness under privacy mode.",
    category: "Intelligence",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["desktop.active_window"],
    dependencies: ["permissions_vault"],
    originEdition: "Both",
  },
  {
    id: "memory",
    name: "Memory & History",
    description: "Searchable approved memory, talk history, and verified activity log.",
    category: "Intelligence",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["storage.local_data"],
    dependencies: ["permissions_vault"],
    originEdition: "Both",
  },
  {
    id: "messaging",
    name: "Messaging Intelligence",
    description: "Contacts, confirmation-gated drafts, and reply assistance.",
    category: "Productivity",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["messaging.drafts"],
    dependencies: ["ai_orchestrator", "permissions_vault"],
    originEdition: "Both",
  },
  {
    id: "clipboard",
    name: "Clipboard Manager",
    description: "Local searchable clipboard history with sensitive-item guard.",
    category: "Utilities",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["desktop.clipboard"],
    dependencies: [],
    originEdition: "WindowsNotchPro",
  },
  {
    id: "file_shelf",
    name: "File Shelf",
    description: "Drag-and-drop staging shelf for quick file sharing.",
    category: "Utilities",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["storage.user_files"],
    dependencies: [],
    originEdition: "WindowsNotchPro",
  },
  {
    id: "media",
    name: "Media Controls",
    description: "WinRT SMTC session controls, metadata, and synced lyrics.",
    category: "Utilities",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["desktop.media_session"],
    dependencies: [],
    originEdition: "Both",
  },
  {
    id: "developer_intelligence",
    name: "Developer Intelligence",
    description: "Safe workspace checks, build awareness, and project insights.",
    category: "Productivity",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["storage.user_files"],
    dependencies: ["ai_orchestrator"],
    originEdition: "Both",
  },
  {
    id: "weather",
    name: "Weather & Ambient Scene",
    description: "Keyless GeoJS/Open-Meteo weather, sun/moon position, and ambient theme.",
    category: "Experience",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["network.weather_api"],
    dependencies: [],
    originEdition: "WindowsNotch",
  },
  {
    id: "writing_assistant",
    name: "Writing & Document Writer",
    description: "Inline typo fixes, tone rewrites, and safe OOXML .docx generation.",
    category: "Productivity",
    isCore: false,
    defaultEnabled: true,
    requiredPermissions: ["storage.user_files"],
    dependencies: ["ai_orchestrator"],
    originEdition: "WindowsNotch",
  },
  {
    id: "phone_link",
    name: "Android Companion Link",
    description: "LAN pairing (nova-companion-v2) with 5-attempt lockout and 25 MB limit.",
    category: "Connectivity",
    isCore: false,
    defaultEnabled: false,
    requiredPermissions: ["network.local_lan"],
    dependencies: ["permissions_vault"],
    originEdition: "WindowsNotch",
  },
  {
    id: "screen_watcher",
    name: "Ephemeral Screen Watcher",
    description: "User-authorized single-window watcher that never stores screenshots on disk.",
    category: "Intelligence",
    isCore: false,
    defaultEnabled: false,
    requiredPermissions: ["desktop.screen_capture"],
    dependencies: ["context_awareness", "permissions_vault"],
    originEdition: "WindowsNotch",
  },
];

export function createInitialUnifiedModuleStates(): UnifiedModuleState[] {
  return UNIFIED_MODULE_CATALOG.map((desc) => ({
    ...desc,
    enabled: desc.isCore || desc.defaultEnabled,
    status: desc.isCore || desc.defaultEnabled ? "enabled" : "disabled",
  }));
}

export function toggleUnifiedModule(
  states: UnifiedModuleState[],
  moduleId: string,
  nextEnabled: boolean
): { ok: boolean; message: string; states: UnifiedModuleState[] } {
  const target = states.find((m) => m.id === moduleId);
  if (!target) {
    return { ok: false, message: `Module '${moduleId}' is not registered.`, states };
  }

  if (!nextEnabled) {
    if (target.isCore) {
      return { ok: false, message: `${target.name} is a core module and cannot be disabled.`, states };
    }
    const activeDependents = states.filter(
      (m) => m.enabled && m.id !== moduleId && m.dependencies.includes(moduleId)
    );
    if (activeDependents.length > 0) {
      return {
        ok: false,
        message: `Disable dependent module(s) first: ${activeDependents.map((d) => d.id).join(", ")}.`,
        states,
      };
    }
    const updated = states.map((m) =>
      m.id === moduleId ? { ...m, enabled: false, status: "disabled" as const } : m
    );
    return { ok: true, message: `Disabled ${target.name}.`, states: updated };
  }

  for (const depId of target.dependencies) {
    const dep = states.find((m) => m.id === depId);
    if (!dep || !dep.enabled) {
      return {
        ok: false,
        message: `Cannot enable ${target.name}: requires enabled module '${depId}'.`,
        states,
      };
    }
  }

  const updated = states.map((m) =>
    m.id === moduleId ? { ...m, enabled: true, status: "enabled" as const } : m
  );
  return { ok: true, message: `Enabled ${target.name}.`, states: updated };
}
