using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management
{
    public sealed class QuestEndpoint
    {
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; } = 18080;
        public string DeviceId { get; set; }
        public CaptureIntentCommandContext? CaptureIntentContext
        {
            get;
            set;
        }
    }

    public sealed class FleetStageTiming
    {
        public string Stage { get; init; }
        public double QueueWaitMilliseconds { get; init; }
        public double ManagerElapsedMilliseconds { get; init; }
        public bool Started { get; init; }
        public bool Completed { get; init; }
        public bool Cancelled { get; init; }
        public string Reason { get; init; }
    }

    public sealed class FleetDeviceResult
    {
        public QuestEndpoint Device { get; set; }
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string Stage { get; set; }
        public string CancellationStage { get; set; }
        public string Message { get; set; }
        public AgentOperationInfo? Operation { get; set; }
        public double WorkerQueueWaitMilliseconds { get; init; }
        public double TotalManagerElapsedMilliseconds { get; init; }
        public IReadOnlyList<FleetStageTiming> StageTimings
        {
            get;
            init;
        } = Array.Empty<FleetStageTiming>();

        public double? WakeQueueWaitMilliseconds =>
            GetTiming("wake")?.QueueWaitMilliseconds;
        public double? WakeElapsedMilliseconds =>
            GetTiming("wake")?.ManagerElapsedMilliseconds;
        public double? LaunchQueueWaitMilliseconds =>
            GetTiming("launch")?.QueueWaitMilliseconds;
        public double? LaunchElapsedMilliseconds =>
            GetTiming("launch")?.ManagerElapsedMilliseconds;
        public double? CaptureQueueWaitMilliseconds =>
            GetTiming("capture")?.QueueWaitMilliseconds;
        public double? CaptureElapsedMilliseconds =>
            GetTiming("capture")?.ManagerElapsedMilliseconds;
        public double? StopAllQueueWaitMilliseconds =>
            GetTiming("stopAll")?.QueueWaitMilliseconds;
        public double? StopAllElapsedMilliseconds =>
            GetTiming("stopAll")?.ManagerElapsedMilliseconds;

        private FleetStageTiming? GetTiming(string stage) =>
            StageTimings.FirstOrDefault(
                timing => string.Equals(
                    timing.Stage,
                    stage,
                    StringComparison.Ordinal));
    }

    public interface IQuestFleetOperationExecutor
    {
        Task<AgentOperationInfo> WakeScreenAndWaitAsync(
            QuestEndpoint device,
            CancellationToken cancellationToken);
        Task<bool> WakeScreenAsync(
            QuestEndpoint device,
            CancellationToken cancellationToken);
        Task<AgentOperationInfo> LaunchAppAndWaitAsync(
            QuestEndpoint device,
            string packageName,
            string activityName,
            object? extras,
            bool forceRestart,
            CancellationToken cancellationToken);
        Task<AgentOperationInfo> StartCaptureUiAndWaitAsync(
            QuestEndpoint device,
            CancellationToken cancellationToken);
        Task<bool> StopAllAsync(
            QuestEndpoint device,
            bool goHome,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// 최대 20대의 Activity/MediaProjection 요청을 제한된 작업자와
    /// 단계별 동시성으로 실행합니다.
    /// </summary>
    public sealed class QuestFleetCoordinator
    {
        public const int MaximumConcurrentDevices = Hf31T.MaxDevices;

        private readonly SemaphoreSlim _wakeGate;
        private readonly SemaphoreSlim _launchGate;
        private readonly SemaphoreSlim _captureGate;
        private readonly SemaphoreSlim _stopGate;
        private readonly int _maxConcurrentDevices;
        private readonly IQuestFleetOperationExecutor _executor;

        public QuestFleetCoordinator(
            int maxConcurrentWake = 4,
            int maxConcurrentLaunch = 4,
            int maxConcurrentCapture = 3,
            int maxConcurrentDevices = MaximumConcurrentDevices,
            IQuestFleetOperationExecutor? executor = null)
        {
            _wakeGate = CreateGate(maxConcurrentWake);
            _launchGate = CreateGate(maxConcurrentLaunch);
            _captureGate = CreateGate(maxConcurrentCapture);
            _stopGate = CreateGate(8);
            _maxConcurrentDevices = Math.Clamp(
                maxConcurrentDevices,
                1,
                MaximumConcurrentDevices);
            _executor =
                executor ?? new AgentApiFleetOperationExecutor();
        }

        public Task<IReadOnlyList<FleetDeviceResult>>
            LaunchAndStartCaptureAsync(
                IEnumerable<QuestEndpoint> devices,
                string packageName,
                string activityName =
                    "com.unity3d.player.UnityPlayerActivity",
                object? extras = null,
                bool forceRestart = false,
                CancellationToken cancellationToken = default)
        {
            QuestEndpoint[] targets = SelectTargets(devices);
            return RunBoundedAsync(
                targets,
                cancellationToken,
                (device, index, queueWait) =>
                    RunDeviceFlowAsync(
                        device,
                        index,
                        queueWait,
                        packageName,
                        activityName,
                        extras,
                        forceRestart,
                        cancellationToken));
        }

        public Task<IReadOnlyList<FleetDeviceResult>>
            StopAllAsync(
                IEnumerable<QuestEndpoint> devices,
                bool goHome = true,
                CancellationToken cancellationToken = default)
        {
            QuestEndpoint[] targets = SelectTargets(devices);
            return RunBoundedAsync(
                targets,
                cancellationToken,
                (device, _, queueWait) =>
                    RunStopFlowAsync(
                        device,
                        queueWait,
                        goHome,
                        cancellationToken));
        }

        private async Task<IReadOnlyList<FleetDeviceResult>>
            RunBoundedAsync(
                QuestEndpoint[] targets,
                CancellationToken cancellationToken,
                Func<QuestEndpoint, int, double,
                    Task<FleetDeviceResult>> runDeviceAsync)
        {
            if (targets.Length == 0)
            {
                return Array.Empty<FleetDeviceResult>();
            }

            Stopwatch batch = Stopwatch.StartNew();
            var results =
                new FleetDeviceResult[targets.Length];
            int nextIndex = -1;
            int workerCount =
                Math.Min(_maxConcurrentDevices, targets.Length);
            Task[] workers =
                Enumerable.Range(0, workerCount)
                    .Select(_ => RunWorkerAsync())
                    .ToArray();
            await Task.WhenAll(workers).ConfigureAwait(false);

            double elapsed =
                batch.Elapsed.TotalMilliseconds;
            for (int index = 0;
                 index < results.Length;
                 index++)
            {
                results[index] ??=
                    CancelledResult(
                        targets[index],
                        "worker",
                        "작업 시작 전 취소",
                        elapsed,
                        elapsed,
                        Array.Empty<FleetStageTiming>());
            }

            return results;

            async Task RunWorkerAsync()
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    int index =
                        Interlocked.Increment(ref nextIndex);
                    if (index >= targets.Length)
                    {
                        return;
                    }

                    double queueWait =
                        batch.Elapsed.TotalMilliseconds;
                    if (cancellationToken.IsCancellationRequested)
                    {
                        results[index] =
                            CancelledResult(
                                targets[index],
                                "worker",
                                "작업 시작 전 취소",
                                queueWait,
                                queueWait,
                                Array.Empty<FleetStageTiming>());
                        return;
                    }

                    results[index] =
                        await runDeviceAsync(
                                targets[index],
                                index,
                                queueWait)
                            .ConfigureAwait(false);
                }
            }
        }

        private async Task<FleetDeviceResult> RunDeviceFlowAsync(
            QuestEndpoint device,
            int index,
            double workerQueueWait,
            string packageName,
            string activityName,
            object? extras,
            bool forceRestart,
            CancellationToken cancellationToken)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            var timings = new List<FleetStageTiming>(3);
            AgentOperationInfo? operation = null;
            string cancellationStage = "wake";
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                AgentOperationInfo wake =
                    await RunStageAsync(
                            "wake",
                            _wakeGate,
                            async () =>
                            {
                                AgentOperationInfo result =
                                    await _executor
                                        .WakeScreenAndWaitAsync(
                                            device,
                                            cancellationToken)
                                        .ConfigureAwait(false);
                                if (result == null)
                                {
                                    bool accepted =
                                        await _executor
                                            .WakeScreenAsync(
                                                device,
                                                cancellationToken)
                                            .ConfigureAwait(false);
                                    if (!accepted)
                                    {
                                        return new AgentOperationInfo
                                        {
                                            Failed = true,
                                            Message =
                                                "화면 깨우기 요청 실패"
                                        };
                                    }
                                }

                                return result;
                            },
                            timings,
                            cancellationToken)
                        .ConfigureAwait(false);
                operation = wake;
                if (wake?.Failed == true ||
                    wake != null && !wake.Completed)
                {
                    return FailureResult(
                        device,
                        "wake",
                        wake.Message ?? "화면 깨우기 미완료",
                        workerQueueWait,
                        elapsed.Elapsed.TotalMilliseconds,
                        timings,
                        wake);
                }

                cancellationStage = "launch";
                await Task.Delay(
                    200 + (index % 4) * 150,
                    cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                AgentOperationInfo launch =
                    await RunStageAsync(
                            "launch",
                            _launchGate,
                            () => _executor
                                .LaunchAppAndWaitAsync(
                                    device,
                                    packageName,
                                    activityName,
                                    extras,
                                    forceRestart,
                                    cancellationToken),
                            timings,
                            cancellationToken)
                        .ConfigureAwait(false);
                operation = launch;
                if (launch?.Completed != true)
                {
                    return FailureResult(
                        device,
                        "launch",
                        launch?.Message ??
                            "APP_STATE_ACTIVE 확인 시간 초과",
                        workerQueueWait,
                        elapsed.Elapsed.TotalMilliseconds,
                        timings,
                        launch);
                }

                cancellationStage = "capture";
                await Task.Delay(
                    300 + (index % 3) * 200,
                    cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                AgentOperationInfo capture =
                    await RunStageAsync(
                            "capture",
                            _captureGate,
                            () => _executor
                                .StartCaptureUiAndWaitAsync(
                                    device,
                                    cancellationToken),
                            timings,
                            cancellationToken)
                        .ConfigureAwait(false);
                operation = capture;
                if (capture?.Completed != true)
                {
                    return FailureResult(
                        device,
                        "capture",
                        capture?.Message ??
                            "첫 스트림 시작 확인 시간 초과",
                        workerQueueWait,
                        elapsed.Elapsed.TotalMilliseconds,
                        timings,
                        capture);
                }

                return new FleetDeviceResult
                {
                    Device = device,
                    Success = true,
                    Stage = "completed",
                    Message = "기기 실행 및 캡처 시작 완료",
                    Operation = capture,
                    WorkerQueueWaitMilliseconds =
                        workerQueueWait,
                    TotalManagerElapsedMilliseconds =
                        elapsed.Elapsed.TotalMilliseconds,
                    StageTimings = timings.ToArray()
                };
            }
            catch (OperationCanceledException)
            {
                return CancelledResult(
                    device,
                    cancellationStage,
                    "작업 취소",
                    workerQueueWait,
                    elapsed.Elapsed.TotalMilliseconds,
                    timings,
                    operation);
            }
            catch (Exception ex)
            {
                return FailureResult(
                    device,
                    "exception",
                    $"{ex.GetType().Name}: {ex.Message}",
                    workerQueueWait,
                    elapsed.Elapsed.TotalMilliseconds,
                    timings,
                    operation);
            }
        }

        private async Task<FleetDeviceResult> RunStopFlowAsync(
            QuestEndpoint device,
            double workerQueueWait,
            bool goHome,
            CancellationToken cancellationToken)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            var timings = new List<FleetStageTiming>(1);
            try
            {
                bool ok = await RunStageAsync(
                        "stopAll",
                        _stopGate,
                        () => _executor.StopAllAsync(
                            device,
                            goHome,
                            cancellationToken),
                        timings,
                        cancellationToken)
                    .ConfigureAwait(false);
                return new FleetDeviceResult
                {
                    Device = device,
                    Success = ok,
                    Stage = "stopAll",
                    Message = ok
                        ? "전체 종료 완료"
                        : "전체 종료 실패",
                    WorkerQueueWaitMilliseconds =
                        workerQueueWait,
                    TotalManagerElapsedMilliseconds =
                        elapsed.Elapsed.TotalMilliseconds,
                    StageTimings = timings.ToArray()
                };
            }
            catch (OperationCanceledException)
            {
                return CancelledResult(
                    device,
                    "stopAll",
                    "작업 취소",
                    workerQueueWait,
                    elapsed.Elapsed.TotalMilliseconds,
                    timings);
            }
            catch (Exception ex)
            {
                return FailureResult(
                    device,
                    "exception",
                    $"{ex.GetType().Name}: {ex.Message}",
                    workerQueueWait,
                    elapsed.Elapsed.TotalMilliseconds,
                    timings);
            }
        }

        private static async Task<T> RunStageAsync<T>(
            string stage,
            SemaphoreSlim gate,
            Func<Task<T>> action,
            ICollection<FleetStageTiming> timings,
            CancellationToken cancellationToken)
        {
            Stopwatch queue = Stopwatch.StartNew();
            Stopwatch manager = new();
            bool acquired = false;
            bool started = false;
            bool completed = false;
            bool cancelled = false;
            string reason = string.Empty;
            try
            {
                await gate.WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
                acquired = true;
                queue.Stop();
                cancellationToken.ThrowIfCancellationRequested();
                started = true;
                manager.Start();
                T result =
                    await action().ConfigureAwait(false);
                completed = true;
                return result;
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                reason = "Cancelled";
                throw;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name;
                throw;
            }
            finally
            {
                queue.Stop();
                manager.Stop();
                if (acquired)
                {
                    gate.Release();
                }

                timings.Add(
                    new FleetStageTiming
                    {
                        Stage = stage,
                        QueueWaitMilliseconds =
                            queue.Elapsed.TotalMilliseconds,
                        ManagerElapsedMilliseconds =
                            manager.Elapsed.TotalMilliseconds,
                        Started = started,
                        Completed = completed,
                        Cancelled = cancelled,
                        Reason = completed
                            ? "Completed"
                            : reason
                    });
            }
        }

        private static QuestEndpoint[] SelectTargets(
            IEnumerable<QuestEndpoint> devices) =>
            devices?
                .Where(device =>
                    device != null &&
                    !string.IsNullOrWhiteSpace(device.Host))
                .Take(MaximumConcurrentDevices)
                .ToArray() ??
            Array.Empty<QuestEndpoint>();

        private static SemaphoreSlim CreateGate(
            int maxConcurrency)
        {
            int bounded = Math.Clamp(
                maxConcurrency,
                1,
                MaximumConcurrentDevices);
            return new SemaphoreSlim(bounded, bounded);
        }

        private static FleetDeviceResult FailureResult(
            QuestEndpoint device,
            string stage,
            string message,
            double workerQueueWait,
            double managerElapsed,
            IReadOnlyCollection<FleetStageTiming> timings,
            AgentOperationInfo? operation = null) =>
            new()
            {
                Device = device,
                Stage = stage,
                Message = message,
                Operation = operation,
                WorkerQueueWaitMilliseconds =
                    workerQueueWait,
                TotalManagerElapsedMilliseconds =
                    managerElapsed,
                StageTimings = timings.ToArray()
            };

        private static FleetDeviceResult CancelledResult(
            QuestEndpoint device,
            string cancellationStage,
            string message,
            double workerQueueWait,
            double managerElapsed,
            IReadOnlyCollection<FleetStageTiming> timings,
            AgentOperationInfo? operation = null) =>
            new()
            {
                Device = device,
                Cancelled = true,
                Stage = "cancelled",
                CancellationStage = cancellationStage,
                Message = message,
                Operation = operation,
                WorkerQueueWaitMilliseconds =
                    workerQueueWait,
                TotalManagerElapsedMilliseconds =
                    managerElapsed,
                StageTimings = timings.ToArray()
            };

        private sealed class AgentApiFleetOperationExecutor :
            IQuestFleetOperationExecutor
        {
            public Task<AgentOperationInfo>
                WakeScreenAndWaitAsync(
                    QuestEndpoint device,
                    CancellationToken cancellationToken) =>
                AgentApi.WakeScreenAndWaitAsync(
                    device.Host,
                    device.Port,
                    keepAwake: true,
                    completionTimeout: TimeSpan.FromSeconds(5),
                    cancellationToken: cancellationToken,
                    expectedDeviceId: device.DeviceId);

            public Task<bool> WakeScreenAsync(
                QuestEndpoint device,
                CancellationToken cancellationToken) =>
                AgentApi.WakeScreenAsync(
                    device.Host,
                    device.Port,
                    keepAwake: true,
                    cancellationToken,
                    expectedDeviceId: device.DeviceId);

            public Task<AgentOperationInfo>
                LaunchAppAndWaitAsync(
                    QuestEndpoint device,
                    string packageName,
                    string activityName,
                    object? extras,
                    bool forceRestart,
                    CancellationToken cancellationToken) =>
                AgentApi.LaunchAppAndWaitAsync(
                    device.Host,
                    device.Port,
                    packageName,
                    activityName,
                    extras,
                    forceRestart,
                    completionTimeout: TimeSpan.FromSeconds(15),
                    cancellationToken,
                    expectedDeviceId: device.DeviceId);

            public Task<AgentOperationInfo>
                StartCaptureUiAndWaitAsync(
                    QuestEndpoint device,
                    CancellationToken cancellationToken) =>
                AgentApi.StartCaptureUiAndWaitAsync(
                    device.Host,
                    device.Port,
                    completionTimeout: TimeSpan.FromSeconds(45),
                    cancellationToken,
                    expectedDeviceId: device.DeviceId,
                    captureIntentContext:
                        device.CaptureIntentContext);

            public Task<bool> StopAllAsync(
                QuestEndpoint device,
                bool goHome,
                CancellationToken cancellationToken) =>
                AgentApi.StopAllStoryWingFastAsync(
                    device.Host,
                    device.Port,
                    goHome,
                    cancellationToken: cancellationToken,
                    expectedDeviceId: device.DeviceId);
        }
    }
}
