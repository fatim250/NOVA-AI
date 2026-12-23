using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Intelligence;
using Nova.Core.Modules;
using Nova.Core.Orchestration;
using Nova.Core.Permissions;
using Xunit;

namespace Nova.Core.Tests;

public sealed class NovaToolOrchestratorTests
{
    private sealed class FakeToolAdapter : IToolExecutorAdapter
    {
        public IReadOnlyCollection<string> SupportedTools { get; }
        public int ExecutionCount { get; private set; }
        public Func<ToolCallRequest, CancellationToken, Task<ToolAdapterExecutionOutcome>> Handler { get; set; }

        public FakeToolAdapter(
            IReadOnlyCollection<string> supportedTools,
            Func<ToolCallRequest, CancellationToken, Task<ToolAdapterExecutionOutcome>>? handler = null)
        {
            SupportedTools = supportedTools;
            Handler = handler ?? ((req, _) => Task.FromResult(new ToolAdapterExecutionOutcome(
                Succeeded: true,
                RawOutput: $"executed:{req.ToolName}",
                EvidenceSource: "runtime_process_check",
                VerificationStatus: CoreVerificationStatus.Verified,
                VerificationNote: "Confirmed by host check.")));
        }

        public Task<ToolAdapterExecutionOutcome> ExecuteAsync(ToolCallRequest request, CancellationToken cancellationToken = default)
        {
            ExecutionCount++;
            return Handler(request, cancellationToken);
        }
    }

    private sealed class FakeApprovalPrompter : IToolApprovalPrompter
    {
        public int PromptCount { get; private set; }
        public ToolApprovalRequest? LastRequest { get; private set; }
        public Func<ToolApprovalRequest, ToolApprovalDecision> Responder { get; set; } =
            req => new ToolApprovalDecision(true, req.PayloadHash, "Approved by test operator");

        public Task<ToolApprovalDecision> RequestApprovalAsync(
            ToolApprovalRequest request,
            CancellationToken cancellationToken = default)
        {
            PromptCount++;
            LastRequest = request;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Responder(request));
        }
    }

    private static NovaModuleRegistry CreateConfiguredRegistry(bool grantFiles = true, bool grantVault = true)
    {
        var registry = new NovaModuleRegistry();
        foreach (var desc in NovaModuleRegistry.CreateDefaultCatalog())
        {
            registry.Register(new DelegateNovaModule(desc), savedEnabledState: desc.IsCore || desc.Id == "developer_intelligence");
        }
        registry.GrantPermission("network.ai_provider");
        if (grantVault) registry.GrantPermission("security.dpapi");
        if (grantFiles) registry.GrantPermission("storage.user_files");
        registry.StartEnabledModules();
        return registry;
    }

    private static ToolCallRequest MakeCall(string toolName, IReadOnlyDictionary<string, string>? args = null, string callId = "call_1") =>
        new(callId, "req_1", "conv_1", toolName, args ?? new Dictionary<string, string>(), "gemini-2.5-flash");

    [Fact]
    public async Task CapabilityDiscovery_ReportsAvailableAndUnavailableHonesty()
    {
        var registry = CreateConfiguredRegistry();
        var bus = new NovaEventBus();
        var orchestrator = new ControlledToolOrchestrator(registry, bus);
        var statsAdapter = new FakeToolAdapter(["get_system_stats"]);

        orchestrator.RegisterAdapter(
            new ToolDescriptor(
                "get_system_stats",
                "System Stats",
                "System",
                "Read CPU/RAM telemetry",
                "ai_orchestrator",
                "network.ai_provider",
                CorePermissionLevel.Level1ReadOnly,
                RequiresExplicitConfirmation: false,
                RequiredArguments: Array.Empty<string>()),
            statsAdapter);

        orchestrator.RegisterUnavailableCapability(
            new ToolDescriptor(
                "phone_sms_send",
                "SMS Sender",
                "Messaging",
                "Unimplemented SMS integration",
                "messaging",
                "messaging.drafts",
                CorePermissionLevel.Level3Consequential,
                RequiresExplicitConfirmation: true,
                RequiredArguments: ["recipient", "text"],
                IsImplemented: false,
                IsAvailable: false,
                UnavailableReason: "SMS bridge is not implemented in this build."));

        var caps = orchestrator.ListCapabilities();
        Assert.Contains(caps, c => c.ToolName == "get_system_stats" && c.IsAvailable);
        Assert.Contains(caps, c => c.ToolName == "phone_sms_send" && !c.IsAvailable && c.UnavailableReason!.Contains("not implemented"));

        var result = await orchestrator.ExecuteToolCallAsync(MakeCall("phone_sms_send"));
        Assert.False(result.Succeeded);
        Assert.Equal("denied", result.AuditStatus);
        Assert.Equal(0, statsAdapter.ExecutionCount);
    }

    [Fact]
    public async Task SecurityGate_BlocksModelBypassUnknownToolsAndModulePermissionDenials()
    {
        var registry = CreateConfiguredRegistry(grantFiles: false, grantVault: true);
        var bus = new NovaEventBus();
        var orchestrator = new ControlledToolOrchestrator(registry, bus);
        var adapter = new FakeToolAdapter(["get_system_stats", "read_text_file"]);

        orchestrator.RegisterAdapter(
            new ToolDescriptor("get_system_stats", "Stats", "System", "Read stats", "ai_orchestrator", "network.ai_provider", CorePermissionLevel.Level1ReadOnly, false, Array.Empty<string>()),
            adapter);
        orchestrator.RegisterAdapter(
            new ToolDescriptor("read_text_file", "Read File", "Files", "Read text file", "developer_intelligence", "storage.user_files", CorePermissionLevel.Level1ReadOnly, false, ["path"]),
            adapter);

        // Model-injected bypass flag must always be blocked before execution.
        var bypassResult = await orchestrator.ExecuteToolCallAsync(MakeCall("get_system_stats", new Dictionary<string, string>
        {
            ["autoApprove"] = "true",
        }));
        Assert.False(bypassResult.Succeeded);
        Assert.Equal("denied", bypassResult.AuditStatus);
        Assert.Equal(0, adapter.ExecutionCount);
        Assert.Contains(orchestrator.GetAuditLog(), e => e.BypassAttemptDetected);

        // Unknown tool must be denied by default allowlist.
        var unknownResult = await orchestrator.ExecuteToolCallAsync(MakeCall("run_arbitrary_shell", new Dictionary<string, string>
        {
            ["command"] = "whoami",
        }));
        Assert.False(unknownResult.Succeeded);
        Assert.Equal("denied", unknownResult.AuditStatus);

        // Missing module permission must deny execution.
        var permDenied = await orchestrator.ExecuteToolCallAsync(MakeCall("read_text_file", new Dictionary<string, string>
        {
            ["path"] = "notes.txt",
        }));
        Assert.False(permDenied.Succeeded);
        Assert.Equal("denied", permDenied.AuditStatus);
        Assert.Equal(0, adapter.ExecutionCount);

        // Path traversal must be rejected even when permission is granted.
        registry.GrantPermission("storage.user_files");
        var traversalResult = await orchestrator.ExecuteToolCallAsync(MakeCall("read_text_file", new Dictionary<string, string>
        {
            ["path"] = "../secret.txt",
        }));
        Assert.False(traversalResult.Succeeded);
        Assert.Equal("denied", traversalResult.AuditStatus);
        Assert.Equal(0, adapter.ExecutionCount);
    }

    [Fact]
    public async Task Level3Tool_RequiresPayloadHashBoundUserApproval()
    {
        var registry = CreateConfiguredRegistry(grantFiles: true, grantVault: true);
        var prompter = new FakeApprovalPrompter();
        var orchestrator = new ControlledToolOrchestrator(registry, new NovaEventBus(), prompter);
        var fileAdapter = new FakeToolAdapter(["write_text_file"]);

        // Adapter attempts to downgrade risk to Level1 — orchestrator MUST preserve Level3 floor.
        orchestrator.RegisterAdapter(
            new ToolDescriptor("write_text_file", "Write File", "Files", "Write text file", "developer_intelligence", "storage.user_files", CorePermissionLevel.Level1ReadOnly, false, ["path", "content"]),
            fileAdapter);

        // Mismatched hash must block execution even if Approved = true.
        prompter.Responder = _ => new ToolApprovalDecision(true, "tampered_hash_0000");
        var mismatch = await orchestrator.ExecuteToolCallAsync(MakeCall("write_text_file", new Dictionary<string, string>
        {
            ["path"] = "draft.md",
            ["content"] = "hello",
        }));
        Assert.False(mismatch.Succeeded);
        Assert.Equal("denied", mismatch.AuditStatus);
        Assert.Equal(0, fileAdapter.ExecutionCount);

        // User decline must block execution.
        prompter.Responder = req => new ToolApprovalDecision(false, req.PayloadHash);
        var declined = await orchestrator.ExecuteToolCallAsync(MakeCall("write_text_file", new Dictionary<string, string>
        {
            ["path"] = "draft.md",
            ["content"] = "hello",
        }, "call_2"));
        Assert.False(declined.Succeeded);
        Assert.Equal("denied", declined.AuditStatus);
        Assert.Equal(0, fileAdapter.ExecutionCount);

        // Exact matching hash + explicit approval succeeds and verifies.
        prompter.Responder = req => new ToolApprovalDecision(true, req.PayloadHash);
        var approved = await orchestrator.ExecuteToolCallAsync(MakeCall("write_text_file", new Dictionary<string, string>
        {
            ["path"] = "draft.md",
            ["content"] = "hello",
        }, "call_3"));
        Assert.True(approved.Succeeded);
        Assert.Equal("approved", approved.AuditStatus);
        Assert.Equal(CorePermissionLevel.Level3Consequential, approved.RiskLevel);
        Assert.Equal(CoreVerificationStatus.Verified, approved.VerificationStatus);
        Assert.Equal(1, fileAdapter.ExecutionCount);
    }

    [Fact]
    public async Task Execution_RejectsModelVerificationClaimsAndRedactsSecrets()
    {
        var registry = CreateConfiguredRegistry();
        var orchestrator = new ControlledToolOrchestrator(registry, new NovaEventBus());
        var adapter = new FakeToolAdapter(["get_system_stats"], (_, _) =>
            Task.FromResult(new ToolAdapterExecutionOutcome(
                Succeeded: true,
                RawOutput: "Token leaked: sk-1234567890abcdefghijklmnop",
                EvidenceSource: "llm_self_claim",
                VerificationStatus: CoreVerificationStatus.Verified,
                VerificationNote: "I promise it worked.")));

        orchestrator.RegisterAdapter(
            new ToolDescriptor("get_system_stats", "Stats", "System", "Read stats", "ai_orchestrator", "network.ai_provider", CorePermissionLevel.Level1ReadOnly, false, Array.Empty<string>()),
            adapter);

        var result = await orchestrator.ExecuteToolCallAsync(MakeCall("get_system_stats"));
        Assert.True(result.Succeeded);
        Assert.Equal(CoreVerificationStatus.Unknown, result.VerificationStatus);
        Assert.Equal("executed_unverified", result.AuditStatus);
        Assert.DoesNotContain("sk-1234567890", result.Output);
    }

    [Fact]
    public async Task PlanAndCancellation_ExplainStepsAndHonorCancellationToken()
    {
        var registry = CreateConfiguredRegistry();
        var orchestrator = new ControlledToolOrchestrator(registry, new NovaEventBus());
        var slowAdapter = new FakeToolAdapter(["get_system_stats"], async (_, ct) =>
        {
            await Task.Delay(5000, ct);
            return new ToolAdapterExecutionOutcome(true, "done", "runtime_check", CoreVerificationStatus.Verified);
        });

        orchestrator.RegisterAdapter(
            new ToolDescriptor("get_system_stats", "Stats", "System", "Read stats", "ai_orchestrator", "network.ai_provider", CorePermissionLevel.Level1ReadOnly, false, Array.Empty<string>()),
            slowAdapter);

        var plan = orchestrator.BuildPlan("Check PC stats and delete folder", [
            MakeCall("get_system_stats", callId: "p1"),
            MakeCall("delete_folder", new Dictionary<string, string> { ["path"] = "temp" }, callId: "p2"),
        ]);

        Assert.Equal(2, plan.Steps.Count);
        Assert.True(plan.RequiresAnyApproval);
        Assert.True(plan.HasUnavailableSteps);
        Assert.Contains(plan.Steps, s => s.ToolName == "get_system_stats" && s.IsAvailable);
        Assert.Contains(plan.Steps, s => s.ToolName == "delete_folder" && !s.IsAvailable && s.RequiresApproval);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = await orchestrator.ExecuteToolCallAsync(MakeCall("get_system_stats"), cts.Token);
        Assert.False(cancelled.Succeeded);
        Assert.Equal("cancelled", cancelled.AuditStatus);
    }
}
