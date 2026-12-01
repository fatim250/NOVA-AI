import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import {
  DEFAULT_NOTCH_SETTINGS,
  GLASS_FINISH_PRESETS,
  VALID_GLASS_FINISHES,
  normalizeNotchSettings,
  resolveAutoGlassFinish,
} from "../src/utils/settingsStore";
import { NotificationService } from "../src/utils/notificationService";
import { downsampleTo16k, mergeTranscriptSegment } from "../src/utils/liveVoiceClient";
import { isProtectedSystemProcess, validateSandboxedFolder } from "../src/utils/sandboxEngine";
import { appendMemoryInteraction, MEMORY_WINDOW_SIZE } from "../src/utils/memoryBuffer";

test("settingsStore: defines all 4 required glass finishes with surface styles", () => {
  assert.deepEqual([...VALID_GLASS_FINISHES], [
    "FrostedDark",
    "CrystalAcrylic",
    "ObsidianMatte",
    "AuroraGlass",
  ]);
  for (const finish of VALID_GLASS_FINISHES) {
    const preset = GLASS_FINISH_PRESETS[finish];
    assert.ok(preset.capsuleSurfaceClass.includes("backdrop-blur"));
    assert.ok(preset.shortLabel.length > 0);
  }
});

test("settingsStore: normalizeNotchSettings recovers cleanly from invalid or corrupt input", () => {
  assert.deepEqual(normalizeNotchSettings(null), DEFAULT_NOTCH_SETTINGS);
  assert.deepEqual(normalizeNotchSettings("corrupt"), DEFAULT_NOTCH_SETTINGS);

  const sanitized = normalizeNotchSettings({
    glassFinish: "InvalidFinish",
    autoAurora: "nope",
    themeIndex: 99,
    notificationsEnabled: false,
    ttsMuted: true,
  });

  assert.equal(sanitized.glassFinish, "FrostedDark");
  assert.equal(sanitized.autoAurora, true);
  assert.equal(sanitized.themeIndex, 3);
  assert.equal(sanitized.notificationsEnabled, false);
  assert.equal(sanitized.ttsMuted, true);

  const valid = normalizeNotchSettings({
    glassFinish: "CrystalAcrylic",
    autoGlassFinish: false,
    autoAurora: false,
    themeIndex: 2,
    notificationsEnabled: true,
    ttsMuted: false,
  });
  assert.equal(valid.glassFinish, "CrystalAcrylic");
  assert.equal(valid.autoGlassFinish, false);
  assert.equal(valid.themeIndex, 2);
});

test("settingsStore: resolveAutoGlassFinish adapts automatically to window and OS appearance", () => {
  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext: "desktop",
    }).finish,
    "FrostedDark"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "light",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext: "desktop",
    }).finish,
    "CrystalAcrylic"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext: "app",
    }).finish,
    "CrystalAcrylic"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext: "media",
    }).finish,
    "AuroraGlass"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "light",
      prefersHighContrast: true,
      prefersReducedTransparency: false,
      windowContext: "media",
    }).finish,
    "ObsidianMatte"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: true,
      windowContext: "browser",
    }).finish,
    "ObsidianMatte"
  );

  assert.equal(
    resolveAutoGlassFinish({
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext: "locked",
    }).finish,
    "ObsidianMatte"
  );
});

test("NotificationService: FIFO queue, deduplication window, dismiss, and auto-collapse", () => {
  let fakeNow = 10_000;
  let scheduledCb: (() => void) | null = null;
  let scheduledMs = 0;
  let clearedCount = 0;

  const svc = new NotificationService({
    dedupeWindowMs: 8000,
    defaultDurationMs: 5000,
    nowFn: () => fakeNow,
    setTimerFn: (cb, ms) => {
      scheduledCb = cb;
      scheduledMs = ms;
      return 1 as unknown as ReturnType<typeof setTimeout>;
    },
    clearTimerFn: () => {
      clearedCount += 1;
      scheduledCb = null;
    },
  });

  // First notification activates immediately
  assert.equal(svc.enqueue({ title: "Build", body: "Succeeded", source: "CI" }), true);
  assert.equal(svc.getSnapshot().active?.title, "Build");
  assert.equal(svc.getSnapshot().queueCount, 0);
  assert.equal(scheduledMs, 5000);

  // Duplicate within 8s window is deduplicated
  fakeNow += 2000;
  assert.equal(svc.enqueue({ title: "Build", body: "Succeeded", source: "CI" }), false);
  assert.equal(svc.getSnapshot().queueCount, 0);

  // Distinct second notification queues cleanly
  assert.equal(svc.enqueue({ title: "Focus", body: "Session done", source: "Timer" }), true);
  assert.equal(svc.getSnapshot().active?.title, "Build");
  assert.equal(svc.getSnapshot().queueCount, 1);

  // Dismiss promotes next queued notification
  svc.dismissCurrent();
  assert.equal(svc.getSnapshot().active?.title, "Focus");
  assert.equal(svc.getSnapshot().queueCount, 0);
  assert.ok(clearedCount >= 1);

  // Auto-collapse timer clears active banner
  assert.ok(scheduledCb !== null);
  (scheduledCb as () => void)();
  assert.equal(svc.getSnapshot().active, null);

  // After dedupe window expires, identical notification is accepted again
  fakeNow += 9000;
  assert.equal(svc.enqueue({ title: "Build", body: "Succeeded", source: "CI" }), true);
  assert.equal(svc.getSnapshot().active?.title, "Build");

  // Disabling notifications clears active & blocks subsequent enqueues
  svc.setEnabled(false);
  assert.equal(svc.getSnapshot().active, null);
  assert.equal(svc.enqueue({ title: "Blocked", body: "Should not show" }), false);

  svc.dispose();
});

test("liveVoiceClient: downsamples 48kHz PCM to 16kHz and prevents duplicate transcript echoes", () => {
  const input16k = new Float32Array([0.1, 0.2, 0.3, 0.4]);
  assert.strictEqual(downsampleTo16k(input16k, 16000), input16k);

  const input48k = new Float32Array(480);
  input48k.fill(0.5);
  const downsampled = downsampleTo16k(input48k, 48000);
  assert.equal(downsampled.length, 160);
  assert.ok(Math.abs(downsampled[0] - 0.5) < 1e-6);

  // Deduplicates repeated "hello" packets and merges cumulative or incremental deltas cleanly
  assert.equal(mergeTranscriptSegment("", "Hello"), "Hello");
  assert.equal(mergeTranscriptSegment("Hello", "Hello"), "Hello");
  assert.equal(mergeTranscriptSegment("Hello", "hello"), "Hello");
  assert.equal(mergeTranscriptSegment("Hello", "Hello how are you?"), "Hello how are you?");
  assert.equal(mergeTranscriptSegment("Hello", " there"), "Hello there");
});

test("sandboxEngine & memoryBuffer: existing safety and 20-turn window invariants hold", () => {
  assert.equal(validateSandboxedFolder("Q4 Reports", "Desktop").allowed, true);
  assert.equal(validateSandboxedFolder("..\\Windows\\System32", "Desktop").allowed, false);
  assert.equal(validateSandboxedFolder("CON", "Documents").allowed, false);
  assert.equal(isProtectedSystemProcess("lsass.exe"), true);
  assert.equal(isProtectedSystemProcess("notepad.exe"), false);

  let entries: Parameters<typeof appendMemoryInteraction>[0] = [];
  let total = 0;
  for (let i = 0; i < MEMORY_WINDOW_SIZE + 5; i++) {
    const res = appendMemoryInteraction(
      entries,
      {
        timestamp: "12:00:00",
        userInput: `Turn ${i}`,
        action: "general_qa",
        assistantReply: "ok",
        outcome: "answered",
      },
      total
    );
    entries = res.entries;
    total = res.totalRecorded;
  }
  assert.equal(entries.length, MEMORY_WINDOW_SIZE);
  assert.equal(total, MEMORY_WINDOW_SIZE + 5);
});

test("WindowsNotchPro native package: synced files exist, stay zero-NuGet, and export blur/media/settings/notifications", () => {
  const root = path.resolve(process.cwd(), "WindowsNotchPro");
  const requiredFiles = [
    "WindowsNotchPro.csproj",
    "App.xaml.cs",
    "MainWindow.xaml",
    "MainWindow.xaml.cs",
    "native/notch_native.h",
    "native/notch_native.c",
    "Services/NativeInterop.cs",
    "Services/SettingsStore.cs",
    "Services/BlurHelper.cs",
    "Services/MediaController.cs",
    "Services/NotificationService.cs",
    "Services/CommandParser.cs",
    "Services/CompanionServer.cs",
  ];

  for (const rel of requiredFiles) {
    const full = path.join(root, rel);
    assert.equal(fs.existsSync(full), true, `Missing synced native file: ${rel}`);
  }

  const csproj = fs.readFileSync(path.join(root, "WindowsNotchPro.csproj"), "utf8");
  assert.equal(csproj.includes("<PackageReference"), false, "Native .csproj must remain zero-NuGet");

  const appCs = fs.readFileSync(path.join(root, "App.xaml.cs"), "utf8");
  assert.ok(appCs.includes("RenderOptions.ProcessRenderMode = RenderMode.Default"));

  const nativeC = fs.readFileSync(path.join(root, "native/notch_native.c"), "utf8");
  assert.ok(nativeC.includes("notch_set_window_backdrop"));
  assert.ok(nativeC.includes("notch_set_window_accent_blur"));
  assert.ok(nativeC.includes("notch_media_send_key"));

  const blurCs = fs.readFileSync(path.join(root, "Services/BlurHelper.cs"), "utf8");
  assert.ok(blurCs.includes("SystemParameters.IsRemoteSession"));
  assert.ok(blurCs.includes("ResolveFinishForWindowsAppearance"));
  assert.ok(blurCs.includes("AppsUseLightTheme"));
  assert.ok(blurCs.includes("EnableTransparency"));
  assert.ok(blurCs.includes("GlassFinish.FrostedDark"));
  assert.ok(blurCs.includes("GlassFinish.CrystalAcrylic"));
  assert.ok(blurCs.includes("GlassFinish.ObsidianMatte"));
  assert.ok(blurCs.includes("GlassFinish.AuroraGlass"));

  const mainCs = fs.readFileSync(path.join(root, "MainWindow.xaml.cs"), "utf8");
  assert.ok(mainCs.includes("SyncGlassFinishToWindowsAppearance"));
  assert.ok(mainCs.includes("SystemEvents.UserPreferenceChanged"));
});
