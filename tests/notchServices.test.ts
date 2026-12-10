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
import { createAndDownloadSafeDocument } from "../src/utils/documentWriter";
import {
  computeMoonPhase,
  computeSunPosition,
  isDecemberMonth,
  mapWmoWeatherCode,
} from "../src/utils/weatherAndChristmas";
import {
  ChatSendGateMachine,
  appendAuditEntry,
  buildSafeBrowserLaunchArgs,
  cleanDictationText,
  detectInlineTypos,
  findLatestUndoableEntry,
  getContextActionsForApp,
  markAuditEntryUndone,
  parseChromeLocalStateProfiles,
  parseCopilotCommand,
  parseMultiStepActionPlan,
  resolveChromeProfileFromLocalState,
  sanitizeBrowserProfileName,
  validateSafeHttpsUrl,
} from "../src/utils/writingAndCopilot";
import {
  MemoryTaskStore,
  NovaAutonomyEngine,
  REGISTERED_TOOLS,
  buildAutonomousPlan,
  canPlanAutonomousWorkflow,
  canTransitionTaskStatus,
  computeCanonicalPayloadHash,
  evaluateToolPermission,
  isStepApprovalValid,
  isTerminalTaskStatus,
  redactAuditText,
  validateExecutionPlan,
  validateToolArguments,
} from "../src/utils/novaAutonomyEngine";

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

test("v3.9.0 release metadata: WindowsNotch v3.9.0 workflow, SafeAppManager, Chrome Local State profiles, CDP/Vision DM Copilot & release notes", () => {
  const repoRoot = process.cwd();
  const winRoot = path.join(repoRoot, "WindowsNotch");

  const pkg = JSON.parse(fs.readFileSync(path.join(repoRoot, "package.json"), "utf8"));
  assert.equal(pkg.version, "3.9.0");

  const csproj = fs.readFileSync(path.join(winRoot, "WindowsNotch.csproj"), "utf8");
  assert.ok(csproj.includes("<Version>3.9.0</Version>"));
  assert.ok(csproj.includes("<AssemblyVersion>3.9.0.0</AssemblyVersion>"));
  assert.ok(csproj.includes("<FileVersion>3.9.0.0</FileVersion>"));
  assert.ok(csproj.includes("<ApplicationIcon>icon.ico</ApplicationIcon>"));
  assert.equal(csproj.includes("<PackageReference"), false, "WindowsNotch.csproj must stay zero-NuGet");

  const manifest = fs.readFileSync(path.join(winRoot, "app.manifest"), "utf8");
  assert.ok(manifest.includes('version="3.9.0.0"'));

  const workflow = fs.readFileSync(path.join(repoRoot, ".github/workflows/build-windows-release.yml"), "utf8");
  assert.ok(workflow.includes("WindowsNotch-v3.9.0-win-x64"));
  assert.ok(workflow.includes("RELEASE_TAG: v3.9.0"));
  assert.ok(workflow.includes("RELEASE_NOTES_v3.9.0.md"));
  assert.ok(workflow.includes("softprops/action-gh-release@v2"));
  assert.ok(workflow.includes("make_latest: true"));
  assert.ok(workflow.includes("WindowsNotch\\WindowsNotch.csproj"));

  // Regression guard: never apply DWMWA_SYSTEMBACKDROP_TYPE to an AllowsTransparency=True layered WPF window
  const mainCs = fs.readFileSync(path.join(winRoot, "MainWindow.xaml.cs"), "utf8");
  assert.equal(mainCs.includes("Win32Native.EnableSmokedGlassBlur"), false);
  assert.equal(mainCs.includes("Win32Native.EnableRoundedCorners"), false);
  assert.ok(mainCs.includes("SyncWindowBounds()"));

  // Verify modular SettingsStore, BlurHelper, MediaController, NotificationService, and CoreServices
  const settingsCs = fs.readFileSync(path.join(winRoot, "Services/SettingsStore.cs"), "utf8");
  assert.ok(settingsCs.includes("public bool LiveCaptionsEnabled { get; set; } = true;"));
  for (const finish of ["FrostedDark", "CrystalAcrylic", "ObsidianMatte", "AuroraGlass"]) {
    assert.ok(settingsCs.includes(finish), `Missing GlassFinish value in SettingsStore.cs: ${finish}`);
  }
  assert.ok(settingsCs.includes("CompanionRoaming"));
  assert.ok(settingsCs.includes("CompanionLeft"));
  assert.ok(settingsCs.includes("CompanionTop"));

  const blurCs = fs.readFileSync(path.join(winRoot, "Services/BlurHelper.cs"), "utf8");
  assert.ok(blurCs.includes("SystemParameters.IsRemoteSession"));
  assert.ok(blurCs.includes("EnableTransparency"));
  assert.equal(blurCs.includes("DwmSetWindowAttribute"), false, "BlurHelper must not paint opaque DWM backdrops on layered windows");

  const mediaCs = fs.readFileSync(path.join(winRoot, "Services/MediaController.cs"), "utf8");
  assert.ok(mediaCs.includes("lrclib.net/api/search"));
  assert.ok(mediaCs.includes("timeline.LastUpdatedTime"));
  assert.ok(mediaCs.includes("AlbumArt"));
  assert.ok(mediaCs.includes("ParseArtistAndTrack(rawTitle ?? string.Empty, rawArtist ?? string.Empty)"));

  const coreCs = fs.readFileSync(path.join(winRoot, "Services/CoreServices.cs"), "utf8");
  assert.ok(coreCs.includes("using Windows.Media.SpeechRecognition;"));
  assert.ok(coreCs.includes('Type.GetTypeFromProgID("SAPI.SpVoice")'));
  assert.ok(coreCs.includes("TrySelectPreferredSapiVoice"));
  assert.ok(coreCs.includes("TryStartOfflineSpeechWorkerAsync"));
  assert.ok(coreCs.includes("System.Speech.Recognition.SpeechRecognitionEngine"));
  assert.equal(coreCs.includes("ToggleWindowsVoiceTyping"), false, "Win+H Windows Voice Typing must not exist in CoreServices.cs");

  const tabsCs = fs.readFileSync(path.join(winRoot, "MainWindow.Tabs.cs"), "utf8");
  assert.equal(tabsCs.includes("ToggleWindowsVoiceTyping"), false, "VoiceLive_Click must never trigger Win+H Windows Voice Typing");
  assert.equal(tabsCs.includes("_mediaController.NextTrack("), false, "Use _mediaController.NextAsync()");
  assert.equal(tabsCs.includes("_mediaController.PreviousTrack("), false, "Use _mediaController.PreviousAsync()");
  assert.equal(tabsCs.includes("_mediaController.TogglePlayPause("), false, "Use _mediaController.TogglePlayPauseAsync()");
  assert.equal(tabsCs.includes("Todos.Insert(0, parsed)"), false, "Convert ParsedTodo to TodoItemRecord before inserting into Todos");
  assert.ok(tabsCs.includes("void SpeakBriefing_Click("), "SpeakBriefing_Click must exist for mic-free Notch speech");
  assert.ok(tabsCs.includes("void SpeakLiveBriefing("), "SpeakLiveBriefing must exist for mic-free Notch speech");

  // Verify ZERO duplicate type declarations across WindowsNotch/Services/*.cs (prevents CS0101)
  const servicesDir = path.join(winRoot, "Services");
  const seenTypes = new Map<string, string>();
  for (const file of fs.readdirSync(servicesDir)) {
    if (!file.endsWith(".cs")) continue;
    const src = fs.readFileSync(path.join(servicesDir, file), "utf8");
    for (const m of src.matchAll(/\bpublic\s+(?:sealed\s+|static\s+)?(?:class|enum|record)\s+([A-Za-z0-9_]+)/g)) {
      const typeName = m[1];
      assert.equal(
        seenTypes.has(typeName),
        false,
        `Duplicate type '${typeName}' in ${file} and ${seenTypes.get(typeName)}`
      );
      seenTypes.set(typeName, file);
    }
  }

  // Verify exact Dynamic Island pill, 5-bar EQ, karaoke lyrics, HUDs, droplet stack & Control UI
  const mainXaml = fs.readFileSync(path.join(winRoot, "MainWindow.xaml"), "utf8");
  for (const name of [
    "NotchShell",
    "PillAlbumArtImage",
    "EqBar1",
    "EqBar5",
    "PillLyricSungRun",
    "PillLyricRestRun",
    "HudVolumeGrid",
    "HudWifiGrid",
    "HudPowerGrid",
    "HudUsbGrid",
    "DropletViewAllBtn",
    "DropletDoneBtn",
    "DropletSnoozeBtn",
    "DropletStackBorder",
    "DropletStackClearBtn",
    "DropletShowLessBtn",
    "RoamCompanionBtn",
    "HeaderVoiceMicBtn",
    "VoiceSetupPanel",
    "GeminiApiKeyInput",
    "VoiceKoreBtn",
    "VoicePuckBtn",
    "VoiceAoedeBtn",
    "VoiceCharonBtn",
    "TestClap4Btn",
    "SpeakBriefingBtn",
    "VoiceLiveBtn",
    "MediaCaptionsBtn",
    "WinCaptionsBtn",
    "ControlBatteryText",
    "BrightnessSlider",
    "TileStartWithWindows",
    "TileAutoUpdates",
    "TilePhoneLink",
    "TileWatchScreen",
    "PhoneSetupPanel",
    "WakeWordToggleBtn",
    "ProactiveChatToggleBtn",
    "TodoTalkToggleBtn",
    "ForgetMemoryBtn",
    "InstagramTokenInput",
    "SaveInstagramTokenBtn",
    "ClearInstagramTokenBtn",
    "ProfileMemorySummaryText",
    "CameraCalibrationPanel",
    "ClapSensorBar",
  ]) {
    assert.ok(mainXaml.includes(`x:Name="${name}"`), `Missing x:Name="${name}" in MainWindow.xaml`);
  }
  assert.ok(mainXaml.includes('CornerRadius="22"'), "Pill must use CornerRadius=\"22\"");

  const geminiLiveCs = fs.readFileSync(path.join(winRoot, "Services/GeminiLiveService.cs"), "utf8");
  assert.ok(geminiLiveCs.includes("CryptProtectData"));
  assert.ok(geminiLiveCs.includes("CryptUnprotectData"));
  assert.ok(geminiLiveCs.includes("models/gemini-3.8-live"));
  assert.ok(geminiLiveCs.includes('"Kore"'));
  assert.ok(geminiLiveCs.includes('"Puck"'));
  assert.ok(geminiLiveCs.includes('"Aoede"'));
  assert.ok(geminiLiveCs.includes('"Charon"'));
  assert.ok(geminiLiveCs.includes("SilenceTimeoutSeconds = 60"));
  assert.ok(geminiLiveCs.includes("MusicSilenceTimeoutSeconds = 900"));
  assert.ok(geminiLiveCs.includes("SeamlessReconnectAsync"));
  assert.ok(geminiLiveCs.includes("InjectPromptAsync"));
  assert.ok(geminiLiveCs.includes("waveInOpen"));
  assert.ok(geminiLiveCs.includes("waveOutOpen"));
  assert.ok(coreCs.includes("RegisterTalkHotkey"));
  assert.ok(coreCs.includes("QuadClap"));

  // Safety guard: restart and shutdown must NOT be voice actions in server.ts or GeminiLiveService.cs
  const serverTs = fs.readFileSync(path.join(repoRoot, "server.ts"), "utf8");
  assert.ok(serverTs.includes('action: { type: Type.STRING, description: "lock, sleep, or cancel" }'));
  assert.ok(serverTs.includes("/api/watch/analyze"));
  assert.ok(serverTs.includes("/api/proactive-starter"));

  // Verify Floating / Roaming 3D Robot CompanionWindow.xaml & .cs
  const compXaml = fs.readFileSync(path.join(winRoot, "CompanionWindow.xaml"), "utf8");
  assert.ok(compXaml.includes('Width="96"'));
  assert.ok(compXaml.includes('Height="96"'));
  assert.ok(compXaml.includes('AllowsTransparency="True"'));
  assert.ok(compXaml.includes('Topmost="True"'));
  assert.ok(compXaml.includes('ShowInTaskbar="False"'));
  assert.ok(compXaml.includes("BitmapCache"));
  assert.ok(compXaml.includes("ScaleTransform"));

  const compCs = fs.readFileSync(path.join(winRoot, "CompanionWindow.xaml.cs"), "utf8");
  assert.ok(compCs.includes("DragMove()"));
  assert.ok(compCs.includes("SystemParameters.WorkArea"));
  assert.ok(compCs.includes("DoubleAnimation"));
  assert.ok(compCs.includes("DockRequested"));
  assert.ok(compCs.includes("PauseForLockOrFullscreen"));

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
    fs.existsSync(path.join(repoRoot, "RELEASE_NOTES_v3.9.0.md")),
    true,
    "RELEASE_NOTES_v3.9.0.md must exist at repository root"
  );

  // Anti-freeze / "Not Responding" regression guards
  assert.ok(mainCs.includes("_systemTickRunning"), "OnSystemTick must have re-entrancy guard");
  assert.ok(mainCs.includes("ShutdownGpuJango()"), "OnClosing must detach CompositionTarget.Rendering");
  assert.ok(settingsCs.includes("_cachedGeminiKey"), "SettingsStore must cache decrypted DPAPI secrets");
  assert.ok(coreCs.includes("WindowsNotch.SapiStaWorker"), "SAPI COM TTS must run on a dedicated background STA worker");
  assert.ok(coreCs.includes("GetActiveWifiNameAsync"), "NetworkService must not block UI thread on netsh.exe");
  assert.ok(coreCs.includes("using var proc = Process.GetProcessById"), "GetOpenDesktopWindows must dispose Process handles");
  assert.ok(geminiLiveCs.includes("_waveInRecycleQueue"), "GeminiLiveService must not call waveInAddBuffer inside WinMM callback");
  assert.ok(geminiLiveCs.includes("_waveOutDoneQueue"), "GeminiLiveService must not call waveOutUnprepareHeader inside WinMM callback");
  assert.ok(geminiLiveCs.includes("Task.Run(OpenAudioDevices)"), "OpenAudioDevices must run off the UI thread");
  assert.ok(geminiLiveCs.includes("Task.Run(CloseAudioDevices)"), "CloseAudioDevices must run off the UI thread");
  const profileCs = fs.readFileSync(path.join(winRoot, "Services/ProfileAndMemoryService.cs"), "utf8");
  assert.ok(profileCs.includes("PauseForLiveSession"), "OfflineWakeWordService must coordinate mic handoff with Gemini Live");
  assert.ok(profileCs.includes("ScheduleMemorySave"), "RecordExchange must debounce disk writes off the UI thread");
  const phoneCs = fs.readFileSync(path.join(winRoot, "Services/PhoneLinkService.cs"), "utf8");
  assert.ok(phoneCs.includes("LanInfoUpdated"), "PhoneLinkService must detect LAN IP asynchronously");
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

test("clapDetector: classifies 2 claps, 3 claps, 4 claps, rejects 5+ applause, and honors suppression", () => {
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

  // Four distinct claps -> quad_clap (Talk with Notch / Voice toggle)
  classifier.recordImpulse(5000, false);
  classifier.recordImpulse(5220, false);
  classifier.recordImpulse(5440, false);
  classifier.recordImpulse(5660, false);
  assert.equal(classifier.evaluate(6500), "quad_clap");

  // Five rapid impulses (applause) -> rejected
  classifier.recordImpulse(7000, false);
  classifier.recordImpulse(7200, false);
  classifier.recordImpulse(7400, false);
  classifier.recordImpulse(7600, false);
  classifier.recordImpulse(7800, false);
  assert.equal(classifier.evaluate(8600), null);

  // Suppressed during speaking/music/lock -> resets buffer
  classifier.recordImpulse(9000, false);
  assert.equal(classifier.recordImpulse(9250, true), 0);
  assert.equal(classifier.evaluate(10100), null);
});

test("WindowsNotch v3.8.0: native WPF modular files, XAML StaticResources, every event handler, MIT LICENSE, and docs match", () => {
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
    "MainWindow.Copilot.cs",
    "CompanionWindow.xaml",
    "CompanionWindow.xaml.cs",
    "Services/SettingsStore.cs",
    "Services/BlurHelper.cs",
    "Services/MediaController.cs",
    "Services/NotificationService.cs",
    "Services/GeminiLiveService.cs",
    "Services/CoreServices.cs",
    "Services/ScreenWatcherService.cs",
    "Services/PhoneLinkService.cs",
    "Services/ContactsAndMessagingService.cs",
    "Services/DocumentWriterService.cs",
    "Services/ProfileAndMemoryService.cs",
    "Services/WeatherService.cs",
    "Services/AmbientSceneRenderer.cs",
    "Services/WritingAssistantService.cs",
    "Services/SafeAppManager.cs",
    "Services/CommandParser.cs",
    "Services/BrowserChatCopilot.cs",
    "Services/AuditAndUndoService.cs",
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
    "MainWindow.Copilot.cs",
  ]
    .map((f) => fs.readFileSync(path.join(wpfRoot, f), "utf8"))
    .join("\n");

  assert.ok(allCodeBehind.includes("InitializeComponent()"));

  const appXaml = fs.readFileSync(path.join(wpfRoot, "App.xaml"), "utf8");
  const mainXaml = fs.readFileSync(path.join(wpfRoot, "MainWindow.xaml"), "utf8");
  const compXaml = fs.readFileSync(path.join(wpfRoot, "CompanionWindow.xaml"), "utf8");
  const compCs = fs.readFileSync(path.join(wpfRoot, "CompanionWindow.xaml.cs"), "utf8");

  // 1. Verify every StaticResource in MainWindow.xaml, CompanionWindow.xaml, AND App.xaml exists in App.xaml
  const definedKeys = new Set([...appXaml.matchAll(/x:Key="([^"]+)"/g)].map((m) => m[1]));
  const usedKeys = new Set([
    ...[...mainXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()),
    ...[...compXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()),
    ...[...appXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()),
  ]);
  for (const key of usedKeys) {
    assert.equal(definedKeys.has(key), true, `Missing StaticResource key in WindowsNotch/App.xaml: ${key}`);
  }

  // 2. Verify EVERY event handler bound in MainWindow.xaml is implemented in MainWindow.*.cs
  const eventAttrRegex = /\b(?:Click|KeyDown|TextChanged|ValueChanged|Drop|DragOver|MouseEnter|MouseLeave|MouseLeftButtonUp|MouseLeftButtonDown)="([A-Za-z0-9_]+)"/g;
  const boundHandlers = new Set([...mainXaml.matchAll(eventAttrRegex)].map((m) => m[1]));
  assert.ok(boundHandlers.size >= 40, "Expected full set of 9-tab + droplet + roaming + v3.8.0 XAML event handlers");
  for (const handler of boundHandlers) {
    const methodRegex = new RegExp(`\\bvoid\\s+${handler}\\s*\\(`);
    assert.equal(
      methodRegex.test(allCodeBehind),
      true,
      `Missing C# event handler method for MainWindow.xaml binding: ${handler}`
    );
  }

  // 2B. Verify EVERY event handler bound in CompanionWindow.xaml is implemented in CompanionWindow.xaml.cs
  const compHandlers = new Set([...compXaml.matchAll(eventAttrRegex)].map((m) => m[1]));
  assert.ok(compHandlers.size >= 1, "Expected CompanionWindow.xaml interaction handler");
  for (const handler of compHandlers) {
    const methodRegex = new RegExp(`\\bvoid\\s+${handler}\\s*\\(`);
    assert.equal(
      methodRegex.test(compCs),
      true,
      `Missing C# event handler method for CompanionWindow.xaml binding: ${handler}`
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

test("documentWriter: generates safe .docx files with (2) non-overwrite numbering and blocks executables/system folders", async () => {
  const blockedExe = await createAndDownloadSafeDocument({
    title: "malware.exe",
    folder: "Desktop",
    content: "nope",
  });
  assert.equal(blockedExe.ok, false);

  const blockedPs1 = await createAndDownloadSafeDocument({
    title: "script.ps1",
    folder: "Documents",
    content: "nope",
  });
  assert.equal(blockedPs1.ok, false);

  const blockedSys = await createAndDownloadSafeDocument({
    title: "note.txt",
    folder: "C:\\Windows\\System32",
    content: "nope",
  });
  assert.equal(blockedSys.ok, false);

  const created = await createAndDownloadSafeDocument({
    title: "Cover_Letter",
    folder: "Documents\\Letters",
    format: "docx",
    content: "Dear Hiring Manager,\n\nHello from Windows Notch!",
    existingNames: ["Cover_Letter.docx"],
  });
  assert.equal(created.ok, true);
  assert.equal(created.fileName, "Cover_Letter (2).docx");
  assert.ok(created.virtualPath.includes("Documents\\Letters\\Cover_Letter (2).docx"));
});

test("weatherAndChristmas v3.7.0: sun arc, sunrise/sunset orange glow, lunar phases, WMO codes, December Santa hat & WPF parity", () => {
  // Sunrise / noon / sunset / night sun positions
  const noon = computeSunPosition(new Date(2026, 11, 8, 12, 10, 0), "2026-12-08T06:30", "2026-12-08T17:50");
  assert.equal(noon.isNight, false);
  assert.ok(noon.altitude > 0.9, "Sun should be near zenith at solar noon");
  assert.equal(noon.goldenFactor, 0, "Noon should not be golden orange");

  const sunset = computeSunPosition(new Date(2026, 11, 8, 17, 25, 0), "2026-12-08T06:30", "2026-12-08T17:50");
  assert.equal(sunset.isNight, false);
  assert.ok(sunset.goldenFactor > 0.65, "Sunset should turn warm orange");

  const night = computeSunPosition(new Date(2026, 11, 8, 22, 30, 0), "2026-12-08T06:30", "2026-12-08T17:50");
  assert.equal(night.isNight, true);

  // Known reference New Moon (2000-01-06 18:14 UTC) and Full Moon (~14.765 days later)
  const newMoon = computeMoonPhase(new Date(Date.UTC(2000, 0, 6, 18, 14, 0)));
  assert.equal(newMoon.name, "New Moon");
  assert.ok(newMoon.illumination < 0.02);

  const fullMoon = computeMoonPhase(new Date(Date.UTC(2000, 0, 21, 12, 36, 0)));
  assert.equal(fullMoon.name, "Full Moon");
  assert.ok(fullMoon.illumination > 0.98);

  // WMO weather codes
  assert.equal(mapWmoWeatherCode(0, 8).kind, "clear");
  assert.equal(mapWmoWeatherCode(3, 12).kind, "cloudy");
  assert.equal(mapWmoWeatherCode(45, 4).kind, "fog");
  assert.equal(mapWmoWeatherCode(63, 18).kind, "rain");
  assert.equal(mapWmoWeatherCode(73, 12).kind, "snow");
  assert.equal(mapWmoWeatherCode(1, 35).kind, "wind");
  assert.equal(mapWmoWeatherCode(95, 32).kind, "thunderstorm");

  // December detection
  assert.equal(isDecemberMonth(new Date(2026, 11, 8)), true);
  assert.equal(isDecemberMonth(new Date(2026, 6, 8)), false);

  // Native WPF parity checks
  const wpfRoot = path.join(process.cwd(), "WindowsNotch");
  const mainXaml = fs.readFileSync(path.join(wpfRoot, "MainWindow.xaml"), "utf8");
  const compXaml = fs.readFileSync(path.join(wpfRoot, "CompanionWindow.xaml"), "utf8");
  const voiceCs = fs.readFileSync(path.join(wpfRoot, "MainWindow.VoiceAndActions.cs"), "utf8");
  const rendererCs = fs.readFileSync(path.join(wpfRoot, "Services/AmbientSceneRenderer.cs"), "utf8");
  const settingsCs = fs.readFileSync(path.join(wpfRoot, "Services/SettingsStore.cs"), "utf8");

  assert.ok(mainXaml.includes('x:Name="TileWeatherBackdrop"'));
  assert.ok(mainXaml.includes('x:Name="TileChristmasScene"'));
  assert.ok(mainXaml.includes('x:Name="JangoSantaHat"'));
  assert.ok(compXaml.includes('x:Name="BotSantaHat"'));
  assert.ok(settingsCs.includes("WeatherBackdropEnabled"));
  assert.ok(settingsCs.includes("ChristmasSceneEnabled"));
  assert.ok(voiceCs.includes("new AmbientWeatherChristmasView("));
  assert.ok(rendererCs.includes("DrawRealPhaseMoon"));
  assert.ok(rendererCs.includes("DrawChristmasLightsTop"));
  assert.ok(rendererCs.includes("DrawSnowbankAndTree"));
});

test("writingAndCopilot v3.8.0: command parsing, safe profile arg sanitization, HTTPS validation, and typo/dictation cleanup", () => {
  // Multi-step Profile-Aware Browser & Chat Copilot command parsing
  const igCmd = parseCopilotCommand(
    "Open Chrome Profile 1, open Instagram, check my messages with Person1, analyze our conversation, and help me reply (or flirt naturally)"
  );
  assert.equal(igCmd.kind, "browser_chat_copilot");
  assert.equal(igCmd.browser, "chrome");
  assert.equal(igCmd.profileName, "Profile 1");
  assert.equal(igCmd.platform, "Instagram");
  assert.equal(igCmd.targetUrl, "https://www.instagram.com/direct/inbox/");
  assert.equal(igCmd.contactName, "Person1");
  assert.equal(igCmd.goal, "flirt naturally");

  const edgeWaCmd = parseCopilotCommand(
    "Open Edge profile Work, open WhatsApp, check messages with Alex"
  );
  assert.equal(edgeWaCmd.kind, "browser_chat_copilot");
  assert.equal(edgeWaCmd.browser, "edge");
  assert.equal(edgeWaCmd.profileName, "Work");
  assert.equal(edgeWaCmd.platform, "WhatsApp");
  assert.equal(edgeWaCmd.contactName, "Alex");

  // Writing fix, confirmation, cancellation, undo intents
  const fixCmd = parseCopilotCommand("Fix my text in a professional tone");
  assert.equal(fixCmd.kind, "writing_fix");
  assert.equal(fixCmd.tone, "Professional");

  assert.equal(parseCopilotCommand("Yes, send it").kind, "confirm_send");
  assert.equal(parseCopilotCommand("Cancel").kind, "cancel_send");
  assert.equal(parseCopilotCommand("Undo").kind, "undo_last");

  // Strict browser profile argument sanitization (blocks flag/shell/path injection)
  assert.equal(sanitizeBrowserProfileName("Default"), "Default");
  assert.equal(sanitizeBrowserProfileName("Profile 1"), "Profile 1");
  assert.equal(sanitizeBrowserProfileName("Work_2026"), "Work_2026");
  assert.equal(sanitizeBrowserProfileName("--remote-debugging-port=9222"), null);
  assert.equal(sanitizeBrowserProfileName("Profile 1; calc.exe"), null);
  assert.equal(sanitizeBrowserProfileName("../AppData"), null);
  assert.equal(sanitizeBrowserProfileName("Profile 1 && whoami"), null);

  // Strict HTTPS URL validation
  assert.equal(
    validateSafeHttpsUrl("https://www.instagram.com/direct/inbox/"),
    "https://www.instagram.com/direct/inbox/"
  );
  assert.equal(validateSafeHttpsUrl("javascript:alert(1)"), null);
  assert.equal(validateSafeHttpsUrl("file:///C:/Windows/System32/cmd.exe"), null);
  assert.equal(validateSafeHttpsUrl("http://insecure.example.com"), null);

  // Safe non-shell browser launch args
  const launch = buildSafeBrowserLaunchArgs("chrome", "Profile 1", "https://www.instagram.com/direct/inbox/");
  assert.equal(launch.executable, "chrome.exe");
  assert.deepEqual(launch.args, [
    "--profile-directory=Profile 1",
    "https://www.instagram.com/direct/inbox/",
  ]);
  assert.throws(() =>
    buildSafeBrowserLaunchArgs("chrome", "--disable-web-security", "https://www.instagram.com/")
  );
  assert.throws(() =>
    buildSafeBrowserLaunchArgs("edge", "Default", "javascript:alert(1)")
  );

  // Inline typo detector & dictation cleanup
  const typos = detectInlineTypos("open chorme proflie 1 adn chekc my instgram mesages");
  assert.equal(typos.hasTypos, true);
  assert.ok(typos.matches.length >= 4);
  assert.equal(typos.fixedText, "open Chrome profile 1 and check my Instagram messages");

  const dictation = cleanDictationText("  helo  i  cant beleive it worked tommorow  ");
  assert.equal(dictation, "Hello I can't believe it worked tomorrow.");
});

test("ChatSendGateMachine & Audit/Undo v3.8.0: strictly blocks auto-send without explicit approval and supports LIFO undo", () => {
  const gate = new ChatSendGateMachine();
  let sentPayload: string | null = null;

  gate.beginAnalysis("Person1", "Instagram", "Profile 1");
  // Cannot send during analysis
  assert.throws(() => gate.executeSend((d) => { sentPayload = d; }));

  gate.stageDraft("You always bring the best energy — coffee this week?");
  assert.equal(gate.getSnapshot().state, "awaiting_approval");
  assert.equal(gate.getSnapshot().explicitlyApproved, false);

  // Cannot send before explicit approval
  assert.throws(() => gate.executeSend((d) => { sentPayload = d; }));
  assert.equal(sentPayload, null);

  // Approving then editing MUST reset explicit approval
  gate.approveExplicitly();
  gate.editDraft("You always bring the best energy — free for coffee Thursday?");
  assert.equal(gate.getSnapshot().state, "awaiting_approval");
  assert.equal(gate.getSnapshot().explicitlyApproved, false);
  assert.throws(() => gate.executeSend((d) => { sentPayload = d; }));

  // Explicit approval allows exactly one send, then clears approval
  gate.approveExplicitly();
  const afterSend = gate.executeSend((d) => { sentPayload = d; });
  assert.equal(sentPayload, "You always bring the best energy — free for coffee Thursday?");
  assert.equal(afterSend.state, "sent");
  assert.equal(afterSend.explicitlyApproved, false);
  assert.throws(() => gate.executeSend(() => {}));

  // Cancel clears draft and blocks sending
  gate.stageDraft("Another draft");
  gate.cancel();
  assert.equal(gate.getSnapshot().state, "cancelled");
  assert.throws(() => gate.approveExplicitly());
  assert.throws(() => gate.executeSend(() => {}));

  // Context-Aware Action Bar adapts by foreground app
  assert.equal(getContextActionsForApp("Visual Studio Code", "App.tsx")[0].label, "Explain Error");
  assert.equal(getContextActionsForApp("Google Chrome", "Docs")[0].label, "Summarize Page");
  assert.equal(getContextActionsForApp("File Explorer", "Downloads")[0].label, "Organize Folder");
  assert.equal(getContextActionsForApp("Instagram", "DM")[0].label, "Analyze & Reply");

  // Audit trail & LIFO Undo
  let log = appendAuditEntry([], {
    category: "writing_fix",
    summary: "Replaced text (Natural)",
    undoable: true,
    undoPayload: { kind: "text_replace", previousValue: "teh old", nextValue: "the old" },
  });
  const latest = findLatestUndoableEntry(log);
  assert.ok(latest !== null);
  assert.equal(latest!.undoPayload?.previousValue, "teh old");

  log = markAuditEntryUndone(log, latest!.id);
  assert.equal(findLatestUndoableEntry(log), null);
});

test("WindowsNotch v3.8.0 native WPF & server parity: Ctrl+Shift+G, ArgumentList launch, SendGate, audit.jsonl, and server endpoints", () => {
  const repoRoot = process.cwd();
  const wpfRoot = path.join(repoRoot, "WindowsNotch");

  const coreCs = fs.readFileSync(path.join(wpfRoot, "Services/CoreServices.cs"), "utf8");
  const mainCs = fs.readFileSync(path.join(wpfRoot, "MainWindow.xaml.cs"), "utf8");
  const mainXaml = fs.readFileSync(path.join(wpfRoot, "MainWindow.xaml"), "utf8");
  const writingCs = fs.readFileSync(path.join(wpfRoot, "Services/WritingAssistantService.cs"), "utf8");
  const browserCs = fs.readFileSync(path.join(wpfRoot, "Services/BrowserChatCopilot.cs"), "utf8");
  const auditCs = fs.readFileSync(path.join(wpfRoot, "Services/AuditAndUndoService.cs"), "utf8");
  const settingsCs = fs.readFileSync(path.join(wpfRoot, "Services/SettingsStore.cs"), "utf8");
  const serverTs = fs.readFileSync(path.join(repoRoot, "server.ts"), "utf8");

  // Hotkey & clipboard capture/restore
  assert.ok(coreCs.includes("WritingFixHotkeyId"));
  assert.ok(coreCs.includes("RegisterWritingFixHotkey"));
  assert.ok(coreCs.includes("GetForegroundAppSummary"));
  assert.ok(mainCs.includes("RegisterWritingFixHotkey(_hwnd)"));
  assert.ok(mainCs.includes("UpdateContextActionBar"));
  assert.ok(writingCs.includes("CaptureSelectedTextSafeAsync"));
  assert.ok(writingCs.includes("DetectInlineTypos"));
  assert.ok(writingCs.includes("CleanDictationText"));

  // Safe non-shell profile launch & mandatory human-in-the-loop gate
  const safeAppCs = fs.readFileSync(path.join(wpfRoot, "Services/SafeAppManager.cs"), "utf8");
  const cmdParserCs = fs.readFileSync(path.join(wpfRoot, "Services/CommandParser.cs"), "utf8");

  assert.ok(safeAppCs.includes("SanitizeProfileDirectory"));
  assert.ok(safeAppCs.includes("TryValidateHttpsUrl"));
  assert.ok(safeAppCs.includes("UseShellExecute = false"));
  assert.ok(safeAppCs.includes("psi.ArgumentList.Add"));
  assert.ok(safeAppCs.includes("ParseLocalStateProfiles"));
  assert.ok(safeAppCs.includes("info_cache"));
  assert.ok(safeAppCs.includes("App Paths"));
  assert.ok(safeAppCs.includes("shell:AppsFolder"));
  assert.ok(safeAppCs.includes("--remote-debugging-port="));

  assert.ok(browserCs.includes("ChatSendGateStateMachine"));
  assert.ok(browserCs.includes("ClientWebSocket"));
  assert.ok(browserCs.includes("TryValidateLocalCdpWebSocketUrl"));
  assert.ok(browserCs.includes("CaptureWindowJpegBytes"));
  assert.ok(browserCs.includes("DeliverApprovedReplyAsync"));
  assert.ok(coreCs.includes("SendEnter"));
  assert.ok(coreCs.includes("CaptureWindowJpegBytes"));
  assert.ok(cmdParserCs.includes("ActionStepKind.LaunchApp"));
  assert.ok(cmdParserCs.includes("ActionStepKind.LaunchBrowserProfile"));
  assert.ok(cmdParserCs.includes("ActionStepKind.OpenAndAnalyzeChat"));
  assert.ok(cmdParserCs.includes("ActionStepKind.SendApprovedReply"));

  // JSONL audit trail & persisted local preferences
  assert.ok(auditCs.includes("audit.jsonl"));
  assert.ok(auditCs.includes("TryUndoLatest"));
  assert.ok(settingsCs.includes("PreferredWritingTone"));
  assert.ok(settingsCs.includes("DefaultChromeProfile"));
  assert.ok(settingsCs.includes("ChromeProfileAliases"));

  // XAML cards & context action bar (including Send, Edit, Regenerate, Cancel)
  for (const xName of [
    "ContextActionBar",
    "ContextAppLabel",
    "ContextActionPrimaryBtn",
    "QuickUndoBtn",
    "PromptTypoFixBtn",
    "WritingFixCardBorder",
    "ChatCopilotCardBorder",
    "ChatCopilotEditBtn",
    "ChatCopilotSendBtn",
    "ChatCopilotRegenerateBtn",
    "ChatCopilotCancelBtn",
  ]) {
    assert.ok(mainXaml.includes(`x:Name="${xName}"`), `Missing v3.9.0 x:Name="${xName}" in MainWindow.xaml`);
  }

  // Server endpoints
  assert.ok(serverTs.includes('app.post("/api/writing/fix"'));
  assert.ok(serverTs.includes('app.post("/api/chat-copilot/analyze"'));
  assert.ok(serverTs.includes('"WindowsNotch/MainWindow.Copilot.cs"'));
  assert.ok(serverTs.includes('"WindowsNotch/Services/SafeAppManager.cs"'));
  assert.ok(serverTs.includes('"WindowsNotch/Services/CommandParser.cs"'));

  // Regression guards for C# WPF compilation (CS1061 / CS0246 / CS8132 / CS1739 / CS0029)
  const copilotCs = fs.readFileSync(path.join(wpfRoot, "MainWindow.Copilot.cs"), "utf8");
  assert.equal(copilotCs.includes("_chatService.Threads"), false, "Use _chatThreads, not _chatService.Threads");
  assert.equal(copilotCs.includes("ChatMessageRecord"), false, "Use ChatThreadVm tuple Messages, not ChatMessageRecord");
  assert.equal(/_voiceService\.Speak\([^)]*userInitiated/.test(copilotCs), false, "VoiceAssistantService.Speak only accepts (string text)");
  assert.ok(mainCs.includes("var (procName, winTitle, _) = Win32Native.GetForegroundAppSummary(_hwnd);"), "GetForegroundAppSummary returns a 3-tuple");
  assert.ok(mainCs.includes("_browserCopilot = new BrowserChatCopilot(_appManager);"), "_browserCopilot must be initialized in MainWindow ctor");
  assert.ok(browserCs.includes("new ArraySegment<byte>(buffer)"), "ClientWebSocket.ReceiveAsync must use ArraySegment<byte>");
});

test("v3.9.0 Chrome Local State resolution & multi-step CommandParser action plans", () => {
  const sampleLocalState = JSON.stringify({
    profile: {
      info_cache: {
        Default: { name: "Personal", user_name: "fatim.personal@gmail.com" },
        "Profile 1": { name: "Work", user_name: "fatim@company.com" },
        "Profile 2": { shortcut_name: "Creator Studio", gaia_name: "Creator" },
        "../evil": { name: "Blocked" },
      },
    },
  });

  // 1. Chrome Local State profile name -> --profile-directory resolution
  const parsedProfiles = parseChromeLocalStateProfiles(sampleLocalState, "chrome");
  assert.equal(parsedProfiles.length, 3, "Unsafe '../evil' profile key must be filtered out");

  assert.equal(resolveChromeProfileFromLocalState("Work", sampleLocalState).directoryName, "Profile 1");
  assert.equal(resolveChromeProfileFromLocalState("Personal", sampleLocalState).directoryName, "Default");
  assert.equal(resolveChromeProfileFromLocalState("Profile 1", sampleLocalState).directoryName, "Profile 1");
  assert.equal(resolveChromeProfileFromLocalState("1", sampleLocalState).directoryName, "Profile 1");
  assert.equal(resolveChromeProfileFromLocalState("Creator", sampleLocalState).directoryName, "Profile 2");

  const missingProfile = resolveChromeProfileFromLocalState("NonExistent", sampleLocalState);
  assert.equal(missingProfile.found, false);
  assert.equal(missingProfile.directoryName, null);
  assert.equal(missingProfile.available.length, 3, "Should return available profiles for actionable error pill");

  // 2. Multi-step command parsing: "open chrome profile 1 then open instagram and check Person1"
  const chained1 = parseMultiStepActionPlan("open chrome profile 1 then open instagram and check Person1");
  assert.equal(chained1.hasActionSteps, true);
  assert.equal(chained1.steps.length, 2);
  assert.equal(chained1.steps[0].kind, "LaunchBrowserProfile");
  assert.equal(chained1.steps[0].browser, "chrome");
  assert.equal(chained1.steps[0].profileQuery, "Profile 1");
  assert.equal(chained1.steps[0].targetUrl, "https://www.instagram.com/direct/inbox/");
  assert.equal(chained1.steps[1].kind, "OpenAndAnalyzeChat");
  assert.equal(chained1.steps[1].platform, "Instagram");
  assert.equal(chained1.steps[1].contactName, "Person1");

  const chained2 = parseMultiStepActionPlan(
    "Open Chrome profile Work, open Instagram, check my messages with Person1, analyze our conversation, and help me reply / flirt naturally"
  );
  assert.equal(chained2.steps.length, 2);
  assert.equal(chained2.steps[0].profileQuery, "Work");
  assert.equal(chained2.steps[1].contactName, "Person1");
  assert.equal(chained2.steps[1].goalTone, "flirt naturally");

  // Desktop app launches vs Notch tabs
  const launchSpotify = parseMultiStepActionPlan("open Spotify");
  assert.equal(launchSpotify.steps.length, 1);
  assert.equal(launchSpotify.steps[0].kind, "LaunchApp");
  assert.equal(launchSpotify.steps[0].appName, "Spotify");

  const launchChainedApps = parseMultiStepActionPlan("open VS Code and open Discord");
  assert.equal(launchChainedApps.steps.length, 2);
  assert.equal(launchChainedApps.steps[0].appName, "VS Code");
  assert.equal(launchChainedApps.steps[1].appName, "Discord");

  // Notch tab name stays delegated to tab router (not LaunchApp)
  assert.equal(parseMultiStepActionPlan("open media").hasActionSteps, false);

  // 3. SendApprovedReply command + safety gate enforcement
  const sendCmd = parseMultiStepActionPlan("Yes, send it");
  assert.equal(sendCmd.steps[0].kind, "SendApprovedReply");

  const gate = new ChatSendGateMachine();
  gate.stageDraft("Looking forward to catching up!");
  assert.throws(() => gate.executeSend(() => {}), "SendApprovedReply must never execute without explicit approval");
  gate.approveExplicitly();
  let delivered = "";
  gate.executeSend((txt) => { delivered = txt; });
  assert.equal(delivered, "Looking forward to catching up!");
});

test("Phase 1 Autonomy Engine: workflow planning, 3-level permission policy, shell blocking, and secret redaction", () => {
  assert.equal(canPlanAutonomousWorkflow("Prepare my programming workspace"), true);
  assert.equal(canPlanAutonomousWorkflow("Help me organize my Downloads folder"), true);
  assert.equal(canPlanAutonomousWorkflow("Check my PC status"), true);
  assert.equal(canPlanAutonomousWorkflow("hello there"), false);

  const devPlan = buildAutonomousPlan("Prepare my programming workspace", "Profile 1");
  assert.equal(devPlan.steps.length, 5);
  assert.equal(devPlan.steps[0].toolName, "list_running_apps");
  assert.equal(devPlan.steps[0].permission, 1);
  assert.equal(devPlan.steps[2].toolName, "launch_app");
  assert.equal(devPlan.steps[2].permission, 2);

  const downloadsPlan = buildAutonomousPlan("Help me organize my Downloads folder");
  assert.equal(downloadsPlan.steps.length, 2);
  assert.equal(downloadsPlan.steps[0].toolName, "inspect_downloads");
  assert.equal(downloadsPlan.steps[0].permission, 1);
  assert.equal(downloadsPlan.steps[1].toolName, "organize_downloads_move");
  assert.equal(downloadsPlan.steps[1].permission, 3);

  // Permission policy strictly blocks unrestricted shell tools, unknown tools, and path traversal
  assert.equal(evaluateToolPermission("inspect_downloads", "Downloads", { path: "Downloads" }).allowed, true);
  assert.equal(evaluateToolPermission("inspect_downloads", "Downloads", { path: "Downloads" }).level, 1);
  assert.equal(evaluateToolPermission("launch_app", "VS Code", { app: "VS Code" }).level, 2);
  assert.equal(
    evaluateToolPermission("organize_downloads_move", "Downloads", {
      path: "Downloads",
      mode: "non_overwriting_categories",
    }).level,
    3
  );

  assert.equal(evaluateToolPermission("powershell", "rm -rf", {}).allowed, false);
  assert.equal(evaluateToolPermission("run_shell", "whoami", {}).allowed, false);
  assert.equal(evaluateToolPermission("cmd", "del *", {}).allowed, false);
  assert.equal(evaluateToolPermission("unregistered_tool", "x", {}).allowed, false);
  assert.equal(evaluateToolPermission("inspect_downloads", "Downloads", { path: "..\\Windows" }).allowed, false);

  // Secret redaction removes API keys, bearer tokens, and passwords
  const scrubbed = redactAuditText(
    "Called Gemini key=AIzaSyA1234567890abcdefghijklmno password=MySecret123 Bearer eyJhbGciOiJIUzI1NiJ9.abc"
  );
  assert.equal(scrubbed.includes("AIzaSy"), false);
  assert.equal(scrubbed.includes("MySecret123"), false);
  assert.equal(scrubbed.includes("eyJhbGci"), false);
  assert.ok(scrubbed.includes("[REDACTED]"));
});

test("Phase 1 Autonomy Engine: Level 3 approval binding/invalidation, decline, cancellation, loop/step guards, retry & honest failure", async () => {
  // 1. Multi-step workspace workflow runs Planning -> Running -> Verifying -> Completed
  const audits: string[] = [];
  const statuses: string[] = [];
  const devEngine = new NovaAutonomyEngine({
    onTaskUpdated: (snap) => statuses.push(snap.status),
    onAudit: (cat, summary) => audits.push(`${cat}:${summary}`),
    executor: async (step) => ({
      success: true,
      output: `Executed ${step.toolName} on ${step.target}`,
    }),
  });

  const devRes = await devEngine.runGoal("Prepare my programming workspace");
  assert.equal(devRes.status, "Completed");
  assert.equal(devRes.steps.every((s) => s.state === "Completed"), true);
  assert.ok(statuses.includes("Planning"));
  assert.ok(statuses.includes("Running"));
  assert.ok(statuses.includes("Verifying"));
  assert.ok(audits.length >= 4);

  // 2. Downloads workflow pauses at Awaiting Approval for Level 3 and rejects wrong hash
  let movedCalled = false;
  let capturedHash = "";
  const dlEngine = new NovaAutonomyEngine({
    onApprovalRequested: (req) => {
      capturedHash = req.payloadHash;
      assert.equal(dlEngine.respondToPendingApproval(true, "wrong_hash"), false);
      assert.equal(dlEngine.respondToPendingApproval(true, req.payloadHash), true);
    },
    executor: async (step) => {
      if (step.toolName === "organize_downloads_move") movedCalled = true;
      return { success: true, output: `Ran ${step.toolName}` };
    },
  });

  const dlApproved = await dlEngine.runGoal("Help me organize my Downloads folder");
  assert.equal(dlApproved.status, "Completed");
  assert.equal(movedCalled, true);
  assert.ok(capturedHash.length > 8);

  // 3. Declining Level 3 cancels cleanly and never executes consequential step
  let declinedMoveExecuted = false;
  const declineEngine = new NovaAutonomyEngine({
    onApprovalRequested: (req) => {
      declineEngine.respondToPendingApproval(false, req.payloadHash);
    },
    executor: async (step) => {
      if (step.toolName === "organize_downloads_move") declinedMoveExecuted = true;
      return { success: true, output: `Ran ${step.toolName}` };
    },
  });
  const dlDeclined = await declineEngine.runGoal("Help me organize my Downloads folder");
  assert.equal(dlDeclined.status, "Cancelled");
  assert.equal(declinedMoveExecuted, false);

  // 4. Mutating target/args invalidates prior approval hash
  const l3Step = buildAutonomousPlan("Help me organize my Downloads folder").steps[1];
  l3Step.approvedHash = computeCanonicalPayloadHash(l3Step.toolName, l3Step.target, l3Step.args);
  assert.equal(isStepApprovalValid(l3Step), true);
  l3Step.target = "Desktop";
  assert.equal(isStepApprovalValid(l3Step), false);

  // 5. Duplicate-call guard prevents repeated identical tool calls in one plan
  const dupPlan = buildAutonomousPlan("Check my PC status");
  dupPlan.steps.push({ ...dupPlan.steps[0], stepId: "step_dup", index: 2 });
  let execCount = 0;
  const dupEngine = new NovaAutonomyEngine({
    executor: async () => {
      execCount += 1;
      return { success: true, output: "ok" };
    },
  });
  const dupRes = await dupEngine.runPlan(dupPlan);
  assert.equal(dupRes.status, "Completed");
  assert.equal(execCount, 1);
  assert.equal(dupRes.steps[1].state, "Skipped");

  // 6. Step-limit enforcement stops oversized plan safely
  const bigPlan = buildAutonomousPlan("Prepare my programming workspace", "Profile 1", 10);
  const cappedEngine = new NovaAutonomyEngine({
    policy: { maxStepsPerTask: 2 },
    executor: async () => ({ success: true, output: "ok" }),
  });
  const cappedRes = await cappedEngine.runPlan(bigPlan);
  assert.equal(cappedRes.status, "Failed");
  assert.ok(cappedRes.finalReport.includes("Step limit (2)"));

  // 7. Failed tool execution reports honest Failed status (never fake success)
  const failEngine = new NovaAutonomyEngine({
    executor: async () => ({ success: false, output: "VS Code executable missing", recoverable: false }),
  });
  const failRes = await failEngine.runGoal("Prepare my programming workspace");
  assert.equal(failRes.status, "Failed");
  assert.ok(failRes.finalReport.includes("VS Code executable missing"));

  // 8. Recoverable error retries once and succeeds on second attempt
  let attempts = 0;
  const retryEngine = new NovaAutonomyEngine({
    executor: async () => {
      attempts += 1;
      if (attempts === 1) {
        return { success: false, output: "Transient busy handle", recoverable: true };
      }
      return { success: true, output: "Recovered cleanly on retry" };
    },
  });
  const retryRes = await retryEngine.runGoal("Check my PC status");
  assert.equal(retryRes.status, "Completed");
  assert.equal(attempts, 2);

  // 9. Mid-task cancellation transitions cleanly to Cancelled
  const cancelEngine = new NovaAutonomyEngine({
    executor: async (_step, signal) =>
      new Promise((resolve) => {
        const timer = setTimeout(() => resolve({ success: true, output: "done" }), 300);
        signal.addEventListener("abort", () => {
          clearTimeout(timer);
          resolve({ success: false, output: "aborted" });
        });
      }),
  });
  const runningPromise = cancelEngine.runGoal("Prepare my programming workspace");
  setTimeout(() => cancelEngine.cancelActiveTask(), 20);
  const cancelRes = await runningPromise;
  assert.equal(cancelRes.status, "Cancelled");
});

test("Phase 1 dual-app native parity: WindowsNotch & WindowsNotchPro share Autonomy Engine, zero-NuGet, XAML bindings & secret redaction", () => {
  const repoRoot = process.cwd();
  const wnEngine = fs.readFileSync(path.join(repoRoot, "WindowsNotch/Services/NovaAutonomyEngine.cs"), "utf8");
  const proEngine = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/Services/NovaAutonomyEngine.cs"), "utf8");

  for (const [label, src] of [
    ["WindowsNotch", wnEngine],
    ["WindowsNotchPro", proEngine],
  ]) {
    assert.ok(src.includes("enum AutonomyTaskStatus"), `${label}: missing AutonomyTaskStatus`);
    assert.ok(src.includes("enum PermissionLevel"), `${label}: missing PermissionLevel`);
    assert.ok(src.includes("ComputePayloadHash"), `${label}: missing SHA-256 payload hash`);
    assert.ok(src.includes("BlockedShellTools"), `${label}: missing shell-tool blocklist`);
    assert.ok(src.includes("NovaAuditRedactor"), `${label}: missing secret redactor`);
    assert.ok(src.includes("CancelActiveTask"), `${label}: missing task cancellation`);
    assert.ok(src.includes("RespondToPendingApproval"), `${label}: missing approval response handler`);
  }

  // Verify secret redaction wired into both native audit loggers
  const wnAudit = fs.readFileSync(path.join(repoRoot, "WindowsNotch/Services/AuditAndUndoService.cs"), "utf8");
  const proAudit = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/Services/AuditLogger.cs"), "utf8");
  assert.ok(wnAudit.includes("NovaAuditRedactor.Redact"));
  assert.ok(proAudit.includes("NovaAuditRedactor.Redact"));

  // Verify WindowsNotchPro XAML handlers exist for all newly bound autonomy buttons
  const proXaml = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/MainWindow.xaml"), "utf8");
  const proCs = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/MainWindow.xaml.cs"), "utf8");
  for (const name of ["AutonomyTaskBanner", "AutonomyStatusText", "AutonomyStepSummaryText", "AutonomyApproveBtn", "AutonomyDeclineBtn", "AutonomyCancelBtn"]) {
    assert.ok(proXaml.includes(`x:Name="${name}"`), `WindowsNotchPro/MainWindow.xaml missing ${name}`);
  }
  for (const handler of ["AutonomyApprove_Click", "AutonomyDecline_Click", "AutonomyCancel_Click"]) {
    assert.ok(proCs.includes(`void ${handler}(`), `WindowsNotchPro/MainWindow.xaml.cs missing ${handler}`);
  }

  // Verify WindowsNotch XAML Autonomy card elements exist
  const wnXaml = fs.readFileSync(path.join(repoRoot, "WindowsNotch/MainWindow.xaml"), "utf8");
  for (const name of [
    "AutonomyTaskCardBorder",
    "AutonomyStatusText",
    "AutonomyGoalText",
    "AutonomyStepsPanel",
    "AutonomyHistoryPanel",
    "AutonomyHistoryToggleBtn",
    "AutonomyProgressBar",
    "AutonomyApprovalBar",
    "AutonomyApprovalDetailsText",
    "AutonomyApproveBtn",
    "AutonomyDeclineBtn",
    "AutonomyResumeBtn",
    "AutonomyCancelBtn",
  ]) {
    assert.ok(wnXaml.includes(`x:Name="${name}"`), `WindowsNotch/MainWindow.xaml missing ${name}`);
  }

  // Verify Phase 2 C# parity across both WindowsNotch and WindowsNotchPro
  for (const [label, src] of [
    ["WindowsNotch", wnEngine],
    ["WindowsNotchPro", proEngine],
  ]) {
    assert.ok(src.includes("enum AutonomyVerificationStatus"), `${label}: missing AutonomyVerificationStatus`);
    assert.ok(src.includes("class NovaToolRegistry"), `${label}: missing NovaToolRegistry`);
    assert.ok(src.includes("class AutonomyTaskHistoryStore"), `${label}: missing AutonomyTaskHistoryStore`);
    assert.ok(src.includes("ResumeTaskAsync"), `${label}: missing ResumeTaskAsync`);
    assert.ok(src.includes("DiscardTask"), `${label}: missing DiscardTask`);
    assert.ok(src.includes("PartiallyCompleted"), `${label}: missing PartiallyCompleted status`);
    assert.ok(src.includes("AutonomyTaskStatus.Recovering"), `${label}: missing Recovering state`);
    assert.ok(src.includes("ValidatePlan("), `${label}: missing ValidatePlan`);
    assert.ok(src.includes("APPROVAL_EXPIRED"), `${label}: missing approval expiration handling`);
    assert.ok(src.includes("CONCURRENT_TASK_LIMIT"), `${label}: missing concurrent task limit`);
  }

  // Verify WindowsNotchPro Phase 2 XAML names and handlers
  for (const name of ["AutonomyProgressBar", "AutonomyResumeBtn", "AutonomyHistoryBtn", "AutonomyHistoryListPanel"]) {
    assert.ok(proXaml.includes(`x:Name="${name}"`), `WindowsNotchPro/MainWindow.xaml missing ${name}`);
  }
  for (const handler of ["AutonomyHistoryToggle_Click", "AutonomyResume_Click"]) {
    assert.ok(proCs.includes(`void ${handler}(`), `WindowsNotchPro/MainWindow.xaml.cs missing ${handler}`);
  }

  // Verify WindowsNotchPro uses RefreshStartMenuIndex during APP_NOT_FOUND recovery
  assert.ok(proEngine.includes("RefreshStartMenuIndex"), "WindowsNotchPro must refresh Start Menu index on APP_NOT_FOUND recovery");
});

test("Phase 2 Autonomy: multi-step planning, missing-info clarification, tool registry & strict argument validation", () => {
  // 1. Multi-step planning for development environment
  const plan = buildAutonomousPlan("Prepare my development environment", "Profile 1");
  assert.equal(plan.interpretedIntent.category, "dev_environment");
  assert.equal(plan.steps.length, 5);
  assert.deepEqual(plan.steps[2].dependencies, ["step_1", "step_2"]);
  assert.deepEqual(plan.steps[3].dependencies, ["step_1"]);
  assert.equal(validateExecutionPlan(plan, 8).valid, true);

  // Missing information asks one clear question instead of guessing
  const unclear = buildAutonomousPlan("Send a message");
  assert.equal(unclear.interpretedIntent.category, "clarification_needed");
  assert.equal(unclear.steps.length, 0);
  assert.ok(unclear.interpretedIntent.missingInfoQuestion && unclear.interpretedIntent.missingInfoQuestion.length > 10);

  // 2. Tool registry validation blocks invented/unregistered & shell tools
  assert.ok(REGISTERED_TOOLS["launch_app"]);
  assert.equal(evaluateToolPermission("invented_magic_tool", "x", {}).allowed, false);
  assert.equal(evaluateToolPermission("bash", "ls", {}).allowed, false);
  assert.equal(evaluateToolPermission("exec", "whoami", {}).allowed, false);

  // 3. Invalid tool arguments: missing required, unexpected extra arg, out-of-range int, non-HTTPS URL, system path
  assert.equal(validateToolArguments("start_focus_timer", "Focus", { minutes: "25" }).valid, true);
  assert.equal(validateToolArguments("start_focus_timer", "Focus", {}).valid, false);
  assert.equal(validateToolArguments("start_focus_timer", "Focus", { minutes: "999" }).valid, false);
  assert.equal(validateToolArguments("start_focus_timer", "Focus", { minutes: "not_a_num" }).valid, false);
  assert.equal(validateToolArguments("start_focus_timer", "Focus", { minutes: "25", injected: "1" }).valid, false);
  assert.equal(
    validateToolArguments("launch_browser_profile", "http://insecure.example.com", {
      browser: "Chrome",
      profile: "Profile 1",
      url: "http://insecure.example.com",
    }).valid,
    false
  );
  assert.equal(
    validateToolArguments("check_project_folder", "C:\\Windows\\System32", {
      path: "C:\\Windows\\System32",
    }).valid,
    false
  );
});

test("Phase 2 Autonomy: dependency ordering, state transitions, verification failures, recovery & retry limits", async () => {
  // 4. Dependency ordering validation rejects unknown or cyclic/out-of-order dependencies
  const badDepsPlan = buildAutonomousPlan("Prepare my development environment");
  badDepsPlan.steps[0].dependencies = ["step_3"];
  const depCheck = validateExecutionPlan(badDepsPlan, 8);
  assert.equal(depCheck.valid, false);
  assert.ok(depCheck.errors.some((e) => e.includes("cyclic or out-of-order")));

  // 5. Task state machine transitions & terminal-state lock
  assert.equal(canTransitionTaskStatus("Created", "Understanding"), true);
  assert.equal(canTransitionTaskStatus("Planning", "Validating"), true);
  assert.equal(canTransitionTaskStatus("Executing", "Verifying"), true);
  assert.equal(canTransitionTaskStatus("Verifying", "Recovering"), true);
  assert.equal(canTransitionTaskStatus("Completed", "Executing"), false);
  assert.equal(canTransitionTaskStatus("Failed", "Ready"), false);
  assert.equal(isTerminalTaskStatus("PartiallyCompleted"), true);

  // 6. Verification failure stops execution cleanly and skips dependent steps (never silently succeeds)
  let step3Ran = false;
  const verifyFailEngine = new NovaAutonomyEngine({
    executor: async (step) => {
      if (step.stepId === "step_3") step3Ran = true;
      return { success: true, output: `Invoked ${step.toolName}` };
    },
    verifier: async (step) => {
      if (step.stepId === "step_2") {
        return { status: "Failed", note: "Workspace directory does not exist on disk." };
      }
      return { status: "Verified", note: "Verified." };
    },
  });
  const vfRes = await verifyFailEngine.runGoal("Prepare my development environment");
  assert.equal(vfRes.status, "PartiallyCompleted");
  assert.equal(vfRes.steps[0].verificationStatus, "Verified");
  assert.equal(vfRes.steps[1].state, "Failed");
  assert.equal(vfRes.steps[1].verificationStatus, "Failed");
  assert.equal(vfRes.steps[2].state, "Skipped");
  assert.equal(step3Ran, false, "Dependent step must not run after prerequisite verification failure");

  // Re-running a terminal task directly is blocked
  await assert.rejects(() => verifyFailEngine.runPlan(vfRes), /terminal state/i);

  // 7. Controlled error recovery records RecoveryAttemptRecord and enforces retry limits
  let transientAttempts = 0;
  const recoveryHookCalls: string[] = [];
  const recoverEngine = new NovaAutonomyEngine({
    policy: { maxRetriesPerRecoverableStep: 2 },
    recoveryHook: async (step, code) => {
      recoveryHookCalls.push(`${step.toolName}:${code}`);
      return true;
    },
    executor: async (step) => {
      if (step.toolName === "launch_app") {
        transientAttempts += 1;
        if (transientAttempts <= 1) {
          return { success: false, output: "App not indexed yet", recoverable: true, errorCode: "APP_NOT_FOUND" };
        }
      }
      return { success: true, output: `OK ${step.toolName}` };
    },
  });
  const recRes = await recoverEngine.runGoal("Prepare my development environment");
  assert.equal(recRes.status, "Completed");
  assert.equal(transientAttempts, 2);
  assert.equal(recoveryHookCalls.length, 1);
  assert.equal(recRes.steps[2].recoveryAttempts?.length, 1);
  assert.equal(recRes.steps[2].recoveryAttempts?.[0].succeeded, true);

  // Retry limit stops infinite retries
  let stuckAttempts = 0;
  const limitEngine = new NovaAutonomyEngine({
    policy: { maxRetriesPerRecoverableStep: 1 },
    executor: async () => {
      stuckAttempts += 1;
      return { success: false, output: "Persistent network failure", recoverable: true, errorCode: "NETWORK_ERROR" };
    },
  });
  const limitRes = await limitEngine.runGoal("Check my PC status");
  assert.equal(limitRes.status, "Failed");
  assert.equal(stuckAttempts, 2, "1 initial attempt + 1 bounded retry = 2 max attempts");
});

test("Phase 2 Autonomy: timeouts, non-idempotent guard, approval expiration/mutation, concurrency, partial completion & history persistence", async () => {
  // 8. Per-step timeout cancels slow step & retries idempotent tool; never retries non-idempotent Level 3 tool
  let slowCalls = 0;
  const timeoutEngine = new NovaAutonomyEngine({
    policy: { maxToolDurationMs: 45, maxRetriesPerRecoverableStep: 1 },
    executor: async (_step, signal) => {
      slowCalls += 1;
      if (slowCalls === 1) {
        return new Promise((resolve) => {
          const t = setTimeout(() => resolve({ success: true, output: "too late" }), 400);
          signal.addEventListener("abort", () => {
            clearTimeout(t);
            resolve({ success: false, output: "timed out" });
          });
        });
      }
      return { success: true, output: "Succeeded on retry after timeout" };
    },
  });
  const toRes = await timeoutEngine.runGoal("Check my PC status");
  assert.equal(toRes.status, "Completed");
  assert.equal(slowCalls, 2);

  // 9. Non-idempotent Level 3 step is NEVER blindly retried on failure
  let moveAttempts = 0;
  const noRetryL3Engine = new NovaAutonomyEngine({
    policy: { maxRetriesPerRecoverableStep: 3 },
    onApprovalRequested: (req) => {
      noRetryL3Engine.respondToPendingApproval(true, req.payloadHash);
    },
    executor: async (step) => {
      if (step.toolName === "organize_downloads_move") {
        moveAttempts += 1;
        return { success: false, output: "Disk busy", recoverable: true, errorCode: "IO_BUSY" };
      }
      return { success: true, output: "Inspected 5 files" };
    },
  });
  const l3Fail = await noRetryL3Engine.runGoal("Help me organize my Downloads folder");
  assert.equal(l3Fail.status, "PartiallyCompleted");
  assert.equal(moveAttempts, 1, "Non-idempotent Level 3 action must never be blindly retried");

  // 10. Approval expiration & planRevision mutation invalidation
  const expireEngine = new NovaAutonomyEngine({
    policy: { approvalTimeoutMs: 40 },
    executor: async (step) => ({ success: true, output: `Ran ${step.toolName}` }),
  });
  const expiredRes = await expireEngine.runGoal("Help me organize my Downloads folder");
  assert.equal(expiredRes.status, "PartiallyCompleted");
  assert.ok(expiredRes.failureReason?.toLowerCase().includes("expired"));

  const mutatedPlan = buildAutonomousPlan("Help me organize my Downloads folder");
  const stepL3 = mutatedPlan.steps[1];
  stepL3.approvedHash = computeCanonicalPayloadHash(stepL3.toolName, stepL3.target, stepL3.args, {
    taskId: mutatedPlan.taskId,
    stepId: stepL3.stepId,
    planRevision: mutatedPlan.planRevision,
  });
  stepL3.approvalPlanRevision = mutatedPlan.planRevision;
  assert.equal(
    isStepApprovalValid(stepL3, { taskId: mutatedPlan.taskId, planRevision: mutatedPlan.planRevision }),
    true
  );
  // Bumping planRevision invalidates prior approval
  assert.equal(
    isStepApprovalValid(stepL3, { taskId: mutatedPlan.taskId, planRevision: mutatedPlan.planRevision + 1 }),
    false
  );

  // 11. Partial completion when optional step fails (steps 1-3 succeed, optional step 4 fails)
  const partialEngine = new NovaAutonomyEngine({
    policy: { maxRetriesPerRecoverableStep: 0 },
    executor: async (step) => {
      if (step.stepId === "step_4") {
        return { success: false, output: "Chrome profile locked", recoverable: false };
      }
      return { success: true, output: `Done ${step.toolName}` };
    },
  });
  const partialRes = await partialEngine.runGoal("Prepare my development environment");
  assert.equal(partialRes.status, "PartiallyCompleted");
  assert.equal(partialRes.steps[0].state, "Completed");
  assert.equal(partialRes.steps[2].state, "Completed");
  assert.equal(partialRes.steps[3].state, "Failed");
  assert.equal(partialRes.steps[4].state, "Completed");

  // 12. Concurrent task limit blocks overlapping second task
  const concurrentEngine = new NovaAutonomyEngine({
    policy: { maxConcurrentTasks: 1 },
    executor: async () => {
      await new Promise((r) => setTimeout(r, 60));
      return { success: true, output: "ok" };
    },
  });
  const firstRun = concurrentEngine.runGoal("Check my PC status");
  const secondRun = await concurrentEngine.runGoal("Check my PC status");
  assert.equal(secondRun.status, "Failed");
  assert.ok(secondRun.failureReason?.includes("Concurrent task limit"));
  const firstResult = await firstRun;
  assert.equal(firstResult.status, "Completed");

  // 13. Task history persistence (bounded, secret-redacted, strips Level 3 approvals) + safe Resume & Discard
  const store = new MemoryTaskStore();
  const resumeExecutions: string[] = [];
  let approvalRequestsOnResume = 0;

  const persistEngine1 = new NovaAutonomyEngine({
    storage: store,
    policy: { approvalTimeoutMs: 40, maxHistoryEntries: 5 },
    executor: async (step) => {
      resumeExecutions.push(`run1:${step.stepId}`);
      return { success: true, output: `Inspected token=AIzaSySecret1234567890abcdefghij` };
    },
  });

  // First run: step_1 completes, step_2 approval expires -> PartiallyCompleted & resumable
  const interrupted = await persistEngine1.runGoal("Help me organize my Downloads folder");
  assert.equal(interrupted.status, "PartiallyCompleted");
  assert.equal(interrupted.resumable, true);

  // Verify persisted storage redacted secrets and stripped Level 3 approvals
  const savedRecords = store.load();
  assert.equal(savedRecords.length, 1);
  assert.equal(JSON.stringify(savedRecords).includes("AIzaSySecret"), false);
  assert.equal(savedRecords[0].steps[1].approvedHash, undefined);

  // Reload in a fresh engine instance -> resumeTask skips already-completed step_1 and STILL requires Level 3 approval for step_2
  const persistEngine2 = new NovaAutonomyEngine({
    storage: store,
    onApprovalRequested: (req) => {
      approvalRequestsOnResume += 1;
      persistEngine2.respondToPendingApproval(true, req.payloadHash);
    },
    executor: async (step) => {
      resumeExecutions.push(`run2:${step.stepId}`);
      return { success: true, output: `Resumed ${step.toolName}` };
    },
  });

  const resumed = await persistEngine2.resumeTask(interrupted.taskId);
  assert.equal(resumed.status, "Completed");
  assert.equal(approvalRequestsOnResume, 1, "Resuming MUST require fresh approval for Level 3 step");
  assert.equal(resumeExecutions.includes("run2:step_1"), false, "Already-completed step_1 must not re-run on resume");
  assert.equal(resumeExecutions.includes("run2:step_2"), true, "Pending step_2 must execute on resume");

  // Discard removes task from history and storage
  assert.equal(persistEngine2.discardTaskFromHistory(resumed.taskId), true);
  assert.equal(persistEngine2.getHistory().length, 0);
  assert.equal(store.load().length, 0);
});

test("Phase 2 native C#/XAML/CI compilation guards: Win32Native IntPtr, TodoItemRecord.DueAt, WindowsNotchPro XAML handlers, and dual-app Release workflow", () => {
  const repoRoot = process.cwd();
  const wnEngine = fs.readFileSync(path.join(repoRoot, "WindowsNotch/Services/NovaAutonomyEngine.cs"), "utf8");
  const wnMainCs = fs.readFileSync(path.join(repoRoot, "WindowsNotch/MainWindow.xaml.cs"), "utf8");
  const proXaml = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/MainWindow.xaml"), "utf8");
  const proAppXaml = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/App.xaml"), "utf8");
  const proMainCs = fs.readFileSync(path.join(repoRoot, "WindowsNotchPro/MainWindow.xaml.cs"), "utf8");
  const workflowYml = fs.readFileSync(path.join(repoRoot, ".github/workflows/build-windows-release.yml"), "utf8");

  // Guard against CS1503: Win32Native.GetOpenDesktopWindows expects IntPtr, never an int literal
  assert.equal(
    /Win32Native\.GetOpenDesktopWindows\(\s*\d+\s*\)/.test(wnEngine),
    false,
    "Win32Native.GetOpenDesktopWindows must receive IntPtr (e.g., IntPtr.Zero), not an int"
  );
  assert.ok(wnEngine.includes("Win32Native.GetOpenDesktopWindows(IntPtr.Zero)"));

  // Guard against CS0117: TodoItemRecord uses DueAt (DateTimeOffset?), not DueAtIso, and SaveTodos()
  assert.equal(wnMainCs.includes("DueAtIso"), false, "TodoItemRecord does not define DueAtIso; use DueAt");
  assert.ok(wnMainCs.includes("DueAt = due"));
  assert.ok(wnMainCs.includes("_settingsStore.SaveTodos()"));

  // Guard WindowsNotchPro MainWindow.xaml: every event handler and StaticResource must exist
  const eventAttrRegex = /\b(?:Click|KeyDown|PreviewKeyDown|TextChanged|ValueChanged|MouseEnter|MouseLeave|MouseLeftButtonUp|MouseLeftButtonDown|Loaded|Closing)="([A-Za-z0-9_]+)"/g;
  const proHandlers = new Set([...proXaml.matchAll(eventAttrRegex)].map((m) => m[1]));
  assert.ok(proHandlers.size >= 15, "Expected full set of WindowsNotchPro MainWindow.xaml event handlers");
  for (const handler of proHandlers) {
    assert.equal(
      new RegExp(`\\bvoid\\s+${handler}\\s*\\(`).test(proMainCs),
      true,
      `Missing C# event handler in WindowsNotchPro/MainWindow.xaml.cs: ${handler}`
    );
  }

  const proDefinedKeys = new Set([
    ...[...proAppXaml.matchAll(/x:Key="([^"]+)"/g)].map((m) => m[1]),
    ...[...proXaml.matchAll(/x:Key="([^"]+)"/g)].map((m) => m[1]),
  ]);
  const proUsedKeys = new Set([...proXaml.matchAll(/\{StaticResource\s+([^}]+)\}/g)].map((m) => m[1].trim()));
  for (const key of proUsedKeys) {
    assert.equal(proDefinedKeys.has(key), true, `Missing StaticResource in WindowsNotchPro: ${key}`);
  }

  // Guard WindowsNotchPro layout sizing accounts for AutonomyTaskBanner
  assert.ok(proMainCs.includes("AutonomyTaskBanner?.Visibility == Visibility.Visible"));

  // Guard CI Release workflow builds BOTH WindowsNotch and WindowsNotchPro in Release mode
  assert.ok(workflowYml.includes("dotnet build WindowsNotchPro\\WindowsNotchPro.csproj"));
  assert.ok(workflowYml.includes("dotnet publish WindowsNotch\\WindowsNotch.csproj"));
});
