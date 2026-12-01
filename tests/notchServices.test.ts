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
import { buildQuickScheduleMs, parseNaturalLanguageTodo } from "../src/utils/todoParser";
import { ClapSequenceClassifier } from "../src/utils/clapDetector";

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

test("v3.4.3 release metadata: WindowsNotch v3.4.3 workflow, Control tab UI parity, Voice Live, Auto Captions, and release notes", () => {
  const repoRoot = process.cwd();
  const winRoot = path.join(repoRoot, "WindowsNotch");

  const pkg = JSON.parse(fs.readFileSync(path.join(repoRoot, "package.json"), "utf8"));
  assert.equal(pkg.version, "3.4.3");

  const csproj = fs.readFileSync(path.join(winRoot, "WindowsNotch.csproj"), "utf8");
  assert.ok(csproj.includes("<Version>3.4.3</Version>"));
  assert.ok(csproj.includes("<AssemblyVersion>3.4.3.0</AssemblyVersion>"));
  assert.ok(csproj.includes("<FileVersion>3.4.3.0</FileVersion>"));
  assert.ok(csproj.includes("<ApplicationIcon>icon.ico</ApplicationIcon>"));
  assert.equal(csproj.includes("<PackageReference"), false, "WindowsNotch.csproj must stay zero-NuGet");

  const manifest = fs.readFileSync(path.join(winRoot, "app.manifest"), "utf8");
  assert.ok(manifest.includes('version="3.4.3.0"'));

  const workflow = fs.readFileSync(path.join(repoRoot, ".github/workflows/build-windows-release.yml"), "utf8");
  assert.ok(workflow.includes("WindowsNotch-v3.4.3-win-x64"));
  assert.ok(workflow.includes("RELEASE_TAG: v3.4.3"));
  assert.ok(workflow.includes("RELEASE_NOTES_v3.4.3.md"));
  assert.ok(workflow.includes("WindowsNotch\\WindowsNotch.csproj"));

  // Regression guard: never apply DWMWA_SYSTEMBACKDROP_TYPE to an AllowsTransparency=True layered WPF window
  const mainCs = fs.readFileSync(path.join(winRoot, "MainWindow.xaml.cs"), "utf8");
  assert.equal(mainCs.includes("Win32Native.EnableSmokedGlassBlur"), false);
  assert.equal(mainCs.includes("Win32Native.EnableRoundedCorners"), false);
  assert.ok(mainCs.includes("SyncWindowBounds()"));

  // Verify Voice Live (WinRT SpeechRecognizer + COM SAPI.SpVoice) and Auto-ON Live Captions & Synced Lyrics
  const coreCs = fs.readFileSync(path.join(winRoot, "Services/CoreServices.cs"), "utf8");
  assert.ok(coreCs.includes("public bool LiveCaptionsEnabled { get; set; } = true;"));
  assert.ok(coreCs.includes("using Windows.Media.SpeechRecognition;"));
  assert.ok(coreCs.includes('Type.GetTypeFromProgID("SAPI.SpVoice")'));
  assert.ok(coreCs.includes("lrclib.net/api/search"));
  assert.ok(coreCs.includes("timeline.LastUpdatedTime"));

  // Verify 1:1 Preview Control Tab UI parity + Voice Live + Auto Captions controls
  const mainXaml = fs.readFileSync(path.join(winRoot, "MainWindow.xaml"), "utf8");
  assert.ok(mainXaml.includes('x:Name="VoiceLiveBtn"'));
  assert.ok(mainXaml.includes('x:Name="MediaCaptionsBtn"'));
  assert.ok(mainXaml.includes('x:Name="WinCaptionsBtn"'));
  assert.ok(mainXaml.includes('x:Name="ControlBatteryText"'));
  assert.ok(mainXaml.includes('x:Name="BrightnessSlider"'));
  assert.ok(mainXaml.includes('x:Name="TileStartWithWindows"'));
  assert.ok(mainXaml.includes('x:Name="TileAutoUpdates"'));
  assert.ok(mainXaml.includes('x:Name="CameraCalibrationPanel"'));
  assert.ok(mainXaml.includes('x:Name="ClapSensorBar"'));

  const icoPath = path.join(winRoot, "icon.ico");
  assert.equal(fs.existsSync(icoPath), true, "WindowsNotch/icon.ico must exist");
  const icoBuf = fs.readFileSync(icoPath);
  assert.equal(icoBuf.readUInt16LE(0), 0);
  assert.equal(icoBuf.readUInt16LE(2), 1);
  assert.ok(icoBuf.readUInt16LE(4) >= 3);

  // Ensure legacy WindowsNotchPro still has no duplicate NotchSettings CS0101
  const proServicesDir = path.join(repoRoot, "WindowsNotchPro", "Services");
  let notchSettingsCount = 0;
  for (const file of fs.readdirSync(proServicesDir)) {
    if (!file.endsWith(".cs")) continue;
    const content = fs.readFileSync(path.join(proServicesDir, file), "utf8");
    const matches = content.match(/\bclass\s+NotchSettings\b/g);
    if (matches) notchSettingsCount += matches.length;
  }
  assert.equal(notchSettingsCount, 1, "NotchSettings must be defined exactly once");

  assert.equal(
    fs.existsSync(path.join(repoRoot, "RELEASE_NOTES_v3.4.3.md")),
    true,
    "RELEASE_NOTES_v3.4.3.md must exist at repository root"
  );
});

test("todoParser: parses natural-language dates, relative times, and quick presets", () => {
  const fixedNow = new Date(2026, 11, 1, 10, 0, 0, 0).getTime();

  const callMom = parseNaturalLanguageTodo("call mom at 5pm", fixedNow);
  assert.equal(callMom.title, "call mom");
  assert.ok(callMom.dueAtMs !== null);
  assert.equal(new Date(callMom.dueAtMs!).getHours(), 17);

  const stretch = parseNaturalLanguageTodo("stretch shoulders in 15m", fixedNow);
  assert.equal(stretch.title, "stretch shoulders");
  assert.equal(stretch.dueAtMs, fixedNow + 15 * 60 * 1000);
  assert.equal(stretch.dueLabel, "In 15 min");

  const tomorrowMeeting = parseNaturalLanguageTodo("review PR tomorrow at 9:30am", fixedNow);
  assert.equal(tomorrowMeeting.title, "review PR");
  assert.ok(tomorrowMeeting.dueAtMs !== null);
  const d = new Date(tomorrowMeeting.dueAtMs!);
  assert.equal(d.getDate(), 2);
  assert.equal(d.getHours(), 9);
  assert.equal(d.getMinutes(), 30);

  const quick1h = buildQuickScheduleMs("1h", fixedNow);
  assert.equal(quick1h.dueAtMs, fixedNow + 3600 * 1000);
});

test("clapDetector: classifies 2 claps, 3 claps, rejects echoes/applause, and honors suppression", () => {
  const classifier = new ClapSequenceClassifier();

  // Two distinct claps -> double_clap
  classifier.recordImpulse(1000, false);
  classifier.recordImpulse(1080, false); // <130ms echo ignored
  classifier.recordImpulse(1320, false);
  assert.equal(classifier.evaluate(1500), null); // Still inside settle window
  assert.equal(classifier.evaluate(2100), "double_clap");

  // Three distinct claps -> triple_clap
  classifier.recordImpulse(3000, false);
  classifier.recordImpulse(3260, false);
  classifier.recordImpulse(3520, false);
  assert.equal(classifier.evaluate(4300), "triple_clap");

  // Four rapid impulses (applause) -> rejected
  classifier.recordImpulse(5000, false);
  classifier.recordImpulse(5220, false);
  classifier.recordImpulse(5440, false);
  classifier.recordImpulse(5660, false);
  assert.equal(classifier.evaluate(6500), null);

  // Suppressed during music/lock -> resets buffer
  classifier.recordImpulse(7000, false);
  assert.equal(classifier.recordImpulse(7250, true), 0);
  assert.equal(classifier.evaluate(8100), null);
});

test("WindowsNotch v3.4.0: native WPF 9-tab UI, XAML StaticResources, every event handler, MIT LICENSE, and docs match", () => {
  const repoRoot = process.cwd();
  const wpfRoot = path.join(repoRoot, "WindowsNotch");
  const expectedFiles = [
    "WindowsNotch.csproj",
    "app.manifest",
    "icon.ico",
    "App.xaml",
    "App.xaml.cs",
    "MainWindow.xaml",
    "MainWindow.xaml.cs",
    "MainWindow.JangoGpu.cs",
    "MainWindow.Tabs.cs",
    "MainWindow.VoiceAndActions.cs",
    "Services/CoreServices.cs",
  ];
  for (const rel of expectedFiles) {
    assert.equal(
      fs.existsSync(path.join(wpfRoot, rel)),
      true,
      `Missing WindowsNotch file: ${rel}`
    );
  }

  const appCs = fs.readFileSync(path.join(wpfRoot, "App.xaml.cs"), "utf8");
  assert.ok(appCs.includes("RenderOptions.ProcessRenderMode = RenderMode.Default"));
  assert.ok(appCs.includes("SingleInstanceMutexName"));

  // Combine all MainWindow partial classes to verify every single XAML event handler exists!
  const allCodeBehind = [
    "MainWindow.xaml.cs",
    "MainWindow.JangoGpu.cs",
    "MainWindow.Tabs.cs",
    "MainWindow.VoiceAndActions.cs",
  ]
    .map((f) => fs.readFileSync(path.join(wpfRoot, f), "utf8"))
    .join("\n");

  assert.ok(allCodeBehind.includes("InitializeComponent()"));

  const appXaml = fs.readFileSync(path.join(wpfRoot, "App.xaml"), "utf8");
  const mainXaml = fs.readFileSync(path.join(wpfRoot, "MainWindow.xaml"), "utf8");

  // 1. Verify every StaticResource in MainWindow.xaml AND App.xaml exists in App.xaml
  const definedKeys = new Set([...appXaml.matchAll(/x:Key="([^"]+)"/g)].map((m) => m[1]));
  const usedKeys = new Set([
    ...[...mainXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()),
    ...[...appXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()),
  ]);
  for (const key of usedKeys) {
    assert.equal(definedKeys.has(key), true, `Missing StaticResource key in WindowsNotch/App.xaml: ${key}`);
  }

  // 2. Verify EVERY event handler bound in MainWindow.xaml is implemented in MainWindow.*.cs
  const eventAttrRegex = /\b(?:Click|KeyDown|ValueChanged|Drop|DragOver|MouseEnter|MouseLeave|MouseLeftButtonUp|MouseLeftButtonDown)="([A-Za-z0-9_]+)"/g;
  const boundHandlers = new Set([...mainXaml.matchAll(eventAttrRegex)].map((m) => m[1]));
  assert.ok(boundHandlers.size >= 20, "Expected full set of 9-tab XAML event handlers");
  for (const handler of boundHandlers) {
    const methodRegex = new RegExp(`\\bvoid\\s+${handler}\\s*\\(`);
    assert.equal(
      methodRegex.test(allCodeBehind),
      true,
      `Missing C# event handler method for MainWindow.xaml binding: ${handler}`
    );
  }

  // 3. Verify all 9 tabs exist in MainWindow.xaml
  for (const tabTag of ["Media", "Apps", "Shelf", "Control", "Chats", "Search", "Activity", "Alerts", "Todo"]) {
    assert.ok(mainXaml.includes(`Tag="${tabTag}"`), `Missing tab button for ${tabTag}`);
  }

  assert.equal(fs.existsSync(path.join(repoRoot, "LICENSE")), true);
  assert.ok(fs.readFileSync(path.join(repoRoot, "LICENSE"), "utf8").includes("MIT License"));
  assert.equal(fs.existsSync(path.join(repoRoot, "WINDOWS_NOTCH_GUIDE.md")), true);
});


