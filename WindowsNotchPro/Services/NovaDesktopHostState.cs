using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Intelligence;
using Nova.Core.Modules;
using Nova.Core.Providers;
using Nova.Core.Voice;
using WindowsNotchPro.Controls;

namespace WindowsNotchPro.Services;

/// <summary>
/// Read-only live state snapshot shared by both Floating Notch Mode (MainWindow)
/// and Full Workspace Mode (UnifiedWorkspaceWindow) so both surfaces stay strictly
/// synchronized with zero duplicate engines or stores.
/// </summary>
public sealed record DesktopHostStateSnapshot(
    string ConversationId,
    ProInteractionState InteractionState,
    NovaEyeVisualState EyeState,
    string StatusSubtitle,
    string AssistantName,
    string ActiveProvider,
    string ActiveModel,
    bool HasApiKey,
    bool IsAiBusy,
    bool VoiceActive,
    bool VoiceConnected,
    double LiveAudioLevel,
    string LiveUserTranscript,
    string LiveAssistantTranscript,
    string LastReply,
    PrivacyOperatingMode PrivacyMode,
    string AdaptiveModeTitle,
    string AdaptiveModeReason,
    NovaUpdateSnapshot UpdateSnapshot,
    bool ReducedMotion);

/// <summary>
/// Single shared desktop intelligence host coordinating the existing Nova.Core
/// UnifiedProviderRouter + UnifiedConversationEngine alongside existing host services
/// (SettingsService, AiBrainService, GeminiLiveVoiceService, NovaAutonomyEngine,
/// NovaContextIntelligenceService, UserProfileService, NovaModuleRegistry, NovaUpdateService,
/// SystemTelemetryService, and NovaCoreOrchestrator).
/// </summary>
public sealed class NovaDesktopHostState : IDisposable
{
    public const string CanonicalConversationId = "nova-desktop-main";

    private readonly HttpClient _httpClient;
    private readonly SettingsCredentialResolver _credentialResolver;
    private readonly ModelDiscoveryCache _modelCache = new();
    private readonly UnifiedProviderRouter _router;
    private readonly ControlledContextManager _contextManager;
    private readonly UnifiedConversationEngine _conversationEngine;
    private readonly object _stateSync = new();
    private bool _disposed;

    public SettingsService SettingsService { get; }
    public AiBrainService AiBrain { get; }
    public NovaAutonomyEngine AutonomyEngine { get; }
    public NovaContextIntelligenceService ContextIntelligence { get; }
    public UserProfileService UserProfile { get; }
    public GeminiLiveVoiceService LiveVoice { get; }
    public NovaModuleRegistry ModuleRegistry { get; }
    public NovaUpdateService UpdateService { get; }
    public SystemTelemetryService TelemetryService { get; }
    public NovaCoreOrchestrator CoreOrchestrator { get; }
    public SettingsCredentialResolver CredentialResolver => _credentialResolver;
    public UnifiedProviderRouter ProviderRouter => _router;
    public UnifiedConversationEngine ConversationEngine => _conversationEngine;
    public string ActiveConversationId { get; } = CanonicalConversationId;

    // Shared UI-coordinating delegates supplied once by MainWindow host
    public Func<string, Task>? SubmitPromptAsync { get; set; }
    public Action? CancelPrompt { get; set; }
    public Func<Task>? ToggleVoiceAsync { get; set; }
    public Action? ToggleNotch { get; set; }
    public Action? LockWorkstation { get; set; }
    public Action? ApplyGlassOrThemeChanged { get; set; }
    public Action<string, bool>? SetModuleEnabledRequested { get; set; }
    public Action? ToggleReducedMotionRequested { get; set; }
    public Action? ClearConversationRequested { get; set; }
    public Func<Task>? CheckUpdatesAsync { get; set; }
    public Func<Task>? DownloadUpdateAsync { get; set; }
    public Action? InstallUpdate { get; set; }
    public Func<string, Task>? RunAutonomyGoalAsync { get; set; }

    public DesktopHostStateSnapshot Current { get; private set; }
    public event Action<DesktopHostStateSnapshot>? StateChanged;

    public NovaDesktopHostState(
        SettingsService settingsService,
        AiBrainService aiBrain,
        NovaAutonomyEngine autonomyEngine,
        NovaContextIntelligenceService contextIntelligence,
        UserProfileService userProfile,
        GeminiLiveVoiceService liveVoice,
        NovaModuleRegistry moduleRegistry,
        NovaUpdateService updateService,
        SystemTelemetryService telemetryService,
        NovaCoreOrchestrator coreOrchestrator)
    {
        SettingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        AiBrain = aiBrain ?? throw new ArgumentNullException(nameof(aiBrain));
        AutonomyEngine = autonomyEngine ?? throw new ArgumentNullException(nameof(autonomyEngine));
        ContextIntelligence = contextIntelligence ?? throw new ArgumentNullException(nameof(contextIntelligence));
        UserProfile = userProfile ?? throw new ArgumentNullException(nameof(userProfile));
        LiveVoice = liveVoice ?? throw new ArgumentNullException(nameof(liveVoice));
        ModuleRegistry = moduleRegistry ?? throw new ArgumentNullException(nameof(moduleRegistry));
        UpdateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        TelemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
        CoreOrchestrator = coreOrchestrator ?? throw new ArgumentNullException(nameof(coreOrchestrator));

        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _credentialResolver = new SettingsCredentialResolver(settingsService);
        _router = new UnifiedProviderRouter(
            adapters: new IIntelligenceProviderAdapter[]
            {
                new GeminiProviderAdapter(_httpClient, _credentialResolver, _modelCache),
                new OpenAiProviderAdapter(_httpClient, _credentialResolver, _modelCache),
                new AnthropicProviderAdapter(_httpClient, _credentialResolver),
                new OllamaProviderAdapter(_httpClient, _credentialResolver, _modelCache),
            },
            defaultProviderId: settingsService.Current.AiProvider);

        _contextManager = new ControlledContextManager();
        _conversationEngine = new UnifiedConversationEngine(_router, _contextManager);

        // Non-destructively import persisted talk turns into the single canonical conversation engine
        var privacy = MapCorePrivacy(contextIntelligence.CurrentPrivacyMode);
        var legacyTurns = userProfile.GetRecentTurns(32)
            .Select(t => (t.Role, t.Text, t.TimestampUtc))
            .ToArray();
        if (legacyTurns.Length > 0)
        {
            _conversationEngine.ImportLegacyHistory(
                CanonicalConversationId,
                IntelligenceChannel.DesktopChat,
                privacy,
                legacyTurns,
                BuildSystemInstruction());
        }
        else
        {
            _conversationEngine.GetOrCreateConversation(
                CanonicalConversationId,
                IntelligenceChannel.DesktopChat,
                privacy);
        }

        var provider = settingsService.Current.AiProvider;
        Current = new DesktopHostStateSnapshot(
            ConversationId: CanonicalConversationId,
            InteractionState: ProInteractionState.Idle,
            EyeState: NovaEyeVisualState.Idle,
            StatusSubtitle: "Idle · Ready",
            AssistantName: settingsService.Current.AssistantName,
            ActiveProvider: provider,
            ActiveModel: settingsService.Current.AiModel,
            HasApiKey: _credentialResolver.HasApiKey(provider),
            IsAiBusy: false,
            VoiceActive: liveVoice.IsActive,
            VoiceConnected: liveVoice.IsConnected,
            LiveAudioLevel: 0,
            LiveUserTranscript: string.Empty,
            LiveAssistantTranscript: string.Empty,
            LastReply: string.Empty,
            PrivacyMode: contextIntelligence.CurrentPrivacyMode,
            AdaptiveModeTitle: coreOrchestrator.CurrentRecommendation.Label,
            AdaptiveModeReason: coreOrchestrator.CurrentRecommendation.AdaptationReason,
            UpdateSnapshot: updateService.Current,
            ReducedMotion: false);
    }

    public bool SupportsUnifiedRouter(string? providerId) =>
        _router.TryGetAdapter(providerId, out _);

    public IReadOnlyList<ConversationMessage> GetConversationMessages()
    {
        var privacy = MapCorePrivacy(ContextIntelligence.CurrentPrivacyMode);
        var ctx = _conversationEngine.GetOrCreateConversation(
            CanonicalConversationId,
            IntelligenceChannel.DesktopChat,
            privacy);
        return ctx.Messages;
    }

    public void RecordConversationTurn(string role, string text, string? providerId = null, string? modelId = null, bool persistToProfile = true)
    {
        var clean = (text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;

        var convRole = (role ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "assistant" or "model" => ConversationRole.Assistant,
            "system" => ConversationRole.System,
            "tool" => ConversationRole.Tool,
            _ => ConversationRole.User,
        };

        _conversationEngine.AppendMessage(
            CanonicalConversationId,
            new ConversationMessage(
                MessageId: ConversationContext.GenerateId("msg"),
                ConversationId: CanonicalConversationId,
                Role: convRole,
                Content: Nova.Core.Security.NovaSecretRedactor.Redact(clean),
                TimestampUtc: DateTimeOffset.UtcNow,
                ProviderId: providerId,
                ModelId: modelId));

        if (persistToProfile && convRole is ConversationRole.User or ConversationRole.Assistant)
        {
            UserProfile.RecordTurn(convRole == ConversationRole.User ? "user" : "assistant", clean);
        }
    }

    public void ClearActiveConversation()
    {
        _conversationEngine.ClearConversation(CanonicalConversationId);
        var privacy = MapCorePrivacy(ContextIntelligence.CurrentPrivacyMode);
        _conversationEngine.GetOrCreateConversation(
            CanonicalConversationId,
            IntelligenceChannel.DesktopChat,
            privacy);
    }

    public async Task<IntelligenceResponse> SendViaUnifiedEngineAsync(
        string prompt,
        CancellationToken ct)
    {
        var provider = SettingsService.Current.AiProvider;
        var model = SettingsService.Current.AiModel;
        var privacy = MapCorePrivacy(ContextIntelligence.CurrentPrivacyMode);

        var ctx = _conversationEngine.GetOrCreateConversation(
            CanonicalConversationId,
            IntelligenceChannel.DesktopChat,
            privacy);

        var effectiveCtx = ctx with
        {
            PrivacyMode = privacy,
            SystemInstruction = BuildSystemInstruction(),
        };

        var selection = new ProviderSelection(
            ProviderId: provider,
            ModelId: model,
            FallbackPolicy: FallbackPolicyKind.None,
            AllowImplicitFallback: false);

        var request = IntelligenceRequest.Create(
            userPrompt: prompt,
            context: effectiveCtx,
            selection: selection);

        return await _conversationEngine.SendAsync(request, ct);
    }

    public void PublishState(DesktopHostStateSnapshot next)
    {
        lock (_stateSync)
        {
            Current = next;
        }
        StateChanged?.Invoke(next);
    }

    private string BuildSystemInstruction()
    {
        var name = string.IsNullOrWhiteSpace(SettingsService.Current.AssistantName)
            ? "NOVA"
            : SettingsService.Current.AssistantName;
        var user = string.IsNullOrWhiteSpace(UserProfile.Profile.DisplayName)
            ? "Operator"
            : UserProfile.Profile.DisplayName;
        return $"You are {name}, a concise, helpful, security-conscious personal AI assistant on Windows helping {user}. Never claim to have executed tools unless the host verified execution.";
    }

    private static Nova.Core.Memory.PrivacyOperatingMode MapCorePrivacy(PrivacyOperatingMode mode) =>
        mode switch
        {
            PrivacyOperatingMode.Assistant => Nova.Core.Memory.PrivacyOperatingMode.Assistant,
            PrivacyOperatingMode.Context => Nova.Core.Memory.PrivacyOperatingMode.Context,
            _ => Nova.Core.Memory.PrivacyOperatingMode.Private,
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _httpClient.Dispose();
    }
}
