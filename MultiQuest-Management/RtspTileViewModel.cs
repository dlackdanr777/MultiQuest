using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

using VlcLib = LibVLCSharp.Shared.LibVLC;
using VlcMedia = LibVLCSharp.Shared.Media;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;
using VlcFromType = LibVLCSharp.Shared.FromType;

using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;

using ThreadingTimer = System.Threading.Timer;

namespace MultiQuest_Management
{
    public sealed partial class RtspTileViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly VlcLib _libVlc;
        private readonly RtspQualityManager _qualityManager;
        private readonly bool _disableHardwareDecoding;
        private volatile RtspOperationProfile _profile;
        private volatile RtspOperationProfile _nextProfile436;
        internal void QueueAutoProfile436(RtspOperationProfile profile) => _nextProfile436 = profile;

        private VlcMedia? _media;
        private VlcMediaPlayer _mediaPlayer = null!;

        private string _status = "대기 중";
        private WpfBrush _statusBrush = WpfBrushes.LightGray;

        private bool _disposed;
        private int _stopInProgress;   // 0 = idle, 1 = in-progress (Interlocked)
        private RtspQualityManager.QualityLevel _currentQuality;

        private int _bufferingCount;
        private string _lastPlayedUrl = null;
        private string _qualityLevel = "-";
        private double _bufferingRate = 0.0;
        private int _networkCaching = 0;
        private bool _isPlaying = false;

        private ThreadingTimer? _healthTimer;

        private DateTime _startedAtUtc;
        private DateTime _lastVideoAliveUtc;
        private DateTime _lastTransportAliveUtc;

        private volatile bool _isFrozen = false;
        private volatile int _voutCount;

        private DateTime _errorAtUtc;
        private volatile int _errorCount;
        private int _timeChangedCount;
        private long _lastVideoAliveTick;
        private int _sessionGeneration;
        private int _evidenceSessionGeneration;
        private readonly object _evidenceLock = new();
        private ThreadingTimer? _statisticsTimer;
        private long _decodedVideoBlocks;
        private long _displayedPictures;
        private long _lostPictures;
        private long _demuxReadBytes;
        private double _demuxBitrate;
        private DateTime _statisticsUpdatedUtc;
        private string _decoderMode = "Unknown";
        private bool _firstDisplayedFrameReported;
        private readonly string? _snapshotDirectory;
        private int _outputSnapshotCount;
        private long _lastSnapshotLength;
        private DateTime _lastSnapshotAttemptUtc;
        private string _snapshotStatus = "NotStarted";
        private int _snapshotVerificationAttempts;
        private long _snapshotRequestSequence;
        private readonly object _snapshotRequestLock = new();
        private SnapshotRequest? _activeSnapshotRequest;
        private static long _createdTileCount;
        private static long _disposedTileCount;
        private static long _createdPlayerCount;
        private static long _disposedPlayerCount;
        private static long _createdMediaCount;
        private static long _disposedMediaCount;

        private sealed record SnapshotRequest(
            long RequestId,
            VlcMediaPlayer Player,
            int Generation,
            string Path,
            bool Temporary,
            bool Automatic,
            int PreviousOutputCount,
            DateTime StartedAtUtc, int? Probe = null);

        // Stability 모드는 30초, 그 외 20초
        private int FirstVideoSignalTimeoutSeconds =>
            _profile == RtspOperationProfile.Stability ? 30 : 20;

        // Stability 모드는 8초, 그 외 5초
        private int ReconnectAfterErrorMinSeconds =>
            _profile == RtspOperationProfile.Stability ? 8 : 5;

        public bool IsFrozen => _isFrozen;

        public bool HasDecodedFrame =>
            DecodedVideoBlocks > 0 &&
            DisplayedPictures > 0;

        public bool HasVideoOutputEvidence =>
            GetReadinessSnapshot().IsReady;

        public int TimeChangedCount =>
            System.Threading.Volatile.Read(ref _timeChangedCount);

        public long DecodedVideoBlocks =>
            System.Threading.Interlocked.Read(
                ref _decodedVideoBlocks);

        public long DisplayedPictures =>
            System.Threading.Interlocked.Read(
                ref _displayedPictures);

        public long LostPictures =>
            System.Threading.Interlocked.Read(
                ref _lostPictures);

        public long DemuxReadBytes =>
            System.Threading.Interlocked.Read(
                ref _demuxReadBytes);

        public double DemuxBitrate =>
            System.Threading.Volatile.Read(
                ref _demuxBitrate);

        public DateTime StatisticsUpdatedUtc =>
            _statisticsUpdatedUtc;

        public int PlayerSessionGeneration =>
            System.Threading.Volatile.Read(
                ref _sessionGeneration);

        public double PlayerAgeMilliseconds
        {
            get
            {
                DateTime startedAtUtc = _startedAtUtc;
                return startedAtUtc == default
                    ? -1
                    : Math.Max(
                        0,
                        (DateTime.UtcNow - startedAtUtc)
                            .TotalMilliseconds);
            }
        }

        public double VideoEvidenceAgeMilliseconds
        {
            get
            {
                DateTime lastVideoAliveUtc =
                    _lastVideoAliveUtc;
                if (lastVideoAliveUtc == default)
                {
                    return PlayerAgeMilliseconds;
                }

                return Math.Max(
                    0,
                    (DateTime.UtcNow - lastVideoAliveUtc)
                        .TotalMilliseconds);
            }
        }

        public bool HardwareDecodingRequested =>
            !_disableHardwareDecoding;

        public string DecoderMode => _decoderMode;

        public string StreamKey =>
            AgentIdentity.IsValidDeviceId(
                Agent.DeviceId)
                ? Agent.DeviceId
                : $"{Agent.Host}:{Agent.StatusPort}";

        public RtspVideoReadiness GetReadinessSnapshot()
        {
            return VideoReadinessPolicy.Evaluate(
                new VideoReadinessInput(
                    IsPlaying,
                    IsFrozen,
                    _voutCount,
                    DecodedVideoBlocks,
                    DisplayedPictures,
                    DemuxReadBytes,
                    TimeChangedCount,
                    SnapshotVerificationEnabled,
                    OutputSnapshotCount,
                    PlayerSessionGeneration,
                    System.Threading.Volatile.Read(
                        ref _evidenceSessionGeneration)));
        }

        public int OutputSnapshotCount =>
            System.Threading.Volatile.Read(
                ref _outputSnapshotCount);

        public long LastSnapshotLength =>
            System.Threading.Interlocked.Read(
                ref _lastSnapshotLength);

        public DateTime LastSnapshotAttemptUtc =>
            _lastSnapshotAttemptUtc;

        public string SnapshotStatus =>
            _snapshotStatus;

        public bool SnapshotVerificationEnabled =>
            true;

        public bool IsOutputVerificationPending
        {
            get
            {
                lock (_snapshotRequestLock)
                {
                    return
                        _activeSnapshotRequest !=
                            null;
                }
            }
        }

        public QuestAgentInfo Agent { get; }

        public VlcMediaPlayer MediaPlayer
        {
            get => _mediaPlayer;
            private set
            {
                if (ReferenceEquals(
                        _mediaPlayer,
                        value))
                    return;
                _mediaPlayer = value;
                OnPropertyChanged();
            }
        }

        public string Title =>
            string.IsNullOrWhiteSpace(Agent.Model)
                ? Agent.Host
                : $"{Agent.Model}";

        public string Subtitle =>
            $"{Agent.Host}:{Agent.StatusPort} / Battery {Agent.Battery}%";

        public bool IsPlaying
        {
            get => _isPlaying;
            private set
            {
                if (_isPlaying == value) return;
                _isPlaying = value;
                OnPropertyChanged();
            }
        }

        public string Status
        {
            get => _status;
            private set
            {
                if (_status == value) return;
                _status = value;
                OnPropertyChanged();
            }
        }

        public WpfBrush StatusBrush
        {
            get => _statusBrush;
            private set
            {
                if (_statusBrush == value) return;
                _statusBrush = value;
                OnPropertyChanged();
            }
        }

        public string QualityLevel
        {
            get => _qualityLevel;
            private set
            {
                if (_qualityLevel == value) return;
                _qualityLevel = value;
                OnPropertyChanged();
            }
        }

        public double BufferingRate
        {
            get => _bufferingRate;
            private set
            {
                if (Math.Abs(_bufferingRate - value) < 0.01) return;
                _bufferingRate = value;
                OnPropertyChanged();
            }
        }

        public int NetworkCaching
        {
            get => _networkCaching;
            private set
            {
                if (_networkCaching == value) return;
                _networkCaching = value;
                OnPropertyChanged();
            }
        }

        public RtspTileViewModel(
            VlcLib libVlc,
            QuestAgentInfo agent,
            RtspQualityManager qualityManager,
            bool disableHardwareDecoding = false,
            RtspOperationProfile profile = RtspOperationProfile.Balanced,
            string? snapshotDirectory = null)
        {
            _libVlc = libVlc;
            Agent = agent;
            _qualityManager = qualityManager;
            _disableHardwareDecoding = disableHardwareDecoding;
            _profile = _nextProfile436 = profile;
            _snapshotDirectory = snapshotDirectory;
            System.Threading.Interlocked.Increment(
                ref _createdTileCount);

            MediaPlayer =
                CreateMediaPlayer();
        }

        private VlcMediaPlayer CreateMediaPlayer()
        {
            var player =
                new VlcMediaPlayer(_libVlc)
                {
                    EnableHardwareDecoding =
                        !_disableHardwareDecoding,
                    Mute = true
                };
            System.Threading.Interlocked.Increment(
                ref _createdPlayerCount);

            player.Playing += (_, __) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                _isFrozen = false;
                _errorAtUtc = default;
                if (_disposed)
                    return;

                TouchTransportAlive();

                StartHealthDetector();

                SetStatus("재생 중", WpfBrushes.LightGreen);
                IsPlaying = true;
            };

            player.TimeChanged += (_, __) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                // TimeChanged는 25~30fps로 발생 → 1초에 1번만 처리 (CPU 절감)
                long now = Environment.TickCount64;
                long prev = System.Threading.Interlocked.Read(ref _lastVideoAliveTick);
                if (now - prev < 1000) return;
                System.Threading.Interlocked.Exchange(ref _lastVideoAliveTick, now);

                System.Threading.Interlocked.Increment(
                    ref _timeChangedCount);
                int generation =
                    PlayerSessionGeneration;
                lock (_evidenceLock)
                {
                    if (IsCurrentPlayer(player) &&
                        generation == PlayerSessionGeneration)
                    {
                        System.Threading.Volatile.Write(
                            ref _evidenceSessionGeneration,
                            generation);
                    }
                }
                TouchTransportAlive();
            };

            player.Vout += (_, e) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                _voutCount = e.Count;

                if (e.Count > 0)
                {
                    _isFrozen = false;

                    if (!IsPlaying)
                        IsPlaying = true;

                    SetStatus("재생 중", WpfBrushes.LightGreen);
                    RequestAutomaticOutputSnapshot();
                }
            };

            player.Buffering += (_, e) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                System.Threading.Interlocked.Increment(ref _bufferingCount);
                TouchTransportAlive();

                _qualityManager.RecordBuffering(StreamKey);

                if (!IsPlaying)
                    SetStatus("버퍼링", WpfBrushes.Khaki);
            };

            player.EncounteredError += (_, __) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                _errorCount++;
                _errorAtUtc = DateTime.UtcNow;

                SetStatus("재생 오류", WpfBrushes.OrangeRed);
                IsPlaying = false;
            };

            player.SnapshotTaken +=
                (_, args) =>
                {
                    string? retired = null;
                    SnapshotRequest? request;
                    lock (_snapshotRequestLock)
                    {
                        request =
                            _activeSnapshotRequest;
                        if (request == null ||
                            !ReferenceEquals(
                                request.Player,
                                player) ||
                            !string.Equals(
                                request.Path,
                                args.Filename,
                                StringComparison
                                    .OrdinalIgnoreCase))
                        {
                            retired = _retiredSnapshots.Take(args.Filename);
                            request = null;
                        }
                        else
                        {
                            _activeSnapshotRequest = null;
                        }
                    }

                    if (request == null)
                    {
                        if (retired != null) TryDeleteSnapshot(retired);
                        else ProbeEvent("unmatched");
                        return;
                    }
                    if (request.Probe.HasValue) ProbeEvent("callback");
                    if (!IsCurrentPlayer(player) || _disposed ||
                        request.Generation != PlayerSessionGeneration ||
                        !File.Exists(request.Path))
                    {
                        if (request.Probe.HasValue) ProbeEvent("invalidCallback");
                        if (request.Temporary) TryDeleteSnapshot(request.Path);
                        return;
                    }

                    if (request.Probe.HasValue)
                    {
                        _ = ClassifyAsync(request);
                        return;
                    }
                    long length =
                        new FileInfo(
                            request.Path).Length;
                    if (length <= 0)
                    {
                        if (request.Temporary)
                        {
                            TryDeleteSnapshot(
                                request.Path);
                        }
                        return;
                    }
                    int count;
                    lock (_evidenceLock)
                    {
                        if (!IsCurrentPlayer(player) ||
                            _disposed ||
                            request.Generation !=
                                PlayerSessionGeneration)
                        {
                            if (request.Temporary)
                            {
                                TryDeleteSnapshot(
                                    request.Path);
                            }
                            return;
                        }

                        _lastSnapshotLength = length;
                        _snapshotStatus = "Completed";
                        count =
                            System.Threading.Interlocked.Increment(
                                ref _outputSnapshotCount);
                        System.Threading.Volatile.Write(
                            ref _evidenceSessionGeneration,
                            request.Generation);
                    }
                    if (request.Temporary)
                    {
                        TryDeleteSnapshot(
                            request.Path);
                    }
                    if (count == 1)
                    {
                        VideoAliveRestored?.Invoke(
                            this,
                            EventArgs.Empty);
                    }
                };

            player.Stopped += (_, __) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                StopHealthDetector();

                if (!_isFrozen)
                    SetStatus("중지됨", WpfBrushes.LightGray);

                IsPlaying = false;
            };

            player.EndReached += (_, __) =>
            {
                if (!IsCurrentPlayer(player))
                    return;
                StopHealthDetector();

                SetStatus("스트림 종료됨", WpfBrushes.Orange);
                IsPlaying = false;
            };
            return player;
        }

        private bool IsCurrentPlayer(
            object? sender) =>
            !_disposed &&
            ReferenceEquals(
                sender,
                MediaPlayer);

        private void ReplaceMediaPlayer()
        {
            VlcMediaPlayer previous =
                MediaPlayer;
            VlcMediaPlayer replacement =
                CreateMediaPlayer();
            MediaPlayer = replacement;
            try
            {
                previous.Stop();
            }
            catch (InvalidOperationException)
            {
            }
            try
            {
                previous.Dispose();
                System.Threading.Interlocked.Increment(
                    ref _disposedPlayerCount);
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void UpdateAgent(
            QuestAgentInfo source)
        {
            if (source == null)
                return;
            Agent.Host = source.Host;
            Agent.Ip = source.Ip;
            Agent.StatusPort =
                source.StatusPort;
            Agent.RtspPort =
                source.RtspPort;
            Agent.RtspUrl =
                source.RtspUrl;
            Agent.Model =
                source.Model;
            Agent.DeviceId =
                source.DeviceId;
            Agent.Serial =
                source.Serial;
            Agent.StreamState =
                source.StreamState;
            Agent.DeviceName =
                source.DeviceName;
            Agent.DeviceNameRevision =
                source.DeviceNameRevision;
            Agent.DeviceNameSource =
                source.DeviceNameSource;
            OnPropertyChanged(
                nameof(Subtitle));
            OnPropertyChanged(
                nameof(Title));
        }

        public bool IsProbablyStalled()
        {
            if (_disposed || _isFrozen) return false;
            if (_startedAtUtc == default) return false;

            var now = DateTime.UtcNow;
            var elapsed = (now - _startedAtUtc).TotalSeconds;

            if (_errorAtUtc != default)
            {
                var waitSec = Math.Max(ReconnectAfterErrorMinSeconds, _errorCount switch
                {
                    1 => 5,
                    2 => 8,
                    _ => 12
                });

                return (now - _errorAtUtc).TotalSeconds >= waitSec;
            }

            if (elapsed < FirstVideoSignalTimeoutSeconds)
                return false;

            if (GetReadinessSnapshot().IsReady)
                return false;

            if (MediaPlayer.IsPlaying && _lastTransportAliveUtc != default)
            {
                var transportAge = (now - _lastTransportAliveUtc).TotalSeconds;
                if (transportAge < 30)
                    return false;
            }

            if (_voutCount <= 0 && _lastVideoAliveUtc == default)
                return true;

            if (!MediaPlayer.IsPlaying && _voutCount <= 0)
                return true;

            return false;
        }

        public bool Start(
            int activeStreamCount,
            bool forceRestart = false)
        {
            if (_disposed)
                return false;

            if (string.IsNullOrWhiteSpace(Agent.RtspUrl))
            {
                SetStatus("RTSP URL 없음", WpfBrushes.OrangeRed);
                return false;
            }

            if (!forceRestart &&
                _lastPlayedUrl == Agent.RtspUrl &&
                MediaPlayer.IsPlaying &&
                !_isFrozen)
            {
                return true;
            }

            try
            {
                Stop();
                if (PlayerSessionGeneration > 0)
                {
                    ReplaceMediaPlayer();
                }

                _isFrozen = false;
                _startedAtUtc = DateTime.UtcNow;
                _lastVideoAliveUtc = default;
                _lastTransportAliveUtc = default;
                _errorAtUtc = default;
                _errorCount = 0;
                _voutCount = 0;
                _timeChangedCount = 0;
                System.Threading.Interlocked.Exchange(
                    ref _lastVideoAliveTick,
                    0);
                ResetPicture();
                _snapshotVerificationAttempts = 0;
                InvalidateSnapshotRequest();
                _bufferingCount = 0;
                _firstDisplayedFrameReported = false;
                lock (_evidenceLock)
                {
                    System.Threading.Volatile.Write(
                        ref _evidenceSessionGeneration,
                        0);
                    System.Threading.Interlocked.Exchange(
                        ref _outputSnapshotCount,
                        0);
                    System.Threading.Interlocked.Exchange(
                        ref _lastSnapshotLength,
                        0);
                    _output436 = new OutputProgress436();
                    ResetStatistics();
                    System.Threading.Interlocked.Increment(
                        ref _sessionGeneration);
                }

                // Apply only at a natural start. Never tear down RTSP for tuning.
                _profile = _nextProfile436;
                _currentQuality = _qualityManager.RegisterStream(
                    StreamKey,
                    activeStreamCount);

                int effectiveCachingMs = GetNetworkCachingValueByProfile(_currentQuality);
                string qualityDesc =
                    $"{GetQualityDisplayName(_currentQuality)} ({effectiveCachingMs}ms 버퍼)";

                SetStatus($"연결 중 ({qualityDesc})", WpfBrushes.Khaki);

                if (_media != null)
                {
                    _media.Dispose();
                    System.Threading.Interlocked.Increment(
                        ref _disposedMediaCount);
                }
                _media = new VlcMedia(_libVlc, Agent.RtspUrl, VlcFromType.FromLocation);
                System.Threading.Interlocked.Increment(
                    ref _createdMediaCount);

                var options = RtspQualityManager.GetVlcOptions(_currentQuality);
                foreach (var option in options)
                {
                    if (IsCacheRelatedOption(option))
                        continue;

                    _media.AddOption(option);
                }

                AddStabilizedVlcOptions(_media, effectiveCachingMs);

                UpdateQualityInfo();

                System.Diagnostics.Debug.WriteLine(
                    $"[VLC] {Agent.Host} Start: url={Agent.RtspUrl} " +
                    $"quality={qualityDesc} hwDecoding={!_disableHardwareDecoding}");

                MediaPlayer.Play(_media);
                _lastPlayedUrl = Agent.RtspUrl;

                StartHealthDetector();
                StartStatisticsSampler();
                return true;
            }
            catch (Exception ex)
            {
                SetStatus($"재생 시작 실패: {ex.Message}", WpfBrushes.OrangeRed);

                System.Diagnostics.Debug.WriteLine(
                    $"[VLC] {Agent.Host} Start failed: {ex}");
                return false;
            }
        }

        public void Restart(int activeStreamCount)
        {
            if (_disposed) return;

            if (_lastPlayedUrl != Agent.RtspUrl)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[RtspTileViewModel] URL 변경 감지: {_lastPlayedUrl} -> {Agent.RtspUrl}");

                Start(activeStreamCount);
            }
        }

        public void Stop()
        {
            // Guard against concurrent Stop() calls (e.g. ForceRecreate + HardRestart racing).
            // CompareExchange: only the first caller proceeds; others return immediately.
            if (System.Threading.Interlocked.CompareExchange(ref _stopInProgress, 1, 0) != 0)
                return;

            try
            {
                InvalidateSnapshotRequest();
                StopHealthDetector();
                StopStatisticsSampler();

                _qualityManager.UnregisterStream(StreamKey);

                try { MediaPlayer.Stop(); } catch { }

                _lastPlayedUrl = null;
                IsPlaying = false;
            }
            catch
            {
                // ignored
            }
            finally
            {
                // Reset so the next sequential Start()+Stop() cycle works normally.
                System.Threading.Interlocked.Exchange(ref _stopInProgress, 0);
            }
        }

        private void StartHealthDetector()
        {
            _healthTimer?.Dispose();

            _healthTimer = new ThreadingTimer(
                CheckHealth,
                null,
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(5));
        }

        private void StopHealthDetector()
        {
            _healthTimer?.Dispose();
            _healthTimer = null;
        }

        private void StartStatisticsSampler()
        {
            StopStatisticsSampler();
            int generation = PlayerSessionGeneration;
            VlcMedia? media = _media;
            _statisticsTimer =
                new ThreadingTimer(
                    _ => SampleStatistics(
                        generation,
                        media),
                    null,
                    TimeSpan.FromSeconds(1),
                    TimeSpan.FromSeconds(1));
        }

        private void StopStatisticsSampler()
        {
            _statisticsTimer?.Dispose();
            _statisticsTimer = null;
        }

        private void SampleStatistics(
            int generation,
            VlcMedia? media)
        {
            if (_disposed ||
                media == null ||
                generation != PlayerSessionGeneration ||
                !ReferenceEquals(media, _media))
            {
                return;
            }

            try
            {
                var stats = media.Statistics;
                lock (_evidenceLock)
                {
                    if (_disposed ||
                        generation != PlayerSessionGeneration ||
                        !ReferenceEquals(media, _media))
                    {
                        return;
                    }

                    System.Threading.Interlocked.Exchange(
                        ref _decodedVideoBlocks,
                        Convert.ToInt64(
                            stats.DecodedVideo));
                    System.Threading.Interlocked.Exchange(
                        ref _displayedPictures,
                        Convert.ToInt64(
                            stats.DisplayedPictures));
                    System.Threading.Interlocked.Exchange(
                        ref _lostPictures,
                        Convert.ToInt64(
                            stats.LostPictures));
                    System.Threading.Interlocked.Exchange(
                        ref _demuxReadBytes,
                        Convert.ToInt64(
                            stats.DemuxReadBytes));
                    System.Threading.Volatile.Write(
                        ref _demuxBitrate,
                        Convert.ToDouble(
                            stats.DemuxBitrate));
                    _statisticsUpdatedUtc = DateTime.UtcNow;
                    System.Threading.Volatile.Write(
                        ref _evidenceSessionGeneration,
                        generation);
                    long now = Environment.TickCount64;
                    if (_output436.Advance(now, DemuxReadBytes, DisplayedPictures, _voutCount > 0))
                        TouchVideoAlive();
                    else if (!_output436.Supported && _output436.Receiving(now) && TimeChangedCount >= 2)
                        TouchTransportAlive();
                    TraceOutput436(generation);
                }

                if (DisplayRecent436 && generation == PlayerSessionGeneration &&
                    !_firstDisplayedFrameReported)
                {
                    _firstDisplayedFrameReported = true;
                    VideoAliveRestored?.Invoke(this, EventArgs.Empty);
                }
                RequestAutomaticOutputSnapshot();
            }
            catch (ObjectDisposedException)
            {
                if (!_disposed)
                {
                    _decoderMode = "StatisticsUnavailable";
                }
            }
            catch (InvalidOperationException ex)
            {
                _decoderMode = "StatisticsUnavailable";
                System.Diagnostics.Trace.WriteLine(
                    $"[RtspTileStatistics] {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void ResetStatistics()
        {
            System.Threading.Interlocked.Exchange(
                ref _decodedVideoBlocks,
                0);
            System.Threading.Interlocked.Exchange(
                ref _displayedPictures,
                0);
            System.Threading.Interlocked.Exchange(
                ref _lostPictures,
                0);
            System.Threading.Interlocked.Exchange(
                ref _demuxReadBytes,
                0);
            System.Threading.Volatile.Write(
                ref _demuxBitrate,
                0);
            _statisticsUpdatedUtc = DateTime.MinValue;
            _decoderMode =
                _disableHardwareDecoding
                    ? "SoftwareForced"
                    : "Unknown";
        }

        private void CaptureOutputSnapshot(
            int generation,
            bool automatic, int? probe = null)
        {
            ExpireSnapshotRequestIfNeeded();

            if (generation != PlayerSessionGeneration ||
                !IsPlaying ||
                _voutCount <= 0)
            {
                return;
            }

            if (!probe.HasValue && System.Threading.Interlocked.Increment(
                    ref _snapshotVerificationAttempts) > 6)
            {
                return;
            }

            VlcMediaPlayer player =
                MediaPlayer;
            SnapshotRequest request;
            try
            {
                bool temporary = probe.HasValue ||
                    string.IsNullOrWhiteSpace(
                        _snapshotDirectory);
                string directory =
                    temporary
                        ? Path.Combine(
                            Path.GetTempPath(),
                            "MultiQuest-VideoVerification")
                        : _snapshotDirectory!;
                if (!probe.HasValue) Directory.CreateDirectory(directory);
                string safeId = probe.HasValue ? "z" :
                    string.Concat(
                        Agent.DeviceId
                            .Where(char.IsLetterOrDigit));
                string path =
                    Path.Combine(
                        directory,
                        temporary
                            ? $"session-{generation}-{safeId}-" +
                              $"{Guid.NewGuid():N}.png"
                            : $"session-{generation}-{safeId}.png");
                if (!probe.HasValue && File.Exists(path))
                {
                    File.Delete(path);
                }

                lock (_snapshotRequestLock)
                {
                    if (_activeSnapshotRequest != null ||
                        _disposed ||
                        generation != PlayerSessionGeneration ||
                        !ReferenceEquals(player, MediaPlayer))
                    {
                        return;
                    }

                    request =
                        new SnapshotRequest(
                            ++_snapshotRequestSequence,
                            player,
                            generation,
                            path,
                            temporary,
                            automatic,
                            OutputSnapshotCount,
                            DateTime.UtcNow, probe);
                    _activeSnapshotRequest = request;
                }
            }
            catch (Exception ex)
            {
                if (!probe.HasValue) _snapshotStatus = "Rejected";
                System.Diagnostics.Trace.WriteLine(
                    $"[RtspTileSnapshot] setup failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                return;
            }

            if (!probe.HasValue)
            {
                _lastSnapshotAttemptUtc = DateTime.UtcNow;
                _snapshotStatus = "Requested";
            }

            try
            {
                if (probe.HasValue) ProbeEvent("take");
                if (!request.Player.TakeSnapshot(
                        0,
                        request.Path,
                        probe.HasValue ? 96u : 0u,
                        probe.HasValue ? 54u : 0u))
                {
                    RetireSnapshotRequest(
                        request,
                        "Rejected");
                }
                else
                {
                    if (!probe.HasValue) _snapshotStatus = "Accepted";
                    if (probe.HasValue) ProbeEvent("accepted");
                    _ = CompleteSnapshotRequestAsync(
                        request);
                }
            }
            catch (Exception ex)
            {
                RetireSnapshotRequest(
                    request,
                    "Rejected");
                System.Diagnostics.Trace.WriteLine(
                    $"[RtspTileSnapshot] request failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private async Task CompleteSnapshotRequestAsync(
            SnapshotRequest request)
        {
            await Task.Delay(500).ConfigureAwait(!request.Probe.HasValue);
            if (request.Probe.HasValue)
            {
                lock (_snapshotRequestLock)
                {
                    if (!ReferenceEquals(_activeSnapshotRequest, request)) return;
                    RetireOwnedUnderLock(request);
                }
                TryDeleteSnapshot(request.Path);
                return;
            }

            if (_disposed ||
                request.Generation != PlayerSessionGeneration ||
                OutputSnapshotCount !=
                    request.PreviousOutputCount ||
                !RetireSnapshotRequest(
                    request,
                    request.Automatic
                        ? "Retrying"
                        : "TimedOut"))
            {
                return;
            }

            if (request.Automatic)
            {
                RequestAutomaticOutputSnapshot();
            }
        }

        public void CaptureOutputSnapshotForVerification()
        {
            if (!_disposed)
            {
                CaptureOutputSnapshot(
                    PlayerSessionGeneration,
                    automatic: false);
            }
        }

        private void RequestAutomaticOutputSnapshot()
        {
            if (_disposed ||
                OutputSnapshotCount > 0 ||
                GetReadinessSnapshot().IsReady ||
                _voutCount <= 0 ||
                !IsPlaying)
            {
                return;
            }

            CaptureOutputSnapshot(
                PlayerSessionGeneration,
                automatic: true);
        }

        private readonly RetiredSnapshots _retiredSnapshots = new();

        private void RetireOwnedUnderLock(SnapshotRequest request)
        {
            if (request.Probe.HasValue) ProbeEvent("retired");
            if (request.Temporary) _retiredSnapshots.Remember(request.Path);
            _activeSnapshotRequest = null;
        }

        private bool RetireSnapshotRequest(
            SnapshotRequest request,
            string status)
        {
            bool owned;
            lock (_snapshotRequestLock)
            {
                owned =
                    ReferenceEquals(
                        _activeSnapshotRequest,
                        request);
                if (owned)
                {
                    RetireOwnedUnderLock(request);
                }
            }

            if (!owned)
            {
                // The callback or another retirement already owns cleanup.
                return false;
            }

            if (!request.Probe.HasValue) _snapshotStatus = status;
            if (request.Temporary)
            {
                TryDeleteSnapshot(request.Path);
            }
            return true;
        }

        private void InvalidateSnapshotRequest()
        {
            SnapshotRequest? request;
            lock (_snapshotRequestLock)
            {
                request =
                    _activeSnapshotRequest;
                if (request != null) RetireOwnedUnderLock(request);
            }

            if (request?.Temporary == true)
            {
                TryDeleteSnapshot(request.Path);
            }
        }

        private void ExpireSnapshotRequestIfNeeded()
        {
            SnapshotRequest? request;
            lock (_snapshotRequestLock)
            {
                request =
                    _activeSnapshotRequest;
                if (request == null ||
                    DateTime.UtcNow -
                        request.StartedAtUtc <
                            TimeSpan
                                .FromMilliseconds(500))
                {
                    return;
                }

                RetireOwnedUnderLock(request);
            }

            if (!request.Probe.HasValue) _snapshotStatus = "TimedOut";
            if (request.Temporary)
            {
                TryDeleteSnapshot(
                    request.Path);
            }
        }

        private static void TryDeleteSnapshot(
            string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private void CheckHealth(object? _)
        {
            if (_disposed || _isFrozen)
                return;

            if (_startedAtUtc == default)
                return;

            var now = DateTime.UtcNow;
            var elapsed = (now - _startedAtUtc).TotalSeconds;

            if (_errorAtUtc != default)
            {
                var waitSec = Math.Max(ReconnectAfterErrorMinSeconds, _errorCount switch
                {
                    1 => 5,
                    2 => 8,
                    _ => 12
                });

                if ((now - _errorAtUtc).TotalSeconds >= waitSec)
                {
                    MarkFrozenForReconnect(
                        $"재생 오류 후 {waitSec}초 경과");
                }

                return;
            }

            if (GetReadinessSnapshot().IsReady)
            {
                if (!IsPlaying)
                    IsPlaying = true;

                return;
            }

            RequestAutomaticOutputSnapshot();

            if (elapsed >= FirstVideoSignalTimeoutSeconds &&
                _voutCount <= 0 &&
                _lastVideoAliveUtc == default)
            {
                MarkFrozenForReconnect(
                    $"시작 후 {elapsed:F1}초 동안 영상 출력 없음");
            }
        }

        private void MarkFrozenForReconnect(string reason)
        {
            if (_isFrozen || _disposed)
                return;

            _isFrozen = true;
            StopHealthDetector();

            System.Diagnostics.Debug.WriteLine(
                $"[RtspTile] {Agent.Host} WPF 타일 재연결 필요: {reason} " +
                $"(timeChanges={_timeChangedCount}, decoded={DecodedVideoBlocks}, displayed={DisplayedPictures}, vout={_voutCount})");

            SetStatus("RTSP 재연결 필요", WpfBrushes.OrangeRed);
            IsPlaying = false;

            FrozenDetected?.Invoke(this, EventArgs.Empty);
        }

        private void TouchTransportAlive()
        {
            _lastTransportAliveUtc = DateTime.UtcNow;
        }

        private void TouchVideoAlive()
        {
            _lastVideoAliveUtc = DateTime.UtcNow;
            _lastTransportAliveUtc = _lastVideoAliveUtc;
        }

        private void SetStatus(string status, WpfBrush brush)
        {
            if (_disposed)
                return;
            // 상태가 바뀌지 않으면 Dispatcher 디스패치 자체를 생략 (고빈도 이벤트 최적화)
            if (_status == status && _statusBrush == brush) return;

            var app = System.Windows.Application.Current;
            if (app is null) return;

            app.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed)
                    return;
                Status = status;
                StatusBrush = brush;
            });
        }

        public void UpdateQualityInfo()
        {
            var app = System.Windows.Application.Current;
            if (app is null) return;

            app.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed)
                    return;
                var streamInfo = _qualityManager.GetStreamInfo(StreamKey);

                if (streamInfo != null)
                {
                    QualityLevel = GetQualityDisplayName(streamInfo.CurrentQuality);
                    BufferingRate = streamInfo.BufferingRate * 100;
                    NetworkCaching = GetNetworkCachingValueByProfile(streamInfo.CurrentQuality);
                }
                else
                {
                    QualityLevel = "-";
                    BufferingRate = 0.0;
                    NetworkCaching = 0;
                }
            });
        }

        private static bool IsCacheRelatedOption(string option)
        {
            if (string.IsNullOrWhiteSpace(option))
                return false;

            string s = option.Trim().TrimStart(':').ToLowerInvariant();

            return s.StartsWith("network-caching") ||
                   s.StartsWith("live-caching") ||
                   s.StartsWith("clock-jitter") ||
                   s.StartsWith("drop-late-frames") ||
                   s.StartsWith("skip-frames") ||
                   s.StartsWith("rtsp-tcp");
        }

        private void AddStabilizedVlcOptions(VlcMedia media, int cachingMs)
        {
            media.AddOption(":rtsp-tcp");
            media.AddOption($":network-caching={cachingMs}");
            media.AddOption($":live-caching={cachingMs}");
            media.AddOption(":clock-jitter=0");
            media.AddOption(":drop-late-frames");
            media.AddOption(":skip-frames");
            media.AddOption(":no-audio");

            // 동시 스트림이 많은 환경에서 CPU 과부하 방지: 스트림당 디코더 스레드 수 제한
            // Low/Minimal: 1스레드, 그 외: 2스레드 (n150 4코어에서 10스트림 × 무제한 = 포화)
            bool lowQuality = _currentQuality is RtspQualityManager.QualityLevel.Low
                           or RtspQualityManager.QualityLevel.Minimal;
            int threads31T = Hf31T.DecoderThreads(lowQuality, IntegrationTestRuntime.IsEnabled,
                Environment.GetEnvironmentVariable("MQ_HF31T_THREADS1"));
            media.AddOption($":avcodec-threads={threads31T}");

            if (_disableHardwareDecoding)
            {
                media.AddOption(":avcodec-hw=none");
            }
        }

        private static string GetQualityDisplayName(RtspQualityManager.QualityLevel quality)
        {
            return quality switch
            {
                RtspQualityManager.QualityLevel.Ultra => "Ultra",
                RtspQualityManager.QualityLevel.High => "High",
                RtspQualityManager.QualityLevel.Medium => "Medium",
                RtspQualityManager.QualityLevel.Low => "Low",
                RtspQualityManager.QualityLevel.Minimal => "Minimal",
                _ => "-"
            };
        }

        private int GetNetworkCachingValueByProfile(RtspQualityManager.QualityLevel quality)
        {
            return _profile switch
            {
                RtspOperationProfile.Stability => quality switch
                {
                    RtspQualityManager.QualityLevel.Ultra   => 700,
                    RtspQualityManager.QualityLevel.High    => 800,
                    RtspQualityManager.QualityLevel.Medium  => 900,
                    RtspQualityManager.QualityLevel.Low     => 1000,
                    RtspQualityManager.QualityLevel.Minimal => 1000,
                    _ => 800
                },
                RtspOperationProfile.Quality => quality switch
                {
                    RtspQualityManager.QualityLevel.Ultra   => 500,
                    RtspQualityManager.QualityLevel.High    => 600,
                    RtspQualityManager.QualityLevel.Medium  => 700,
                    RtspQualityManager.QualityLevel.Low     => 800,
                    RtspQualityManager.QualityLevel.Minimal => 900,
                    _ => 600
                },
                _ => quality switch  // Balanced
                {
                    RtspQualityManager.QualityLevel.Ultra   => 600,
                    RtspQualityManager.QualityLevel.High    => 700,
                    RtspQualityManager.QualityLevel.Medium  => 800,
                    RtspQualityManager.QualityLevel.Low     => 900,
                    RtspQualityManager.QualityLevel.Minimal => 1000,
                    _ => 700
                }
            };
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;

            IsPlaying = false;

            StopStatisticsSampler();
            StopHealthDetector();
            InvalidateSnapshotRequest();

            try { _qualityManager.UnregisterStream(StreamKey); } catch { }
            try { MediaPlayer.Stop(); } catch { }
            try
            {
                if (_media != null)
                {
                    _media.Dispose();
                    System.Threading.Interlocked.Increment(
                        ref _disposedMediaCount);
                }
            }
            catch { }
            try
            {
                MediaPlayer.Dispose();
                System.Threading.Interlocked.Increment(
                    ref _disposedPlayerCount);
            }
            catch { }
            System.Threading.Interlocked.Increment(
                ref _disposedTileCount);
        }

        public event EventHandler? VideoAliveRestored;

        public event EventHandler? FrozenDetected;

        public static RtspTileLifetimeMetrics
            LifetimeMetrics =>
            new(
                System.Threading.Interlocked.Read(
                    ref _createdTileCount),
                System.Threading.Interlocked.Read(
                    ref _disposedTileCount),
                System.Threading.Interlocked.Read(
                    ref _createdPlayerCount),
                System.Threading.Interlocked.Read(
                    ref _disposedPlayerCount),
                System.Threading.Interlocked.Read(
                    ref _createdMediaCount),
                System.Threading.Interlocked.Read(
                    ref _disposedMediaCount));

        public int ActiveTimerCount =>
            (_healthTimer == null ? 0 : 1) +
            (_statisticsTimer == null ? 0 : 1);

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? prop = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public readonly record struct RtspTileLifetimeMetrics(
        long CreatedTiles,
        long DisposedTiles,
        long CreatedPlayers,
        long DisposedPlayers,
        long CreatedMedia,
        long DisposedMedia);
}