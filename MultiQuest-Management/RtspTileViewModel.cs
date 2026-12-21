using System;
using System.ComponentModel;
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
    public sealed class RtspTileViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly VlcLib _libVlc;
        private readonly RtspQualityManager _qualityManager;
        private readonly bool _disableHardwareDecoding;
        private readonly RtspOperationProfile _profile;

        private VlcMedia? _media;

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

        // Stability 모드는 30초, 그 외 20초
        private int FirstVideoSignalTimeoutSeconds =>
            _profile == RtspOperationProfile.Stability ? 30 : 20;

        // Stability 모드는 8초, 그 외 5초
        private int ReconnectAfterErrorMinSeconds =>
            _profile == RtspOperationProfile.Stability ? 8 : 5;

        public bool IsFrozen => _isFrozen;

        public bool HasDecodedFrame =>
            System.Threading.Volatile.Read(ref _timeChangedCount) > 0;

        public int DecodedFrameCount =>
            System.Threading.Volatile.Read(ref _timeChangedCount);

        public QuestAgentInfo Agent { get; }

        public VlcMediaPlayer MediaPlayer { get; }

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
            RtspOperationProfile profile = RtspOperationProfile.Balanced)
        {
            _libVlc = libVlc;
            Agent = agent;
            _qualityManager = qualityManager;
            _disableHardwareDecoding = disableHardwareDecoding;
            _profile = profile;

            MediaPlayer = new VlcMediaPlayer(_libVlc)
            {
                EnableHardwareDecoding = !disableHardwareDecoding,
                Mute = true
            };

            MediaPlayer.Playing += (_, __) =>
            {
                _isFrozen = false;
                _errorAtUtc = default;

                TouchTransportAlive();
                TouchVideoAlive();

                StartHealthDetector();

                SetStatus("재생 중", WpfBrushes.LightGreen);
                IsPlaying = true;
            };

            MediaPlayer.TimeChanged += (_, __) =>
            {
                // TimeChanged는 25~30fps로 발생 → 1초에 1번만 처리 (CPU 절감)
                long now = Environment.TickCount64;
                long prev = System.Threading.Interlocked.Read(ref _lastVideoAliveTick);
                if (now - prev < 1000) return;
                System.Threading.Interlocked.Exchange(ref _lastVideoAliveTick, now);

                TouchVideoAlive();
                if (System.Threading.Interlocked.Increment(ref _timeChangedCount) == 1)
                    VideoAliveRestored?.Invoke(this, EventArgs.Empty);
            };

            MediaPlayer.Vout += (_, e) =>
            {
                _voutCount = e.Count;

                if (e.Count > 0)
                {
                    TouchVideoAlive();
                    _isFrozen = false;

                    if (!IsPlaying)
                        IsPlaying = true;

                    SetStatus("재생 중", WpfBrushes.LightGreen);
                }
            };

            MediaPlayer.Buffering += (_, e) =>
            {
                System.Threading.Interlocked.Increment(ref _bufferingCount);
                TouchTransportAlive();

                _qualityManager.RecordBuffering(Agent.Host);

                if (!IsPlaying)
                    SetStatus("버퍼링", WpfBrushes.Khaki);
            };

            MediaPlayer.EncounteredError += (_, __) =>
            {
                _errorCount++;
                _errorAtUtc = DateTime.UtcNow;

                SetStatus("재생 오류", WpfBrushes.OrangeRed);
                IsPlaying = false;
            };

            MediaPlayer.Stopped += (_, __) =>
            {
                StopHealthDetector();

                if (!_isFrozen)
                    SetStatus("중지됨", WpfBrushes.LightGray);

                IsPlaying = false;
            };

            MediaPlayer.EndReached += (_, __) =>
            {
                StopHealthDetector();

                SetStatus("스트림 종료됨", WpfBrushes.Orange);
                IsPlaying = false;
            };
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

            if (MediaPlayer.IsPlaying && _voutCount > 0)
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

        public void Start(int activeStreamCount)
        {
            if (_disposed) return;

            if (string.IsNullOrWhiteSpace(Agent.RtspUrl))
            {
                SetStatus("RTSP URL 없음", WpfBrushes.OrangeRed);
                return;
            }

            if (_lastPlayedUrl == Agent.RtspUrl &&
                MediaPlayer.IsPlaying &&
                !_isFrozen)
            {
                return;
            }

            try
            {
                Stop();

                _isFrozen = false;
                _startedAtUtc = DateTime.UtcNow;
                _lastVideoAliveUtc = default;
                _lastTransportAliveUtc = default;
                _errorAtUtc = default;
                _errorCount = 0;
                _voutCount = 0;
                _timeChangedCount = 0;
                _bufferingCount = 0;

                _currentQuality = _qualityManager.RegisterStream(
                    Agent.Host,
                    activeStreamCount);

                int effectiveCachingMs = GetNetworkCachingValueByProfile(_currentQuality);
                string qualityDesc =
                    $"{GetQualityDisplayName(_currentQuality)} ({effectiveCachingMs}ms 버퍼)";

                SetStatus($"연결 중 ({qualityDesc})", WpfBrushes.Khaki);

                _media?.Dispose();
                _media = new VlcMedia(_libVlc, Agent.RtspUrl, VlcFromType.FromLocation);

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
            }
            catch (Exception ex)
            {
                SetStatus($"재생 시작 실패: {ex.Message}", WpfBrushes.OrangeRed);

                System.Diagnostics.Debug.WriteLine(
                    $"[VLC] {Agent.Host} Start failed: {ex}");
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
                StopHealthDetector();

                _qualityManager.UnregisterStream(Agent.Host);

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

            if (MediaPlayer.IsPlaying && _voutCount > 0)
            {
                if (!IsPlaying)
                    IsPlaying = true;

                return;
            }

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
                $"(timeChanges={_timeChangedCount}, vout={_voutCount})");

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
            // 상태가 바뀌지 않으면 Dispatcher 디스패치 자체를 생략 (고빈도 이벤트 최적화)
            if (_status == status && _statusBrush == brush) return;

            var app = System.Windows.Application.Current;
            if (app is null) return;

            app.Dispatcher.InvokeAsync(() =>
            {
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
                var streamInfo = _qualityManager.GetStreamInfo(Agent.Host);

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
            media.AddOption(lowQuality ? ":avcodec-threads=1" : ":avcodec-threads=2");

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

            StopHealthDetector();

            try { _qualityManager.UnregisterStream(Agent.Host); } catch { }
            try { MediaPlayer.Stop(); } catch { }
            try { _media?.Dispose(); } catch { }
            try { MediaPlayer.Dispose(); } catch { }
        }

        public event EventHandler? VideoAliveRestored;

        public event EventHandler? FrozenDetected;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? prop = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }
}