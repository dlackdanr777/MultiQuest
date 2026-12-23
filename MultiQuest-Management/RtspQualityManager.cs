using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management
{
    // WPF 수신 최적화 프로파일 ? 현장 환경에 맞게 MainWindow._operationProfile 로 선택
    public enum RtspOperationProfile
    {
        Stability,   // 저사양/불안정 네트워크: 끊김 방지 우선, 큰 캐시
        Balanced,    // 기본 균형 모드
        Quality      // 고사양/고속 네트워크: 지연 최소화, 화질 우선
    }

    public enum RtspQualityObservationState
    {
        UNKNOWN,
        OBSERVING,
        HEALTHY,
        DEGRADED,
        RECOVERING
    }

    public sealed class RtspQualityObservationSample
    {
        public DateTimeOffset SampledAtUtc { get; init; } =
            DateTimeOffset.UtcNow;
        public double? AgentResponseElapsedMilliseconds { get; init; }
        public long? EncodedFrameCount { get; init; }
        public long? DecodedVideoBlocks { get; init; }
        public long? DisplayedPictures { get; init; }
        public long? BufferingEventCount { get; init; }
        public double? PcTimingMilliseconds { get; init; }
    }

    public sealed class RtspQualityMetric
    {
        public bool IsValid { get; init; }
        public bool? Healthy { get; init; }
        public double? Value { get; init; }
        public double AgeMilliseconds { get; init; }
        public int ConsecutiveSamples { get; init; }
        public string Reason { get; init; } = "NoSample";
    }

    public sealed class RtspQualityObservation
    {
        public RtspQualityObservationState State { get; init; } =
            RtspQualityObservationState.UNKNOWN;
        public bool IsValid { get; init; }
        public double AgeMilliseconds { get; init; }
        public int ConsecutiveSamples { get; init; }
        public string Reason { get; init; } = "NoSample";
        public RtspQualityMetric AgentResponse { get; init; } = new();
        public RtspQualityMetric FrameProgress { get; init; } = new();
        public RtspQualityMetric DecodedDisplayed { get; init; } = new();
        public RtspQualityMetric Buffering { get; init; } = new();
        public RtspQualityMetric PcTiming { get; init; } = new();
    }

    public sealed class RtspQualityProductionSampleInput
    {
        public string StatusSource { get; init; } = string.Empty;
        public DateTimeOffset? StatusUpdatedAtUtc { get; init; }
        public double? AgentResponseElapsedMilliseconds { get; init; }
        public long? EncodedFrameCount { get; init; }
        public DateTime StatisticsUpdatedAtUtc { get; init; }
        public long DecodedVideoBlocks { get; init; }
        public long DisplayedPictures { get; init; }
        public long BufferingEventCount { get; init; }
        public DateTimeOffset SampledAtUtc { get; init; }
    }

    public static class RtspQualityProductionFeedPolicy
    {
        private static readonly TimeSpan SourceFreshness =
            TimeSpan.FromSeconds(15);

        public static bool IsStatusEvidenceCurrent(
            string? statusSource,
            DateTimeOffset? statusUpdatedAtUtc,
            DateTimeOffset sampledAtUtc)
        {
            if (!string.Equals(
                    statusSource,
                    "Agent",
                    StringComparison.OrdinalIgnoreCase) ||
                !statusUpdatedAtUtc.HasValue ||
                sampledAtUtc == default)
            {
                return false;
            }

            TimeSpan statusAge =
                sampledAtUtc -
                statusUpdatedAtUtc.Value;
            return statusAge >= TimeSpan.Zero &&
                statusAge <= SourceFreshness;
        }

        public static bool IsStatusEvidenceCurrent(
            QuestAgentInfo? status,
            ConnectionDiagnosticSnapshot diagnostic,
            DateTimeOffset sampledAtUtc)
        {
            ArgumentNullException.ThrowIfNull(
                diagnostic);
            if (status?.ReceivedAtUtc is not
                { } receivedAtUtc)
            {
                return IsStatusEvidenceCurrent(
                    diagnostic.StatusSource,
                    diagnostic.LastStatusResponseUtc,
                    sampledAtUtc);
            }

            if (diagnostic.CollectedAtUtc >
                    receivedAtUtc &&
                !string.Equals(
                    diagnostic.StatusSource,
                    "Agent",
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return IsStatusEvidenceCurrent(
                "Agent",
                receivedAtUtc,
                sampledAtUtc);
        }

        public static bool TryCreateSample(
            RtspQualityProductionSampleInput? input,
            out RtspQualityObservationSample? sample)
        {
            sample = null;
            if (input == null ||
                input.SampledAtUtc == default ||
                input.StatisticsUpdatedAtUtc == default ||
                input.DecodedVideoBlocks < 0 ||
                input.DisplayedPictures < 0 ||
                input.BufferingEventCount < 0 ||
                input.EncodedFrameCount < 0)
            {
                return false;
            }

            DateTime statisticsUpdatedUtc =
                input.StatisticsUpdatedAtUtc.Kind ==
                    DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(
                        input.StatisticsUpdatedAtUtc,
                        DateTimeKind.Utc)
                    : input.StatisticsUpdatedAtUtc.ToUniversalTime();
            var statisticsUpdatedAtUtc =
                new DateTimeOffset(statisticsUpdatedUtc);
            TimeSpan statisticsAge =
                input.SampledAtUtc -
                statisticsUpdatedAtUtc;
            if (!IsStatusEvidenceCurrent(
                    input.StatusSource,
                    input.StatusUpdatedAtUtc,
                    input.SampledAtUtc) ||
                statisticsAge < TimeSpan.Zero ||
                statisticsAge > SourceFreshness)
            {
                return false;
            }

            sample = new RtspQualityObservationSample
            {
                SampledAtUtc = input.SampledAtUtc,
                AgentResponseElapsedMilliseconds =
                    input.AgentResponseElapsedMilliseconds,
                EncodedFrameCount = input.EncodedFrameCount,
                DecodedVideoBlocks = input.DecodedVideoBlocks,
                DisplayedPictures = input.DisplayedPictures,
                BufferingEventCount = input.BufferingEventCount,
                PcTimingMilliseconds =
                    statisticsAge.TotalMilliseconds
            };
            return true;
        }
    }

    public static class RtspQualityObservationPolicy
    {
        public static bool? EvaluateCorroboratedEvidence(
            IEnumerable<RtspQualityMetric> metrics)
        {
            ArgumentNullException.ThrowIfNull(metrics);
            int healthy = 0;
            int degraded = 0;
            foreach (RtspQualityMetric metric in metrics)
            {
                if (!metric.IsValid)
                {
                    continue;
                }

                if (metric.Healthy == true)
                {
                    healthy++;
                }
                else if (metric.Healthy == false)
                {
                    degraded++;
                }
            }

            if (degraded >= 2)
            {
                return false;
            }

            return healthy >= 2 && degraded == 0
                ? true
                : null;
        }

        public static RtspQualityObservationState Advance(
            RtspQualityObservationState current,
            bool? healthyEvidence,
            int consecutiveHealthy,
            int consecutiveDegraded)
        {
            if (current ==
                RtspQualityObservationState.DEGRADED)
            {
                return healthyEvidence == true
                    ? consecutiveHealthy >= 3
                        ? RtspQualityObservationState.HEALTHY
                        : RtspQualityObservationState.RECOVERING
                    : RtspQualityObservationState.DEGRADED;
            }

            if (current ==
                RtspQualityObservationState.RECOVERING)
            {
                return healthyEvidence == false
                    ? RtspQualityObservationState.DEGRADED
                    : consecutiveHealthy >= 3
                        ? RtspQualityObservationState.HEALTHY
                        : RtspQualityObservationState.RECOVERING;
            }

            if (current ==
                RtspQualityObservationState.HEALTHY)
            {
                return healthyEvidence == false
                    ? RtspQualityObservationState.OBSERVING
                    : RtspQualityObservationState.HEALTHY;
            }

            if (healthyEvidence == true &&
                consecutiveHealthy >= 2)
            {
                return RtspQualityObservationState.HEALTHY;
            }

            if (healthyEvidence == false &&
                consecutiveDegraded >= 3)
            {
                return RtspQualityObservationState.DEGRADED;
            }

            return RtspQualityObservationState.OBSERVING;
        }
    }

    /// <summary>
    /// 다중 RTSP 스트림의 성능을 모니터링하고 동적으로 품질을 조절합니다.
    /// </summary>
    public sealed class RtspQualityManager : IDisposable
    {
        private readonly ConcurrentDictionary<string, StreamMetrics> _metrics = new();
        private readonly System.Threading.Timer _monitorTimer;
        private bool _disposed;

        // 품질 레벨 정의 (네트워크 캐시 크기는 RtspTileViewModel.GetNetworkCachingValueByProfile 이 결정)
        public enum QualityLevel
        {
            Ultra,   // 최고 품질
            High,    // 고품질
            Medium,  // 중품질
            Low,     // 저품질: avcodec-fast 활성화
            Minimal  // 최소 품질: avcodec-fast 활성화, 최대 캐시
        }

        // 시스템 성능 임계값
        private const int MaxConcurrentStreams_Ultra = 4;    // Ultra: 4대
        private const int MaxConcurrentStreams_High = 8;     // High: 8대
        private const int MaxConcurrentStreams_Medium = 12;  // Medium: 12대
        private const int MaxConcurrentStreams_Low = 16;     // Low: 16대

        // 버퍼링 임계값
        private const double BufferingThreshold_Upgrade = 0.02;   // 2% 이하면 업그레이드
        private const double BufferingThreshold_Downgrade = 0.10; // 10% 이상이면 다운그레이드

        public RtspQualityManager()
        {
            // 5초마다 성능 모니터링
            _monitorTimer = new System.Threading.Timer(MonitorPerformance, null, 5000, 5000);
        }

        /// <summary>
        /// 스트림 시작 시 호출
        /// </summary>
        public QualityLevel RegisterStream(string streamId, int activeStreamCount)
        {
            var metrics = new StreamMetrics
            {
                StreamId = streamId,
                StartTime = DateTime.UtcNow,
                CurrentQuality = DetermineInitialQuality(activeStreamCount)
            };

            _metrics[streamId] = metrics;
            return metrics.CurrentQuality;
        }

        /// <summary>
        /// 버퍼링 이벤트 기록
        /// </summary>
        public void RecordBuffering(string streamId)
        {
            if (_metrics.TryGetValue(streamId, out var metrics))
            {
                Interlocked.Increment(ref metrics.BufferingCount);
                metrics.LastBufferingTime = DateTime.UtcNow;
            }
        }

        /// <summary>
        /// 프레임 드롭 이벤트 기록
        /// </summary>
        public void RecordFrameDrop(string streamId, int droppedFrames)
        {
            if (_metrics.TryGetValue(streamId, out var metrics))
            {
                Interlocked.Add(ref metrics.DroppedFrames, droppedFrames);
            }
        }

        public RtspQualityObservation RecordQualityObservation(
            string streamId,
            RtspQualityObservationSample sample)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
            ArgumentNullException.ThrowIfNull(sample);
            if (!_metrics.TryGetValue(
                    streamId,
                    out StreamMetrics metrics))
            {
                return new RtspQualityObservation
                {
                    Reason = "StreamNotRegistered"
                };
            }

            DateTimeOffset sampledAt =
                sample.SampledAtUtc == default
                    ? DateTimeOffset.UtcNow
                    : sample.SampledAtUtc;
            lock (metrics)
            {
                metrics.AgentResponse.Update(
                    EvaluateTiming(
                        sample.AgentResponseElapsedMilliseconds,
                        1_000,
                        "AgentResponse"),
                    sampledAt);
                UpdateCounter(
                    metrics.FrameProgress,
                    sample.EncodedFrameCount,
                    sampledAt,
                    "FrameProgress");
                UpdateDecodedDisplayed(
                    metrics,
                    sample,
                    sampledAt);
                UpdateCounter(
                    metrics.Buffering,
                    sample.BufferingEventCount,
                    sampledAt,
                    "Buffering",
                    healthyWhenAdvanced: false,
                    requireObservationWindow: false);
                metrics.PcTiming.Update(
                    EvaluateTiming(
                        sample.PcTimingMilliseconds,
                        500,
                        "PcTiming"),
                    sampledAt);

                RtspQualityMetric[] metricSnapshots =
                [
                    metrics.AgentResponse.Snapshot(sampledAt),
                    metrics.FrameProgress.Snapshot(sampledAt),
                    metrics.DecodedDisplayed.Snapshot(sampledAt),
                    metrics.Buffering.Snapshot(sampledAt),
                    metrics.PcTiming.Snapshot(sampledAt)
                ];
                bool? evidence =
                    RtspQualityObservationPolicy
                        .EvaluateCorroboratedEvidence(
                            metricSnapshots);
                if (evidence == true)
                {
                    metrics.ConsecutiveHealthySamples++;
                    metrics.ConsecutiveDegradedSamples = 0;
                }
                else if (evidence == false)
                {
                    metrics.ConsecutiveHealthySamples = 0;
                    metrics.ConsecutiveDegradedSamples++;
                }
                else
                {
                    metrics.ConsecutiveHealthySamples = 0;
                    metrics.ConsecutiveDegradedSamples = 0;
                }

                metrics.ObservationState =
                    RtspQualityObservationPolicy.Advance(
                        metrics.ObservationState,
                        evidence,
                        metrics.ConsecutiveHealthySamples,
                        metrics.ConsecutiveDegradedSamples);
                metrics.LastObservationUtc = sampledAt;
                metrics.LastObservationReason =
                    evidence == true
                        ? "CorroboratedHealthySignals"
                        : evidence == false
                            ? "CorroboratedDegradedSignals"
                            : "InsufficientCorroboratingSignals";
                return BuildObservation(metrics, sampledAt);
            }
        }

        public RtspQualityObservation GetQualityObservation(
            string streamId,
            DateTimeOffset? nowUtc = null)
        {
            DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
            if (!_metrics.TryGetValue(
                    streamId,
                    out StreamMetrics metrics))
            {
                return new RtspQualityObservation
                {
                    Reason = "StreamNotRegistered"
                };
            }

            lock (metrics)
            {
                return BuildObservation(metrics, now);
            }
        }

        /// <summary>
        /// 스트림 종료 시 호출
        /// </summary>
        public void UnregisterStream(string streamId)
        {
            _metrics.TryRemove(streamId, out _);
        }

        /// <summary>
        /// 현재 품질 레벨 가져오기
        /// </summary>
        public QualityLevel GetCurrentQuality(string streamId)
        {
            return _metrics.TryGetValue(streamId, out var metrics) 
                ? metrics.CurrentQuality 
                : QualityLevel.Medium;
        }

        /// <summary>
        /// 스트림 정보 가져오기 (UI 바인딩용)
        /// </summary>
        public StreamInfo GetStreamInfo(string streamId)
        {
            if (!_metrics.TryGetValue(streamId, out var metrics))
                return null;

            var elapsed = (DateTime.UtcNow - metrics.StartTime).TotalSeconds;
            var bufferingRate = elapsed > 0 ? metrics.BufferingCount / elapsed : 0;

            return new StreamInfo
            {
                StreamId = streamId,
                CurrentQuality = metrics.CurrentQuality,
                BufferingRate = bufferingRate,
                BufferingCount = metrics.BufferingCount,
                DroppedFrames = metrics.DroppedFrames,
                Uptime = elapsed,
                QualityObservation =
                    GetQualityObservation(streamId)
            };
        }

        /// <summary>
        /// 스트림 정보 (읽기 전용)
        /// </summary>
        public class StreamInfo
        {
            public string StreamId { get; set; }
            public QualityLevel CurrentQuality { get; set; }
            public double BufferingRate { get; set; }
            public int BufferingCount { get; set; }
            public int DroppedFrames { get; set; }
            public double Uptime { get; set; }
            public RtspQualityObservation QualityObservation
            {
                get;
                set;
            }
        }

        /// <summary>
        /// 품질 레벨에 따른 VLC 옵션 반환
        /// </summary>
        public static string[] GetVlcOptions(QualityLevel quality)
        {
            return quality switch
            {
                QualityLevel.Ultra => new[]
                {
                    ":rtsp-tcp",
                    ":network-caching=1000",
                    ":live-caching=1000",
                    ":clock-jitter=0",
                    ":drop-late-frames",
                    ":skip-frames"
                },

                QualityLevel.High => new[]
                {
                    ":rtsp-tcp",
                    ":network-caching=1000",
                    ":live-caching=1000",
                    ":clock-jitter=0",
                    ":drop-late-frames",
                    ":skip-frames"
                },

                QualityLevel.Medium => new[]
                {
                    ":rtsp-tcp",
                    ":network-caching=1200",
                    ":live-caching=1200",
                    ":clock-jitter=0",
                    ":drop-late-frames",
                    ":skip-frames"
                },

                QualityLevel.Low => new[]
                {
                    ":rtsp-tcp",
                    ":network-caching=2500",
                    ":live-caching=2500",
                    ":clock-jitter=0",
                    ":drop-late-frames",
                    ":skip-frames",
                    ":avcodec-fast",
                    ":no-audio"
                },

                QualityLevel.Minimal => new[]
                {
                    ":rtsp-tcp",
                    ":network-caching=3500",
                    ":live-caching=3500",
                    ":clock-jitter=0",
                    ":drop-late-frames",
                    ":skip-frames",
                    ":avcodec-fast",
                    ":no-audio"
                },

                _ => GetVlcOptions(QualityLevel.Medium)
            };
        }

        /// <summary>
        /// 품질 레벨 설명
        /// </summary>
        public static string GetQualityDescription(QualityLevel quality)
        {
            return quality switch
            {
                QualityLevel.Ultra => "Ultra",
                QualityLevel.High => "High",
                QualityLevel.Medium => "Medium",
                QualityLevel.Low => "Low",
                QualityLevel.Minimal => "Minimal",
                _ => "Medium"
            };
        }

        /// <summary>
        /// 초기 품질 결정 (동시 스트림 수 기반)
        /// </summary>
        private QualityLevel DetermineInitialQuality(int activeStreamCount)
        {
            if (activeStreamCount <= MaxConcurrentStreams_Ultra)
                return QualityLevel.Ultra;

            if (activeStreamCount <= MaxConcurrentStreams_High)
                return QualityLevel.High;

            if (activeStreamCount <= MaxConcurrentStreams_Medium)
                return QualityLevel.Medium;

            if (activeStreamCount <= MaxConcurrentStreams_Low)
                return QualityLevel.Low;

            return QualityLevel.Minimal;
        }

        /// <summary>
        /// 주기적으로 성능 모니터링 및 품질 조정
        /// </summary>
        private void MonitorPerformance(object state)
        {
            if (_disposed) return;

            try
            {
                int activeCount = _metrics.Count;

                foreach (var kvp in _metrics.ToArray())
                {
                    var metrics = kvp.Value;
                    var elapsed = (DateTime.UtcNow - metrics.StartTime).TotalSeconds;

                    if (elapsed < 10) continue; // 최소 10초 동안 데이터 수집

                    // 버퍼링 비율 계산
                    double bufferingRate = metrics.BufferingCount / elapsed;

                    // 품질 조정 결정
                    var newQuality = DecideQualityAdjustment(
                        metrics.CurrentQuality,
                        bufferingRate,
                        activeCount);

                    if (newQuality != metrics.CurrentQuality)
                    {
                        metrics.CurrentQuality = newQuality;
                        metrics.QualityChangedTime = DateTime.UtcNow;

                        Debug.WriteLine(
                            $"[RTSP Quality] {metrics.StreamId}: " +
                            $"{metrics.CurrentQuality} → {newQuality} " +
                            $"(버퍼링률: {bufferingRate:F3}/s, 활성: {activeCount})");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RTSP Quality] 모니터링 오류: {ex.Message}");
            }
        }

        /// <summary>
        /// 품질 조정 결정
        /// </summary>
        private QualityLevel DecideQualityAdjustment(
            QualityLevel current,
            double bufferingRate,
            int activeStreamCount)
        {
            // 버퍼링이 많으면 품질 다운
            if (bufferingRate > BufferingThreshold_Downgrade)
            {
                return current switch
                {
                    QualityLevel.Ultra => QualityLevel.High,
                    QualityLevel.High => QualityLevel.Medium,
                    QualityLevel.Medium => QualityLevel.Low,
                    QualityLevel.Low => QualityLevel.Minimal,
                    _ => current
                };
            }

            // 버퍼링이 거의 없고 여유 있으면 품질 업
            if (bufferingRate < BufferingThreshold_Upgrade)
            {
                // 동시 스트림 수에 따른 최대 품질 제한
                var maxAllowedQuality = DetermineInitialQuality(activeStreamCount);

                var upgraded = current switch
                {
                    QualityLevel.Minimal => QualityLevel.Low,
                    QualityLevel.Low => QualityLevel.Medium,
                    QualityLevel.Medium => QualityLevel.High,
                    QualityLevel.High => QualityLevel.Ultra,
                    _ => current
                };

                // 허용된 최대 품질을 넘지 않도록
                return upgraded > maxAllowedQuality ? maxAllowedQuality : upgraded;
            }

            return current;
        }

        private static RtspQualityMetric EvaluateTiming(
            double? value,
            double degradedAtMilliseconds,
            string reasonPrefix)
        {
            if (!value.HasValue ||
                !double.IsFinite(value.Value) ||
                value.Value < 0)
            {
                return new RtspQualityMetric
                {
                    Reason = $"{reasonPrefix}Unavailable"
                };
            }

            bool healthy =
                value.Value < degradedAtMilliseconds;
            return new RtspQualityMetric
            {
                Healthy = healthy,
                Value = value.Value,
                Reason = healthy
                    ? $"{reasonPrefix}Healthy"
                    : $"{reasonPrefix}Slow"
            };
        }

        private static void UpdateCounter(
            QualityMetricTracker tracker,
            long? value,
            DateTimeOffset sampledAt,
            string reasonPrefix,
            bool healthyWhenAdvanced = true,
            bool requireObservationWindow = true)
        {
            if (!value.HasValue || value.Value < 0)
            {
                tracker.Update(
                    new RtspQualityMetric
                    {
                        Reason = $"{reasonPrefix}Unavailable"
                    },
                    sampledAt);
                return;
            }

            if (!tracker.Counter.HasValue)
            {
                tracker.Counter = value.Value;
                tracker.CounterTime = sampledAt;
                tracker.Update(
                    new RtspQualityMetric
                    {
                        Value = 0,
                        Reason = $"{reasonPrefix}Baseline"
                    },
                    sampledAt);
                return;
            }

            long previous = tracker.Counter.Value;
            double elapsed =
                Math.Max(
                    0,
                    (sampledAt - tracker.CounterTime)
                        .TotalMilliseconds);
            tracker.Counter = value.Value;
            tracker.CounterTime = sampledAt;
            if (value.Value < previous)
            {
                tracker.Update(
                    new RtspQualityMetric
                    {
                        Value = 0,
                        Reason = $"{reasonPrefix}Reset"
                    },
                    sampledAt);
                return;
            }

            bool advanced = value.Value > previous;
            bool healthy = healthyWhenAdvanced
                ? advanced
                : !advanced;
            bool observing =
                requireObservationWindow &&
                elapsed < 2_000 &&
                !advanced;
            tracker.Update(
                new RtspQualityMetric
                {
                    Healthy = observing ? null : healthy,
                    Value = value.Value - previous,
                    Reason = observing
                        ? $"{reasonPrefix}Observing"
                        : healthy
                            ? $"{reasonPrefix}Healthy"
                            : $"{reasonPrefix}Degraded"
                },
                sampledAt);
        }

        private static void UpdateDecodedDisplayed(
            StreamMetrics metrics,
            RtspQualityObservationSample sample,
            DateTimeOffset sampledAt)
        {
            if (!sample.DecodedVideoBlocks.HasValue ||
                !sample.DisplayedPictures.HasValue ||
                sample.DecodedVideoBlocks.Value < 0 ||
                sample.DisplayedPictures.Value < 0)
            {
                metrics.DecodedDisplayed.Update(
                    new RtspQualityMetric
                    {
                        Reason = "DecodedDisplayedUnavailable"
                    },
                    sampledAt);
                return;
            }

            if (!metrics.DecodedVideoBlocks.HasValue ||
                !metrics.DisplayedPictures.HasValue)
            {
                metrics.DecodedVideoBlocks =
                    sample.DecodedVideoBlocks.Value;
                metrics.DisplayedPictures =
                    sample.DisplayedPictures.Value;
                metrics.DecodedDisplayedTime = sampledAt;
                metrics.DecodedDisplayed.Update(
                    new RtspQualityMetric
                    {
                        Value = 0,
                        Reason = "DecodedDisplayedBaseline"
                    },
                    sampledAt);
                return;
            }

            long decodedDelta =
                sample.DecodedVideoBlocks.Value -
                metrics.DecodedVideoBlocks.Value;
            long displayedDelta =
                sample.DisplayedPictures.Value -
                metrics.DisplayedPictures.Value;
            double elapsed =
                Math.Max(
                    0,
                    (sampledAt - metrics.DecodedDisplayedTime)
                        .TotalMilliseconds);
            metrics.DecodedVideoBlocks =
                sample.DecodedVideoBlocks.Value;
            metrics.DisplayedPictures =
                sample.DisplayedPictures.Value;
            metrics.DecodedDisplayedTime = sampledAt;
            if (decodedDelta < 0 || displayedDelta < 0)
            {
                metrics.DecodedDisplayed.Update(
                    new RtspQualityMetric
                    {
                        Reason = "DecodedDisplayedReset"
                    },
                    sampledAt);
                return;
            }

            bool advanced =
                decodedDelta > 0 &&
                displayedDelta > 0;
            bool observing = elapsed < 2_000 &&
                !advanced;
            metrics.DecodedDisplayed.Update(
                new RtspQualityMetric
                {
                    Healthy = observing
                        ? null
                        : advanced,
                    Value = displayedDelta,
                    Reason = observing
                        ? "DecodedDisplayedObserving"
                        : advanced
                            ? "DecodedAndDisplayedAdvanced"
                            : "DecodedOrDisplayedStalled"
                },
                sampledAt);
        }

        private static RtspQualityObservation BuildObservation(
            StreamMetrics metrics,
            DateTimeOffset nowUtc)
        {
            double age = metrics.LastObservationUtc ==
                default
                ? 0
                : Math.Max(
                    0,
                    (nowUtc - metrics.LastObservationUtc)
                        .TotalMilliseconds);
            bool stale =
                age > 15_000 ||
                metrics.LastObservationUtc == default;
            RtspQualityMetric agent =
                metrics.AgentResponse.Snapshot(nowUtc);
            RtspQualityMetric frames =
                metrics.FrameProgress.Snapshot(nowUtc);
            RtspQualityMetric decoded =
                metrics.DecodedDisplayed.Snapshot(nowUtc);
            RtspQualityMetric buffering =
                metrics.Buffering.Snapshot(nowUtc);
            RtspQualityMetric pcTiming =
                metrics.PcTiming.Snapshot(nowUtc);
            return new RtspQualityObservation
            {
                State = stale
                    ? RtspQualityObservationState.UNKNOWN
                    : metrics.ObservationState,
                IsValid = !stale,
                AgeMilliseconds = age,
                ConsecutiveSamples =
                    metrics.ConsecutiveHealthySamples +
                    metrics.ConsecutiveDegradedSamples,
                Reason = stale
                    ? "ObservationStale"
                    : metrics.LastObservationReason,
                AgentResponse = agent,
                FrameProgress = frames,
                DecodedDisplayed = decoded,
                Buffering = buffering,
                PcTiming = pcTiming
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _monitorTimer?.Dispose();
            _metrics.Clear();
        }

        /// <summary>
        /// 스트림별 성능 메트릭
        /// </summary>
        private class StreamMetrics
        {
            public string StreamId { get; set; }
            public DateTime StartTime { get; set; }
            public QualityLevel CurrentQuality { get; set; }
            public int BufferingCount;
            public int DroppedFrames;
            public DateTime LastBufferingTime { get; set; }
            public DateTime QualityChangedTime { get; set; }
            public RtspQualityObservationState ObservationState
            {
                get;
                set;
            } = RtspQualityObservationState.UNKNOWN;
            public DateTimeOffset LastObservationUtc { get; set; }
            public string LastObservationReason { get; set; } =
                "NoSample";
            public int ConsecutiveHealthySamples { get; set; }
            public int ConsecutiveDegradedSamples { get; set; }
            public QualityMetricTracker AgentResponse { get; } = new();
            public QualityMetricTracker FrameProgress { get; } = new();
            public QualityMetricTracker DecodedDisplayed { get; } = new();
            public QualityMetricTracker Buffering { get; } = new();
            public QualityMetricTracker PcTiming { get; } = new();
            public long? DecodedVideoBlocks { get; set; }
            public long? DisplayedPictures { get; set; }
            public DateTimeOffset DecodedDisplayedTime { get; set; }
        }

        private sealed class QualityMetricTracker
        {
            private RtspQualityMetric _metric = new();
            private DateTimeOffset _updatedAt;
            private int _consecutiveSamples;
            public long? Counter { get; set; }
            public DateTimeOffset CounterTime { get; set; }

            public void Update(
                RtspQualityMetric metric,
                DateTimeOffset updatedAt)
            {
                if (metric.Healthy.HasValue &&
                    _metric.Healthy == metric.Healthy)
                {
                    _consecutiveSamples++;
                }
                else
                {
                    _consecutiveSamples =
                        metric.Healthy.HasValue ? 1 : 0;
                }

                _metric = metric;
                _updatedAt = updatedAt;
            }

            public RtspQualityMetric Snapshot(
                DateTimeOffset nowUtc)
            {
                double age = _updatedAt == default
                    ? 0
                    : Math.Max(
                        0,
                        (nowUtc - _updatedAt)
                            .TotalMilliseconds);
                return new RtspQualityMetric
                {
                    IsValid =
                        _metric.Healthy.HasValue &&
                        age <= 15_000,
                    Healthy = _metric.Healthy,
                    Value = _metric.Value,
                    AgeMilliseconds = age,
                    ConsecutiveSamples =
                        _consecutiveSamples,
                    Reason = _updatedAt == default
                        ? "NoSample"
                        : age > 15_000
                            ? "Stale"
                            : _metric.Reason
                };
            }
        }
    }
}
