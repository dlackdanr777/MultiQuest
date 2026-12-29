using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management;

public partial class MainWindow
{
    // One admission per device per Manager lifetime. Never reset on rediscovery.
    private readonly long _opened31U = Environment.TickCount64;
    private readonly HashSet<string> _observed31U = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _startup31U = new();
    private readonly SemaphoreSlim _parallel31U = new(3, 3);

    private bool PriorPause31U(QuestAgentInfo s, out CaptureIntentExpectation expected)
    {
        expected = default;
        return (s.StreamState is "STOPPED" or "IDLE") &&
            ConnectionDiagnosticPolicy.IsManualStop(s) &&
            s.AutoCapturePause is JsonElement pause &&
            StartupPolicy31U.PredatesLaunch(pause, Environment.TickCount64 - _opened31U) &&
            pause.TryGetProperty("reason", out var reason) &&
            reason.ValueKind == JsonValueKind.String &&
            (reason.GetString() is "MANUAL_STOP" or "STOP_ALL_UI_DISABLED" or "APP_STOP_UI_DISABLED") &&
            CaptureIntentContract.TryRead(pause, out expected);
    }

    private void ObserveStartup31U(Device d)
    {
        if (_startup31U.IsCancellationRequested ||
            _observed31U.Count >= Hf31T.MaxDevices || d.LastAgentStatus is not { } s ||
            d.AgentDeviceId is not string id || !AgentIdentity.IsValidDeviceId(id) ||
            !string.Equals(id, s.DeviceId, StringComparison.OrdinalIgnoreCase) ||
            d.ConnectionDiagnostic.Snapshot.ConsecutiveFailures != 0 ||
            d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc is not DateTimeOffset stamp ||
            (DateTimeOffset.UtcNow - stamp).TotalMilliseconds is < 0 or >= 7000) return;
        // Consume even a healthy first observation. A later stop belongs to this session.
        if (!PriorPause31U(s, out var expected))
        {
            if (!_observed31U.Add(id)) return;
            if (ConnectionDiagnosticPolicy.IsManualStop(s)) d.StartupResult31U="held";
            return;
        }
        if (d.HasIdentityConflict || d.HasIdentityNotice ||
            string.IsNullOrWhiteSpace(d.AgentHost) ||
            !_agentNameRecoveryStore.ExportDocument().Registrations.Any(r =>
                string.Equals(r.DeviceId, id, StringComparison.OrdinalIgnoreCase))) return;
        if (!_observed31U.Add(id)) return;
        d.StartupResult31U="queued";
        _ = ResumeStartup31U(d, id, d.AgentHost!, Port31S(d), expected, _startup31U.Token);
    }

    private async Task ResumeStartup31U(Device d, string id, string host, int port,
        CaptureIntentExpectation expected, CancellationToken token)
    {
        long commandEpoch=Interlocked.Read(ref d.AppCommandEpoch);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        var ct = timeout.Token;
        try
        {
            bool woke = false;
            string? firstBoot = null;
            for (int i = 0; i < 24; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (_paused31P || _ending31P || _isShuttingDown || IntegrationTestRuntime.IsEnabled ||
                    commandEpoch!=Interlocked.Read(ref d.AppCommandEpoch) ||
                    !Devices.Contains(d) || d.AgentDeviceId != id || d.AgentHost != host ||
                    Port31S(d) != port || d.HasIdentityConflict || d.HasIdentityNotice ||
                    d.LastAgentStatus is not { } s || !PriorPause31U(s, out var current) ||
                    current.SessionId != expected.SessionId || current.Revision != expected.Revision) return;
                if (d.ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0 && Eligible31P(d, out var boot, out _, out _, inspectPause:true) &&
                    s.PowerSampleValid == true && s.PowerSampleAgeMs is >= 0 and < 7000 &&
                    s.CaptureServiceAlive == false && s.CaptureCleanupInProgress == false &&
                    string.IsNullOrWhiteSpace(s.ActiveCaptureOperationId))
                {
                    firstBoot ??= boot;
                    if (firstBoot != boot) return;
                    if (s.Interactive && !s.DeviceIdle && s.MirrorDisplayState == 2 &&
                        IsInteractiveReady(s, legacyWakeCompleted:false))
                    {
                        var context = CaptureIntentCommandContext.Create(s.AutoCapturePause, true);
                        if (context.Expectation == null) return;
                        d.StartupResult31U="sent";
                        await _parallel31U.WaitAsync(ct);
                        try
                        {
                            var result = await AgentApi.RestartCaptureDetailedAsync(host, port, ct, id,
                                allowManualStopResume:true, captureIntentContext:context);
                            d.StartupResult31U=result.IsAcceptedSuccess?"accepted":"notConfirmed";
                            System.Diagnostics.Debug.WriteLine($"[31U] restart accepted={result.IsAcceptedSuccess}");
                        }
                        finally { _parallel31U.Release(); }
                        return; // Never retry an ambiguous delivery. Only fresh video proves success.
                    }
                    if (!woke && (!s.Interactive || s.DeviceIdle || s.MirrorDisplayState == 1))
                    {
                        woke = true;
                        d.StartupResult31U="wake";
                        await _parallel31U.WaitAsync(ct);
                        try
                        {
                            await AgentApi.WakeScreenDetailedAsync(host, port, true, ct, id);
                        }
                        finally { _parallel31U.Release(); }
                    }
                }
                await Task.Delay(500, ct);
            }
        }
        catch (OperationCanceledException) { d.StartupResult31U="cancelled"; }
        catch (Exception error) { d.StartupResult31U="error"; System.Diagnostics.Debug.WriteLine("[31U] " + error.GetType().Name); }
        finally { if(d.StartupResult31U is "queued" or "wake") d.StartupResult31U="deferred"; }
    }
}
