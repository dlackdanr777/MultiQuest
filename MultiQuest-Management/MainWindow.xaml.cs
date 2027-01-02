// MainWindow.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO; // ← NuGet: Zeroconf
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Button = System.Windows.Controls.Button;
using MessageBox = MultiQuest_Management.NoticeService31Z;
using Window = System.Windows.Window;


namespace MultiQuest_Management
{
    public partial class MainWindow : Window
    {
        private const int PaintBattleScene = 5;
        private FrameworkElement ActivityPaintBattleOverlayElement =>
            FindName("ActivityPaintBattleOverlay") as FrameworkElement;

        public event Action<Device> AddDeviceEvent;
        public ObservableCollection<Device> Devices { get; set; } = new();

        private DispatcherTimer _statusCheckTimer;
        private DispatcherTimer _qualityInfoTimer;
        private DispatcherTimer _integrationVideoSnapshotTimer;
        private int _integrationActionStep;
        private bool _integrationActionRunning;
        private bool _integrationSnapshotRunning;
        private bool _integrationDiagnosticScreenshotPending;
        private bool _integrationDiagnosticScreenshotSaved;
        private DateTime _lastIntegrationActionUtc;
        private readonly Dictionary<
            string,
            DateTime> _integrationLastVideoEvidenceUtc =
            new(StringComparer.OrdinalIgnoreCase);
        private long _lastSnapshotTick31T;
        private readonly Stopwatch _receiveTestClock = new();
        private readonly List<string>
            _integrationActionResults = [];
        private readonly Dictionary<string, IntegrationVideoProbeWindow>
            _integrationVideoProbes =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] MindStepPackages =
            { "com.StoryWing.XRMindSteps" };

        // 각 콘텐츠별 패키지 후보 목록 (XAML 버튼 Tag와 인덱스 동일)
        // 앞에 있는 패키지부터 순서대로 실행 시도하며, 설치된 것이 있으면 실행
        private readonly string[][] _pkgNames =
        {
            // Tag=0: 영어마을
            new[] { "com.StoryWing.EnglishTown",        "com.StoryWing.AlphabatApp" },
            // Tag=1: 해양탐험
            new[] { "com.StoryWing.Ocean_Adventure",    "com.StoryWing.OceanAdventure" },
            // Tag=2: 한국사
            new[] { "com.StoryWing.Korea_History",      "com.StoryWing.KoreaHistory2" },
            // Tag=3: 태양계/우주
            new[] { "com.StoryWing.Solar_System",       "com.StoryWing.SpaceApp" },
            // Tag=4: 소방안전
            new[] { "com.StoryWing.Fire_Safety",        "com.StoryWing.FirepreventionApp" },
            // Tag=5: 쥬라기공원
            new[] { "com.StoryWing.Jurassic" },
            // Tag=6: 브레인팝
            new[] { "com.StoryWing.BrainPop",           "com.StoryWing.XR_BrainTraining" },
            // Tag=7: 스마트팜
            new[] { "com.StoryWing.SmartFarm",          "com.StoryWing.GyeongjuMR" },
            // Tag=8: 박물관
            new[] { "com.StoryWing.Museum",             "com.StoryWing.XR_Museum" },
            // Tag=9: 세계여행
            new[] { "com.StoryWing.World_Travel",       "com.StoryWing.XR_WorldMap" },
            // Tag=10: 해양 관람
            new[] { "com.StoryWing.OceanAdventure_ViewVer" },
            // Tag=11: 우주 관람
            new[] { "com.StoryWing.SpaceAppTest" },
            // Tag=12: 코딩
            new[] { "com.StoryWing.XR_Coding" },
            // Tag=13: 영어
            new[] { "com.StoryWing.Storywing_Class", "com.StoryWing.StorywingClass"  },
        };
        private CancellationTokenSource? _scanCancelSource;
        private IReadOnlyDictionary<string, string> _serialNameDic = SettingsService.Instance.Snapshot();

        // Agent clean-install/서명 변경 뒤에도 stable deviceId로 이름을 복원합니다.
        private readonly AgentNameRecoveryStore _agentNameRecoveryStore =
            AgentNameRecoveryStore.Load();

        private readonly ConcurrentDictionary<string, DateTime>
            _agentNameRestoreCooldownUtc =
                new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int>
            _agentNameRestoreFailures =
                new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte>
            _agentNameRestoreInProgress =
                new(StringComparer.OrdinalIgnoreCase);
        private readonly RtspReceiveGuard _receiveGuard = new();
        private readonly HashSet<Device> _trackedDevices = new(ReferenceEqualityComparer.Instance);

        private const int AgentNameRestoreCooldownSeconds = 30;

        private LibVLC _rtspLibVlc = null!;
        private RtspQualityManager _rtspQualityManager = null!;
        private readonly RtspMirroringControlTracker
            _rtspMirroringControl = RtspMirroringControlTracker.CreateContinuous();
        private Task? _rtspInitializationTask;
        private readonly CancellationTokenSource _recoveryLifetimeCts = new();
        private bool _closeAfterRegistryFlush;
        private long _agentStatusRequestSequence;

        // Scrcpy and ADB removed - using RTSP + HTTP Agent only

        // 네트워크 안정성:
        private readonly Dictionary<string, int> _missCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _missLock = new();

        private bool _isShuttingDown;
        private volatile bool _isStatusCheckRunning;

        // Agent 디바이스 재연결 관리
        private readonly Dictionary<string, DateTime> _agentReconnectAttempts = new(StringComparer.OrdinalIgnoreCase);

        // RTSP 복구 상태 추적
        private readonly object _rtspHealthLock = new();
        private readonly HashSet<string> _rtspWasDown = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _lastRtspHardRestartUtc = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool>
            _lastRtspProbeReachable =
                new(StringComparer.OrdinalIgnoreCase);
        // 실제 클라이언트 stall 재시작 예산
        private readonly Dictionary<string, RtspRestartWindow> _restartWindows = new(StringComparer.OrdinalIgnoreCase);
        private readonly RtspRecoveryPendingSlot<RtspRecoveryRequest>
            _rtspRecoveryPending = new();
        private readonly RtspRecoveryEpochTracker
            _rtspRecoveryEpochs = new();
        private readonly DeviceRecoveryGuard _deviceRecoveryInProgress = new();
        private readonly SemaphoreSlim _deviceRecoveryGate = new(3, 3);

        // 운영 프로파일 (Stability / Balanced / Quality)
        // 현장 네트워크/PC 성능에 따라 변경하십시오.
        private RtspOperationProfile _operationProfile = RtspOperationProfile.Balanced;

        // 프로파일 자동 감지 모드
        private DispatcherTimer _profileAutoTimer;
        private Task _initialProfileTask = Task.CompletedTask;
        private bool _initialProfileStarted;
        private int _profileSelectionVersion;

        // 자동 감지용 측정값 (이동 평균)
        private double _avgBufferingRate = 0.0;   // 전체 스트림 평균 버퍼링률 (0~1)
        private double _cpuUsage = 0.0;   // 0~100

        // CPU 측정용
        private System.Diagnostics.PerformanceCounter _cpuCounter;
        private volatile float _lastCpuSample = float.NaN;   // 백그라운드 스레드가 기록, UI 스레드가 읽음
        private System.Threading.Timer _cpuSampleTimer; // 백그라운드 CPU 폴링 전용

        // Device scanning flag
        private bool _isScanning;
        private readonly SemaphoreSlim _agentDiscoveryGate =
            new(1, 1);
        private readonly SemaphoreSlim _automaticDiscoveryWake =
            new(0, 1);
        private readonly ConcurrentQueue<(
            QuestAgentInfo Agent,
            AgentStatusResultRequestContext Request,
            long StatusSequence)> _pendingAutomaticAgents = new();
        private readonly AgentDiscoveryBackoff _automaticDiscoveryBackoff =
            new();
        private DispatcherTimer? _automaticDiscoveryUiTimer;
        private Task _automaticDiscoveryTask = Task.CompletedTask;
        private int _automaticDiscoveryNetworkGeneration;
        private long _agentDiscoveryGeneration;
        private int _firstAgentDiscoveryRecorded;
        private int _firstAgentConnectionRecorded;

        // 전체 앱 빠른 실행 모드:
        // 동시 실행은 16대로 제한합니다. 대기 기기가 있으면 한 차례의 추가 시간을 둡니다.
        // 여기서 Success는 실제 APP_STATE_ACTIVE 완료가 아니라 Agent의 명령 접수(ACCEPTED)입니다.
        private const int FleetLaunchConcurrency = 16;
        private const int FleetLaunchTotalTimeoutMs = 3_800;

        // 저성능 PC/AP에서도 전체 종료 요청이 한 번에 폭주하지 않도록 8대씩 전송합니다.
        // 실제 STOP은 각 Quest Agent 내부에서 0초/1초/2초에 독립적으로 재시도합니다.
        private const int FleetStopConcurrency = 8;

        // Agent의 STOP 재전송은 Quest 내부 백그라운드에서 계속됩니다.
        // WPF는 0/1/2초 전체를 기다리지 않고 접수 확인 후 짧게만 안정화합니다.
        private const int FleetStopSettleDelayMs = 350;

        // 개별 실행도 전체 실행과 같은 fastDispatch를 사용합니다.
        // 정상 시 1~2초, 종료 barrier 재시도까지 포함해 최대 7초만 기다립니다.
        private const int IndividualLaunchTotalTimeoutMs = 7_000;

        // 코딩/영어 콘텐츠 실행은 WPF가 Unity 준비/ACK를 동기 대기하지 않습니다.
        //
        // WPF는 앱 launch와 Agent의 장기 재전송 예약까지만 확인하고 6.5초 안에
        // UI를 해제합니다. 실제 Quest 내부에서는 Agent가 0~16초 동안
        // 2초 간격으로 9회 ACTION_COMMAND를 재전송합니다.
        //
        // 따라서:
        // - 웜 스타트: 첫 방송으로 즉시 적용
        // - 콜드 스타트: Unity Receiver가 약 9초에 등록돼도 10/12/14/16초 방송이 포착
        // - WPF 실행 UI: 18초 준비 대기 + 7초 ACK 대기를 제거
        private const int FleetContentConcurrency = 16;

        /*
         * 이전 6.5초 제한은 launch HTTP 응답을 먼저 기다린 뒤 appCommand를
         * 보내는 구조와 결합되어, 6대 중 일부는 Agent 예약 요청 자체를
         * 보내기 전에 전체 CancellationToken이 취소됐습니다.
         *
         * 새 구조는 launch와 appCommand를 동시에 시작하고,
         * UI는 appCommand 예약 응답만 기다립니다.
         */
        private const int FleetContentTotalTimeoutMs = 9_000;
        private const int ContentCommandRetryCount = 9;
        private const int ContentCommandRetryIntervalMs = 2_000;

        // DeviceWindow에서 코딩/영어를 한 대에 실행할 때의 최대 대기 시간
        private const int IndividualContentTotalTimeoutMs = 12_000;

        private readonly SemaphoreSlim _fleetLaunchGate =
            new(FleetLaunchConcurrency, FleetLaunchConcurrency);
        private readonly SemaphoreSlim _fleetContentGate =
            new(FleetContentConcurrency, FleetContentConcurrency);

        private CancellationTokenSource? _fleetLaunchCancelSource;
        private volatile bool _isFleetLaunchRunning;

        private sealed class DeviceAppLaunchResult
        {
            public LaunchReceipt Receipt { get; init; }
            public Device Device { get; init; }
            public bool Success { get; init; }
            public string PackageName { get; init; }
            public string State { get; init; }
            public string Message { get; init; }
            public string OperationId { get; init; }
            public int Attempts { get; init; }
            public long ElapsedMs { get; init; }
        }

        private enum RtspRecoveryOperation
        {
            HardRestart,
            ForceRecreate
        }

        private sealed class RtspRecoveryRequest
        {
            public AutoPlayer31Z? Automatic31Z { get; set; }
            public required Device Device { get; init; }
            public required string OperationKey { get; init; }
            public required AgentRtspRecoveryTarget Target { get; set; }
            public required RtspTileViewModel? Player { get; set; }
            public required RtspRecoveryOperation Operation { get; init; }
            public required string Reason { get; init; }
            public required bool RequireRunning { get; init; }
            public required long MirrorEpoch { get; init; }
            public required bool AllowDuringManualRecovery { get; init; }
            public required long RecoveryEpoch { get; init; }
            public CancellationToken CancellationToken { get; init; }
            public TaskCompletionSource<bool> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private sealed record AdaptiveMirroringProbeSnapshot(
            AgentRtspStaggeredStartTarget Target,
            RtspTileViewModel Player);

        private sealed class AgentStatusResultRequestContext
        {
            public required long StatusSequence { get; init; }
            public required long DiscoveryGeneration { get; init; }
            public required int? NetworkGeneration { get; init; }
            public required CancellationToken CancellationToken { get; init; }
            public required IReadOnlyDictionary<Device, long>
                RecoveryEpochs
            {
                get;
                init;
            }

            public long GetExpectedRecoveryEpoch(Device device)
            {
                ArgumentNullException.ThrowIfNull(device);
                return RecoveryEpochs.TryGetValue(
                           device,
                           out long epoch)
                    ? epoch
                    : 0;
            }
        }

        private sealed class RtspStaggeredStartRequest
        {
            public required QuestAgentInfo Agent { get; init; }
            public required Device Device { get; init; }
            public required RtspTileViewModel Player { get; init; }
            public required AgentStatusResultRequestContext
                StatusRequest
            {
                get;
                init;
            }
            public required long RecoveryEpoch { get; init; }
        }

        // Show the Garden (SmartFarm) panel and hide other XR panels.
        public void ShowGardenPanel()
        {
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.Invoke(() => ShowGardenPanel());
                    return;
                }
                if (PanelXrGarden != null)
                    PanelXrGarden.Visibility = Visibility.Visible;

                PanelMindStep.Visibility = Visibility.Collapsed;

                if (PanelXrBrain != null)
                    PanelXrBrain.Visibility = Visibility.Collapsed;

                if (PanelXrExperience != null)
                    PanelXrExperience.Visibility = Visibility.Collapsed;

                if (PanelXrCoding != null)
                    PanelXrCoding.Visibility = Visibility.Collapsed;

                if (PanelXrEnglish != null)
                    PanelXrEnglish.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ShowGardenPanel] error: {ex}");
            }
        }

        // Show the BrainPop (두뇌 트레이닝) panel and hide other XR panels.
        public void ShowBrainPanel()
        {
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.Invoke(() => ShowBrainPanel());
                    return;
                }

                if (PanelXrBrain != null)
                    PanelXrBrain.Visibility = Visibility.Visible;

                PanelMindStep.Visibility = Visibility.Collapsed;

                if (PanelXrGarden != null)
                    PanelXrGarden.Visibility = Visibility.Collapsed;

                if (PanelXrExperience != null)
                    PanelXrExperience.Visibility = Visibility.Collapsed;

                if (PanelXrCoding != null)
                    PanelXrCoding.Visibility = Visibility.Collapsed;

                if (PanelXrEnglish != null)
                    PanelXrEnglish.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ShowBrainPanel] error: {ex}");
            }
        }

        // ====================== Garden 앱 전용 버튼 ======================
        // XR 사이드 버튼에서 Garden을 선택하면 Garden 패널을 표시합니다.
        private void BtnXrGarden_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();

            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;

            ShowGardenPanel();

            SetSideButtonActive(BtnXrGarden);
        }

        // Garden 아이콘 클릭 → stage(Tag) 전달 (0=딸기,1=당근,2=블루베리)
        private async void GardenAppBtn_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();
            if (sender is not Button btn) return;
            if (!int.TryParse(btn.Tag as string, out int tag) || tag < 0) return;

            await StartGardenAppAsync(tag);
        }

        // ====================== BrainPop 앱 전용 버튼 ======================
        // BrainPop 아이콘 클릭 → stage(Tag) 전달 (0=인지, 1=감각, 2=반응, 3=반응적응)
        private async void BrainAppBtn_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();
            if (sender is not Button btn) return;
            if (!int.TryParse(btn.Tag as string, out int tag) || tag < 0) return;

            await StartBrainAppAsync(tag);
        }

        // 선택된 두뇌 트레이닝 stage를 모든 연결 기기에 전달하고 앱 실행
        private async Task StartBrainAppAsync(int stage, ClassroomTarget[]? reviewed = null)
        {
            var scope = reviewed ?? ClassroomTargets();
            if (scope == null) return;
            if (reviewed == null && !IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.Brain,stage));
                return;
            }
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg("Agent로 연결된 기기가 없습니다. 먼저 Agent 검색을 실행하세요.");
                return;
            }

            PanelMetaDevice.Visibility = Visibility.Visible;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            if (PanelXrGarden != null) PanelXrGarden.Visibility = Visibility.Collapsed;
            if (PanelXrBrain != null) PanelXrBrain.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnMetaDevice);

            string[] candidates = _pkgNames[6];

            var extras = new Dictionary<string, object>
            {
                ["stage"] = stage,
                ["level"] = stage,
                ["contentType"] = "braintraining"
            };

            await ExecuteReliableContentFleetAsync(
                targetDevices,
                candidates,
                command: "set_content",
                payload: extras,
                resultTitle: $"BrainPop 앱: {GetBrainStageLabel(stage)}");
        }

        /// <summary>
        /// BrainTrainingChapter의 startStage(0~3) 표시 이름입니다.
        /// </summary>
        internal static string GetBrainStageLabel(int stage)
        {
            return stage switch
            {
                0 => "인지 운동",
                1 => "감각 운동",
                2 => "반응 운동",
                _ => "반응 적응 운동"
            };
        }

        // 선택된 stage를 모든 연결 기기에 전달하고 앱 실행
        private async Task StartGardenAppAsync(int stage, ClassroomTarget[]? reviewed = null)
        {
            var scope = reviewed ?? ClassroomTargets();
            if (scope == null) return;
            if (reviewed == null && !IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.Farm,stage));
                return;
            }
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg("Agent로 연결된 기기가 없습니다. 먼저 Agent 검색을 실행하세요.");
                return;
            }

            PanelMetaDevice.Visibility = Visibility.Visible;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            if (PanelXrGarden != null) PanelXrGarden.Visibility = Visibility.Collapsed;
            if (PanelXrBrain != null) PanelXrBrain.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnMetaDevice);

            string[] candidates = _pkgNames[7];

            string plant = stage switch
            {
                0 => "strawberry",
                1 => "carrot",
                _ => "blueberry"
            };

            var extras = new Dictionary<string, object>
            {
                ["stage"] = stage,
                ["plant"] = plant,
                ["contentType"] = "garden"
            };

            await ExecuteReliableContentFleetAsync(
                targetDevices,
                candidates,
                command: "set_content",
                payload: extras,
                resultTitle: $"Garden 앱: {(plant)}");
        }

        private sealed class ContentDispatchResult
        {
            public LaunchReceipt Receipt { get; init; }
            public Device Device { get; init; }
            public string PackageName { get; init; }

            // 현재 AAR는 command ACK용 operationId를 Unity에 전달하지 않으므로
            // Agent가 명령 재전송 시퀀스를 접수한 상태와 앱 ACK 확인 상태를 분리합니다.
            public bool Dispatched { get; init; }
            public bool Verified { get; init; }

            public string State { get; init; }
            public string Message { get; init; }
        }

        /// <summary>
        /// DeviceWindow의 코딩/영어 단일 기기 실행 결과입니다.
        /// Success=true는 콘텐츠 명령을 접수했다는 의미입니다. 앱 실행 결과는 별도로 관찰합니다.
        /// Verified=true는 작업 ID가 있는 완료 응답입니다. 학생 화면은 별도 확인이 필요합니다.
        /// </summary>
        public sealed class DeviceContentLaunchResult
        {
            public bool Success { get; init; }
            public bool Verified { get; init; }

            public string PackageName { get; init; }
            public string State { get; init; }
            public string Message { get; init; }
        }

        // IPv4 또는 IPv4:PORT 형태만 허용
        private static bool IsValidIpEndpoint(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var s = value.Trim();
            // ip:port
            var idx = s.LastIndexOf(':');
            if (idx > 0 && idx < s.Length - 1)
            {
                var host = s.Substring(0, idx);
                var portStr = s[(idx + 1)..];
                if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork &&
                    int.TryParse(portStr, out var port) && port > 0 && port <= 65535)
                {
                    return true;
                }
            }
            // ip only
            return IPAddress.TryParse(s, out var ipOnly) && ipOnly.AddressFamily == AddressFamily.InterNetwork;
        }

        public MainWindow()
        {
            StartupTimeline.Record("main-window-constructor-start");
            // EnsureAdbRunning removed - ADB not needed
            InitializeComponent();
            if (IntegrationTestRuntime.IsEnabled)
                Title = "MultiQuest Management [TEST MODE]";
            StartupTimeline.Record("main-window-initializecomponent-complete");
            if (!IntegrationTestRuntime.IsEnabled) InstallFieldRecorder();
            InstallClassSession31M();

            // WindowState는 Window_Loaded에서 설정
            DataContext = this;

            // 종료 시점 감지 및 진행 중인 복구 작업 취소
            this.Closing += Window_Closing;

            // 자동 미러링을 위한 구독
            Devices.CollectionChanged += Devices_CollectionChanged;
            this.StateChanged += Window_StateChanged;
            this.SourceInitialized += Window_SourceInitialized;
            this.Loaded += Window_Loaded;
            this.ContentRendered += Window_ContentRendered;
            this.Closed += OnClose;
            if (!IntegrationTestRuntime.IsEnabled)
            {
                _lessonLedger = new LessonLedger();
                _perf = new PerfHub();
            }

            // 통합 상태 체크 타이머: 배터리, RTSP, 오프라인 감지 (3초 주기)
            _statusCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusCheckTimer.Tick += UpdateStatus;
            _statusCheckTimer.Start();

            // 품질 정보 업데이트 타이머: 5초마다 RTSP 품질 정보를 UI에 반영
            _qualityInfoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _qualityInfoTimer.Tick += QualityInfoTimer_Tick;
            _qualityInfoTimer.Start();

            if (IntegrationTestRuntime.IsEnabled)
            {
                _integrationVideoSnapshotTimer =
                    new DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(1)
                    };
                _integrationVideoSnapshotTimer.Tick +=
                    IntegrationVideoSnapshotTimer_Tick;
                _integrationVideoSnapshotTimer.Start();
            }

            SettingsService.Instance.Changed += OnChangeSerialName;
            OnChangeSerialName(_serialNameDic);
            // 이름 변경 즉시 UI 반영
            UpdateDeviceLabels();

            // 에디션에 따라 코딩/영어 버튼 표시 여부 결정
            ApplyEditionVisibility();

            // 프로파일 자동 감지 타이머 (15초 주기)
            _profileAutoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _profileAutoTimer.Tick += ProfileAutoTimer_Tick;
            _profileAutoTimer.Start();

            // 초기 UI 반영
            UpdateWall();

            StartupTimeline.Record("main-window-constructor-complete");
        }

        private async void IntegrationVideoSnapshotTimer_Tick(
            object? sender,
            EventArgs e)
        {
            if (!IntegrationTestRuntime.IsEnabled)
                return;
            if (_isShuttingDown)
                return;
            if (_integrationSnapshotRunning)
                return;

            _integrationSnapshotRunning = true;
            try
            {
                DateTime snapshotNow =
                DateTime.UtcNow;
            // Snapshot cadence includes work done by the previous tick. It is not network latency.
            long currentTick31T = System.Diagnostics.Stopwatch.GetTimestamp();
            double dispatcherDelayMs = _lastSnapshotTick31T == 0 ? 0 :
                Math.Max(0, System.Diagnostics.Stopwatch.GetElapsedTime(
                    _lastSnapshotTick31T, currentTick31T).TotalMilliseconds - 1000);
            _lastSnapshotTick31T = currentTick31T;

            if (IntegrationTestRuntime.ReceiveIsolation && IntegrationTestRuntime.UsesProductTile)
                await RunReceiveIsolationStepAsync();
            else if (!IntegrationTestRuntime.DeskUiEnabled)
                await RunIntegrationProductTileActionsAsync();
            if (_isShuttingDown)
                return;

            foreach (Device device in Devices)
            {
                device.Rtsp?
                    .CaptureOutputSnapshotForVerification();
                EnsureRtspVideoViewAttachment(
                    device);
            }
            foreach (IntegrationVideoProbeWindow probe
                     in _integrationVideoProbes.Values)
            {
                probe.Tile
                    .CaptureOutputSnapshotForVerification();
            }

            string directory =
                Path.Combine(
                    IntegrationTestRuntime.DataRoot,
                    "Video");
            Directory.CreateDirectory(directory);
            var deviceSnapshots =
                Devices
                    .Select(device =>
                    {
                        ProductTileVisualState visual =
                            GetProductTileVisualState(
                                device);
                        RtspVideoReadiness readiness =
                            device.Rtsp?
                                .GetReadinessSnapshot() ??
                            default;
                        bool currentEvidence =
                            device.Rtsp?.IsPlaying == true &&
                            readiness.IsReady &&
                            (!IntegrationTestRuntime.ReceiveIsolation || device.HasFreshSource);
                        DateTime lastEvidence =
                            DateTime.MinValue;
                        if (!string.IsNullOrWhiteSpace(
                                device.AgentDeviceId) &&
                            _integrationLastVideoEvidenceUtc
                                .TryGetValue(
                                    device.AgentDeviceId,
                                    out DateTime savedEvidence))
                        {
                            lastEvidence =
                                savedEvidence;
                        }
                        if (currentEvidence)
                        {
                            lastEvidence =
                                snapshotNow;
                            _integrationLastVideoEvidenceUtc[
                                device.AgentDeviceId] =
                                    lastEvidence;
                        }
                        double evidenceAgeMs =
                            lastEvidence == DateTime.MinValue
                                ? double.MaxValue
                                : Math.Max(
                                    0,
                                    (snapshotNow -
                                     lastEvidence)
                                        .TotalMilliseconds);
                        bool? rtspProbeReachable = null;
                        lock (_rtspHealthLock)
                        {
                            string operationKey =
                                GetDeviceOperationKey(
                                    device);
                            if (_lastRtspProbeReachable
                                    .TryGetValue(
                                     operationKey,
                                     out bool reachable))
                            {
                                rtspProbeReachable =
                                    reachable;
                            }
                        }
                        return
                        new
                        {
                            DeviceId = device.AgentDeviceId,
                            Serial = device.ObservedSerial,
                            AgentId = device.ObservedAgentId,
                            AgentIdCleared = device.ObservedNameCleared,
                            StreamState = device.StreamState,
                            CaptureGeneration = device.LastAgentStatus?.StreamGeneration,
                            // 전원 표본과 신규 인코딩을 PC 표시 카운터와 분리해 기록한다.
                            PowerSampleValid = device.LastAgentStatus?.PowerSampleValid,
                            PowerSampleAgeMs = device.LastAgentStatus?.PowerSampleAgeMs,
                            MirrorDisplayState =
                                device.LastAgentStatus?
                                    .MirrorDisplayState,
                            MirrorReady =
                                device.AutoMirrorReady,
                            MirrorCanRetry =
                                device.CanAutoRetry,
                            ParkedConfirmed =
                                device.ParkedConfirmed,
                            ParkedCanJoin =
                                Device.CanJoinParkedStream(
                                    device.LastAgentStatus),
                            Interactive = device.LastAgentStatus?.Interactive,
                            DeviceIdle = device.LastAgentStatus?.DeviceIdle,
                            LastScreenEvent = device.LastAgentStatus?.LastScreenEvent,
                            SourceEncodedFrames = device.LastAgentStatus?.EncodedFrameCount,
                            SourceAdvanced = device.HasFreshSource,
                            ProbeEvents = device.Rtsp?.ProbeEvents,
                            BrightSampleAt = device.Rtsp?.BrightSampleAt ?? -1,
                            NearBlackSamples = device.Rtsp?.DarkSamples ?? 0,
                            NearBlackWarning = device.ShowDarkWarning,
                            RecoveryActive = _rtspRecoveryPending.IsActive(GetDeviceOperationKey(device)),
                            SourceFrameAgeMs = device.LastAgentStatus?.FrameAgeMs,
                            StaticFrameReplayAgeMs = device.LastAgentStatus?.StaticFrameReplayAgeMs,
                            IntentRevision = CaptureIntentContract.TryRead(device.LastAgentStatus?.AutoCapturePause, out var intent)
                                ? intent.Revision : (long?)null,
                            ManagerConnected = device.LastAgentStatus?.ManagerConnected,
                            PollUtc = device.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc,
                            NetworkRevision = device.LastAgentStatus?.ManagementNetworkRevision,
                            RecoveryEpoch = _rtspRecoveryEpochs.Capture(device),
                            ReceiveBlocked = _receiveGuard.IsBlocked(device.AgentDeviceId),
                            Host = device.AgentHost,
                            Port = device.AgentStatusPort,
                            TilePort =
                                device.Rtsp?.Agent.StatusPort ?? 0,
                            RtspUrl =
                                device.Rtsp?.Agent.RtspUrl ?? string.Empty,
                            AdaptiveMirroringPhase =
                                device.AdaptiveMirroringPhase
                                    .ToString(),
                            StatusRtspClientCount =
                                device.LastAgentStatus?
                                    .RtspClientCount ??
                                -1,
                            RtspProbeReachable =
                                rtspProbeReachable,
                            PlayerAgeMilliseconds =
                                device.Rtsp?
                                    .PlayerAgeMilliseconds ??
                                -1,
                            VideoEvidenceAgeMilliseconds =
                                device.Rtsp?
                                    .VideoEvidenceAgeMilliseconds ??
                                -1,
                            PlayerStatus =
                                device.Rtsp?.Status ?? string.Empty,
                            IsPlaying =
                                device.Rtsp?.IsPlaying == true,
                            IsFrozen =
                                device.Rtsp?.IsFrozen == true,
                            DecodedVideoBlocks =
                                device.Rtsp?.DecodedVideoBlocks ?? 0,
                            DisplayedPictures =
                                device.Rtsp?.DisplayedPictures ?? 0,
                            LostPictures =
                                device.Rtsp?.LostPictures ?? 0,
                            TimeChangedCount =
                                device.Rtsp?.TimeChangedCount ?? 0,
                            HasVideoOutputEvidence =
                                currentEvidence || (!IntegrationTestRuntime.ReceiveIsolation && evidenceAgeMs <= 3_000),
                            VideoEvidenceAgeMs =
                                evidenceAgeMs,
                            VideoReadinessEvidence =
                                readiness.Evidence ??
                                string.Empty,
                            PlayerSessionGeneration =
                                device.Rtsp?.PlayerSessionGeneration ?? 0,
                            HardwareDecodingRequested =
                                device.Rtsp?.HardwareDecodingRequested ?? false,
                            DecoderMode =
                                device.Rtsp?.DecoderMode ?? "Unknown",
                            OutputSnapshotCount =
                                device.Rtsp?.OutputSnapshotCount ?? 0,
                            LastSnapshotLength =
                                device.Rtsp?.LastSnapshotLength ?? 0,
                            SnapshotVerificationEnabled =
                                device.Rtsp?.SnapshotVerificationEnabled ?? false,
                            LastSnapshotAttemptUtc =
                                device.Rtsp?.LastSnapshotAttemptUtc,
                            SnapshotStatus =
                                device.Rtsp?.SnapshotStatus ?? "Unavailable",
                            DeviceTileCreated =
                            visual.TileCreated,
                            ProductTileCreated =
                            visual.TileCreated &&
                            device.Rtsp != null,
                            DiagnosticVisible =
                            device.HasDiagnostic,
                            VideoViewConnected =
                                visual.VideoViewConnected,
                            VideoViewVisible =
                                visual.VideoViewVisible,
                            VideoViewWidth =
                                visual.Width,
                            VideoViewHeight =
                                visual.Height
                        };
                    })
                    .ToArray();
            object[] probeSnapshots =
                _integrationVideoProbes
                    .Values
                    .Select(probe =>
                        new
                        {
                            DeviceId = probe.DeviceId,
                            Host = probe.Tile.Agent.Host,
                            Port = probe.Tile.Agent.StatusPort,
                            TilePort = probe.Tile.Agent.StatusPort,
                            RtspUrl = probe.Tile.Agent.RtspUrl,
                            AdaptiveMirroringPhase =
                                "Probe",
                            StatusRtspClientCount = -1,
                            RtspProbeReachable =
                                (bool?)null,
                            PlayerAgeMilliseconds =
                                probe.Tile
                                    .PlayerAgeMilliseconds,
                            VideoEvidenceAgeMilliseconds =
                                probe.Tile
                                    .VideoEvidenceAgeMilliseconds,
                            PlayerStatus = probe.Tile.Status,
                            IsPlaying = probe.Tile.IsPlaying,
                            IsFrozen = probe.Tile.IsFrozen,
                            DecodedVideoBlocks =
                                probe.Tile.DecodedVideoBlocks,
                            DisplayedPictures =
                                probe.Tile.DisplayedPictures,
                            LostPictures =
                                probe.Tile.LostPictures,
                            TimeChangedCount =
                                probe.Tile.TimeChangedCount,
                            HasVideoOutputEvidence =
                                probe.Tile
                                    .HasVideoOutputEvidence,
                            VideoEvidenceAgeMs =
                                probe.Tile
                                    .HasVideoOutputEvidence
                                    ? 0d
                                    : double.MaxValue,
                            VideoReadinessEvidence =
                                probe.Tile
                                    .GetReadinessSnapshot()
                                    .Evidence,
                            PlayerSessionGeneration =
                                probe.Tile.PlayerSessionGeneration,
                            HardwareDecodingRequested =
                                probe.Tile.HardwareDecodingRequested,
                            DecoderMode =
                                probe.Tile.DecoderMode,
                            OutputSnapshotCount =
                                probe.Tile.OutputSnapshotCount,
                            LastSnapshotLength =
                                probe.Tile.LastSnapshotLength,
                            SnapshotVerificationEnabled =
                                probe.Tile.SnapshotVerificationEnabled,
                            LastSnapshotAttemptUtc =
                                (DateTime?)probe.Tile
                                    .LastSnapshotAttemptUtc,
                            SnapshotStatus =
                                probe.Tile.SnapshotStatus,
                            DeviceTileCreated = false,
                            ProductTileCreated = false,
                            DiagnosticVisible = false,
                            VideoViewConnected = true,
                            VideoViewVisible = true,
                            VideoViewWidth = 320d,
                            VideoViewHeight = 180d
                        })
                    .ToArray();
            var snapshot = new
            {
                CapturedAtUtc = snapshotNow,
                ManagerPid = Environment.ProcessId,
                IsolationSeconds = _receiveTestClock.Elapsed.TotalSeconds,
                PendingRecoveries = _rtspRecoveryPending.PendingCount,
                Mode =
                    IntegrationTestRuntime.VideoMode,
                ProductTileStage =
                    IntegrationTestRuntime.ProductTileStage,
                ProductTileCount =
                    deviceSnapshots.Count(
                        snapshot =>
                            snapshot.ProductTileCreated),
                RtspLifetime =
                    RtspTileViewModel
                        .LifetimeMetrics,
                ActiveTileCount =
                    Devices.Count(
                        device =>
                            device.Rtsp != null),
                ActiveTimerCount =
                    Devices.Sum(
                        device =>
                            device.Rtsp?
                                .ActiveTimerCount ??
                            0),
                ManagedHeapBytes =
                    GC.GetTotalMemory(false),
                DispatcherElapsedUtc =
                    DateTime.UtcNow,
                DispatcherDelayMs =
                    dispatcherDelayMs,
                Devices =
                    probeSnapshots.Length > 0
                        ? probeSnapshots
                        : deviceSnapshots
            };
            string target =
                Path.Combine(
                    directory,
                    "manager-video.json");
            string temp = target + ".tmp";
            try
            {
                if (_isShuttingDown)
                    return;
                if (IntegrationTestRuntime.ReceiveIsolation)
                    await File.AppendAllTextAsync(Path.Combine(directory, "receive.jsonl"),
                        JsonSerializer.Serialize(snapshot) + Environment.NewLine);
                await File.WriteAllTextAsync(
                    temp,
                    JsonSerializer.Serialize(
                        snapshot,
                        new JsonSerializerOptions
                        {
                            WriteIndented = true
                        }));
                File.Move(
                    temp,
                    target,
                    overwrite: true);
            }
            catch (IOException ex)
            {
                Debug.WriteLine(
                    $"[IntegrationVideo] snapshot failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Debug.WriteLine(
                    $"[IntegrationVideo] snapshot target busy: {ex.Message}");
            }
            }
            finally
            {
                _integrationSnapshotRunning = false;
            }
        }

        private async Task RunReceiveIsolationStepAsync()
        {
            bool longRun = IntegrationTestRuntime.LongReceiveIsolation;
            int[] seconds = longRun
                ? [900, 2400, 5400, 9000, 9180, 9360, 9540]
                : [60, 120, 270, 390, 510, 690, 750, 765, 795, 810, 900];
            if (_integrationActionStep >= seconds.Length)
                return;
            var targets = IntegrationTestRuntime.LoadInjectedTargets();
            if (targets.Count != 2 || !AgentIdentity.IsValidDeviceId(targets[1].DeviceId))
                throw new InvalidDataException("Receive isolation requires two manifest targets.");
            if (!_receiveTestClock.IsRunning)
            {
                if (Devices.Count != 2 || Devices.Select(d => d.AgentDeviceId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 2 ||
                    Devices.Any(d => d.Rtsp?.HasVideoOutputEvidence != true ||
                    !d.HasFreshSource || !IntegrationTestRuntime.MatchesTarget(
                        d.AgentHost, d.AgentStatusPort, d.AgentDeviceId)))
                    return;
                _receiveTestClock.Start();
                IntegrationTestRuntime.TraceIsolation("baseline=two-advancing-sources");
            }
            if (_receiveTestClock.Elapsed.TotalSeconds < seconds[_integrationActionStep])
                return;

            int step = _integrationActionStep++;
            Device? target = Devices.SingleOrDefault(d => d.AgentDeviceId == targets[1].DeviceId);
            Console.Error.WriteLine($"{DateTime.UtcNow:O} isolation step={step} target={targets[1].DeviceId}");
            if (step is 0 or 2 || (!longRun && step == 4))
            {
                PauseDeviceRtspReceive(target ?? throw new InvalidOperationException("Missing pause target."));
                return;
            }
            if (!longRun && step is 6 or 8)
            {
                Devices.Remove(target ?? throw new InvalidOperationException("Missing removal target."));
                return;
            }

            var token = _recoveryLifetimeCts.Token;
            await _agentDiscoveryGate.WaitAsync(token);
            try
            {
                var request = BeginAgentStatusResultRequest(true, token);
                IntegrationTestRuntime.TraceIsolation($"search=scheduled step={step} sequence={request.StatusSequence}");
                var agents = await AgentMdnsDiscovery.DiscoverAsync(cancellationToken: token);
                int active = ApplyRtspAgentsToDeviceTiles(agents, request);
                Console.Error.WriteLine($"{DateTime.UtcNow:O} isolation search-end step={step} active={active}");
            }
            finally
            {
                _agentDiscoveryGate.Release();
            }
        }

        private async Task RunIntegrationProductTileActionsAsync()
        {
            if (!IntegrationTestRuntime.UsesProductTile ||
                IntegrationTestRuntime.ReceiveIsolation ||
                (!LocalTransferRequested &&
                 !LiveSyncRequested &&
                 IntegrationTestRuntime.UsesLocalVideoTargets) ||
                IntegrationTestRuntime
                    .LoadInjectedTargets()
                    .Count > 2 ||
                !string.Equals(
                    IntegrationTestRuntime.ProductTileStage,
                    IntegrationTestRuntime
                        .ProductTileStageVideo,
                    StringComparison.OrdinalIgnoreCase) ||
                _integrationActionRunning ||
                Devices.Count == 0 ||
                DateTime.UtcNow -
                    _lastIntegrationActionUtc <
                        TimeSpan.FromSeconds(3))
            {
                return;
            }

            // An opt-in local mirror test must never enter the emitter/refresh steps.
            if (LocalTransferRequested)
            {
                if (_integrationActionStep>34 || !LocalTransferTargetsReady())return;
                if (_integrationActionStep==0)_integrationActionStep=14;
                if (_integrationActionStep<14)return;
            }
            if (LiveSyncRequested &&
                _integrationActionStep > 0) return;
            _integrationActionRunning = true;
            _lastIntegrationActionUtc = DateTime.UtcNow;
            int step = _integrationActionStep;
            Device? primary =
                Devices.FirstOrDefault(
                    device => device.Rtsp != null) ??
                Devices.FirstOrDefault();
            if (primary == null)
            {
                _integrationActionRunning = false;
                return;
            }
            if (step == 0 &&
                primary.Rtsp?.OutputSnapshotCount <= 0 &&
                primary.Rtsp?
                    .GetReadinessSnapshot()
                    .IsReady != true)
            {
                _integrationActionRunning = false;
                return;
            }
            _integrationActionStep++;
            try
            {
                if (step < 10)
                {
                    int beforeSession =
                        primary.Rtsp?
                            .PlayerSessionGeneration ??
                        0;
                    await RequestManualReconnectAsync(
                        primary);
                    bool refreshSucceeded =
                        primary.LastManualRecoveryState ==
                            "PASSED" &&
                        primary.Rtsp != null &&
                        primary.Rtsp
                            .GetReadinessSnapshot()
                            .IsReady &&
                        (LiveSyncRequested
                            ? primary.Rtsp
                                .PlayerSessionGeneration ==
                                beforeSession
                            : primary.Rtsp
                                .PlayerSessionGeneration >
                                beforeSession);
                    _integrationActionResults.Add(
                        $"refresh:{step + 1}:" +
                        $"{(refreshSucceeded ? "passed" : "failed")}:" +
                        $"{primary.LastManualRecoveryDurationMs}ms:" +
                        $"level={primary.LastManualRecoveryLevel}:" +
                        $"{primary.LastManualRecoveryMessage}");
                }
                else if (step == 10)
                {
                    ApplyIntegrationDiagnosticOverlay();
                    _integrationActionResults.Add(
                        "diagnostic:show");
                }
                else if (step == 11)
                {
                    foreach (Device device in Devices)
                    {
                        device.ApplyConnectionDiagnostic(
                            ConnectionDiagnosticSnapshot.Normal());
                    }
                    _integrationActionResults.Add(
                        "diagnostic:hide");
                }
                else if (step == 12)
                {
                    WindowState = WindowState.Minimized;
                    _integrationActionResults.Add(
                        "window:minimize");
                }
                else if (step == 13)
                {
                    WindowState = WindowState.Normal;
                    Width = 1200;
                    Height = 720;
                    _integrationActionResults.Add(
                        "window:restore-resize");
                }
                else if (step >= 14 &&
                         step <= 33 &&
                         step % 2 == 0)
                {
                    BeginTransferTrace(primary,(step-12)/2);
                    OpenDeviceWindow(primary);
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                    AppendTransferTrace(primary,"open");
                    _integrationActionResults.Add(
                        $"device-window:open:{(step - 12) / 2}");
                }
                else if (step >= 14 &&
                         step <= 33)
                {
                    AppendTransferTrace(primary,"held");
                    _deviceWindow?.Close();
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                    AppendTransferTrace(primary,"return");
                    _transferCheck=null;
                    _integrationActionResults.Add(
                        $"device-window:close:{(step - 13) / 2}");
                }
                else if (step == 34)
                {
                    Width = 1600;
                    Height = 900;
                    _integrationActionResults.Add(
                        "window:resize-large");
                }
                else
                {
                    return;
                }

                string actionDirectory =
                    Path.Combine(
                        IntegrationTestRuntime.DataRoot,
                        "Video");
                Directory.CreateDirectory(
                    actionDirectory);
                if(step>=14 && step<=34)await SaveMirrorTraceAsync(actionDirectory,step==34);
                await File.WriteAllTextAsync(
                    Path.Combine(
                        actionDirectory,
                        "product-tile-actions.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            CompletedActions =
                                _integrationActionResults.ToArray()
                        },
                        new JsonSerializerOptions
                        {
                            WriteIndented = true
                        }));
            }
            catch (Exception ex)
            {
                _integrationActionResults.Add(
                    $"action:{step}:failed:{ex.GetType().Name}");
                Debug.WriteLine(
                    $"[ProductTileAction] {step} failed: {ex}");
            }
            finally
            {
                _integrationActionRunning = false;
            }
        }

        private ProductTileVisualState GetProductTileVisualState(
            Device device)
        {
            DependencyObject? container =
                Tiles?.ItemContainerGenerator
                    .ContainerFromItem(device);
            if (container == null)
                return default;

            var videoView=FindSurface(device);
            bool connected=videoView!=null && device.Rtsp!=null &&
                ReferenceEquals(videoView.Player,device.Rtsp.MediaPlayer) &&
                videoView.Parent is System.Windows.Controls.Border site &&
                videoView.IsAttached(site);
            return new ProductTileVisualState(
                container != null,
                connected,
                connected &&
                    videoView!.IsVisible &&
                    videoView.Visibility ==
                        Visibility.Visible,
                videoView?.ActualWidth ?? 0,
                videoView?.ActualHeight ?? 0);
        }

        private static T? FindVisualChild<T>(
            DependencyObject parent)
            where T : DependencyObject
        {
            int count =
                System.Windows.Media.VisualTreeHelper
                    .GetChildrenCount(parent);
            for (int index = 0;
                 index < count;
                 index++)
            {
                DependencyObject child =
                    System.Windows.Media.VisualTreeHelper
                        .GetChild(
                            parent,
                            index);
                if (child is T match)
                    return match;
                T? nested =
                    FindVisualChild<T>(
                        child);
                if (nested != null)
                    return nested;
            }
            return null;
        }

        private readonly record struct ProductTileVisualState(
            bool TileCreated,
            bool VideoViewConnected,
            bool VideoViewVisible,
            double Width,
            double Height);

        private Task EnsureRtspComponentsAsync()
        {
            if (_rtspInitializationTask != null)
                return _rtspInitializationTask;

            _rtspInitializationTask = InitializeRtspComponentsAsync();
            return _rtspInitializationTask;
        }

        private async Task InitializeCpuSamplingAsync()
        {
            PerformanceCounter? counter = await Task.Run(() =>
            {
                try
                {
                    var created =
                        new PerformanceCounter(
                            "Processor",
                            "% Processor Time",
                            "_Total");
                    created.NextValue();
                    return created;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[InitialCpuSampling] unavailable: " +
                        $"{ex.GetType().Name}");
                    return null;
                }
            });

            if (counter == null)
                return;

            if (_isShuttingDown)
            {
                counter.Dispose();
                return;
            }

            _cpuCounter = counter;
            _cpuSampleTimer = new System.Threading.Timer(
                _ =>
                {
                    if (_isShuttingDown)
                        return;

                    try
                    {
                        _lastCpuSample =
                            _cpuCounter.NextValue();
                        System.Threading.Interlocked.Exchange(ref _cpuAt441, Environment.TickCount64);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(
                            $"[CpuSampling] failed: " +
                            $"{ex.GetType().Name}");
                    }
                },
                null,
                2_000,
                2_000);
        }

        private async Task InitializeRtspComponentsAsync()
        {
            StartupTimeline.Record("main-window-libvlc-initialize-start");
            CancellationToken token = _recoveryLifetimeCts.Token;

            try
            {
                    var libVlcOptions =
                        new List<string>
                        {
                            "--no-osd",
                            "--no-snapshot-preview",
                            "--no-video-title-show",
                            "--no-audio",
                            "--rtsp-tcp",
                            "--network-caching=1000",
                            "--live-caching=1000",
                            "--clock-jitter=0",
                            "--drop-late-frames",
                            "--skip-frames",
                            IntegrationTestRuntime.IsEnabled
                                ? "--verbose=2"
                                : "--verbose=-1"
                        };
                // Isolated load experiment only. Production keeps its previous decoder settings.
                if (IntegrationTestRuntime.IsEnabled &&
                    Environment.GetEnvironmentVariable("MQ_HF31_AVCODEC2") == "1")
                    libVlcOptions.Add("--avcodec-threads=2");
                (LibVLC LibVlc, RtspQualityManager Manager) components =
                    await Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        Core.Initialize();
                        return (
                            new LibVLC(
                                libVlcOptions.ToArray()),
                            new RtspQualityManager());
                    }, token);

                if (token.IsCancellationRequested)
                {
                    components.LibVlc.Dispose();
                    components.Manager.Dispose();
                    token.ThrowIfCancellationRequested();
                }

                _rtspLibVlc = components.LibVlc;
                _rtspQualityManager = components.Manager;
                StartupTimeline.Record(
                    "main-window-libvlc-initialize-complete");
            }
            catch (OperationCanceledException)
            {
                StartupTimeline.Record(
                    "main-window-libvlc-initialize-cancelled");
                throw;
            }
            catch (Exception ex)
            {
                StartupTimeline.Record(
                    "main-window-libvlc-initialize-failed",
                    ex.GetType().Name);
                throw;
            }
        }

        private void ApplyEditionVisibility()
        {
            string edition = UpdateService.GetLocalEdition();
            bool isFull = edition == UpdateService.EditionFull;
            bool activityEnabled = UpdateService.IsActivityEnabled();
            var vis = isFull ? Visibility.Visible : Visibility.Collapsed;
            BtnXrCoding.Visibility = vis;
            BtnXrEnglish.Visibility = vis;
            BtnMindStep.Visibility = activityEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (BtnMindStep.Visibility != Visibility.Visible)
                PanelMindStep.Visibility = Visibility.Collapsed;

            if(_ready31V)ApplyDesk31V();
            Debug.WriteLine($"[Edition] path={UpdateService.LocalEditionPath} " +
                $"edition={edition} Activity={activityEnabled}");
        }


        /// <summary>
        /// 통합 상태 체크: 배터리, RTSP, 오프라인 감지를 짧은 주기로 처리
        /// </summary>
        private async void UpdateStatus(object? sender, EventArgs e)
        {
            if (IntegrationTestRuntime.UsesProductTile &&
                !string.Equals(
                    IntegrationTestRuntime.ProductTileStage,
                    IntegrationTestRuntime.ProductTileStageVideo,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            // 전체 앱 실행 중에는 16대 상태 폴링 버스트를 잠시 중지합니다.
            // 4GB 메모리/저전력 CPU 환경에서 명령 HTTP가 상태 조회와 경쟁하지 않게 합니다.
            if (_isFleetLaunchRunning) return;
            if (_isStatusCheckRunning) return;
            _isStatusCheckRunning = true;
            try
            {
                ObserveVideo31Z();
                var targets = Devices
                    .Where(d => d != null && !string.IsNullOrWhiteSpace(d.AgentHost))
                    .ToList();

                if (targets.Count == 0) return;

                var requests = targets
                    .Select(device =>
                    {
                        AgentStatusResultRequestContext request =
                            BeginAgentStatusResultRequest(
                                startsDiscovery: false,
                                _recoveryLifetimeCts.Token);
                        return (
                            Device: device,
                            QueryHost: device.AgentHost,
                            QueryPort: device.AgentStatusPort > 0
                                ? device.AgentStatusPort
                                : 18080,
                            Ip: device.Ip,
                            Request: request);
                    })
                    .ToArray();

                // Snapshot the ID before scheduling. Spread only status reads, never commands.
                var tasks = requests.Select((request,index) =>
                {
                    string queriedDeviceId = request.Device.AgentDeviceId;
                    return Task.Run(async () =>
                    {
                        int offset31U=StartupPolicy31U.PollOffsetMs(index);
                        if(offset31U>0)await Task.Delay(offset31U,_recoveryLifetimeCts.Token).ConfigureAwait(false);
                        string queriedHost = request.QueryHost;
                        int queriedPort = request.QueryPort;
                        AgentStatusResult statusResult =
                            await AgentApi.GetStatusDetailedAsync(
                                queriedHost,
                                queriedPort,
                                TimeSpan.FromSeconds(2),
                                queriedDeviceId,
                                _recoveryLifetimeCts.Token,
                                managerConnectionEvidence:
                                    AgentIdentity.IsValidDeviceId(
                                        queriedDeviceId));
                        return (
                            Device: request.Device,
                            QueryHost: queriedHost,
                            QueryPort: queriedPort,
                            Ip: request.Ip,
                            Request: request.Request,
                            StatusResult: statusResult,
                            Status: statusResult.IsSuccess
                                ? statusResult.Status
                                : null);
                    });
                }).ToArray();

                var results = await Task.WhenAll(tasks);
                _recoveryLifetimeCts.Token.ThrowIfCancellationRequested();

                await Dispatcher.InvokeAsync(() =>
                {
                    lock (_rtspHealthLock)
                    {
                        var duplicateIds = results
                            .Where(x =>
                                IsAgentStatusEndpointCurrent(
                                    x.Device,
                                    x.QueryHost,
                                    x.QueryPort) &&
                                CanAcceptAgentStatusResult(
                                    x.Request,
                                    x.Device) &&
                                AgentIdentity.IsValidDeviceId(
                                    x.Status?.DeviceId))
                            .GroupBy(
                                x => x.Status?.DeviceId ?? string.Empty,
                                StringComparer.OrdinalIgnoreCase)
                            .Where(x =>
                                x.Select(y => y.QueryHost)
                                    .Distinct(
                                        StringComparer.OrdinalIgnoreCase)
                                    .Count() > 1)
                            .ToDictionary(
                                x => x.Key,
                                x => true,
                                StringComparer.OrdinalIgnoreCase);

                        foreach (var item in results)
                        {
                            string ip = item.Ip;
                            QuestAgentInfo? status = item.Status;

                            if (!IsAgentStatusEndpointCurrent(
                                    item.Device,
                                    item.QueryHost,
                                    item.QueryPort))
                            {
                                continue;
                            }

                            bool identityFailure =
                                item.StatusResult.FailureKind ==
                                AgentStatusFailureKind
                                    .DeviceIdentityMismatch ||
                                item.StatusResult.FailureKind ==
                                    AgentStatusFailureKind
                                        .DeviceIdentityUnavailable;
                            Device? resolvedDevice =
                                status == null || identityFailure
                                    ? item.Device
                                    : ResolveDeviceForStatus(
                                        item.Device,
                                        item.QueryHost,
                                        status,
                                        recordNotices: false);
                            Device?[] acceptanceTargets =
                                resolvedDevice == null
                                    ? [item.Device]
                                    : ReferenceEquals(
                                        resolvedDevice,
                                        item.Device)
                                        ? [item.Device]
                                        : [item.Device, resolvedDevice];
                            if (!TryAcceptAgentStatusResult(
                                    item.Request,
                                    acceptanceTargets))
                            {
                                continue;
                            }

                            if (identityFailure)
                            {
                                _perf?.Break(item.Device.AgentDeviceId);
                                _lessonLedger?.Break(item.Device.AgentDeviceId);
                                if (item.StatusResult.FailureKind ==
                                    AgentStatusFailureKind
                                        .DeviceIdentityMismatch)
                                {
                                    item.Device.IdentityPendingMessage =
                                        null;
                                    item.Device.IdentityConflictMessage =
                                        $"기대 DeviceId " +
                                        $"{item.StatusResult.ExpectedDeviceId}와 " +
                                        $"다른 기기 " +
                                        $"{item.StatusResult.ObservedDeviceId}가 " +
                                        $"{item.QueryHost}에서 응답했습니다.";
                                }
                                else
                                {
                                    item.Device.IdentityPendingMessage =
                                        $"주소 {item.QueryHost}의 기기 고유 ID를 " +
                                        "확인할 수 없습니다.";
                                }

                                InvalidateRtspRecovery(
                                    item.Device,
                                    $"identity:{item.StatusResult.FailureKind}");
                                try { item.Device.Rtsp?.Stop(); } catch { }
                                lock (_rtspHealthLock)
                                {
                                    _rtspWasDown.Add(
                                        GetDeviceOperationKey(
                                            item.Device));
                                }
                                UpdateConnectionDiagnostic(
                                    item.Device,
                                    item.StatusResult);
                                continue;
                            }

                            if (status != null &&
                                AgentIdentity.IsValidDeviceId(
                                    status.DeviceId) &&
                                duplicateIds.ContainsKey(status.DeviceId))
                            {
                                _perf?.Break(status.DeviceId);
                                _lessonLedger?.Break(status.DeviceId);
                                item.Device.IdentityConflictMessage =
                                    $"동일 DeviceId가 여러 주소에서 확인됨: " +
                                    $"{status.DeviceId}";
                                InvalidateRtspRecovery(
                                    item.Device,
                                    "identity:duplicate");
                                try { item.Device.Rtsp?.Stop(); } catch { }
                                Debug.WriteLine(
                                    $"[IdentityConflict] duplicate deviceId=" +
                                    $"{status.DeviceId} host={item.QueryHost}");
                                UpdateConnectionDiagnostic(
                                    item.Device,
                                    item.StatusResult);
                                continue;
                            }

                            Device? d = resolvedDevice;
                            if (d == null)
                            {
                                _perf?.Break(item.Device.AgentDeviceId);
                                _lessonLedger?.Break(item.Device.AgentDeviceId);
                                if (status != null)
                                {
                                    ResolveDeviceForStatus(
                                        item.Device,
                                        item.QueryHost,
                                        status,
                                        recordNotices: true);
                                }
                                InvalidateRtspRecovery(
                                    item.Device,
                                    "identity:unresolved");
                                try { item.Device.Rtsp?.Stop(); } catch { }
                                continue;
                            }

                        if (status != null &&
                            !TryApplyAgentIdentityStatus(
                                d,
                                status,
                                item.QueryHost,
                                "STATUS_POLL"))
                        {
                            _perf?.Break(d.AgentDeviceId);
                            _lessonLedger?.Break(d.AgentDeviceId);
                            InvalidateRtspRecovery(
                                d,
                                "identity:rejected");
                            try { d.Rtsp?.Stop(); } catch { }
                            UpdateConnectionDiagnostic(
                                d,
                                item.StatusResult);
                            continue;
                        }

                        if (status == null)
                        {
                            _perf?.Break(d.AgentDeviceId);
                            _lessonLedger?.Break(d.AgentDeviceId);
                            d.ObservePowerPoll(null);
                        }
                        if (status != null)
                            d.LastAgentStatus = status;

                        if (status == null)
                        {
                            InvalidateRtspRecovery(
                                d,
                                $"network:{item.StatusResult.FailureKind}");
                            // 응답 없음 → 단계적 상태 전환
                            // 3초 × 3회 = 9초 → 노란불, × 6회 = 18초 → 주황불, × 10회 = 30초 → 빨간불
                            int miss;
                            string missKey =
                                GetDeviceOperationKey(d);
                            lock (_missLock)
                            {
                                _missCounts.TryGetValue(missKey, out miss);
                                _missCounts[missKey] = ++miss;
                            }

                            if (miss >= 10 && d.Status != "Failed")
                            {
                                d.Status = "Failed";
                                d.StreamState = null;
                                InvalidateRtspRecovery(
                                    d,
                                    "status:offline");
                                try { d.Rtsp?.Stop(); } catch { }
                                Debug.WriteLine($"[Offline] {d.Name} 오프라인 (miss={miss})");
                            }
                            else if (miss >= 6 && miss < 10 && d.Status != "Checking" && d.Status != "Failed")
                            {
                                d.Status = "Checking";
                                Debug.WriteLine($"[Checking] {d.Name} 재확인 중 (miss={miss})");
                            }
                            else if (miss >= 3 && miss < 6 && d.Status != "Unstable" && d.Status != "Checking" && d.Status != "Failed")
                            {
                                d.Status = "Unstable";
                                Debug.WriteLine($"[Unstable] {d.Name} 응답 지연 (miss={miss})");
                            }
                            UpdateConnectionDiagnostic(
                                d,
                                item.StatusResult);
                        }
                        else
                        {
                            // 응답 성공
                            lock (_missLock)
                            {
                                _missCounts[
                                    GetDeviceOperationKey(d)] = 0;
                            }

                            if (d.Status == "Failed" || d.Status == "Checking" || d.Status == "Unstable" || d.Status == "AgentOnly")
                            {
                                d.Status = "Connected";
                                Debug.WriteLine($"[Online] {d.Name} ({d.AgentHost}) 재연결");
                                // RTSP URL이 있으면 타일 재시작
                                if (!string.IsNullOrWhiteSpace(d.RtspUrl))
                                    HardRestartRtspTile(d, "reconnected");
                            }

                            d.ApplyBatteryStatus(status);
                            ObserveLesson(d, status);
                            if (!string.IsNullOrEmpty(status.Serial) && string.IsNullOrEmpty(d.Serial))
                                d.Serial = status.Serial;

                            if (!string.IsNullOrWhiteSpace(status.StreamState))
                            {
                                bool httpStopped =
                                    string.Equals(status.StreamState, "STOPPED", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(status.StreamState, "IDLE", StringComparison.OrdinalIgnoreCase);
                                bool agentFrozenOrError =
                                    string.Equals(status.StreamState, "FROZEN", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(status.StreamState, "ERROR", StringComparison.OrdinalIgnoreCase);
                                bool rtspFrozen = d.Rtsp?.IsFrozen == true;
                                bool httpSaysRunning =
                                    string.Equals(status.StreamState, "RUNNING", StringComparison.OrdinalIgnoreCase);
                                bool httpIsStarting =
                                    string.Equals(status.StreamState, "STARTING", StringComparison.OrdinalIgnoreCase);
                                bool httpSaysActive = httpSaysRunning;

                                if (httpIsStarting)
                                {
                                    d.StreamState = status.StreamState;
                                    d.AgentStoppedSinceUtc = DateTime.MinValue;

                                    // STARTING 중에는 RTSP 타일을 붙이지 않습니다.
                                    // 서버/MediaProjection/Encoder가 아직 준비 중일 수 있습니다.
                                    d.MirrorError = "화면공유 준비 중";

                                    Debug.WriteLine($"[StreamStarting] {d.Name} Agent STARTING → RTSP 재생 대기");
                                }
                                else if (httpStopped)
                                {
                                    CancelAdaptiveMirroringControl(
                                        d,
                                        $"stream:{status.StreamState}");
                                    d.StreamState = status.StreamState;
                                    d.MirrorError = "화면공유 중지됨 - Android Agent 복구 대기";
                                    InvalidateRtspRecovery(
                                        d,
                                        $"stream:{status.StreamState}");

                                    if (d.Rtsp != null && d.Rtsp.IsPlaying)
                                    {
                                        Debug.WriteLine($"[StreamStop] {d.Name} Agent {status.StreamState} → RTSP 타일 정지");
                                        try { d.Rtsp.Stop(); } catch { }
                                    }

                                    d.AgentStoppedSinceUtc = DateTime.UtcNow;

                                    // 중요:
                                    // 여기서 WPF가 startCaptureUi를 자동 호출하지 않습니다.
                                    // 화면공유 재시작은 Android AgentService 와치독이 담당합니다.
                                }
                                else if (agentFrozenOrError)
                                {
                                    // Android 와치독이 복구를 담당합니다.
                                    // WPF는 restartCapture를 보내지 않고 _rtspWasDown에 등록만.
                                    // Agent가 RUNNING으로 복구되면 CheckRtspRecoveryAsync가 HardRestart합니다.
                                    d.StreamState = status.StreamState;
                                    d.AgentStoppedSinceUtc = DateTime.MinValue; // 복구 시 리셋
                                    Debug.WriteLine(
                                        $"[AgentFrozen] {d.Name} Agent state={status.StreamState}. " +
                                        $"Android 와치독이 복구합니다. WPF restartCapture 안 보냄");
                                    if (!string.IsNullOrWhiteSpace(d.RtspUrl) &&
                                        TryGetRtspEndpoint(d.RtspUrl, out var _, out var _))
                                    {
                                        lock (_rtspHealthLock)
                                        {
                                            _rtspWasDown.Add(
                                                GetDeviceOperationKey(d));
                                        }
                                    }
                                }
                                else if (rtspFrozen && httpSaysRunning && d.CanAutoRetry && !d.DeferIdleStall)
                                {
                                    // Android Agent는 RUNNING입니다.
                                    // WPF RTSP 타일만 멈춘 상태이므로 StreamState는 Agent 값을 유지합니다.
                                    d.StreamState = status.StreamState;
                                    d.AgentStoppedSinceUtc = DateTime.MinValue;

                                    d.MirrorError = "RTSP 영상 정지 감지 - 타일 재연결 중";

                                    string key =
                                        $"rtspfrozen:{GetDeviceOperationKey(d)}";

                                    if (CanHardRestartRtsp(key, cooldownMs: 20_000))
                                    {
                                        Debug.WriteLine(
                                            $"[RtspFrozenActive] {d.Name} Agent={status.StreamState}, " +
                                            $"WPF RTSP frozen. WPF 타일만 재연결");

                                        _ = HardRestartRtspTileAsync(
                                            d,
                                            "RTSP frozen while Agent RUNNING: WPF tile reconnect only");
                                    }
                                }
                                else
                                {
                                    d.StreamState = status.StreamState;

                                    if (httpSaysRunning)
                                    {
                                        d.AgentStoppedSinceUtc = DateTime.MinValue;

                                        if (d.Rtsp?.IsFrozen != true)
                                            d.MirrorError = null;
                                    }
                                    else if (httpIsStarting)
                                    {
                                        d.MirrorError = "화면공유 준비 중";
                                    }
                                }
                            }

                            // generated Quest3_XXXX가 기존 사용자 이름을 덮어쓰지 않게 합니다.
                            ApplyResolvedAgentName(status, d);

                            bool rtspAddressUnavailable =
                                status.ReportedFields.Contains(
                                    "managementNetworkAvailable",
                                    StringComparer.OrdinalIgnoreCase) &&
                                status.ManagementNetworkAvailable ==
                                    false &&
                                !string.IsNullOrWhiteSpace(
                                    d.RtspUrl);
                            bool rtspAddressMismatch =
                                !string.IsNullOrWhiteSpace(
                                    status.ManagementIpv4) &&
                                !string.IsNullOrWhiteSpace(
                                    status.RtspUrl) &&
                                TryGetRtspEndpoint(
                                    status.RtspUrl,
                                    out string rtspHost,
                                    out _) &&
                                !string.Equals(
                                    status.ManagementIpv4,
                                    rtspHost,
                                    StringComparison.OrdinalIgnoreCase);
                            if (rtspAddressUnavailable ||
                                rtspAddressMismatch)
                            {
                                InvalidateRtspRecovery(
                                    d,
                                    rtspAddressMismatch
                                        ? "network:address-mismatch"
                                        : "network:unavailable");
                                lock (_rtspHealthLock)
                                {
                                    _rtspWasDown.Add(
                                        GetDeviceOperationKey(d));
                                }
                                d.MirrorError =
                                    rtspAddressMismatch
                                        ? "영상 주소와 관리 네트워크 주소가 다름"
                                        : "기기 네트워크 주소 확인 중";
                                try { d.Rtsp?.Stop(); } catch { }
                            }

                            // RTSP URL 변경 체크
                            if (!rtspAddressUnavailable &&
                                !rtspAddressMismatch &&
                                !string.IsNullOrEmpty(status.RtspUrl) &&
                                TryGetRtspEndpoint(
                                    status.RtspUrl,
                                    out _,
                                    out _))
                            {
                                bool urlChanged = !string.Equals(
                                    d.RtspUrl, status.RtspUrl,
                                    StringComparison.OrdinalIgnoreCase);

                                string prevUrl = d.RtspUrl;
                                d.RtspUrl = status.RtspUrl;

                                if (urlChanged && d.Rtsp != null)
                                {
                                    CancelAdaptiveMirroringControl(
                                        d,
                                        "rtsp-url-changed");
                                    InvalidateRtspRecovery(
                                        d,
                                        "network:rtsp-url-changed");
                                    // URL이 바뀌면 쿨다운 없이 즉시 Dispose 후 재생성
                                    Debug.WriteLine(
                                        $"[RTSP] URL 변경 감지 {d.Name}: " +
                                        $"{prevUrl} → {status.RtspUrl}. 즉시 Dispose+Recreate");
                                    _ = ForceRecreateRtspTileAsync(d, "url-changed");
                                }
                            }

                            // frameAgeMs ≥ 8000ms: RUNNING인데 컴포지터가 너무 오래됨 → 실제 프리즈 또는 세션 실패
                            long encodedFrames = status.EncodedFrameCount ?? -1;
                            long lastFrameAtMs = status.LastFrameAtMs ?? -1;
                            long frameAgeMs = status.FrameAgeMs
                                ?? (lastFrameAtMs > 0
                                    ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastFrameAtMs
                                    : -1);
                            int rtspClients = status.RtspClientCount ?? -1;

                            Debug.WriteLine(
                                $"[Status] {d.Name} state={d.StreamState} vlcPlaying={d.Rtsp?.IsPlaying} vlcFrozen={d.Rtsp?.IsFrozen}");
                            if (!rtspAddressUnavailable &&
                                !rtspAddressMismatch)
                            {
                                _ = CheckRtspRecoveryAsync(
                                    d,
                                    d.StreamState);
                            }
                            if (d.Rtsp is { } pictureTile)
                            {
                                bool eligible = !_isShuttingDown && !rtspAddressUnavailable &&
                                    !rtspAddressMismatch && !d.HasIdentityNotice &&
                                    !d.MirrorGuard.Waiting() && !d.HasIdleHint && status.StreamGeneration is >= 0 &&
                                    status.StreamState == "RUNNING" && status.RtspClientCount > 0 &&
                                    status.Interactive && !status.DeviceIdle &&
                                    status.PowerSampleValid == true && status.PowerSampleAgeMs is >= 0 and <= 30000 &&
                                    !ConnectionDiagnosticPolicy.IsManualStop(status) &&
                                    !_receiveGuard.IsBlocked(d.AgentDeviceId) &&
                                    !_rtspMirroringControl.IsReceivingSuppressed(GetDeviceOperationKey(d)) &&
                                    AgentIdentity.IsValidDeviceId(d.AgentDeviceId) &&
                                    string.Equals(status.DeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase);
                                pictureTile.ObservePicture(d.AgentDeviceId,status.StreamGeneration ?? -1,eligible);
                            }
                            _ = CheckRtspClientStallAsync(d);

                            // ── Agent 프레임 상태 확인 ─────────────────────────────────────
                            // 중요: WPF는 Android 화면공유 자체를 재시작하지 않습니다.
                            // 화면공유 재시작은 Android AgentService 와치독이 담당합니다.
                            // WPF는 RTSP/VLC 타일 재연결만 수행합니다.
                            bool agentRunning = string.Equals(
                                d.StreamState, "RUNNING", StringComparison.OrdinalIgnoreCase);

                            if (agentRunning && d.Rtsp != null && d.CanAutoRetry && !d.DeferIdleStall &&
                                !Device.CanJoinParkedStream(status))
                            {
                                bool hasTelemetry =
                                    status.EncodedFrameCount.HasValue ||
                                    status.LastFrameAtMs.HasValue ||
                                    status.FrameAgeMs.HasValue;

                                if (!hasTelemetry)
                                {
                                    d.LastKnownEncodedFrameCount = -1;
                                    d.EncodedFrameCountSameAtUtc = DateTime.MinValue;
                                    d.RunningZeroFramesSinceUtc = DateTime.MinValue;
                                }
                                else
                                {
                                    long frames = status.EncodedFrameCount ?? -1;
                                    long lastFrMs = status.LastFrameAtMs ?? -1;
                                    long ageMs = status.FrameAgeMs
                                        ?? (lastFrMs > 0
                                            ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastFrMs
                                            : -1);

                                    if (frames > 0 || lastFrMs > 0)
                                    {
                                        // 프레임이 있으면 zero-frames 타이머 리셋
                                        d.RunningZeroFramesSinceUtc = DateTime.MinValue;

                                        // encodedFrameCount 정체 감지 (60초 이상)
                                        if (frames > 0)
                                        {
                                            if (d.LastKnownEncodedFrameCount != frames)
                                            {
                                                d.LastKnownEncodedFrameCount = frames;
                                                d.EncodedFrameCountSameAtUtc = DateTime.UtcNow;
                                            }
                                            else if (d.EncodedFrameCountSameAtUtc != DateTime.MinValue)
                                            {
                                                var stuckSec =
                                                    (DateTime.UtcNow - d.EncodedFrameCountSameAtUtc).TotalSeconds;
                                                if (stuckSec >= 60)
                                                {
                                                    string key =
                                                        $"encstall:{GetDeviceOperationKey(d)}";
                                                    if (CanHardRestartRtsp(key, cooldownMs: 60_000))
                                                    {
                                                        Debug.WriteLine(
                                                            $"[EncStall] {d.Name} frames={frames} " +
                                                            $"정체 {stuckSec:F0}초. " +
                                                            $"restartCapture 금지, WPF RTSP 타일만 재연결");
                                                        d.EncodedFrameCountSameAtUtc = DateTime.MinValue;
                                                        _ = HardRestartRtspTileAsync(
                                                            d,
                                                            "encoder count stalled: WPF tile reconnect only");
                                                    }
                                                }
                                            }

                                        }

                                        // frameAgeMs 60초 이상: WPF 타일만 재연결
                                        if (ageMs >= 60_000)
                                        {
                                            string key =
                                                $"frameage:{GetDeviceOperationKey(d)}";
                                            if (CanHardRestartRtsp(key, cooldownMs: 60_000))
                                            {
                                                Debug.WriteLine(
                                                    $"[FrameAgeStall] {d.Name} frameAgeMs={ageMs}. " +
                                                    $"restartCapture 금지, WPF RTSP 타일만 재연결");
                                                _ = HardRestartRtspTileAsync(
                                                    d,
                                                    "frame age stale: WPF tile reconnect only");
                                            }
                                        }
                                        else if (
                                            ageMs >= 8_000 &&
                                            d.Rtsp != null)
                                        {
                                            // 8초 이상 프레임이 안 오면 RTSP 세션이 죽은 것으로 판단
                                            // Dispose 후 재생성 (단순 재연결로는 복구 안 됨)
                                            string key =
                                                $"frameage8k:{GetDeviceOperationKey(d)}";
                                            if (CanHardRestartRtsp(key, cooldownMs: 20_000))
                                            {
                                                Debug.WriteLine(
                                                    $"[FrameAge8k] {d.Name} frameAgeMs={ageMs} ≥ 8s. " +
                                                    $"ForceRecreate");
                                                _ = ForceRecreateRtspTileAsync(d, "frame-age-8k");
                                            }
                                        }
                                    }
                                    else
                                    {
                                        // RUNNING인데 frames=0: 30초 이상 지속 시 WPF 타일만 재연결
                                        // (5초는 너무 공격적 — Android와 충돌함)
                                        if (d.RunningZeroFramesSinceUtc == DateTime.MinValue)
                                        {
                                            d.RunningZeroFramesSinceUtc = DateTime.UtcNow;
                                        }
                                        else
                                        {
                                            var zeroSec =
                                                (DateTime.UtcNow - d.RunningZeroFramesSinceUtc).TotalSeconds;
                                            if (zeroSec >= 30)
                                            {
                                                string key =
                                                    $"zeroframes:{GetDeviceOperationKey(d)}";
                                                if (CanHardRestartRtsp(key, cooldownMs: 60_000))
                                                {
                                                    Debug.WriteLine(
                                                        $"[ZeroFrames] {d.Name} RUNNING {zeroSec:F0}초간 frames=0. " +
                                                        $"restartCapture 금지, WPF RTSP 타일만 재연결");
                                                    d.RunningZeroFramesSinceUtc = DateTime.MinValue;
                                                    _ = HardRestartRtspTileAsync(
                                                        d,
                                                        "zero frames: WPF tile reconnect only");
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            else
                            {
                                // RUNNING 아닐 때는 모든 트래킹 리셋
                                d.LastKnownEncodedFrameCount = -1;
                                d.EncodedFrameCountSameAtUtc = DateTime.MinValue;
                                d.RunningZeroFramesSinceUtc = DateTime.MinValue;
                            }
                            UpdateConnectionDiagnostic(
                                d,
                                item.StatusResult);
                            CheckParkedStream(d, status);
                            CheckPicture31O(d);
                        }
                    }
                    bool managerNetworkAvailable =
                        NetworkInterface.GetIsNetworkAvailable();
                    if (!managerNetworkAvailable)
                    {
                        foreach (Device device in Devices)
                        {
                            InvalidateRtspRecovery(
                                device,
                                "network:manager-unavailable");
                        }
                    }

                    ApplyFleetDiagnostic(
                        managerNetworkAvailable,
                        Devices.ToList());
                    }
                });
            }
            catch (OperationCanceledException)
                when (_recoveryLifetimeCts.IsCancellationRequested)
            {
            }
            finally
            {
                _isStatusCheckRunning = false;
            }
        }

        private void UpdateConnectionDiagnostic(
            Device device,
            AgentStatusResult result)
        {
            if (device == null || result == null)
                return;

            ConnectionDiagnosticSnapshot previous =
                device.ConnectionDiagnostic.Snapshot;
            string operationKey =
                GetDeviceOperationKey(device);
            bool recoveryInProgress;
            lock (_rtspHealthLock)
            {
                recoveryInProgress =
                    _deviceRecoveryInProgress.Contains(
                        operationKey) ||
                    _rtspRecoveryPending.IsActive(
                        operationKey);
            }

            ConnectionDiagnosticSnapshot diagnostic =
                ConnectionDiagnosticPolicy.Evaluate(
                    new DeviceDiagnosticInput
                    {
                        Device = device,
                        Result = result,
                        NowUtc = DateTimeOffset.UtcNow,
                        ManagerNetworkAvailable =
                            NetworkInterface.GetIsNetworkAvailable(),
                        RecoveryInProgress = recoveryInProgress,
                        PreviousFailureCount =
                            previous.ConsecutiveFailures,
                        PreviousLastSuccessfulConnectionUtc =
                            previous.LastSuccessfulConnectionUtc,
                        PreviousLastStatusResponseUtc =
                            previous.LastStatusResponseUtc,
                        PlayerStalled =
                            device.Rtsp?.IsFrozen == true ||
                            device.Rtsp?.IsProbablyStalled() == true,
                        PlayerHasDecodedFrame =
                            device.Rtsp?.HasVideoOutputEvidence == true,
                        ManualReconnectQueued = recoveryInProgress
                    });
            if(result.FailureKind!=AgentStatusFailureKind.RequestCancelled)
            {
                device.PollStage31U=result.Stage.ToString();
                device.PollOutcome31U=result.FailureKind.ToString();
                Interlocked.Increment(ref device.PollEvent31U);
            }
            device.ApplyConnectionDiagnostic(diagnostic);
        }

        private void ApplyFleetDiagnostic(
            bool managerNetworkAvailable,
            IReadOnlyList<Device> devices)
        {
            FleetDiagnosticSnapshot fleet =
                ConnectionDiagnosticPolicy.EvaluateFleet(
                    managerNetworkAvailable,
                    devices);
            FleetDiagnosticBanner.Visibility =
                fleet.IsVisible
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            FleetDiagnosticText.Text = fleet.IsVisible
                ? fleet.Message
                : string.Empty;
        }

        /// <summary>
        /// Agent가 보낸 이름과 WPF 보조 캐시를 결합해 최종 표시 이름을 결정합니다.
        ///
        /// - deviceNameSource=custom: Agent 이름을 신뢰하고 WPF에 저장
        /// - deviceNameSource=generated 또는 Quest3_XXXX: WPF 캐시/Settings 이름으로 복구
        /// - 구형 Agent: 명백한 자동 생성 이름이 아니면 사용자 이름으로 간주
        /// </summary>
        private void ApplyResolvedAgentName(
            QuestAgentInfo agent,
            Device device)
        {
            if (agent == null || device == null)
                return;

            string? reportedName =
                agent.DeviceName?.Trim();

            string? source =
                agent.DeviceNameSource?.Trim();

            if (!AgentIdentity.IsValidDeviceId(agent.DeviceId))
                return;

            bool explicitlyCustom =
                string.Equals(
                    source,
                    "custom",
                    StringComparison.OrdinalIgnoreCase);

            bool explicitlyGenerated =
                string.Equals(
                    source,
                    "generated",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    source,
                    "default",
                    StringComparison.OrdinalIgnoreCase);

            bool looksGenerated =
                IsGeneratedAgentName(
                    reportedName,
                    agent,
                    device);

            bool customFromLegacyAgent =
                string.IsNullOrWhiteSpace(source) &&
                !string.IsNullOrWhiteSpace(reportedName) &&
                !looksGenerated;

            // Prefer a verified tombstone even if a legacy packet also carries an old name.
            if (agent.DeviceNameExplicitlyCleared ||
                ((explicitlyCustom || customFromLegacyAgent) && !string.IsNullOrWhiteSpace(reportedName)))
            {
                bool clear = agent.DeviceNameExplicitlyCleared;
                AgentRegistrationRecord observed = _agentNameRecoveryStore.ObserveAgentName(
                    agent.DeviceId, clear ? string.Empty : reportedName,
                    agent.DeviceNameRevision, clear, agent.Serial, agent.Host,
                    reason: clear ? "AGENT_EXPLICIT_CLEAR" : "AGENT_NAME_OBSERVED",
                    actor: "Agent");

                // ObserveAgentName returns the newer stored decision on out-of-order revisions.
                if (observed.NameExplicitlyCleared)
                    device.ApplyVerifiedClassroomName(string.Empty, cleared: true);
                else if (!string.IsNullOrWhiteSpace(observed.UserId))
                    device.ApplyVerifiedClassroomName(observed.UserId, cleared: false);
                _agentNameRestoreFailures[agent.DeviceId] = 0;
                return;
            }

            string? recoveredName = null;
            if (_agentNameRecoveryStore.Find(agent.DeviceId)?.NameExplicitlyCleared == true)
            {
                // Never resurrect a cleared ID from the serial alias, including after reconnect.
                device.ApplyVerifiedClassroomName(string.Empty, cleared: true);
                return;
            }

            if (_agentNameRecoveryStore.TryGetAutoRestoreName(
                    agent.DeviceId,
                    currentExplicitlyCleared: false,
                    out string cachedName))
            {
                recoveredName = cachedName;
            }
            else if (!string.IsNullOrWhiteSpace(device.Serial) &&
                     AgentIdentity.IsTrustedSerial(device.Serial) &&
                     _serialNameDic.TryGetValue(
                         device.Serial,
                         out string mappedName) &&
                     !string.IsNullOrWhiteSpace(mappedName))
            {
                recoveredName = mappedName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(recoveredName))
            {
                device.Name = recoveredName;

                // Agent 쪽 이름까지 복원하여 다음 PC/다음 검색에서도 동일하게 보이게 합니다.
                if (explicitlyGenerated ||
                    looksGenerated ||
                    string.IsNullOrWhiteSpace(reportedName))
                {
                    ScheduleAgentNameRestore(
                        agent,
                        device,
                        recoveredName,
                        BuildAgentNameCacheKeys(
                            agent,
                            device));
                }

                return;
            }

            if (!string.IsNullOrWhiteSpace(reportedName))
            {
                device.Name = reportedName;
                return;
            }

            if (!string.IsNullOrWhiteSpace(agent.Model))
            {
                device.Name = agent.Model.Trim();
                return;
            }

            device.Name =
                !string.IsNullOrWhiteSpace(device.Serial)
                    ? device.Serial
                    : agent.Host ?? device.AgentHost ?? device.Ip;
        }

        private string[] BuildAgentNameCacheKeys(
            QuestAgentInfo agent,
            Device device)
        {
            var keys = new List<string>();

            if (!string.IsNullOrWhiteSpace(agent?.DeviceId))
                keys.Add("id:" + agent.DeviceId.Trim());

            string serial =
                !string.IsNullOrWhiteSpace(agent?.Serial)
                    ? agent.Serial.Trim()
                    : device?.Serial?.Trim();

            if (!string.IsNullOrWhiteSpace(serial) &&
                !string.Equals(serial, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                keys.Add("serial:" + serial);
            }

            string host =
                !string.IsNullOrWhiteSpace(agent?.Host)
                    ? agent.Host.Trim()
                    : device?.AgentHost?.Trim();

            if (!string.IsNullOrWhiteSpace(host))
                keys.Add("host:" + host);

            return keys
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static bool IsGeneratedAgentName(
            string? name,
            QuestAgentInfo agent,
            Device device)
        {
            if (string.IsNullOrWhiteSpace(name))
                return true;

            string normalized = name.Trim();

            if (normalized.StartsWith(
                    "Quest3_",
                    StringComparison.OrdinalIgnoreCase) &&
                normalized.Length <= 24)
            {
                return true;
            }

            return
                string.Equals(normalized, agent?.Model, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, agent?.Host, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, agent?.Ip, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, agent?.Serial, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, agent?.DeviceId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, device?.AgentHost, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, device?.Ip, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, device?.Serial, StringComparison.OrdinalIgnoreCase);
        }

        private void ScheduleAgentNameRestore(
            QuestAgentInfo agent,
            Device device,
            string recoveredName,
            IEnumerable<string> cacheKeys)
        {
            if (agent == null ||
                device == null ||
                string.IsNullOrWhiteSpace(device.AgentHost) ||
                string.IsNullOrWhiteSpace(recoveredName))
            {
                return;
            }

            string cooldownKey =
                cacheKeys?.FirstOrDefault() ??
                "host:" + device.AgentHost;

            DateTime now = DateTime.UtcNow;

            string deviceId = agent.DeviceId;
            if (!AgentIdentity.IsValidDeviceId(deviceId))
                return;

            if (_agentNameRestoreCooldownUtc.TryGetValue(
                    cooldownKey,
                    out DateTime previous) &&
                (now - previous).TotalSeconds <
                    AgentNameRestoreCooldownSeconds)
            {
                return;
            }

            _agentNameRestoreCooldownUtc[cooldownKey] = now;

            if (_agentNameRestoreFailures.TryGetValue(
                    deviceId,
                    out int failureCount) &&
                failureCount >= 3)
            {
                Debug.WriteLine(
                    $"[NameRecovery] auto restore budget exhausted: " +
                    $"deviceId={deviceId}");
                return;
            }

            if (!_agentNameRestoreInProgress.TryAdd(
                    deviceId,
                    0))
            {
                return;
            }

            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;

            _ = RestoreAgentNameAsync(
                deviceId,
                device.AgentHost,
                port,
                recoveredName,
                automaticRestore: true);
        }

        private async Task RestoreAgentNameAsync(
            string deviceId,
            string host,
            int port,
            string recoveredName,
            bool automaticRestore)
        {
            try
            {
                _agentNameRecoveryStore.BeginPendingNameChange(
                    deviceId,
                    recoveredName,
                    automaticRestore
                        ? "AUTO_RESTORE_AFTER_REINSTALL"
                        : "MANUAL_HISTORY_RESTORE",
                    automaticRestore
                        ? "Auto Restore"
                        : "Administrator",
                    automaticRestore);

                bool restored =
                    await AgentApi.SetDeviceNameAsync(
                        host,
                        port,
                        recoveredName,
                        _recoveryLifetimeCts.Token,
                        deviceId)
                    .ConfigureAwait(false);

                if (!restored)
                {
                    IncrementAgentNameRestoreFailure(deviceId);
                    return;
                }

                QuestAgentInfo verified =
                    await WaitForAgentNameAsync(
                        deviceId,
                        host,
                        port,
                        recoveredName,
                        TimeSpan.FromSeconds(8),
                        _recoveryLifetimeCts.Token)
                    .ConfigureAwait(false);

                if (verified == null)
                {
                    IncrementAgentNameRestoreFailure(deviceId);
                    return;
                }

                AgentRegistrationRecord observed =
                    _agentNameRecoveryStore.ObserveAgentName(
                    deviceId,
                    verified.DeviceName,
                    verified.DeviceNameRevision,
                    verified.DeviceNameExplicitlyCleared,
                    verified.Serial,
                    verified.Host,
                    reason: automaticRestore
                        ? "AUTO_RESTORE_VERIFIED"
                        : "MANUAL_HISTORY_RESTORE_VERIFIED",
                    actor: automaticRestore
                        ? "Auto Restore"
                        : "Administrator");

                if (!string.Equals(
                        observed.UserId,
                        recoveredName,
                        StringComparison.Ordinal) ||
                    (verified.DeviceNameRevision > 0 &&
                     observed.LastAgentRevision >
                        verified.DeviceNameRevision))
                {
                    IncrementAgentNameRestoreFailure(deviceId);
                    Debug.WriteLine(
                        $"[NameRecovery] stale verification rejected: " +
                        $"deviceId={deviceId} expected={recoveredName} " +
                        $"observed={observed.UserId} " +
                        $"revision={verified.DeviceNameRevision}");
                    return;
                }

                _agentNameRestoreFailures[deviceId] = 0;

                Debug.WriteLine(
                    $"[NameRecovery] restore verified: " +
                    $"deviceId={deviceId} host={host}:{port} " +
                    $"name='{recoveredName}' automatic={automaticRestore}");
            }
            catch (OperationCanceledException)
                when (_recoveryLifetimeCts.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                IncrementAgentNameRestoreFailure(deviceId);
                Debug.WriteLine(
                    $"[NameRecovery] restore failed: deviceId={deviceId} " +
                    $"host={host}:{port} " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                _agentNameRestoreInProgress.TryRemove(
                    deviceId,
                    out _);
            }
        }

        private void IncrementAgentNameRestoreFailure(
            string deviceId)
        {
            _agentNameRestoreFailures.AddOrUpdate(
                deviceId,
                1,
                (_, count) => Math.Min(3, count + 1));
        }

        private static async Task<QuestAgentInfo?> WaitForAgentNameAsync(
            string deviceId,
            string host,
            int port,
            string expectedName,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                QuestAgentInfo status =
                    await AgentApi.GetStatusFastAsync(
                        host,
                        port,
                        cancellationToken,
                        managerConnectionEvidence:
                            AgentIdentity.IsValidDeviceId(
                                deviceId));

                if (status != null &&
                    string.Equals(
                        status.DeviceId,
                        deviceId,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        status.DeviceName?.Trim(),
                        expectedName,
                        StringComparison.Ordinal) &&
                    !status.DeviceNameExplicitlyCleared)
                {
                    return status;
                }

                await Task.Delay(300, cancellationToken);
            }

            return null;
        }

        internal AgentNameRecoveryStore AgentRegistry =>
            _agentNameRecoveryStore;

        internal IReadOnlyList<AgentRegistrationHistoryEntry>
            GetAgentNameHistory(Device device)
        {
            if (device == null)
                return Array.Empty<
                    AgentRegistrationHistoryEntry>();

            return _agentNameRecoveryStore.GetHistory(
                device.AgentDeviceId);
        }

        internal async Task SetDeviceNameFromAdministratorAsync(
            Device device,
            string requestedName,
            string reason)
        {
            if (device == null)
                throw new ArgumentNullException(nameof(device));

            if (device.HasIdentityConflict)
                throw new InvalidOperationException(
                    "DeviceId 충돌 상태에서는 ID 변경 명령을 보낼 수 없습니다.");

            if (!AgentIdentity.IsValidDeviceId(
                    device.AgentDeviceId) ||
                string.IsNullOrWhiteSpace(device.AgentHost))
            {
                throw new InvalidOperationException(
                    "확인된 DeviceId가 있는 기기만 ID를 변경할 수 있습니다.");
            }

            Dispatcher.VerifyAccess();
            var target = ClassroomTarget.Capture(device, Devices);
            if (target == null || ScopeBlocked)
                throw new InvalidOperationException("기기 연결과 대상 정보를 다시 확인하세요.");

            string normalizedName = requestedName?.Trim() ?? string.Empty;
            bool explicitClear =
                string.IsNullOrWhiteSpace(normalizedName);
            int port = target.Port;

            if (!explicitClear)
            {
                _agentNameRecoveryStore.BeginPendingNameChange(
                    target.Id,
                    normalizedName,
                    reason,
                    actor: "Administrator",
                    automaticRestore: false);
            }

            bool accepted = explicitClear
                ? await AgentApi.ClearDeviceNameAsync(
                        target.Host,
                        port,
                        _recoveryLifetimeCts.Token,
                        target.Id)
                    .ConfigureAwait(false)
                : await AgentApi.SetDeviceNameAsync(
                        target.Host,
                        port,
                        normalizedName,
                        _recoveryLifetimeCts.Token,
                        target.Id)
                    .ConfigureAwait(false);

            if (!accepted)
                throw new IOException("Agent ID 변경 요청이 거절되었습니다.");

            QuestAgentInfo verified = explicitClear
                ? await WaitForAgentNameClearAsync(
                        target.Id,
                        target.Host,
                        port,
                        TimeSpan.FromSeconds(8),
                        _recoveryLifetimeCts.Token)
                    .ConfigureAwait(false)
                : await WaitForAgentNameAsync(
                        target.Id,
                        target.Host,
                        port,
                        normalizedName,
                        TimeSpan.FromSeconds(8),
                        _recoveryLifetimeCts.Token)
                    .ConfigureAwait(false);

            if (verified == null)
            {
                throw new TimeoutException(
                    "Agent 상태에서 ID 변경 완료를 확인하지 못했습니다.");
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (ScopeBlocked || !target.IsCurrent(Devices))
                    throw new InvalidOperationException("대상이 변경되어 이름을 다시 확인해야 합니다.");

                AgentRegistrationRecord observed =
                    _agentNameRecoveryStore.ObserveAgentName(
                    target.Id,
                    verified.DeviceName,
                    verified.DeviceNameRevision,
                    verified.DeviceNameExplicitlyCleared,
                    verified.Serial,
                    verified.Host,
                    reason,
                    actor: "Administrator");

                bool verificationAccepted = explicitClear
                    ? observed.NameExplicitlyCleared
                    : string.Equals(
                        observed.UserId,
                        normalizedName,
                        StringComparison.Ordinal);

                if (verified.DeviceNameRevision > 0 &&
                    observed.LastAgentRevision >
                        verified.DeviceNameRevision)
                {
                    verificationAccepted = false;
                }

                if (!verificationAccepted)
                {
                    throw new InvalidOperationException(
                        "더 최신 Agent 이름 변경이 확인되어 요청을 적용하지 않았습니다.");
                }

                device.ApplyVerifiedClassroomName(
                    explicitClear ? string.Empty : normalizedName, explicitClear);
            });
        }

        private static async Task<QuestAgentInfo?>
            WaitForAgentNameClearAsync(
                string deviceId,
                string host,
                int port,
                TimeSpan timeout,
                CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                QuestAgentInfo status =
                    await AgentApi.GetStatusFastAsync(
                        host,
                        port,
                        cancellationToken,
                        managerConnectionEvidence:
                            AgentIdentity.IsValidDeviceId(
                                deviceId));

                if (status != null &&
                    string.Equals(
                        status.DeviceId,
                        deviceId,
                        StringComparison.OrdinalIgnoreCase) &&
                    status.DeviceNameExplicitlyCleared)
                {
                    return status;
                }

                await Task.Delay(300, cancellationToken);
            }

            return null;
        }

        private void OnChangeSerialName(IReadOnlyDictionary<string, string> serialNameDic)
        {
            // 최신 스냅샷으로 갱신 (저장 직후 반영 누락 방지)
            _serialNameDic = serialNameDic ?? new Dictionary<string, string>();

            foreach (var device in Devices)
            {
                if (device.ObservedNameCleared || string.IsNullOrWhiteSpace(device.Serial))
                    continue;
                if (_serialNameDic.TryGetValue(device.Serial, out var name))
                {
                    if (device.Name?.Equals(name, StringComparison.Ordinal) == true) continue;
                    device.Name = name;
                }
                else if (string.IsNullOrWhiteSpace(device.Name))
                {
                    // Agent/복구 캐시에서 이미 받은 이름은 유지합니다.
                    device.Name = device.Serial;
                }
            }
            // 이름 변경 즉시 UI 반영
            UpdateDeviceLabels();
        }

        // 디바이스 이름(Label) 즉시 반영
        private void UpdateDeviceLabels()
        {
            if (Tiles == null || Devices == null) return;
            foreach (var device in Devices)
            {
                var host = FindInItemTemplate<Border>(Tiles, device, "PART_MirrorHost");
                if (host == null) continue;
                var label = FindVisualChildByName<System.Windows.Controls.Label>(host, "DeviceNameLabel");
                if (label != null) label.Content = device.Name;
            }
        }

        /// <summary>
        /// 품질 정보 업데이트 타이머 이벤트 핸들러
        /// </summary>
        private void QualityInfoTimer_Tick(object? sender, EventArgs e)
        {
            UpdateCapacity30();
            QueueWall(); // Re-evaluate freshness even if there were no new status notifications.
            try
            {
                DateTimeOffset sampledAtUtc =
                    DateTimeOffset.UtcNow;
                var observations =
                    new List<(
                        Device Device,
                        RtspQualityObservation Observation)>();
                foreach (var device in Devices)
                {
                    RtspTileViewModel? tile =
                        device.Rtsp;
                    if (tile != null && device.HasRtsp)
                    {
                        RtspQualityManager.StreamInfo?
                            streamInfo =
                                _rtspQualityManager
                                    .GetStreamInfo(
                                        tile.StreamKey);
                        ConnectionDiagnosticSnapshot
                            diagnostic =
                                device
                                    .ConnectionDiagnostic
                                    .Snapshot;
                        if (streamInfo != null &&
                            RtspQualityProductionFeedPolicy
                                .TryCreateSample(
                                    new RtspQualityProductionSampleInput
                                    {
                                        StatusSource =
                                            diagnostic.StatusSource,
                                        StatusUpdatedAtUtc =
                                            diagnostic
                                                .LastStatusResponseUtc,
                                        AgentResponseElapsedMilliseconds =
                                            diagnostic
                                                .LastResponseMilliseconds,
                                        EncodedFrameCount =
                                            device
                                                .LastAgentStatus?
                                                .EncodedFrameCount,
                                        StatisticsUpdatedAtUtc =
                                            tile
                                                .StatisticsUpdatedUtc,
                                        DecodedVideoBlocks =
                                            tile
                                                .DecodedVideoBlocks,
                                        DisplayedPictures =
                                            tile
                                                .DisplayedPictures,
                                        BufferingEventCount =
                                            streamInfo
                                                .BufferingCount,
                                        SampledAtUtc =
                                            sampledAtUtc
                                    },
                                    out RtspQualityObservationSample?
                                        sample))
                        {
                            _rtspQualityManager
                                .RecordQualityObservation(
                                    tile.StreamKey,
                                    sample!);
                        }

                        observations.Add(
                            (
                                device,
                                _rtspQualityManager
                                    .GetQualityObservation(
                                        tile.StreamKey,
                                        sampledAtUtc)));
                        tile.UpdateQualityInfo();
                        EnsureRtspVideoViewAttachment(
                            device);
                    }
                }

                ProcessAdaptiveMirroringControl(
                    observations,
                    sampledAtUtc);
                Poll441();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[QualityInfo] Error updating quality info: {ex.Message}");
            }
        }

        private void ProcessAdaptiveMirroringControl(
            IReadOnlyList<(
                Device Device,
                RtspQualityObservation Observation)> observations,
            DateTimeOffset nowUtc)
        {
            var eligible =
                observations
                    .Where(item =>
                    {
                        QuestAgentInfo? status =
                            item.Device.LastAgentStatus;
                        return item.Observation.IsValid &&
                            status != null &&
                            string.Equals(
                                status.StreamState,
                                "RUNNING",
                                StringComparison.OrdinalIgnoreCase) &&
                            !ConnectionDiagnosticPolicy
                                .IsManualStop(status) &&
                            !item.Device.HasIdentityNotice;
                    })
                    .ToArray();
            bool pcWidePressure =
                eligible.Length >= 2 &&
                eligible.All(item =>
                    item.Observation.State ==
                    RtspQualityObservationState.DEGRADED);
            int activeStreamCount =
                Devices.Count(device =>
                    device.Rtsp != null &&
                    string.Equals(
                        device.LastAgentStatus?
                            .StreamState ??
                        device.StreamState,
                        "RUNNING",
                        StringComparison.OrdinalIgnoreCase));

            foreach ((
                Device device,
                RtspQualityObservation observation) in observations)
            {
                QuestAgentInfo? status =
                    device.LastAgentStatus;
                bool manualStop =
                    status != null &&
                    ConnectionDiagnosticPolicy
                        .IsManualStop(status);
                bool agentRunning =
                    string.Equals(
                        status?.StreamState,
                        "RUNNING",
                        StringComparison.OrdinalIgnoreCase);
                bool identityReady =
                    !device.HasIdentityNotice &&
                    AgentIdentity.IsValidDeviceId(
                        device.AgentDeviceId);
                string deviceKey =
                    GetDeviceOperationKey(device);
                ConnectionDiagnosticSnapshot diagnostic =
                    device.ConnectionDiagnostic.Snapshot;
                bool statusCurrent =
                    RtspQualityProductionFeedPolicy
                        .IsStatusEvidenceCurrent(
                            status,
                            diagnostic,
                            nowUtc);
                RtspMirroringControlDecision decision =
                    _rtspMirroringControl.Evaluate(
                        new RtspMirroringControlInput(
                            deviceKey,
                            observation.State,
                            observation.IsValid,
                            agentRunning,
                            manualStop,
                            identityReady,
                            device.Rtsp?
                                .HasVideoOutputEvidence ==
                                true,
                            pcWidePressure,
                            nowUtc,
                            statusCurrent));

                ApplyAdaptiveMirroringDecision(
                    device,
                    decision,
                    activeStreamCount,
                    decision.Action ==
                        RtspMirroringControlAction.StartProbe
                        ? CaptureAdaptiveMirroringProbeSnapshot(
                            device)
                        : null);
            }
        }

        private void ApplyAdaptiveMirroringDecision(
            Device device,
            RtspMirroringControlDecision decision,
            int activeStreamCount,
            AdaptiveMirroringProbeSnapshot? probeSnapshot = null)
        {
            device.AdaptiveMirroringPhase =
                decision.State.Phase;
            string deviceKey =
                GetDeviceOperationKey(device);

            switch (decision.Action)
            {
                case RtspMirroringControlAction.SuspendReceive:
                    InvalidateRtspRecovery(
                        device,
                        $"quality:{decision.Reason}");
                    lock (_rtspHealthLock)
                    {
                        _rtspWasDown.Add(deviceKey);
                    }
                    try
                    {
                        device.Rtsp?.Stop();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(
                            $"[LAN Quality] {device.Name} stop failed: {ex.Message}");
                    }
                    device.MirrorError =
                        "통신이 불안정해 화면 공유 수신을 잠시 멈췄습니다.";
                    Debug.WriteLine(
                        $"[LAN Quality] {device.Name} limited. reason={decision.Reason} next={decision.NextProbeAfter}");
                    break;

                case RtspMirroringControlAction.StartProbe:
                    if (!IsAdaptiveMirroringProbeCurrent(
                            device,
                            probeSnapshot) || !device.MirrorGuard.Reserve(Environment.TickCount64))
                    {
                        DeferAdaptiveMirroringProbe(
                            device,
                            "TargetChangedOrStatusStale");
                        Debug.WriteLine(
                            $"[LAN Quality] {device.Name} probe deferred. " +
                            "latest target or status is not current.");
                        break;
                    }

                    device.MirrorError =
                        "화면 연결을 다시 확인하고 있습니다.";
                    try
                    {
                        bool started =
                            probeSnapshot?.Player.Start(
                                Math.Max(
                                    1,
                                    activeStreamCount),
                                forceRestart: true) ==
                            true;
                        if (!started)
                        {
                            DeferAdaptiveMirroringProbe(
                                device,
                                "PlayerStartFailed");
                            Debug.WriteLine(
                                $"[LAN Quality] {device.Name} probe " +
                                "start returned false.");
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        DeferAdaptiveMirroringProbe(
                            device,
                            "PlayerStartException");
                        Debug.WriteLine(
                            $"[LAN Quality] {device.Name} probe start failed: {ex.Message}");
                        break;
                    }
                    Debug.WriteLine(
                        $"[LAN Quality] {device.Name} probe started. timeout={decision.NextProbeAfter}");
                    break;

                case RtspMirroringControlAction.ResumeNormal:
                    lock (_rtspHealthLock)
                    {
                        _rtspWasDown.Remove(deviceKey);
                    }
                    device.MirrorError = null;
                    Debug.WriteLine(
                        $"[LAN Quality] {device.Name} normal video restored.");
                    break;

                case RtspMirroringControlAction.Cancel:
                    device.MirrorError = null;
                    Debug.WriteLine(
                        $"[LAN Quality] {device.Name} control cancelled. reason={decision.Reason}");
                    break;
            }
        }

        private AdaptiveMirroringProbeSnapshot?
            CaptureAdaptiveMirroringProbeSnapshot(
                Device device)
        {
            RtspTileViewModel? player =
                device?.Rtsp;
            if (device == null || player == null)
            {
                return null;
            }

            string host =
                device.AgentHost ??
                GetHostOnly(device.Ip) ??
                string.Empty;
            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            QuestAgentInfo? status =
                device.LastAgentStatus;
            var recoveryTarget =
                new AgentRtspRecoveryTarget(
                    device.AgentDeviceId,
                    host,
                    port,
                    device.RtspUrl,
                    player.PlayerSessionGeneration,
                    status?.ManagementNetworkRevision);
            return new AdaptiveMirroringProbeSnapshot(
                new AgentRtspStaggeredStartTarget(
                    Interlocked.Read(
                        ref device.LastAgentStatusSequence),
                    _rtspRecoveryEpochs.Capture(device),
                    device.RegisteredAtUtc,
                    recoveryTarget),
                player);
        }

        private bool IsAdaptiveMirroringProbeCurrent(
            Device device,
            AdaptiveMirroringProbeSnapshot? snapshot)
        {
            if (_isShuttingDown ||
                snapshot == null ||
                !Devices.Any(candidate =>
                    ReferenceEquals(
                        candidate,
                        device)) ||
                device.HasIdentityNotice ||
                !ReferenceEquals(
                    device.Rtsp,
                    snapshot.Player))
            {
                return false;
            }

            QuestAgentInfo? status =
                device.LastAgentStatus;
            ConnectionDiagnosticSnapshot diagnostic =
                device.ConnectionDiagnostic.Snapshot;
            if (status == null ||
                ConnectionDiagnosticPolicy.IsManualStop(
                    status) ||
                !RtspQualityProductionFeedPolicy
                    .IsStatusEvidenceCurrent(
                        status,
                        diagnostic,
                        DateTimeOffset.UtcNow))
            {
                return false;
            }

            string host =
                device.AgentHost ??
                GetHostOnly(device.Ip) ??
                string.Empty;
            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            var currentTarget =
                new AgentRtspRecoveryTarget(
                    device.AgentDeviceId,
                    host,
                    port,
                    device.RtspUrl,
                    device.Rtsp?
                        .PlayerSessionGeneration ?? 0,
                    status.ManagementNetworkRevision);
            string operationKey =
                GetDeviceOperationKey(device);
            lock (_rtspHealthLock)
            {
                if (_deviceRecoveryInProgress.Contains(
                        operationKey))
                {
                    return false;
                }
            }

            return AgentRtspRecoveryPolicy
                .IsStaggeredStartCurrent(
                    snapshot.Target,
                    Interlocked.Read(
                        ref device.LastAgentStatusSequence),
                    _rtspRecoveryEpochs.Capture(device),
                    device.RegisteredAtUtc,
                    currentTarget,
                    status.StreamState,
                    status.ManagementNetworkAvailable,
                    status.ManagementIpv4,
                    statusCurrent: true,
                    manualStop: false);
        }

        private void DeferAdaptiveMirroringProbe(
            Device device,
            string reason)
        {
            if (device == null)
            {
                return;
            }

            string deviceKey =
                GetDeviceOperationKey(device);
            bool cancel =
                _isShuttingDown ||
                device.HasIdentityNotice ||
                device.LastAgentStatus != null &&
                ConnectionDiagnosticPolicy.IsManualStop(
                    device.LastAgentStatus);
            if (cancel)
            {
                _rtspMirroringControl.Cancel(deviceKey);
                device.AdaptiveMirroringPhase =
                    RtspMirroringControlPhase.Normal;
            }
            else if (_rtspMirroringControl
                    .DeferRecoveryProbe(
                        deviceKey,
                        DateTimeOffset.UtcNow,
                        reason,
                        probeFailed:
                            reason.Equals(
                                "PlayerStartFailed",
                                StringComparison.Ordinal) ||
                            reason.Equals(
                                "PlayerStartException",
                                StringComparison.Ordinal)) &&
                _rtspMirroringControl.TryGetState(
                    deviceKey,
                    out RtspMirroringControlState state))
            {
                device.AdaptiveMirroringPhase =
                    state.Phase;
            }

            try
            {
                device.Rtsp?.Stop();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[LAN Quality] {device.Name} probe cleanup " +
                    $"failed: {ex.Message}");
            }

            device.MirrorError =
                cancel
                    ? null
                    : "화면 연결 상태를 다시 확인한 뒤 복구합니다.";
        }

        private void CancelAdaptiveMirroringControl(
            Device device,
            string reason)
        {
            if (device == null)
            {
                return;
            }

            string deviceKey =
                GetDeviceOperationKey(device);
            _rtspMirroringControl.Cancel(deviceKey);
            device.AdaptiveMirroringPhase =
                RtspMirroringControlPhase.Normal;
            Debug.WriteLine(
                $"[LAN Quality] {device.Name} control reset. reason={reason}");
        }

        // ====================== 프로파일 자동 감지 ======================

        private async Task DetectInitialProfileAsync()
        {
            int version = ++_profileSelectionVersion;
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(2_500));
            CancellationToken token = cancellation.Token;
            StartupProfileProbe.Result result;

            try
            {
                result = await Task.Run(
                    () => StartupProfileProbe.MeasureAsync(token), token)
                    .WaitAsync(TimeSpan.FromMilliseconds(2_500));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[InitialProfile] fallback: {ex.Message}");
                _cause31F = ex is TimeoutException ? " · 초기 2.5초 초과" : " · "+ex.GetType().Name;
                result = StartupProfileProbe.Fallback;
            }
            finally
            {
                cancellation.Cancel();
            }

            if (_isShuttingDown || version != _profileSelectionVersion)
                return;

            if (result.CpuPercent.HasValue)
                _cpuUsage = result.CpuPercent.Value;

            ApplyProfile(result.Profile);
            ShowStartupCapacity30(result);
            Debug.WriteLine($"[InitialProfile] {result.Hint} → {result.Profile}");
        }

        /// <summary>
        /// 15초마다 네트워크/CPU 상태를 측정하여 프로파일을 자동 결정합니다.
        /// </summary>
        private Dictionary<RtspTileViewModel,(int Session,int Events,long At)> _autoSamples436 = new();
        private RtspOperationProfile _candidate436;
        private int _autoVotes436;

        internal static bool AcceptProfile436(RtspOperationProfile next, RtspOperationProfile active,
            int samples, int streams, double cpu, ref RtspOperationProfile pending, ref int votes)
        {
            bool pressure = cpu >= 65 || (streams >= 16 && cpu >= 55);
            if (streams == 0 || next == active || !double.IsFinite(cpu) ||
                (samples == 0 && !pressure) ||
                (samples < streams && next != RtspOperationProfile.Stability))
            {
                votes = 0;
                return false;
            }
            votes = pending == next ? votes + 1 : 1;
            pending = next;
            if (votes < (next == RtspOperationProfile.Stability ? 2 : 3)) return false;
            votes = 0;
            return true;
        }

        private void ProfileAutoTimer_Tick(object? sender, EventArgs e)
        {
            if (_isShuttingDown || !_initialProfileTask.IsCompleted) return;

            try
            {
                // 1) CPU 측정 — 항상 EMA 적용 (초기 스파이크 무시)
                double cpu = _lastCpuSample;
                if (!double.IsFinite(cpu)) { _autoVotes436 = 0; _autoSamples436.Clear(); return; }
                _cpuUsage = _cpuUsage < 0.01
                    ? cpu                             // 첫 샘플
                    : _cpuUsage * 0.5 + cpu * 0.5;   // EMA α=0.5 (빠른 반응 → CPU 급등 즉시 감지)

                // A lifetime average masks recent congestion. Never compare across sessions or sleep.
                long now = Environment.TickCount64;
                int count = 0, totalStreams = 0;
                double totalRate = 0;
                var current = new Dictionary<RtspTileViewModel,(int Session,int Events,long At)>();
                foreach (var device in Devices)
                {
                    if (device.Rtsp is not { IsPlaying:true, IsFrozen:false } tile ||
                        device.HasIdleHint || !device.IsConnected || device.HasIdentityNotice) continue;
                    totalStreams++;
                    var info = _rtspQualityManager.GetStreamInfo(tile.StreamKey);
                    if (info == null || info.Uptime < 15 || !tile.Receiving436) continue;
                    current[tile] = (tile.PlayerSessionGeneration, info.BufferingCount, now);
                    if (!_autoSamples436.TryGetValue(tile, out var old) ||
                        old.Session != tile.PlayerSessionGeneration || info.BufferingCount < old.Events ||
                        now - old.At is < 5000 or > 35000) continue;
                    totalRate += 1000.0 * (info.BufferingCount - old.Events) / (now - old.At);
                    count++;
                }
                _autoSamples436 = current;
                if (totalStreams == 0)
                {
                    _autoVotes436 = 0;
                    _avgBufferingRate = 0;
                    return;
                }
                if (count > 0) _avgBufferingRate = totalRate / count;
                var decided = DecideProfile(_cpuUsage, _avgBufferingRate, totalStreams);
                if (!AcceptProfile436(decided, _operationProfile, count, totalStreams, _cpuUsage,
                    ref _candidate436, ref _autoVotes436)) return;


                Debug.WriteLine(
                    $"[ProfileAuto] cpu={_cpuUsage:F0}% bufRate={_avgBufferingRate:F4}/s " +
                    $"stableStreams={count}/{totalStreams} → {decided}");

                if (decided != _operationProfile)
                    ApplyProfile(decided);

            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ProfileAuto] 오류: {ex.Message}");
            }
        }

        /// <summary>
        /// CPU 점유율과 평균 버퍼링률(이벤트/초)을 기반으로 최적 프로파일을 결정합니다.
        ///
        /// BufferingRate 단위: 이벤트/초 (VLC Buffering 이벤트 수 / 경과 초)
        ///   VLC는 버퍼링 1회에 0%·25%·50%·75%·100% 이벤트를 여러 번 발생시킴.
        ///   실제 "끊김 없음" 상태 = 0.0~0.02/s 수준.
        ///   실제 "심각한 끊김" 상태 = 0.5/s 이상.
        /// </summary>
        internal static RtspOperationProfile DecideProfile(
            double cpuPct, double bufRatePerSec, int streamCount)
        {
            // ─ 안정 우선 조건 ─────────────────────────────────────────
            // CPU 65% 이상 (n150 4코어 저전력 CPU 기준 — 이 수치를 넘으면 체감 지연 발생)
            if (cpuPct >= 65)
                return RtspOperationProfile.Stability;

            // 버퍼링 0.3/s 이상 = 스트림당 분당 18회 = 심각한 네트워크 문제
            if (bufRatePerSec >= 0.3)
                return RtspOperationProfile.Stability;

            // 16대 이상 + CPU 55% 이상
            if (streamCount >= 16 && cpuPct >= 55)
                return RtspOperationProfile.Stability;

            // ─ 화질 우선 조건 ─────────────────────────────────────────
            // CPU 35% 이하 + 버퍼링 거의 없음(분당 1회 미만) + 8대 이하 (n150 4코어 기준 보수적 임계값)
            if (cpuPct <= 35 && bufRatePerSec <= 0.015 && streamCount <= 8)
                return RtspOperationProfile.Quality;

            // ─ 기본 균형 ──────────────────────────────────────────────
            return RtspOperationProfile.Balanced;
        }

        /// <summary>
        /// 프로파일을 적용하고 UI와 로그를 갱신합니다.
        /// 실행 중인 타일은 다음 HardRestart 때 새 프로파일이 적용됩니다.
        /// </summary>
        private void ApplyProfile(RtspOperationProfile profile)
        {
            _operationProfile = profile;
            foreach (var row in Devices) row.Rtsp?.QueueAutoProfile436(profile);
            Debug.WriteLine($"[Profile] 전환 → {profile}");
        }

        // ====================== 앱 버튼들 ======================

        // 버튼 클릭 사운드 (UI 스레드에서 논블로킹으로 재생)
        private static void PlayClickSound()
        {
            try { System.Media.SystemSounds.Beep.Play(); } catch { }
        }

        // 지정된 디바이스에서 설치된 패키지를 순서대로 찾아 실행합니다.
        // 개별 창에서도 안전하게 취소할 수 있도록 Task 기반 API를 제공합니다.
        public async Task<bool> StartAppAsync(
            Device device,
            int index,
            CancellationToken cancellationToken = default,
            bool showErrorUi = false)
        {
            if (device == null)
            {
                if (showErrorUi)
                    ShowMsg("기기를 확인하세요.");

                return false;
            }

            if (device.HasIdentityConflict)
            {
                if (showErrorUi)
                    ShowMsg(
                        "DeviceId 충돌 상태에서는 앱 명령을 실행하지 않습니다.");
                return false;
            }

            if (index < 0 || index >= _pkgNames.Length)
            {
                if (showErrorUi)
                    ShowMsg("패키지 인덱스가 올바르지 않습니다.");

                return false;
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                if (showErrorUi)
                {
                    ShowMsg(
                        "이 기기는 Agent로 연결되어 있지 않습니다. " +
                        "Agent 검색을 먼저 실행하세요.");
                }

                return false;
            }

            var pinned = ClassroomTarget.Capture(device, Devices);
            if (pinned == null || !AllowsDetail(device))
            {
                if (showErrorUi) ShowMsg("기기 정보가 바뀌었습니다. 목록에서 확인하세요.");
                return false;
            }

            using var timeoutCts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);

            timeoutCts.CancelAfter(
                IndividualLaunchTotalTimeoutMs);

            try
            {
                DeviceAppLaunchResult result =
                    await LaunchCandidatesByAgentFastAsync(
                        device,
                        _pkgNames[index],
                        extras: null,
                        timeoutCts.Token, pinned: pinned);

                if (result.Success)
                {
                    return true;
                }

                if (AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    if (showErrorUi)
                        ShowMsg($"{device.Name} 실행 여부를 기기에서 확인하세요.");

                    return false;
                }

                device.MirrorError =
                    $"앱 실행 명령 확인 필요: " +
                    $"{result.State} {result.Message}";

                if (showErrorUi)
                {
                    ShowMsg(
                        $"{device.Name} 앱 실행 명령 전송 실패\n" +
                        $"상태: {result.State}\n" +
                        $"내용: {result.Message}");
                }

                return false;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                // DeviceWindow가 닫히면서 취소한 경우입니다.
                // 예외 UI를 띄우지 않고 호출자에게 취소를 전달합니다.
                throw;
            }
            catch (OperationCanceledException)
            {
                if (showErrorUi)
                    ShowMsg($"{device.Name} 응답이 없습니다. 기기 화면을 확인하세요.");

                return false;
            }
            catch (Exception ex)
            {
                device.MirrorError =
                    $"앱 실행 요청 오류: " +
                    $"{ex.GetType().Name}: {ex.Message}";

                Debug.WriteLine(
                    $"[StartAppAsync] device={device.Name} " +
                    $"error={ex}");

                if (showErrorUi)
                {
                    ShowMsg(
                        $"앱 실행 중 오류가 발생했습니다: " +
                        $"{ex.GetType().Name}: {ex.Message}");
                }

                return false;
            }
        }

        /// <summary>
        /// 기존 XAML 및 호출부 호환용 async-void 래퍼입니다.
        /// DeviceWindow는 이 래퍼 대신 StartAppAsync를 직접 await합니다.
        /// </summary>
        public async void StartApp(
            Device device,
            int index,
            Action? onCompleted = null)
        {
            try
            {
                await StartAppAsync(
                    device,
                    index,
                    CancellationToken.None,
                    showErrorUi: true);
            }
            catch (OperationCanceledException)
            {
                // CancellationToken.None 경로에서는 정상적으로 발생하지 않지만,
                // 호환 래퍼에서 예외가 UI Dispatcher까지 전파되지 않게 합니다.
                Debug.WriteLine(
                    $"[StartApp] cancelled. device={device?.Name}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[StartApp] unhandled wrapper error: {ex}");

                ShowMsg(
                    $"앱 실행 중 오류가 발생했습니다: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                try
                {
                    onCompleted?.Invoke();
                }
                catch (Exception callbackEx)
                {
                    // 닫힌 DeviceWindow를 캡처한 콜백 등이 실패해도
                    // WPF Dispatcher 예외 UI로 전파하지 않습니다.
                    Debug.WriteLine(
                        $"[StartApp] completion callback ignored: " +
                        $"{callbackEx.GetType().Name}: {callbackEx.Message}");
                }
            }
        }

        /// <summary>
        /// DeviceWindow에서 선택한 한 대의 Quest에
        /// 코딩 Stage와 Lesson을 전달하고 앱을 실행합니다.
        ///
        /// level:
        /// 0~27이며 화면 표시 시에는 level + 1로 표시합니다.
        ///
        /// lesson:
        /// 1~4입니다.
        /// </summary>
        public Task<DeviceContentLaunchResult> StartCodingAppForDeviceAsync(
            Device device,
            int level,
            int lesson,
            CancellationToken cancellationToken = default)
        {
            if (level < 0 || level > 27)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_CODING_LEVEL",
                        "코딩 Stage는 0~27 범위여야 합니다."));
            }

            if (lesson < 1 || lesson > 4)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_CODING_LESSON",
                        "코딩 Lesson은 1~4 범위여야 합니다."));
            }

            if (device == null)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_DEVICE",
                        "기기 정보가 없습니다."));
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "NO_AGENT_HOST",
                        "Agent로 연결되어 있지 않습니다."));
            }

            string[] candidates = _pkgNames[12];

            var extras = new Dictionary<string, object>
            {
                ["stage"] = level,
                ["level"] = level,
                ["lesson"] = lesson,
                ["unit"] = lesson,
                ["contentType"] = "coding"
            };

            return ExecuteSingleDeviceContentAsync(
                device,
                candidates,
                command: "set_content",
                payload: extras,
                cancellationToken);
        }

        /// <summary>
        /// DeviceWindow에서 선택한 한 대의 Quest에
        /// 영어 Stage를 전달하고 앱을 실행합니다.
        ///
        /// stage:
        /// 0~9이며 화면 표시 시에는 stage + 1로 표시합니다.
        /// </summary>
        public Task<DeviceContentLaunchResult> StartEnglishAppForDeviceAsync(
            Device device,
            int stage,
            CancellationToken cancellationToken = default)
        {
            if (stage < 0 || stage > 9)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_ENGLISH_STAGE",
                        "영어 Stage는 0~9 범위여야 합니다."));
            }

            if (device == null)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_DEVICE",
                        "기기 정보가 없습니다."));
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "NO_AGENT_HOST",
                        "Agent로 연결되어 있지 않습니다."));
            }

            string[] candidates = _pkgNames[13];

            var extras = new Dictionary<string, object>
            {
                ["stage"] = stage,
                ["level"] = stage,
                ["contentType"] = "english"
            };

            return ExecuteSingleDeviceContentAsync(
                device,
                candidates,
                command: "set_content",
                payload: extras,
                cancellationToken);
        }

        /// <summary>
        /// DeviceWindow 또는 MainWindow에서 Garden(가든) 앱에
        /// stage 정보를 전달하고 앱을 실행합니다.
        ///
        /// stage: 0=딸기, 1=당근
        /// </summary>
        public Task<DeviceContentLaunchResult> StartGardenAppForDeviceAsync(
            Device device,
            int stage,
            CancellationToken cancellationToken = default)
        {
            if (stage < 0 || stage > 2)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_GARDEN_STAGE",
                        "가든 Stage는 0~2 범위여야 합니다."));
            }

            if (device == null)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_DEVICE",
                        "기기 정보가 없습니다."));
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "NO_AGENT_HOST",
                        "Agent로 연결되어 있지 않습니다."));
            }

            string[] candidates = _pkgNames[7]; // SmartFarm / Garden candidate packages

            string plant = stage switch
            {
                0 => "strawberry",
                1 => "carrot",
                _ => "blueberry"
            };

            var extras = new Dictionary<string, object>
            {
                ["stage"] = stage,
                ["plant"] = plant,
                ["contentType"] = "garden"
            };

            return ExecuteSingleDeviceContentAsync(
                device,
                candidates,
                command: "set_content",
                payload: extras,
                cancellationToken);
        }

        /// <summary>
        /// DeviceWindow에서 선택한 한 대의 Quest에
        /// BrainPop(두뇌 트레이닝) 시작 stage를 전달하고 앱을 실행합니다.
        ///
        /// stage: 0=인지 운동, 1=감각 운동, 2=반응 운동, 3=반응 적응 운동
        /// </summary>
        public Task<DeviceContentLaunchResult> StartBrainAppForDeviceAsync(
            Device device,
            int stage,
            CancellationToken cancellationToken = default)
        {
            if (stage < 0 || stage > 3)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_BRAIN_STAGE",
                        "두뇌 트레이닝 Stage는 0~3 범위여야 합니다."));
            }

            if (device == null)
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "INVALID_DEVICE",
                        "기기 정보가 없습니다."));
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return Task.FromResult(
                    CreateDeviceContentFailure(
                        "NO_AGENT_HOST",
                        "Agent로 연결되어 있지 않습니다."));
            }

            string[] candidates = _pkgNames[6]; // BrainPop / XR_BrainTraining

            var extras = new Dictionary<string, object>
            {
                ["stage"] = stage,
                ["level"] = stage,
                ["contentType"] = "braintraining"
            };

            return ExecuteSingleDeviceContentAsync(
                device,
                candidates,
                command: "set_content",
                payload: extras,
                cancellationToken);
        }

        private async Task<DeviceContentLaunchResult> ExecuteSingleDeviceContentAsync(
            Device device,
            string[] candidates,
            string command,
            Dictionary<string, object> payload,
            CancellationToken cancellationToken)
        {
            var pinned = ClassroomTarget.Capture(device, Devices);
            if (pinned == null || !AllowsDetail(device))
                return CreateDeviceContentFailure("TARGET_CHANGED","기기 정보를 확인하세요.");

            using var timeoutCts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);

            timeoutCts.CancelAfter(IndividualContentTotalTimeoutMs);
            var results = new ConcurrentBag<ContentDispatchResult>();

            try
            {
                await DispatchContentToDeviceAsync(
                    device,
                    candidates,
                    command,
                    payload,
                    batchId: Guid.NewGuid().ToString("N"),
                    results,
                    timeoutCts.Token, pinned: pinned);

                if (results.IsEmpty)
                {
                    return CreateDeviceContentFailure(
                        "NO_RESULT",
                        "콘텐츠 명령 결과를 확인할 수 없습니다.");
                }

                ContentDispatchResult result = results.First();

                if (result.Dispatched)
                {
                    return new DeviceContentLaunchResult
                    {
                        Success = true,
                        Verified = result.Verified,
                        PackageName = result.PackageName,
                        State = result.State ?? "DISPATCHED",
                        Message = result.Message ?? "Agent가 콘텐츠 명령을 접수했습니다."
                    };
                }

                return new DeviceContentLaunchResult
                {
                    Success = false,
                    Verified = false,
                    PackageName = result.PackageName,
                    State = result.State ?? "FAILED",
                    Message = result.Message ?? "콘텐츠 명령 전송에 실패했습니다."
                };
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return CreateDeviceContentFailure(
                    "TIMEOUT",
                    $"콘텐츠 명령 제한 시간({IndividualContentTotalTimeoutMs}ms)을 초과했습니다.");
            }
            catch (Exception ex)
            {
                return CreateDeviceContentFailure(
                    "EXCEPTION",
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static DeviceContentLaunchResult CreateDeviceContentFailure(
            string state,
            string message)
        {
            return new DeviceContentLaunchResult
            {
                Success = false,
                Verified = false,
                PackageName = null,
                State = state,
                Message = message
            };
        }

        // ====================== 앱 제어 버튼 ======================

        /// <summary>
        /// 기존 호출부 호환용 bool 래퍼입니다.
        /// 내부적으로는 Agent operation의 COMPLETED(APP_STATE_ACTIVE)까지 기다립니다.
        /// </summary>
        private async Task<bool> LaunchCandidatesByAgentAsync(
            Device device,
            string[] candidates,
            object? extras = null,
            bool forceRestart = false)
        {
            DeviceAppLaunchResult result = await LaunchCandidatesByAgentVerifiedAsync(
                device,
                candidates,
                extras,
                forceRestart,
                CancellationToken.None);

            return result.Success;
        }

        /// <summary>
        /// 후보 패키지를 순서대로 실행하고 실제 전면 활성화(APP_STATE_ACTIVE)를 확인합니다.
        /// LaunchAppAsync의 accepted=true만으로 성공 처리하지 않습니다.
        /// </summary>
        private async Task<DeviceAppLaunchResult> LaunchCandidatesByAgentVerifiedAsync(
            Device device,
            string[] candidates,
            object? extras,
            bool forceRestart,
            CancellationToken cancellationToken)
        {
            if (device == null)
            {
                return FailedLaunchResult(null, "INVALID_DEVICE", "기기 정보가 없습니다.", 0);
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return FailedLaunchResult(device, "NO_AGENT_HOST", "AgentHost가 없습니다.", 0);
            }

            string[] normalizedCandidates = candidates?
                .Where(pkg => !string.IsNullOrWhiteSpace(pkg))
                .Select(pkg => pkg.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? Array.Empty<string>();

            if (normalizedCandidates.Length == 0)
            {
                return FailedLaunchResult(device, "NO_PACKAGE", "실행할 패키지가 없습니다.", 0);
            }

            int port = device.AgentStatusPort > 0
                ? device.AgentStatusPort
                : 18080;

            // 먼저 Agent가 실제 응답하는지 확인합니다.
            QuestAgentInfo? status = await AgentApi.GetStatusAsync(
                device.AgentHost,
                port,
                cancellationToken,
                managerConnectionEvidence:
                    AgentIdentity.IsValidDeviceId(
                        device.AgentDeviceId));

            if (status == null)
            {
                return FailedLaunchResult(
                    device,
                    "AGENT_OFFLINE",
                    $"Agent 상태 응답이 없습니다: {device.AgentHost}:{port}",
                    0);
            }

            string activity = "com.unity3d.player.UnityPlayerActivity";
            string lastMessage = "실행 가능한 후보 패키지를 찾지 못했습니다.";
            string lastState = "FAILED";
            int attempts = 0;

            foreach (string packageName in normalizedCandidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // 1차 실행: 실제 ACTIVE 완료까지 최대 45초 대기
                attempts++;
                AgentOperationInfo operation = await AgentApi.LaunchAppAndWaitAsync(
                    device.AgentHost,
                    port,
                    packageName,
                    activity,
                    extras,
                    forceRestart,
                    completionTimeout: TimeSpan.FromSeconds(45),
                    cancellationToken: cancellationToken,
                    expectedDeviceId:
                        device.AgentDeviceId);

                LogLaunchOperation(device, packageName, attempts, operation);

                if (IsCompletedLaunch(operation))
                {
                    await SafeHideKeepAwakeAsync(device, cancellationToken);

                    return new DeviceAppLaunchResult
                    {
                        Device = device,
                        Success = true,
                        PackageName = packageName,
                        State = operation.State ?? "COMPLETED",
                        Message = operation.Message ?? "APP_STATE_ACTIVE",
                        Attempts = attempts
                    };
                }

                lastState = operation?.State ?? "NO_OPERATION";
                lastMessage = operation?.Message ?? "Agent operation 응답이 없습니다.";

                // 설치되지 않은 후보/Activity dispatch 실패라면 다음 후보로 넘어갑니다.
                if (LooksLikePackageDispatchFailure(operation))
                {
                    continue;
                }

                // 장시간 운용 후 화면 전환이 늦거나 일시적으로 차단된 경우 같은 패키지를 1회 재시도합니다.
                if (operation == null || operation.Retryable)
                {
                    await Task.Delay(1_500, cancellationToken);

                    await AgentApi.WakeScreenAsync(
                        device.AgentHost,
                        port,
                        keepAwake: true,
                        cancellationToken: cancellationToken,
                        expectedDeviceId:
                            device.AgentDeviceId);

                    attempts++;
                    AgentOperationInfo retryOperation = await AgentApi.LaunchAppAndWaitAsync(
                        device.AgentHost,
                        port,
                        packageName,
                        activity,
                        extras,
                        forceRestart: true,
                        completionTimeout: TimeSpan.FromSeconds(45),
                        cancellationToken: cancellationToken,
                        expectedDeviceId:
                            device.AgentDeviceId);

                    LogLaunchOperation(device, packageName, attempts, retryOperation);

                    if (IsCompletedLaunch(retryOperation))
                    {
                        await SafeHideKeepAwakeAsync(device, cancellationToken);

                        return new DeviceAppLaunchResult
                        {
                            Device = device,
                            Success = true,
                            PackageName = packageName,
                            State = retryOperation.State ?? "COMPLETED",
                            Message = retryOperation.Message ?? "APP_STATE_ACTIVE",
                            Attempts = attempts
                        };
                    }

                    lastState = retryOperation?.State ?? "NO_OPERATION";
                    lastMessage = retryOperation?.Message ?? lastMessage;
                }
            }

            await SafeHideKeepAwakeAsync(device, CancellationToken.None);

            return FailedLaunchResult(
                device,
                lastState,
                lastMessage,
                attempts);
        }

        /// <summary>
        /// 전체 실행 전용 빠른 경로입니다.
        ///
        /// 실제 APP_STATE_ACTIVE 완료를 기다리지 않고 Agent가 launch 명령을
        /// 접수했는지만 확인하므로 16대 명령 전송을 5초 안에 마칠 수 있습니다.
        /// 실제 활성화 결과는 operationId를 이용해 백그라운드에서 저빈도로 확인합니다.
        /// </summary>
        private async Task<DeviceAppLaunchResult> LaunchCandidatesByAgentFastAsync(
            Device device,
            string[] candidates,
            object? extras,
            CancellationToken cancellationToken,
            bool fleetReport = false,
            ClassroomTarget? pinned = null)
        {
            var stopwatch = Stopwatch.StartNew();

            if (device == null)
            {
                return FailedLaunchResult(
                    null,
                    "INVALID_DEVICE",
                    "기기 정보가 없습니다.",
                    0,
                    elapsedMs: stopwatch.ElapsedMilliseconds);
            }

            if (string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return FailedLaunchResult(
                    device,
                    "NO_AGENT_HOST",
                    "AgentHost가 없습니다.",
                    0,
                    elapsedMs: stopwatch.ElapsedMilliseconds);
            }

            string[] normalizedCandidates = candidates?
                .Where(packageName => !string.IsNullOrWhiteSpace(packageName))
                .Select(packageName => packageName.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()
                ?? Array.Empty<string>();

            if (normalizedCandidates.Length == 0)
            {
                return FailedLaunchResult(
                    device,
                    "NO_PACKAGE",
                    "실행할 패키지가 없습니다.",
                    0,
                    elapsedMs: stopwatch.ElapsedMilliseconds);
            }

            if (pinned != null && (!ReferenceEquals(device,pinned.Row) ||
                !await CurrentTargetAsync(pinned,cancellationToken).ConfigureAwait(false)))
                return FailedLaunchResult(device, "TARGET_CHANGED", "기기 연결 정보가 바뀌었습니다.", 0);

            int port = pinned?.Port ?? (device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080);

            long epoch = Interlocked.Increment(ref device.AppCommandEpoch);
            string host = pinned?.Host ?? device.AgentHost;
            string deviceId = pinned?.Id ?? device.AgentDeviceId;

            bool Current() =>
                (pinned==null || pinned.MatchesRow()) &&
                Interlocked.Read(ref device.AppCommandEpoch) == epoch &&
                !device.HasIdentityNotice &&
                string.Equals(device.AgentDeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(device.AgentHost, host, StringComparison.OrdinalIgnoreCase) &&
                (device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080) == port;

            DeviceAppLaunchResult Superseded() =>
                FailedLaunchResult(device, "SUPERSEDED", "더 최근 요청이나 기기 변경이 있습니다.", 0);

            const string activity =
                "com.unity3d.player.UnityPlayerActivity";

            int attempts = 0;
            AgentCommandReply? lastReply = null;
            string? lastPackageName = null;

            foreach (string packageName in normalizedCandidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if ((pinned!=null && attempts>0 && !await CurrentTargetAsync(pinned,cancellationToken).ConfigureAwait(false)) || !Current())
                    return Superseded();

                attempts++;
                lastPackageName = packageName;

                AgentCommandReply reply =
                    await AgentApi.LaunchAppFastDetailedAsync(
                        host,
                        port,
                        packageName,
                        activity,
                        extras,
                        cancellationToken,
                        deviceId)
                    .ConfigureAwait(false);

                lastReply = reply;

                Debug.WriteLine(
                    $"[FastFleetDispatch] " +
                    $"device={device.Name} " +
                    $"host={host}:{port} " +
                    $"package={packageName} " +
                    $"attempt={attempts} " +
                    $"accepted={reply?.IsAcceptedSuccess} " +
                    $"operationId={reply?.OperationId} " +
                    $"status={(int?)reply?.StatusCode} " +
                    $"error={reply?.Error} " +
                    $"message={reply?.Message}");

                /*
                 * 개별 종료 직후 실행하면 Android Agent의 stop barrier가
                 * 약 2.75초 동안 launch를 거부할 수 있습니다. 이 응답을
                 * 일반 실패로 끝내면 IdleShield가 남아 UI가 잠긴 것처럼
                 * 보이므로, Agent가 알려준 RetryAfterMs만큼 기다린 뒤
                 * 동일 패키지를 한 번만 재전송합니다.
                 */
                if (reply?.IsDeliveryUncertain == false && IsStopSequenceInProgress(reply))
                {
                    int retryDelayMs =
                        Math.Min(
                            3_200,
                            Math.Max(
                                200,
                                reply.RetryAfterMs > 0
                                    ? reply.RetryAfterMs + 150
                                    : 1_000));

                    await Task.Delay(
                        retryDelayMs,
                        cancellationToken);

                    if ((pinned!=null && !await CurrentTargetAsync(pinned,cancellationToken).ConfigureAwait(false)) || !Current())
                        return Superseded();

                    attempts++;

                    reply =
                        await AgentApi.LaunchAppFastDetailedAsync(
                            host,
                            port,
                            packageName,
                            activity,
                            extras,
                            cancellationToken,
                            deviceId);

                    lastReply = reply;

                    Debug.WriteLine(
                        $"[FastLaunchBarrierRetry] " +
                        $"device={device.Name} " +
                        $"package={packageName} " +
                        $"attempt={attempts} " +
                        $"accepted={reply?.IsAcceptedSuccess} " +
                        $"operationId={reply?.OperationId} " +
                        $"error={reply?.Error} " +
                        $"message={reply?.Message}");
                }

                if (pinned!=null && !await CurrentTargetAsync(pinned,CancellationToken.None).ConfigureAwait(false))
                    return FailedLaunchResult(device, "DELIVERY_UNCERTAIN",
                        "명령을 보낸 후 기기 정보가 바뀌었습니다. 기기에서 실행 여부를 확인하세요.", attempts);
                if (!Current())
                    return Superseded();

                if (reply?.IsAcceptedSuccess == true)
                {
                    QueueMenu31Z(device,epoch,deviceId,host,"launch",packageName);
                    stopwatch.Stop();

                    LaunchReceipt? receipt = null;
                    if (fleetReport)
                    {
                        if (
                            Guid.TryParseExact(
                                reply.OperationId,
                                "D",
                                out _) &&
                            AgentIdentity.IsValidDeviceId(
                                deviceId) &&
                            (
                                string.IsNullOrEmpty(
                                    reply.PackageName) ||
                                string.Equals(
                                    reply.PackageName,
                                    packageName,
                                    StringComparison.Ordinal)))
                        {
                            receipt =
                                new LaunchReceipt(
                                    device,
                                    deviceId,
                                    host,
                                    port,
                                    epoch,
                                    packageName,
                                    reply.OperationId);
                        }
                    }
                    else if (
                        !string.IsNullOrWhiteSpace(reply.OperationId) &&
                        SupportsAppStateVerification(packageName)
                    )
                    {
                        _ = VerifyFastLaunchInBackgroundAsync(
                            device,
                            packageName,
                            reply.OperationId,
                            host,
                            port,
                            Current);
                    }
                    else
                    {
                        /*
                         * 레거시 일반 앱 10개는 APP_STATE_ACTIVE를 전송하지 않습니다.
                         * 이 앱들을 operation 완료 검증에 넣으면 실제 실행됐어도 나중에
                         * TIMEOUT/FAILED로 MirrorError가 덮어써지는 오판이 발생합니다.
                         */
                        Debug.WriteLine(
                            $"[FastFleetVerify] skipped for legacy package. " +
                            $"device={device.Name} package={packageName}");
                    }

                    return new DeviceAppLaunchResult
                    {
                        Device = device,
                        Receipt = receipt,
                        Success = true,
                        PackageName = packageName,
                        State = reply.Completed
                            ? "COMPLETED"
                            : "ACCEPTED",
                        Message = reply.Message
                            ?? "Agent가 앱 실행 명령을 접수했습니다.",
                        OperationId = reply.OperationId,
                        Attempts = attempts,
                        ElapsedMs = stopwatch.ElapsedMilliseconds
                    };
                }

                if (reply?.IsDeliveryUncertain == true)
                {
                    stopwatch.Stop();

                    Debug.WriteLine(
                        $"[FastFleetDispatch] delivery uncertain; " +
                        $"no automatic resend. device={device.Name} " +
                        $"host={host}:{port} " +
                        $"package={packageName} " +
                        $"error={reply.Error} message={reply.Message}");

                    return new DeviceAppLaunchResult
                    {
                        Device = device,
                        Success = false,
                        PackageName = packageName,
                        State = "DELIVERY_UNCERTAIN",
                        Message =
                            "응답이 없어 실행 여부를 확인할 수 없습니다. 기기 화면을 확인하세요.",
                        OperationId = reply.OperationId,
                        Attempts = attempts,
                        ElapsedMs = stopwatch.ElapsedMilliseconds
                    };
                }

                /*
                 * 첫 번째 후보가 설치되지 않았다는 명시적 응답인 경우에만
                 * 다음 후보를 시도합니다.
                 *
                 * 타임아웃/네트워크 오류에서는 첫 요청이 실제로 전달됐을 가능성이
                 * 있으므로 중복 앱 실행을 막기 위해 다음 후보를 보내지 않습니다.
                 */
                if (!IsExplicitPackageUnavailable(reply))
                {
                    break;
                }
            }

            stopwatch.Stop();

            return FailedLaunchResult(
                device,
                lastReply?.TimedOut == true
                    ? "TIMEOUT"
                    : lastReply?.Error
                        ?? "DISPATCH_FAILED",
                lastReply?.Message
                    ?? "Agent가 앱 실행 명령을 접수하지 않았습니다.",
                attempts,
                packageName: lastPackageName,
                operationId: lastReply?.OperationId,
                elapsedMs: stopwatch.ElapsedMilliseconds);
        }

        private static bool SupportsAppStateVerification(
            string packageName)
        {
            if (string.IsNullOrWhiteSpace(packageName))
            {
                return false;
            }

            return
                string.Equals(
                    packageName,
                    "com.StoryWing.XR_Coding",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    packageName,
                    "com.StoryWing.Storywing_Class",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    packageName,
                    "com.StoryWing.StorywingClass",
                    StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStopSequenceInProgress(
            AgentCommandReply reply)
        {
            if (reply == null)
            {
                return false;
            }

            return
                string.Equals(
                    reply.Error,
                    "stop_sequence_in_progress",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    reply.State,
                    "stop_sequence_in_progress",
                    StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExplicitPackageUnavailable(
            AgentCommandReply? reply)
        {
            if (reply == null)
            {
                return false;
            }

            return AppDispatchPolicy.IsMissingPackage(reply.Error);
        }

        /// <summary>
        /// 빠른 명령 전송 UI를 막지 않는 후속 검증입니다.
        /// 5초 간격으로 최대 4회만 조회하여 16대 환경의 HTTP 부하를 제한합니다.
        /// </summary>
        private async Task VerifyFastLaunchInBackgroundAsync(
            Device device,
            string packageName,
            string operationId,
            string host,
            int port,
            Func<bool> current)
        {
            try
            {
                int hostHash =
                    StringComparer.OrdinalIgnoreCase
                        .GetHashCode(host);

                int staggerMs =
                    5_000 +
                    ((hostHash & 0x7FFF_FFFF) % 1_500);

                await Task.Delay(staggerMs)
                    .ConfigureAwait(false);

                AgentOperationInfo? lastOperation = null;

                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (!current())
                        return;

                    lastOperation =
                        await AgentApi.GetOperationAsync(
                            host,
                            port,
                            operationId,
                            cancellationToken: CancellationToken.None)
                        .ConfigureAwait(false);

                    if (lastOperation?.IsTerminal == true)
                    {
                        break;
                    }

                    if (attempt < 3)
                    {
                        await Task.Delay(5_000)
                            .ConfigureAwait(false);
                    }
                }

                Debug.WriteLine(
                    $"[FastFleetVerify] " +
                    $"device={device.Name} " +
                    $"host={host}:{port} " +
                    $"package={packageName} " +
                    $"operationId={operationId} " +
                    $"state={lastOperation?.State ?? "NO_RESPONSE"} " +
                    $"completed={lastOperation?.Completed} " +
                    $"message={lastOperation?.Message}");

                if (lastOperation != null && AppDispatchPolicy.IsLaunchFailure(lastOperation, operationId, packageName))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!current() || _isShuttingDown ||
                            !Devices.Any(item => ReferenceEquals(item, device)))
                            return;

                        device.MirrorError =
                            $"앱 실행 확인 실패: " +
                            $"{lastOperation.State} " +
                            $"{lastOperation.Message}";
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[FastFleetVerify] " +
                    $"device={device.Name} " +
                    $"operationId={operationId} " +
                    $"error={ex.GetType().Name}: {ex.Message}");
            }
        }

        private static bool IsCompletedLaunch(AgentOperationInfo operation)
        {
            return operation != null &&
                   operation.Completed &&
                   string.Equals(
                       operation.State,
                       "COMPLETED",
                       StringComparison.OrdinalIgnoreCase);
        }

        private static bool LooksLikePackageDispatchFailure(AgentOperationInfo? operation)
        {
            if (operation == null) return false;
            string message = operation.Message ?? string.Empty;
            string state = operation.State ?? string.Empty;

            return
                message.IndexOf("activity_launch_dispatch_failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("launch_failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("package", StringComparison.OrdinalIgnoreCase) >= 0 &&
                message.IndexOf("not", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(state, "REJECTED", StringComparison.OrdinalIgnoreCase) &&
                !operation.Retryable;
        }

        private static DeviceAppLaunchResult FailedLaunchResult(
            Device device,
            string state,
            string message,
            int attempts,
            string? packageName = null,
            string? operationId = null,
            long elapsedMs = 0L)
        {
            return new DeviceAppLaunchResult
            {
                Device = device,
                Success = false,
                PackageName = packageName,
                State = state,
                Message = message,
                OperationId = operationId,
                Attempts = attempts,
                ElapsedMs = elapsedMs
            };
        }

        private static void LogLaunchOperation(
            Device device,
            string packageName,
            int attempt,
            AgentOperationInfo operation)
        {
            Debug.WriteLine(
                $"[AppLaunch] device={device?.Name} " +
                $"host={device?.AgentHost} " +
                $"package={packageName} " +
                $"attempt={attempt} " +
                $"state={operation?.State ?? "null"} " +
                $"completed={operation?.Completed} " +
                $"retryable={operation?.Retryable} " +
                $"message={operation?.Message}");
        }

        private static async Task SafeHideKeepAwakeAsync(
            Device device,
            CancellationToken cancellationToken)
        {
            if (device == null || string.IsNullOrWhiteSpace(device.AgentHost))
                return;

            try
            {
                await AgentApi.HideKeepAwakeAsync(
                    device.AgentHost,
                    device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080,
                    cancellationToken,
                    device.AgentDeviceId);
            }
            catch
            {
                // 보조 Activity 정리 실패만으로 앱 실행 성공을 실패 처리하지 않습니다.
            }
        }

        private void StartAppBtn_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();
            var button = sender as Button;
            var device = button?.DataContext as Device;
            if (!TryGetPkgIndex(sender, out int index)) { this.IsEnabled = true; return; }

            // SmartFarm(가든) 앱은 즉시 실행하지 않고 딸기/당근 선택 UI만 표시합니다.
            // 실제 실행은 GardenAppBtn_Click(딸기/당근 버튼)에서 stage 값과 함께 이루어집니다.
            if (index == 7)
            {
                ShowGardenPanel();
                SetSideButtonActive(BtnXrGarden);
                return;
            }

            if (device == null)
            {
                this.IsEnabled = true;
                ShowMsg("기기 정보를 확인하세요.");
                return;
            }
            StartApp(device, index);
        }

        /// <summary>
        /// 전체 기기 앱 실행 버튼입니다.
        ///
        /// 최대 16대씩 launch 명령을 전송하고
        /// Agent 접수 결과를 표시합니다. 실제 APP_STATE_ACTIVE 완료는
        /// 백그라운드 검증에서 확인하므로 이 UI를 지연시키지 않습니다.
        /// </summary>
        private async void AllDeviceStartAppBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (IntegrationTestRuntime.ReceiveIsolation)
            {
                IntegrationTestRuntime.TraceIsolation("source=AllDeviceStartAppBtn_Click blocked=unscheduled-launch");
                return;
            }
            PlayClickSound();

            if (!TryGetPkgIndex(sender, out int index))
            {
                return;
            }

            var scope = ClassroomTargets();
            if (scope == null) return;
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg(
                    "Agent로 연결된 기기가 없습니다. " +
                    "먼저 Agent 검색을 실행하세요.");
                return;
            }

            // SmartFarm(가든) 앱은 즉시 실행하지 않고 딸기/당근/블루베리 선택 UI만 표시합니다.
            // 실제 실행은 GardenAppBtn_Click에서 stage 값과 함께 이루어집니다.
            if (index == 7)
            {
                ShowGardenPanel();
                SetSideButtonActive(BtnXrGarden);
                return;
            }

            // BrainPop(두뇌 트레이닝) 앱도 시작 stage 선택이 필요합니다.
            // 실제 실행은 BrainAppBtn_Click에서 stage 값과 함께 이루어집니다.
            if (index == 6)
            {
                ShowBrainPanel();
                return;
            }

            if (!IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, ClassroomChoice.Experience(index));
                return;
            }
            await RunXrExperienceAsync(index,scope);
        }

        private async Task RunXrExperienceAsync(int index, ClassroomTarget[] scope)
        {
            var targetDevices=scope.ToList();
            BtnMetaDevice_Click(BtnMetaDevice, new RoutedEventArgs());
            string[] candidates =
                IntegrationTestRuntime.IsEnabled
                    ? [ "tdg.MultiquestAgent" ]
                    : _pkgNames[index];
            await ExecuteFastFleetLaunchAsync(
                targetDevices,
                candidates,
                extras: null,
                resultTitle: $"대상 {targetDevices.Count}대 앱 실행");
        }

        /// <summary>
        /// 전체 실행, 코딩 전체 실행, 영어 전체 실행에서 공통으로 사용하는
        /// 5초 미만 명령 전송 파이프라인입니다.
        /// </summary>
        private async Task ExecuteFastFleetLaunchAsync(
            IReadOnlyList<ClassroomTarget> targetDevices,
            string[] candidates,
            object? extras,
            string resultTitle)
        {
            if (_isFleetLaunchRunning)
            {
                ShowMsg("전체 앱 실행이 이미 진행 중입니다.");
                return;
            }

            if (targetDevices == null ||
                targetDevices.Count == 0)
            {
                ShowMsg("실행할 Agent 기기가 없습니다.");
                return;
            }

            _fleetReport?.Close();
            _isFleetLaunchRunning = true;
            this.IsEnabled = false;

            if (IntegrationTestRuntime.IsEnabled)
            {
                candidates =
                    [ "tdg.MultiquestAgent" ];
            }

            _fleetLaunchCancelSource?.Cancel();
            _fleetLaunchCancelSource?.Dispose();
            _fleetLaunchCancelSource =
                new CancellationTokenSource();

            _statusCheckTimer?.Stop();

            var stopwatch = Stopwatch.StartNew();

            using var totalTimeoutCts =
                CancellationTokenSource
                    .CreateLinkedTokenSource(
                        _fleetLaunchCancelSource.Token);

            int batchTimeoutMs = FleetLaunchTotalTimeoutMs *
                (targetDevices.Count > FleetLaunchConcurrency ? 2 : 1);
            totalTimeoutCts.CancelAfter(batchTimeoutMs);

            var results =
                new ConcurrentBag<DeviceAppLaunchResult>();

            try
            {
                Task[] tasks = targetDevices
                    .Select(device =>
                        LaunchOneFleetDeviceFastAsync(
                            device,
                            candidates,
                            extras,
                            results,
                            batchTimeoutMs,
                            totalTimeoutCts.Token))
                    .ToArray();

                await Task.WhenAll(tasks);

                stopwatch.Stop();

                DeviceAppLaunchResult[] orderedResults =
                    results
                        .OrderBy(result =>
                            result.Device?.Name)
                        .ThenBy(result =>
                            result.Device?.AgentHost)
                        .ToArray();

                foreach (
                    DeviceAppLaunchResult result
                    in orderedResults)
                {
                    Debug.WriteLine(
                        $"[FastFleetResult] " +
                        $"device={result.Device?.Name} " +
                        $"host={result.Device?.AgentHost} " +
                        $"success={result.Success} " +
                        $"package={result.PackageName} " +
                        $"state={result.State} " +
                        $"operationId={result.OperationId} " +
                        $"attempts={result.Attempts} " +
                        $"elapsedMs={result.ElapsedMs} " +
                        $"message={result.Message}");
                }

                if (!_isShuttingDown)
                {
                    ShowFleetLaunchReport(
                        orderedResults,
                        resultTitle);
                }
            }
            catch (OperationCanceledException)
            {
                stopwatch.Stop();

                ShowMsg(
                    $"{resultTitle} 명령 전송 제한 시간 초과\n" +
                    $"소요 시간: " +
                    $"{stopwatch.Elapsed.TotalSeconds:F2}초\n" +
                    "응답하지 않은 기기는 백그라운드에서 " +
                    "추가 실행하지 않습니다.");
            }
            catch (Exception ex)
            {
                stopwatch.Stop();

                ShowMsg(
                    $"{resultTitle} 중 오류가 발생했습니다.\n" +
                    $"{ex.GetType().Name}: {ex.Message}\n" +
                    $"소요 시간: " +
                    $"{stopwatch.Elapsed.TotalSeconds:F2}초");
            }
            finally
            {
                _fleetLaunchCancelSource?.Dispose();
                _fleetLaunchCancelSource = null;

                _isFleetLaunchRunning = false;
                _statusCheckTimer?.Start();
                this.IsEnabled = true;
            }
        }

        private async Task LaunchOneFleetDeviceFastAsync(
            ClassroomTarget target,
            string[] candidates,
            object? extras,
            ConcurrentBag<DeviceAppLaunchResult> results,
            int batchTimeoutMs,
            CancellationToken cancellationToken)
        {
            Device device=target.Row;
            try
            {
                await _fleetLaunchGate
                    .WaitAsync(cancellationToken);

                try
                {
                    DeviceAppLaunchResult result =
                        await LaunchCandidatesByAgentFastAsync(
                            device,
                            candidates,
                            extras,
                            cancellationToken,
                            fleetReport: true, pinned: target);

                    results.Add(result);
                }
                finally
                {
                    _fleetLaunchGate.Release();
                }
            }
            catch (OperationCanceledException)
            {
                results.Add(
                    FailedLaunchResult(
                        device,
                        "TOTAL_TIMEOUT",
                        $"전체 명령 전송 제한 시간 " +
                        $"{batchTimeoutMs}ms를 " +
                        "초과했습니다.",
                        0,
                        elapsedMs:
                            batchTimeoutMs));
            }
            catch (Exception ex)
            {
                results.Add(
                    FailedLaunchResult(
                        device,
                        "CLIENT_EXCEPTION",
                        $"{ex.GetType().Name}: " +
                        $"{ex.Message}",
                        0));
            }
        }

        // ====================== 코딩 앱 전용 버튼 ======================
        // 아이콘(Tag=0~27) 클릭 → 레벨(Tag+1) 오버레이 표시 → Unit 1~4 선택 → 앱 실행
        // Unity 수신: getIntExtra("level", 1), getIntExtra("unit", 1)

        // ShowDialog keeps Tab and Shift+Tab inside the unit chooser.
        private async void CodingAppBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || !int.TryParse(button.Tag as string, out int tag) ||
                tag is < 0 or > 27 || BtnXrCoding.Visibility != Visibility.Visible) return;
            var scope = ClassroomTargets();
            if (scope == null) return;
            PlayClickSound();
            await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.Coding,tag));
            if (!_isShuttingDown && button.IsVisible && button.IsEnabled)
                button.Focus();
        }

        // level + lesson 을 모든 연결 기기에 병렬 전송
        private async Task StartCodingAppAsync(
            int level,
            int lesson, ClassroomTarget[]? reviewed = null)
        {
            var scope = reviewed ?? ClassroomTargets();
            if (scope == null) return;
            if (reviewed == null && !IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.Coding,level,lesson));
                return;
            }
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg(
                    "Agent로 연결된 기기가 없습니다. " +
                    "먼저 Agent 검색을 실행하세요.");
                return;
            }

            PanelMetaDevice.Visibility =
                Visibility.Visible;
            PanelXrExperience.Visibility =
                Visibility.Collapsed;
            PanelXrCoding.Visibility =
                Visibility.Collapsed;
            PanelXrEnglish.Visibility =
                Visibility.Collapsed;
            SetSideButtonActive(BtnMetaDevice);

            string[] candidates =
                _pkgNames[12];

            var extras =
                new Dictionary<string, object>
                {
                    // 구버전/신버전 Coding 앱의 키 차이를 모두 지원합니다.
                    ["stage"] = level,
                    ["level"] = level,
                    ["lesson"] = lesson,
                    ["unit"] = lesson,
                    ["contentType"] = "coding"
                };

            await ExecuteReliableContentFleetAsync(
                targetDevices,
                candidates,
                command: "set_content",
                payload: extras,
                resultTitle:
                    $"코딩 앱 Stage {level + 1} / Lesson {lesson}");
        }

        /// <summary>
        /// 코딩/영어 전용 신뢰성 파이프라인입니다.
        /// 1) Activity launch extras 전달
        /// 2) Agent가 동일 payload를 manifest receiver로 4회 재전송
        /// 3) Unity 플러그인의 COMMAND_ACK를 operationId로 확인
        /// </summary>
        private async Task ExecuteReliableContentFleetAsync(
            IReadOnlyList<ClassroomTarget> targetDevices,
            string[] candidates,
            string command,
            Dictionary<string, object> payload,
            string resultTitle)
        {
            if (_isFleetLaunchRunning)
            {
                ShowMsg("다른 전체 실행/콘텐츠 명령이 이미 진행 중입니다.");
                return;
            }

            if (targetDevices == null || targetDevices.Count == 0)
            {
                ShowMsg("명령을 보낼 Agent 기기가 없습니다.");
                return;
            }

            _fleetReport?.Close();
            _isFleetLaunchRunning = true;
            this.IsEnabled = false;

            if (IntegrationTestRuntime.IsEnabled)
            {
                candidates =
                    [ "tdg.MultiquestAgent" ];
            }

            _fleetLaunchCancelSource?.Cancel();
            _fleetLaunchCancelSource?.Dispose();
            _fleetLaunchCancelSource = new CancellationTokenSource();

            bool statusTimerWasEnabled =
                _statusCheckTimer?.IsEnabled == true;
            _statusCheckTimer?.Stop();

            var stopwatch = Stopwatch.StartNew();
            string batchId = Guid.NewGuid().ToString("N");

            using var totalCts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    _fleetLaunchCancelSource.Token);

            totalCts.CancelAfter(FleetContentTotalTimeoutMs *
                (targetDevices.Count > FleetContentConcurrency ? 2 : 1));

            var results =
                new ConcurrentBag<ContentDispatchResult>();

            try
            {
                Task[] tasks = targetDevices
                    .Select(device =>
                        DispatchContentToDeviceAsync(
                            device.Row,
                            candidates,
                            command,
                            payload,
                            batchId,
                            results,
                            totalCts.Token,
                            pinned: device))
                    .ToArray();

                await Task.WhenAll(tasks);
                stopwatch.Stop();

                ContentDispatchResult[] ordered = results
                    .OrderBy(x => x.Device?.Name)
                    .ThenBy(x => x.Device?.AgentHost)
                    .ToArray();

                if (!_isShuttingDown)
                {
                    ShowFleetLaunchReport(
                        ordered
                            .Select(result =>
                                new DeviceAppLaunchResult
                                {
                                    Device =
                                        result.Device,
                                    Receipt =
                                        result.Receipt,
                                    Success =
                                        result.Dispatched,
                                    PackageName =
                                        result.PackageName,
                                    State =
                                        result.State,
                                    Message =
                                        result.Message
                                })
                            .ToArray(),
                        resultTitle,
                        lessons: true);
                }
            }
            catch (OperationCanceledException)
            {
                stopwatch.Stop();
                ShowMsg(
                    $"{resultTitle} 명령 제한 시간 초과\n" +
                    $"소요 시간: {stopwatch.Elapsed.TotalSeconds:F2}초\n" +
                    "일부 기기는 launch extras 또는 재전송 방송을 이미 받았을 수 있습니다.");
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                ShowMsg(
                    $"{resultTitle} 명령 중 오류\n" +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                _fleetLaunchCancelSource?.Dispose();
                _fleetLaunchCancelSource = null;
                _isFleetLaunchRunning = false;

                if (statusTimerWasEnabled && !_isShuttingDown)
                    _statusCheckTimer?.Start();

                this.IsEnabled = true;
            }
        }

        private static async Task ObserveStopPresentationAsync(Task presentation)
        {
            try
            {
                await presentation.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (presentation.IsCanceled)
            {
                Trace.TraceInformation("Bulk stop presentation cancelled.");
            }
            catch (Exception ex)
            {
                Trace.TraceError("Bulk stop presentation failed: {0}", ex.GetType().Name);
            }
        }

        private async Task DispatchContentToDeviceAsync(
            Device device,
            string[] candidates,
            string command,
            Dictionary<string, object> payload,
            string batchId,
            ConcurrentBag<ContentDispatchResult> results,
            CancellationToken cancellationToken,
            ClassroomTarget? pinned = null)
        {
            ArgumentNullException.ThrowIfNull(device);
            bool gateEntered = false;

            try
            {
                await _fleetContentGate
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);

                gateEntered = true;
                if (pinned!=null && (!ReferenceEquals(device,pinned.Row) ||
                    !await CurrentTargetAsync(pinned,cancellationToken).ConfigureAwait(false)))
                {
                    results.Add(new ContentDispatchResult { Device=device, Dispatched=false, Verified=false,
                        State="TARGET_CHANGED", Message="기기 연결 정보가 바뀌었습니다." });
                    return;
                }

                string deviceKey = pinned?.Id ?? (
                    !string.IsNullOrWhiteSpace(
                        device.AgentDeviceId)
                        ? device.AgentDeviceId
                        : device.AgentHost
                          ?? "unknown");

                string requestId =
                    $"{batchId}:{deviceKey}:{command}";

                string[] normalizedCandidates =
                    candidates?
                        .Where(packageName =>
                            !string.IsNullOrWhiteSpace(
                                packageName))
                        .Select(packageName =>
                            packageName.Trim())
                        .Distinct(
                            StringComparer.OrdinalIgnoreCase)
                        .ToArray()
                    ?? Array.Empty<string>();

                if (normalizedCandidates.Length == 0)
                {
                    results.Add(
                        new ContentDispatchResult
                        {
                            Device = device,
                            Dispatched = false,
                            Verified = false,
                            State = "NO_PACKAGE",
                            Message =
                                "콘텐츠 앱 패키지 후보가 없습니다."
                        });

                    return;
                }

                var launchPayload =
                    new Dictionary<string, object>(
                        payload ??
                        new Dictionary<string, object>(),
                        StringComparer.OrdinalIgnoreCase)
                    {
                        ["requestId"] = requestId,
                        ["command"] = command,
                        ["issuedAtMs"] =
                            DateTimeOffset.UtcNow
                                .ToUnixTimeMilliseconds()
                    };

                var commandPayload =
                    new Dictionary<string, object>(
                        payload ??
                        new Dictionary<string, object>(),
                        StringComparer.OrdinalIgnoreCase)
                    {
                        ["requestId"] = requestId,
                        ["command"] = command
                    };

                string originalDeviceId = pinned?.Id ?? device.AgentDeviceId;
                string originalHost = pinned?.Host ?? device.AgentHost;
                int originalPort = pinned?.Port ?? (device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080);
                long expectedEpoch =
                        Interlocked.Read(
                            ref device.AppCommandEpoch) +
                        1;

                /*
                 * 핵심 변경:
                 *
                 * 기존:
                 * launch 응답 완료
                 * → appCommand 전송
                 *
                 * 문제:
                 * 일부 Quest의 launch HTTP가 늦으면 6.5초 전체 제한이 먼저
                 * 끝나 appCommand가 Agent에 전혀 도착하지 않았습니다.
                 *
                 * 수정:
                 * launch와 appCommand 예약을 동시에 시작합니다.
                 * Agent는 appCommand를 0~16초 동안 로컬 재전송하므로,
                 * 앱이 아직 실행 중이어도 명령을 먼저 예약해도 안전합니다.
                 */
                Task<DeviceAppLaunchResult> launchTask =
                    LaunchCandidatesByAgentFastAsync(
                        device,
                        normalizedCandidates,
                        launchPayload,
                        cancellationToken,
                        pinned: pinned);

                _ = ObserveContentLaunchInBackgroundAsync(
                    device,
                    launchTask,
                    requestId);

                Task<(
                    AgentCommandReply Reply,
                    string PackageName)>
                    commandTask =
                        QueueContentCommandForCandidatesAsync(
                            device,
                            normalizedCandidates,
                            command,
                            commandPayload,
                            requestId,
                            cancellationToken,
                            pinned);

                (
                    AgentCommandReply commandReply,
                    string commandPackageName) =
                        await commandTask
                            .ConfigureAwait(false);

                if (pinned!=null && commandPackageName!=null &&
                    (!await CurrentTargetAsync(pinned,CancellationToken.None).ConfigureAwait(false) ||
                     Interlocked.Read(ref device.AppCommandEpoch)!=expectedEpoch))
                {
                    results.Add(new ContentDispatchResult
                    {
                        Device=device, Dispatched=false, Verified=false, State="DELIVERY_UNCERTAIN",
                        Message="명령을 보낸 후 대상이나 요청이 바뀌었습니다. 기기에서 수업 내용을 확인하세요."
                    });
                    return;
                }

                /*
                 * WPF 결과창은 Agent의 콘텐츠 재전송 예약 여부를 기준으로
                 * 즉시 반환합니다. launch 결과는 위 백그라운드 관찰자가
                 * 별도로 기록합니다.
                 */
                bool accepted =
                    commandReply?.IsAcceptedSuccess == true;

                bool deliveryUncertain =
                    commandReply?.IsDeliveryUncertain == true;

                bool dispatched = accepted;

                string state =
                    accepted
                        ? "RETRY_SEQUENCE_QUEUED"
                        : deliveryUncertain
                            ? "DELIVERY_UNCERTAIN"
                            : commandReply?.Error ??
                              commandReply?.State ??
                              "APP_COMMAND_REJECTED";

                string message =
                    accepted
                        ? "Agent가 0~16초 콘텐츠 재전송을 예약했습니다."
                        : deliveryUncertain
                            ? "응답이 없습니다. 기기에서 선택한 수업을 확인하세요."
                            : commandReply?.Message ??
                              "Agent가 콘텐츠 명령 예약을 거부했습니다.";

                Debug.WriteLine(
                    $"[ContentAgentQueue] " +
                    $"device={device.Name} " +
                    $"host={device.AgentHost}:" +
                    $"{(device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080)} " +
                    $"package={commandPackageName} " +
                    $"accepted={accepted} " +
                    $"deliveryUncertain={deliveryUncertain} " +
                    $"operationId={commandReply?.OperationId} " +
                    $"requestId={requestId}");

                results.Add(
                    new ContentDispatchResult
                    {
                        Device = device,
                        PackageName =
                            commandPackageName,
                        Dispatched =
                            dispatched,
                        Verified =
                            false,
                        Receipt =
                            accepted && originalHost != null && commandPackageName != null &&
                            AgentIdentity.IsValidDeviceId(
                                originalDeviceId) &&
                            Guid.TryParseExact(
                                commandReply?.OperationId,
                                "D",
                                out _)
                                ? new LaunchReceipt(
                                    device,
                                    originalDeviceId,
                                    originalHost,
                                    originalPort,
                                    expectedEpoch,
                                    commandPackageName,
                                    commandReply.OperationId,
                                    requestId,
                                    command)
                                : null,
                        State = state,
                        Message = message
                    });
            }
            catch (OperationCanceledException)
            {
                results.Add(
                    new ContentDispatchResult
                    {
                        Device = device,
                        Dispatched = false,
                        Verified = false,
                        State = "TIMEOUT",
                        Message =
                            "제한 시간 안에 Agent 콘텐츠 재전송 예약을 확인하지 못했습니다."
                    });
            }
            catch (Exception ex)
            {
                results.Add(
                    new ContentDispatchResult
                    {
                        Device = device,
                        Dispatched = false,
                        Verified = false,
                        State = "CLIENT_EXCEPTION",
                        Message =
                            $"{ex.GetType().Name}: " +
                            $"{ex.Message}"
                    });
            }
            finally
            {
                if (gateEntered)
                {
                    _fleetContentGate.Release();
                }
            }
        }

        /// <summary>
        /// 패키지 후보가 2개인 영어 앱도 설치된 후보 하나를 찾아
        /// appCommand 재전송 시퀀스를 예약합니다.
        ///
        /// AgentApi는 같은 requestId로 HTTP 확인 요청을 최대 2회 보내며,
        /// Agent는 중복 requestId를 하나의 operation으로 합칩니다.
        /// </summary>
        private async Task<(
            AgentCommandReply Reply,
            string PackageName)>
            QueueContentCommandForCandidatesAsync(
                Device device,
                IReadOnlyList<string> candidates,
                string command,
                Dictionary<string, object> payload,
                string requestId,
                CancellationToken cancellationToken,
                ClassroomTarget? pinned)
        {
            if (device == null ||
                string.IsNullOrWhiteSpace(
                    device.AgentHost))
            {
                return (
                    new AgentCommandReply
                    {
                        Ok = false,
                        Accepted = false,
                        Completed = false,
                        Retryable = false,
                        Error = "invalid_device",
                        Message =
                            "AgentHost가 없습니다."
                    },
                    null);
            }

            int port = pinned?.Port ?? (device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080);

            AgentCommandReply? lastReply = null;
            string? lastPackageName = null;

            foreach (string packageName
                     in candidates)
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                lastPackageName =
                    packageName;

                if (pinned!=null && (!ReferenceEquals(device,pinned.Row) ||
                    !await CurrentTargetAsync(pinned,cancellationToken).ConfigureAwait(false) || !pinned.MatchesRow()))
                    return (TargetChangedReply(),null);

                AgentCommandReply reply =
                    await AgentApi
                        .SendReliableAppCommandDetailedAsync(
                            host: pinned?.Host ?? device.AgentHost,
                            port: port,
                            packageName: packageName,
                            command: command,
                            args: payload,
                            requestId: requestId,
                            retryCount:
                                ContentCommandRetryCount,
                            retryIntervalMs:
                                ContentCommandRetryIntervalMs,
                            cancellationToken:
                                cancellationToken,
                            expectedDeviceId:
                                pinned?.Id ?? device.AgentDeviceId)
                        .ConfigureAwait(false);

                lastReply =
                    reply;

                Debug.WriteLine(
                    $"[ContentCandidateQueue] " +
                    $"device={device.Name} " +
                    $"host={device.AgentHost}:{port} " +
                    $"package={packageName} " +
                    $"accepted={reply?.IsAcceptedSuccess} " +
                    $"uncertain={reply?.IsDeliveryUncertain} " +
                    $"retryable={reply?.Retryable} " +
                    $"error={reply?.Error} " +
                    $"requestId={requestId}");

                if (reply?.IsAcceptedSuccess == true ||
                    reply?.IsDeliveryUncertain == true)
                {
                    return (
                        reply,
                        packageName);
                }

                // 다른 앱으로 넘어갈 수 있는 근거는 패키지 미설치뿐이다.
                if (!IsExplicitPackageUnavailable(reply))
                    break;
            }

            return (
                lastReply ??
                new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error = "no_candidate_accepted",
                    Message =
                        "설치된 콘텐츠 앱 후보를 찾지 못했습니다."
                },
                lastPackageName);
        }

        private async Task ObserveContentLaunchInBackgroundAsync(
            Device device,
            Task<DeviceAppLaunchResult> launchTask,
            string requestId)
        {
            try
            {
                DeviceAppLaunchResult launch =
                    await launchTask
                        .ConfigureAwait(false);

                Debug.WriteLine(
                    $"[ContentLaunchBackground] " +
                    $"device={device?.Name} " +
                    $"host={device?.AgentHost} " +
                    $"success={launch?.Success} " +
                    $"package={launch?.PackageName} " +
                    $"state={launch?.State} " +
                    $"message={launch?.Message} " +
                    $"requestId={requestId}");
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine(
                    $"[ContentLaunchBackground] cancelled. " +
                    $"device={device?.Name} " +
                    $"requestId={requestId}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[ContentLaunchBackground] error. " +
                    $"device={device?.Name} " +
                    $"requestId={requestId} " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 개별 창에서 await 및 취소가 가능한 종료 API입니다.
        /// DeviceWindow가 닫히면 전달된 CancellationToken으로 대기만 취소하고,
        /// Quest에 이미 접수된 0초/1초/2초 STOP 시퀀스는 계속 진행됩니다.
        /// </summary>
        public async Task<AgentCommandReply> StopDeviceAppAsync(
            Device device,
            CancellationToken cancellationToken = default,
            bool showErrorUi = false,
            ClassroomTarget? pinned = null)
        {
            if (pinned != null && (!ReferenceEquals(pinned.Row,device) ||
                !await CurrentTargetAsync(pinned,cancellationToken)))
                return TargetChangedReply();
            if (device == null ||
                string.IsNullOrWhiteSpace(device.AgentHost))
            {
                if (device != null)
                {
                    InvalidateRtspRecovery(
                        device,
                        "command:STOP");
                }

                var invalidReply = new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error = "invalid_device",
                    Message = "Agent 기기 정보가 없습니다."
                };

                if (showErrorUi)
                    ShowMsg(invalidReply.Message);

                return invalidReply;
            }

            if (device.HasIdentityConflict)
            {
                InvalidateRtspRecovery(
                    device,
                    "command:STOP");
                var conflictReply = new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error = "device_identity_mismatch",
                    Message = "DeviceId 충돌 상태에서는 종료 명령을 보내지 않습니다."
                };
                if (showErrorUi)
                    ShowMsg(conflictReply.Message);
                return conflictReply;
            }

            try
            {
                AgentCommandReply reply =
                    await StopDeviceUnifiedDetailedAsync(
                        device,
                        cancellationToken, pinned);

                if (reply == null)
                {
                    reply = new AgentCommandReply
                    {
                        Error = "no_response",
                        State = "NO_RESPONSE",
                        Message = "종료 요청의 응답을 확인할 수 없습니다."
                    };
                }

                bool deliveryUncertain =
                    reply.TimedOut == true ||
                    string.Equals(
                        reply.Error,
                        "timeout",
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(
                        reply.Error,
                        "network_error",
                        StringComparison.OrdinalIgnoreCase);

                if (reply.IsAcceptedSuccess == true ||
                    deliveryUncertain)
                {
                    // Agent 응답은 즉시 반환되지만 실제 STOP은
                    // Quest 내부에서 0초/1초/2초에 진행됩니다.
                    await Task.Delay(
                        FleetStopSettleDelayMs,
                        cancellationToken);

                    if (deliveryUncertain)
                    {
                        Debug.WriteLine(
                            $"[StopDeviceAppAsync] delivery uncertain. " +
                            $"device={device.Name} host={device.AgentHost} " +
                            $"error={reply.Error} message={reply.Message}");
                    }

                    return reply;
                }

                if (showErrorUi)
                {
                    ShowMsg(
                        $"{device.Name} 앱 종료 요청이 거부되었습니다.\n" +
                        $"상태: {reply.Error ?? "unknown_error"}\n" +
                        $"내용: {reply.Message ?? "Agent 응답을 확인하지 못했습니다."}");
                }

                return reply;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                // DeviceWindow 닫기 또는 사용자 취소입니다.
                // 예외 UI 없이 호출자에게 취소를 전달합니다.
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[StopDeviceAppAsync] device={device.Name} error={ex}");

                var failureReply = new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = true,
                    Error = "client_exception",
                    Message = $"{ex.GetType().Name}: {ex.Message}"
                };

                if (showErrorUi)
                {
                    ShowMsg(
                        $"{device.Name} 앱 종료 중 오류가 발생했습니다.\n" +
                        failureReply.Message);
                }

                return failureReply;
            }
        }

        /// <summary>
        /// 기존 호출부 호환용 async-void 래퍼입니다.
        /// DeviceWindow는 StopDeviceAppAsync를 직접 await합니다.
        /// </summary>
        public async void StopDeviceApp(
            Device device,
            Action? onCompleted = null)
        {
            try
            {
                await StopDeviceAppAsync(
                    device,
                    CancellationToken.None,
                    showErrorUi: true);
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine(
                    $"[StopDeviceApp] cancelled. device={device?.Name}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[StopDeviceApp] unhandled wrapper error: {ex}");

                ShowMsg(
                    $"{device?.Name ?? "기기"} 앱 종료 중 오류가 발생했습니다.\n" +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                try
                {
                    onCompleted?.Invoke();
                }
                catch (Exception callbackEx)
                {
                    Debug.WriteLine(
                        $"[StopDeviceApp] completion callback ignored: " +
                        $"{callbackEx.GetType().Name}: {callbackEx.Message}");
                }
            }
        }

        /// <summary>
        /// 개별/전체 종료가 같은 Agent API와 같은 0초/1초/2초 정책을
        /// 사용하도록 하는 공통 상세 경로입니다.
        /// </summary>
        private Task<AgentCommandReply> StopDeviceUnifiedDetailedAsync(
            Device device,
            CancellationToken cancellationToken = default,
            ClassroomTarget? pinned = null)
        {
            if (device != null)
            {
                InvalidateRtspRecovery(
                    device,
                    "command:STOP");
            }

            return SendStopDeviceUnifiedDetailedAsync(
                device,
                cancellationToken, pinned);
        }

        private Task<AgentCommandReply>
            SendStopDeviceUnifiedDetailedAsync(
                Device? device,
                CancellationToken cancellationToken,
                ClassroomTarget? pinned = null)
        {
            if (device == null ||
                string.IsNullOrWhiteSpace(
                    device.AgentHost))
            {
                return Task.FromResult(
                    new AgentCommandReply
                    {
                        Ok = false,
                        Accepted = false,
                        Completed = false,
                        Retryable = false,
                        Error = "invalid_device",
                        Message = "Agent 기기 정보가 없습니다."
                    });
            }

            if (device.HasIdentityConflict)
            {
                return Task.FromResult(
                    new AgentCommandReply
                    {
                        Ok = false,
                        Accepted = false,
                        Completed = false,
                        Retryable = false,
                        Error = "device_identity_mismatch",
                        Message =
                            "DeviceId 충돌 상태에서는 종료 명령을 보내지 않습니다."
                    });
            }

            if (pinned!=null && (!ReferenceEquals(device,pinned.Row) || !pinned.MatchesRow()))
                return Task.FromResult(TargetChangedReply());
            int port = pinned?.Port ?? (device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080);

            long stopEpoch31Z=Interlocked.Increment(ref device.AppCommandEpoch);
            string stopId31Z=pinned?.Id ?? device.AgentDeviceId;
            string stopHost31Z=pinned?.Host ?? device.AgentHost;
            Interlocked.Exchange(ref device.ContentStopTick31U, Environment.TickCount64);
            async Task<AgentCommandReply> ObserveStop31Z()
            {
                var reply=await AgentApi.StopAllStoryWingFastDetailedAsync(
                    host: stopHost31Z,
                    port: port,
                    goHome: false,
                    retryCount: 3,
                    retryIntervalMs: 1_000,
                    goHomeDelayMs: 0,
                    cancellationToken: cancellationToken,
                    expectedDeviceId: stopId31Z).ConfigureAwait(false);
                if (reply?.IsAcceptedSuccess==true)
                    QueueMenu31Z(device,stopEpoch31Z,stopId31Z,stopHost31Z,"stop",null);
                return reply!;
            }
            return ObserveStop31Z();
        }

        /// <summary>
        /// 기존 호출부 호환용 bool 래퍼입니다.
        /// 개별과 전체 모두 동일한 종료 시퀀스를 사용합니다.
        /// timeout은 요청이 이미 처리 중일 수 있으므로 확정 실패로 세지 않습니다.
        /// </summary>
        private async Task<bool> StopDeviceByBestMethodAsync(
            Device device,
            bool fastMode = true)
        {
            AgentCommandReply reply =
                await StopDeviceUnifiedDetailedAsync(
                    device,
                    CancellationToken.None);

            return
                reply?.IsAcceptedSuccess == true;
        }

        // 전체 기기 종료:
        // WPF는 Quest마다 HTTP 요청을 한 번만 보내고,
        // 각 Agent가 내부에서 0초/1초/2초에 현재 앱 STOP을 재전송합니다.
        private async void AllDeviceStopAppBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            ClearBoard31U();
            var scope = ClassroomTargets();
            if (scope == null || ClassroomCommandsBlocked || !ConfirmStop(scope)) return;
            IntegrationTestRuntime.TraceIsolation("source=AllDeviceStopAppBtn_Click action=stopAll");
            PlayClickSound();
            _fleetReport?.Close();
            this.IsEnabled = false;

            var sw = Stopwatch.StartNew();
            bool statusTimerWasEnabled =
                _statusCheckTimer?.IsEnabled == true;

            _fleetStopBusy=true;
            try
            {
                try
                {
                    _fleetLaunchCancelSource?.Cancel();
                }
                catch (ObjectDisposedException ex)
                {
                    Debug.WriteLine(ex);
                }

                _statusCheckTimer?.Stop();

                var uncertain =
                    new ConcurrentBag<string>();
                var failed =
                    new ConcurrentBag<string>();
                var agentDevices = scope.Select(t=>t.Row).ToList();

                if (agentDevices.Count == 0)
                {
                    ShowMsg("Agent로 연결된 기기가 없습니다.");
                    return;
                }

                await AgentFleetStopPolicy
                    .RunFencedAsync(
                        agentDevices,
                        devices =>
                            InvalidateRtspRecovery(
                                devices,
                                "command:STOP_ALL"),
                        async device =>
                        {
                            try
                            {
                                var target=scope.First(t=>ReferenceEquals(t.Row,device));
                                if (!await CurrentTargetAsync(target,CancellationToken.None).ConfigureAwait(false))
                                {
                                    failed.Add(device.Name+" (연결 정보 변경)");
                                    return;
                                }
                                AgentCommandReply reply =
                                    await SendStopDeviceUnifiedDetailedAsync(
                                        device,
                                        CancellationToken.None,
                                        pinned: target)
                                    .ConfigureAwait(false);

                                if (!await CurrentTargetAsync(target,CancellationToken.None).ConfigureAwait(false))
                                {
                                    uncertain.Add(target.Name+" (종료 요청 후 기기 정보 변경)");
                                    return;
                                }
                                if (reply?.IsAcceptedSuccess == true)
                                {
                                    return;
                                }

                                string detail =
                                    $"{device.Name} ({device.AgentHost}:" +
                                    $"{(device.AgentStatusPort > 0 ? device.AgentStatusPort : 18080)}) " +
                                    $"[{reply?.Error ?? "no_response"}] " +
                                    $"{reply?.Message ?? "Agent 응답 없음"}";

                                Debug.WriteLine(detail);
                                if (reply == null || reply.IsDeliveryUncertain ||
                                    AppDispatchPolicy.IsUnconfirmed(reply.Error))
                                {
                                    uncertain.Add(device.Name);
                                }
                                else
                                {
                                    failed.Add(device.Name);
                                }
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine(ex);
                                uncertain.Add(device.Name);
                            }
                        },
                        FleetStopConcurrency);

                await Task.Delay(FleetStopSettleDelayMs);

                sw.Stop();

                int accepted = agentDevices.Count - failed.Count - uncertain.Count;
                string details = string.Join("\n",
                    uncertain.Select(x => "[확인 필요] " + x)
                        .Concat(failed.Select(x => "[실패] " + x))
                        .OrderBy(x => x));

                // Restore polling and release the fleet command guard before opening the result.
                var presentation = Dispatcher.InvokeAsync(() =>
                {
                    if (!_isShuttingDown && IsVisible)
                        ShowStopResult31S(accepted,uncertain.Count,failed.Count,details);
                }, DispatcherPriority.Normal);
                _ = ObserveStopPresentationAsync(presentation.Task);
            }
            finally
            {
                if (statusTimerWasEnabled &&
                    !_isShuttingDown)
                {
                    _statusCheckTimer?.Start();
                }

                _fleetStopBusy=false;
                if(!_isShuttingDown)UpdateWall();
                this.IsEnabled = true;
            }
        }

        // ====================== 검색 오버레이 제어 ======================
        private DispatcherTimer _spinnerTimer;
        private double _spinnerAngle = 0;

        // Search always hands back to the mirror, including cancel, empty and error exits.
        private void ResetSearchToMirror()
        {
            _classroomReview?.Close();
            SecondaryTools.Visibility = Visibility.Visible;
            BtnMetaDevice_Click(BtnMetaDevice, new RoutedEventArgs());
            ClassToolbar.Visibility = Visibility.Visible;
            CinemaButton.Content = ButtonLabels31X.Simple;
        }

        private void ShowSearchOverlay(string statusText = "디바이스 탐색 중...")
        {
            _isScanning = true;
            ResetSearchToMirror();
            SupportPane.Visibility=Visibility.Collapsed;
            ClassToolbar.IsEnabled=false;
            SecondaryTools.IsEnabled=false;
            SearchStatusText.Text = statusText;
            SearchPercentText.Text = "0%";

            // RTSP VideoView Airspace 문제 해결: PanelMetaDevice를 숨겨서 VideoView가 오버레이 위에 표시되지 않도록 함
            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelMindStep.Visibility = Visibility.Collapsed;

            SearchOverlay.Visibility = Visibility.Visible;
            ClassroomStop.IsEnabled=false;
            BtnXrGarden.IsEnabled = false;
            BtnMetaDevice.IsEnabled = false;
            BtnXrExperience.IsEnabled = false;
            BtnXrCoding.IsEnabled = false;
            BtnXrEnglish.IsEnabled = false;
            BtnMindStep.IsEnabled = false;
            if (_spinnerTimer == null)
            {
                _spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                _spinnerTimer.Tick += (_, __) =>
                {
                    _spinnerAngle = (_spinnerAngle + 6) % 360;
                    SpinnerRotate.Angle = _spinnerAngle;
                };
            }
            _spinnerAngle = 0;
            _spinnerTimer.Start();
        }

        private void HideSearchOverlay()
        {
            _isScanning = false;
            _spinnerTimer?.Stop();
            SearchOverlay.Visibility = Visibility.Collapsed;

            ResetSearchToMirror();

            ClassToolbar.IsEnabled=true;
            SecondaryTools.IsEnabled=true;
            UpdateWall();
            BtnXrGarden.IsEnabled = true;
            BtnMetaDevice.IsEnabled = true;
            BtnXrExperience.IsEnabled = true;
            BtnXrCoding.IsEnabled = true;
            BtnXrEnglish.IsEnabled = true;
            BtnMindStep.IsEnabled = true;
            if (!_isShuttingDown) BtnMetaDevice.Focus();
        }

        private string DiscoverySummary(int found)
        {
            // HideSearchOverlay refreshes Wall from verified picture evidence first.
            int connected = Devices.Count(d => d.Wall.Connected);
            int receiving = Devices.Count(d => d.Wall.Video);
            int eligible = Devices.Count(d => ClassroomTarget.Eligible(d, Devices));
            int disconnected = Devices.Count - connected;
            int unverified = connected - eligible;
            string summary = $"이번 검색에서 {found}대 발견\n" +
                $"현재 등록 {Devices.Count}대 · 연결 {connected}대 · 표시 확인 {receiving}대\n" +
                $"앱 명령 가능 {eligible}대";
            if (disconnected + unverified > 0)
                summary += $"\n명령 제외 {disconnected + unverified}대  " +
                    $"(연결 확인 {disconnected}대 · 기기 ID 또는 주소 확인 {unverified}대)";
            if (eligible > ClassroomScopeText.CommandLimit) summary += $"\n한 번에 최대 {ClassroomScopeText.CommandLimit}대를 선택하세요.";
            return summary;
        }

        private void SearchCancelBtn_Click(object sender, RoutedEventArgs e)
        {
            _scanCancelSource?.Cancel();
        }

        private async void AgentSearchButton_Click(object sender, RoutedEventArgs e)
        {
            if (IntegrationTestRuntime.ReceiveIsolation)
            {
                IntegrationTestRuntime.TraceIsolation("source=AgentSearchButton_Click blocked=unscheduled-search");
                return;
            }
            PlayClickSound();

            // 기존 검색 취소
            _scanCancelSource?.Cancel();
            var scanCancelSource = new CancellationTokenSource();
            _scanCancelSource = scanCancelSource;

            ShowSearchOverlay("MultiQuest Agent 검색 준비 중...");
            bool discoveryGateAcquired = false;

            try
            {
                await _agentDiscoveryGate.WaitAsync(
                    scanCancelSource.Token);
                discoveryGateAcquired = true;
                if (scanCancelSource.IsCancellationRequested ||
                    !ReferenceEquals(
                        _scanCancelSource,
                        scanCancelSource))
                {
                    return;
                }

                AgentStatusResultRequestContext request =
                    BeginAgentStatusResultRequest(
                        startsDiscovery: true,
                        scanCancelSource.Token);
                RegisteredAgentTarget[] registeredTargets =
                    _agentNameRecoveryStore
                        .ExportDocument()
                        .Registrations
                        .Where(record =>
                            AgentIdentity.IsValidDeviceId(
                                record.DeviceId) &&
                            !string.IsNullOrWhiteSpace(
                                record.LastKnownIp))
                        .Select(record => new RegisteredAgentTarget
                        {
                            DeviceId = record.DeviceId,
                            Host = record.LastKnownIp!,
                            Port = 18080
                        })
                        .ToArray();
                SearchStatusText.Text = "MultiQuest Agent 검색 중...";
                var agents = await AgentMdnsDiscovery.DiscoverWithProgressAsync(
                    mdnsTimeoutMs: 3000,
                    directScanTimeoutMs: 2500,
                    reportProgress: percent =>
                    {
                        if (ReferenceEquals(_scanCancelSource, scanCancelSource) &&
                            IsAgentStatusResultRequestCurrent(request))
                        {
                            SearchStatusText.Text = "로컬 네트워크에서 Agent 확인 중...";
                            SearchPercentText.Text = $"{percent}%";
                        }
                    },
                    reportRegisteredProbeStarted: () =>
                    {
                        if (ReferenceEquals(_scanCancelSource, scanCancelSource) &&
                            IsAgentStatusResultRequestCurrent(request))
                        {
                            SearchStatusText.Text =
                                "남은 등록 기기를 확인하고 있습니다...";
                            SearchPercentText.Text = "확인 중";
                        }
                    },
                    cancellationToken: scanCancelSource.Token,
                    registeredTargets: registeredTargets);

                if (!ReferenceEquals(
                        _scanCancelSource,
                        scanCancelSource) ||
                    !IsAgentStatusResultRequestCurrent(
                        request))
                {
                    return;
                }

                if (agents.Count == 0)
                {
                    HideSearchOverlay();

                    MessageBox.Show(
                        DiscoverySummary(0) + "\n\n이번 검색에서 기기를 찾지 못했습니다.\n" +
                        "1. 헤드셋이 켜져 있는지 확인해 주세요.\n" +
                        "2. PC와 헤드셋의 Wi-Fi 연결을 확인해 주세요.\n" +
                        "3. 잠시 후 다시 검색해 주세요.",
                        "Agent 검색 실패",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var rtspAgents = new List<QuestAgentInfo>();
                var warnings = new List<string>();

                foreach (var agent in agents)
                {
                    if (string.IsNullOrWhiteSpace(agent.RtspUrl))
                        continue;

                    if (!TryGetRtspEndpoint(agent.RtspUrl, out var rtspHost, out var rtspPort))
                    {
                        warnings.Add($"{agent.Model} - RTSP URL 파싱 실패: {agent.RtspUrl}");
                        continue;
                    }

                    bool isStreaming =
                        string.Equals(agent.StreamState, "RUNNING", StringComparison.OrdinalIgnoreCase);

                    // RTSP 포트에 직접 TCP 접속하지 않습니다.
                    // stopped여도 RTSP URL이 있으면 일단 타일에 넣고 재생 시도
                    rtspAgents.Add(agent);

                    // RUNNING 상태가 아닐 때만 경고 표시
                    if (!isStreaming)
                    {
                        warnings.Add(
                            $"{agent.Model} / {rtspHost}:{rtspPort}\n" +
                            $"streamState={agent.StreamState}");
                    }
                }

                SearchStatusText.Text = "검색 결과 적용 중...";
                await _initialProfileTask.WaitAsync(scanCancelSource.Token);
                await EnsureRtspComponentsAsync().WaitAsync(scanCancelSource.Token);
                if (_isShuttingDown ||
                    !ReferenceEquals(
                        _scanCancelSource,
                        scanCancelSource) ||
                    !IsAgentStatusResultRequestCurrent(
                        request))
                {
                    return;
                }
                int activeStreamCount =
                    ApplyRtspAgentsToDeviceTiles(
                        agents,
                        request,
                        stopMissingAgents: false);

                if (rtspAgents.Count == 0)
                {
                    HideSearchOverlay();

                    MessageBox.Show(
                        DiscoverySummary(agents.Count) +
                        "\n\n새로 확인한 영상 주소가 없습니다. 헤드셋에서 화면 공유 상태를 확인하세요.",
                        "기기 검색 완료",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // Agent 검색 후 즉시 상태 업데이트
                UpdateStatus(null, null);

                HideSearchOverlay();

                MessageBox.Show(
                    DiscoverySummary(agents.Count) +
                    $"\n이번 검색에서 영상 표시를 준비한 기기 {activeStreamCount}대",
                    "기기 검색 완료",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (OperationCanceledException) when (scanCancelSource.IsCancellationRequested)
            {
                Debug.WriteLine("[Discovery] Manual search cancelled.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Discovery] Manual search failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                if (ReferenceEquals(
                        _scanCancelSource,
                        scanCancelSource))
                {
                    HideSearchOverlay();
                    MessageBox.Show(
                        "검색 중 문제가 발생했습니다.\n" +
                        "잠시 후 다시 검색해 주세요.",
                        "오류",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            finally
            {
                if (discoveryGateAcquired)
                    _agentDiscoveryGate.Release();

                if (ReferenceEquals(
                        _scanCancelSource,
                        scanCancelSource))
                {
                    if (_isScanning && !_isShuttingDown)
                        HideSearchOverlay();
                    _scanCancelSource = null;
                }

                scanCancelSource.Dispose();
            }
        }

        private static bool TryGetRtspEndpoint(string rtspUrl, out string host, out int port)
        {
            return AgentRtspEndpointPolicy.TryParse(
                rtspUrl,
                out host,
                out port);
        }

        private int ApplyRtspAgentsToDeviceTiles(
            IReadOnlyList<QuestAgentInfo> agents,
            AgentStatusResultRequestContext request,
            bool stopMissingAgents = false)
        {
            if (agents == null ||
                agents.Count == 0 ||
                request == null ||
                !IsAgentStatusResultRequestCurrent(
                    request))
                return 0;

            bool isManualSearch = !request.NetworkGeneration.HasValue;
            if (IntegrationTestRuntime.ReceiveIsolation)
                IntegrationTestRuntime.TraceIsolation($"apply sequence={request.StatusSequence} manual={isManualSearch} network={request.NetworkGeneration}");
            var activeAgentHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var newRtspAgents =
                new List<RtspStaggeredStartRequest>();
            int activeStreamCount = 0;
            var conflictingDeviceIds = agents
                .Where(x =>
                    AgentIdentity.IsValidDeviceId(
                        x?.DeviceId))
                .GroupBy(
                    x => x.DeviceId.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .Where(group =>
                    group.Select(DiscoveryEndpoint)
                        .Distinct(
                            StringComparer.OrdinalIgnoreCase)
                        .Count() > 1)
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var agent in agents)
            {
                lock (_rtspHealthLock)
                {
                    string host = NormalizeAgentHost(agent);
                    if (string.IsNullOrWhiteSpace(host))
                        continue;

                    if (!IntegrationTestRuntime.MatchesTarget(host, agent.StatusPort, agent.DeviceId))
                    {
                        IntegrationTestRuntime.TraceIsolation($"rejected=target-mismatch port={agent.StatusPort} sequence={request.StatusSequence}");
                        continue;
                    }
                    bool conflict = conflictingDeviceIds.Contains(agent.DeviceId?.Trim() ?? string.Empty);
                    if (!_receiveGuard.CanDiscover(agent.DeviceId, request.StatusSequence, isManualSearch, conflict))
                        continue;
                    if (conflict)
                    {
                        Device conflicting =
                            Devices.FirstOrDefault(device =>
                                string.Equals(
                                    device.AgentDeviceId,
                                    agent.DeviceId,
                                    StringComparison.OrdinalIgnoreCase));
                        bool isNew = conflicting == null;
                        if (isNew && !Hf31T.CanAdd(Devices.Count)) continue;
                        conflicting ??= new Device
                        {
                            AgentDeviceId =
                                agent.DeviceId,
                            Ip = host,
                            Status = "Failed",
                            Name =
                                $"ID 충돌 {agent.DeviceId}"
                        };

                        if (!TryAcceptAgentStatusResult(
                                request,
                                conflicting))
                        {
                            continue;
                        }

                        if (isNew)
                            Devices.Add(conflicting);

                        activeAgentHosts.Add(host);
                        conflicting.IdentityConflictMessage =
                            $"동일 DeviceId가 여러 주소에서 발견됨: " +
                            $"{agent.DeviceId}";
                        conflicting.AgentHost = null;
                        InvalidateRtspRecovery(
                            conflicting,
                            "identity:discovery-conflict");
                        try { conflicting.Rtsp?.Stop(); } catch { }
                        continue;
                    }

                    Device device = FindDeviceByAgentInfo(agent, out bool collision);
                    if (collision)
                        continue;
                    bool isNewDevice = device == null;
                    if (isNewDevice && !Hf31T.CanAdd(Devices.Count)) continue;
                    device ??= new Device
                    {
                        Serial = AgentIdentity.IsTrustedSerial(
                                agent.Serial)
                            ? agent.Serial.Trim()
                            : null,
                        Ip = host,
                        Status = "AgentOnly",
                        Name = !string.IsNullOrWhiteSpace(agent.Model) ? agent.Model : host
                    };

                    if (!TryAcceptAgentStatusResult(
                            request,
                            device))
                    {
                        continue;
                    }

                    if (!TryApplyAgentIdentityStatus(
                            device,
                            agent,
                            host,
                            "DISCOVERY"))
                    {
                        device.IdentityConflictMessage =
                            device.IdentityConflictMessage ??
                            "기기 식별 충돌로 상태 적용을 건너뜁니다.";
                        InvalidateRtspRecovery(
                            device,
                            "identity:discovery-rejected");
                        continue;
                    }

                    bool wasBlocked = _receiveGuard.IsBlocked(device.AgentDeviceId);
                    if (!IsAgentStatusResultRequestCurrent(request) ||
                        !_receiveGuard.AcceptIdentity(device.AgentDeviceId, agent.DeviceId, request.StatusSequence, isManualSearch))
                        continue;
                    if (wasBlocked)
                        IntegrationTestRuntime.TraceIsolation($"unblock=validated-search device={device.AgentDeviceId} sequence={request.StatusSequence}");

                    if (isNewDevice)
                        Devices.Add(device);
                    activeAgentHosts.Add(host);

                if (!string.IsNullOrWhiteSpace(agent.Serial) &&
                    AgentIdentity.IsTrustedSerial(agent.Serial))
                {
                    device.Serial = agent.Serial;
                }
                device.ApplyBatteryStatus(agent);
                if (!string.IsNullOrWhiteSpace(
                        agent.StreamState))
                {
                    device.StreamState = agent.StreamState;
                    if (string.Equals(
                            agent.StreamState,
                            "STOPPED",
                            StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(
                            agent.StreamState,
                            "STOPPING",
                            StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(
                            agent.StreamState,
                            "IDLE",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        InvalidateRtspRecovery(
                            device,
                            $"stream:discovery:{agent.StreamState}");
                        try { device.Rtsp?.Stop(); } catch { }
                    }
                }

                // 시리얼이 없으면 Agent에서 가져오기
                if (string.IsNullOrEmpty(device.Serial) && !string.IsNullOrEmpty(agent.Serial))
                {
                    device.Serial = agent.Serial;
                }

                ApplyResolvedAgentName(agent, device);

                if (string.IsNullOrWhiteSpace(agent.RtspUrl) ||
                    !TryGetRtspEndpoint(
                        agent.RtspUrl,
                        out _,
                        out _))
                {
                    continue;
                }

                device.RtspUrl = agent.RtspUrl;

                if (IntegrationTestRuntime.UsesProductTile &&
                    (!agent.IntegrationVideoEnabled ||
                     !IntegrationTestRuntime.IsVideoTarget(
                         agent.Host,
                         agent.StatusPort)))
                {
                    continue;
                }

                bool needNewTile =
                    device.Rtsp == null;
                bool urlChanged =
                    device.Rtsp != null &&
                    !string.Equals(
                        device.Rtsp.Agent.RtspUrl,
                        agent.RtspUrl,
                        StringComparison.OrdinalIgnoreCase);

                if (needNewTile)
                {
                    try { device.Rtsp?.Dispose(); } catch { }

                    var rtsp =
                        CreateRtspTile(
                            agent);
                    AssignRtspTile(
                        device,
                        rtsp);
                    newRtspAgents.Add(
                        new RtspStaggeredStartRequest
                        {
                            Agent = agent,
                            Device = device,
                            Player = rtsp,
                            StatusRequest = request,
                            RecoveryEpoch =
                                _rtspRecoveryEpochs.Capture(
                                    device)
                        });
                }
                else if (urlChanged ||
                         device.Rtsp?.PlayerSessionGeneration == 0)
                {
                    device.Rtsp!
                        .UpdateAgent(agent);
                    newRtspAgents.Add(
                        new RtspStaggeredStartRequest
                        {
                            Agent = agent,
                            Device = device,
                            Player = device.Rtsp!,
                            StatusRequest = request,
                            RecoveryEpoch =
                                _rtspRecoveryEpochs.Capture(
                                    device)
                        });
                }

                activeStreamCount++;
                }
            }

            // 타일을 200ms 간격으로 순차 시작 (20대 동시 IDR/DESCRIBE burst 방지)
            if (newRtspAgents.Count > 0)
            {
                _ = StartRtspTilesStaggeredAsync(
                    newRtspAgents,
                    activeStreamCount);
            }

            if (stopMissingAgents)
            {
                IReadOnlyList<string> hostsToStop =
                    AgentDiscoveryRetentionPolicy
                        .SelectTilesToStop(
                            Devices
                                .Select(
                                    device =>
                                        device.AgentHost)
                                .Where(
                                    host =>
                                        !string.IsNullOrWhiteSpace(
                                            host))
                                .Cast<string>(),
                            activeAgentHosts,
                            stopMissingAgents: true);
                foreach (string host in hostsToStop)
                {
                    Device? device =
                        Devices.FirstOrDefault(
                            candidate =>
                                string.Equals(
                                    candidate.AgentHost,
                                    host,
                                    StringComparison.OrdinalIgnoreCase));
                    if (device != null)
                    {
                        InvalidateRtspRecovery(
                            device,
                            "network:discovery-missing");
                        try { device.Rtsp?.Stop(); } catch { }
                    }
                }
            }

            return activeStreamCount;
        }

        private RtspTileViewModel CreateRtspTile(
            QuestAgentInfo agent)
        {
            return new RtspTileViewModel(
                _rtspLibVlc,
                agent,
                _rtspQualityManager,
                disableHardwareDecoding:
                    IntegrationTestRuntime.IsEnabled &&
                    !IntegrationTestRuntime.UsesProductTile,
                profile: _operationProfile,
                snapshotDirectory:
                    IntegrationTestRuntime.IsEnabled
                        ? Path.Combine(
                            IntegrationTestRuntime.DataRoot,
                            "Video",
                            "Snapshots",
                            agent.DeviceId)
                        : null);
        }

        private void AssignRtspTile(
            Device device,
            RtspTileViewModel tile)
        {
            device.Rtsp = tile;
            tile.FrozenDetected += OnRtspFrozen;
            _ = Dispatcher.InvokeAsync(
                () =>
                {
                    if (!ReferenceEquals(
                            device.Rtsp,
                            tile))
                        return;
                    EnsureRtspVideoViewAttachment(
                        device);
                },
                DispatcherPriority.Background);
        }

        private async Task StartRtspTilesStaggeredAsync(
            IReadOnlyList<RtspStaggeredStartRequest> requests,
            int activeStreamCount)
        {
            int delayMs = 0;
            var pendingStarts = new List<Task>();

            foreach (RtspStaggeredStartRequest request in requests)
            {
                QuestAgentInfo agent = request.Agent;
                Device device = request.Device;
                if (device.Rtsp == null ||
                    !ReferenceEquals(
                        device.Rtsp,
                        request.Player) ||
                    !string.Equals(
                        agent.StreamState,
                        "RUNNING",
                        StringComparison.OrdinalIgnoreCase))
                {
                    delayMs += 200;
                    continue;
                }

                int capturedDelay = delayMs;
                Device capturedDevice = request.Device;
                RtspTileViewModel capturedPlayer = request.Player;
                int capturedStreamCount = activeStreamCount;
                long capturedStatusSequence =
                    request.StatusRequest.StatusSequence;
                DateTimeOffset capturedRegisteredAtUtc =
                    device.RegisteredAtUtc;
                QuestAgentInfo? capturedStatus =
                    device.LastAgentStatus;
                var recoveryTarget =
                    new AgentRtspRecoveryTarget(
                        device.AgentDeviceId,
                        device.AgentHost ??
                        GetHostOnly(device.Ip) ??
                        string.Empty,
                        device.AgentStatusPort > 0
                            ? device.AgentStatusPort
                            : 18080,
                        device.RtspUrl,
                        capturedPlayer
                            .PlayerSessionGeneration,
                        capturedStatus?
                            .ManagementNetworkRevision);
                CancellationTokenSource
                    staggeredCancellation =
                        CancellationTokenSource
                            .CreateLinkedTokenSource(
                                _recoveryLifetimeCts.Token,
                                request.StatusRequest
                                    .CancellationToken);
                bool registered;
                lock (_rtspHealthLock)
                {
                    registered =
                        IsAgentStatusResultRequestCurrent(
                            request.StatusRequest) &&
                        Interlocked.Read(
                            ref capturedDevice
                                .LastAgentStatusSequence) ==
                            capturedStatusSequence &&
                        _rtspRecoveryEpochs
                            .TryRegisterStaggeredStart(
                                capturedDevice,
                                staggeredCancellation,
                                request.RecoveryEpoch);
                }
                if (!registered)
                {
                    staggeredCancellation.Dispose();
                    delayMs += 200;
                    continue;
                }

                var expected =
                    new AgentRtspStaggeredStartTarget(
                        capturedStatusSequence,
                        request.RecoveryEpoch,
                        capturedRegisteredAtUtc,
                        recoveryTarget);

                pendingStarts.Add(
                    StartRtspTileAfterDelayAsync(
                        expected,
                        capturedDevice,
                        capturedPlayer,
                        capturedDelay,
                        capturedStreamCount,
                        staggeredCancellation,
                        request.StatusRequest));
                delayMs += 200;
            }

            if (pendingStarts.Count > 0)
            {
                await Task.WhenAll(pendingStarts);
            }
        }

        private async Task StartRtspTileAfterDelayAsync(
            AgentRtspStaggeredStartTarget expected,
            Device device,
            RtspTileViewModel player,
            int delayMs,
            int activeStreamCount,
            CancellationTokenSource cancellation,
            AgentStatusResultRequestContext statusRequest)
        {
            try
            {
                await Task.Delay(
                    delayMs,
                    cancellation.Token);
                await Dispatcher.InvokeAsync(
                    () =>
                    {
                        lock (_rtspHealthLock)
                        {
                            try
                            {
                                _rtspRecoveryEpochs
                                    .TryRunStaggeredStart(
                                        device,
                                        cancellation,
                                        expected
                                            .RecoveryEpoch,
                                        () =>
                                        {
                                            QuestAgentInfo?
                                                status =
                                                    device
                                                        .LastAgentStatus;
                                            string currentHost =
                                                device.AgentHost ??
                                                GetHostOnly(
                                                    device.Ip) ??
                                                string.Empty;
                                            int currentPort =
                                                device
                                                    .AgentStatusPort >
                                                0
                                                    ? device
                                                        .AgentStatusPort
                                                    : 18080;
                                            var currentTarget =
                                                new AgentRtspRecoveryTarget(
                                                    device
                                                        .AgentDeviceId,
                                                    currentHost,
                                                    currentPort,
                                                    device.RtspUrl,
                                                    device.Rtsp?
                                                        .PlayerSessionGeneration ??
                                                        0,
                                                    status?
                                                        .ManagementNetworkRevision);
                                            bool statusEvidenceCurrent =
                                                RtspQualityProductionFeedPolicy
                                                    .IsStatusEvidenceCurrent(
                                                        status,
                                                        device
                                                            .ConnectionDiagnostic
                                                            .Snapshot,
                                                        DateTimeOffset
                                                            .UtcNow);
                                            bool initialStart =
                                                player.PlayerSessionGeneration == 0;
                                            return IsAgentStatusResultRequestCurrent(
                                                       statusRequest) &&
                                                Devices.Any(
                                                    candidate =>
                                                        ReferenceEquals(
                                                            candidate,
                                                            device)) &&
                                                !device
                                                    .HasIdentityNotice &&
                                                !_rtspMirroringControl
                                                    .IsControlActive(
                                                        GetDeviceOperationKey(
                                                            device)) &&
                                                ReferenceEquals(
                                                    device.Rtsp,
                                                    player) &&
                                                AgentRtspRecoveryPolicy
                                                    .IsStaggeredStartCurrent(
                                                        expected,
                                                        Interlocked.Read(
                                                            ref device
                                                                .LastAgentStatusSequence),
                                                        _rtspRecoveryEpochs
                                                            .Capture(
                                                                device),
                                                        device
                                                            .RegisteredAtUtc,
                                                        currentTarget,
                                                        status?
                                                            .StreamState ??
                                                        device
                                                            .StreamState,
                                                        status?
                                                            .ManagementNetworkAvailable,
                                                        status?
                                                            .ManagementIpv4,
                                                        statusCurrent:
                                                            statusEvidenceCurrent,
                                                        manualStop:
                                                            status != null &&
                                                            ConnectionDiagnosticPolicy
                                                                .IsManualStop(
                                                                    status),
                                                        initialStart:
                                                            initialStart);
                                        },
                                        () =>
                                        {
                                            bool waiting =
                                                device.MirrorGuard.Waiting();
                                            bool blockedResume =
                                                device.MirrorGuard.NeedsResume() &&
                                                !device.CanAutoRetry;
                                            if (ParkedJoinRequested &&
                                                player.PlayerSessionGeneration == 0)
                                                return;
                                            if (waiting || blockedResume) return;
                                            EnsureRtspVideoViewAttachment(device);
                                            device.Rtsp?
                                                .Start(
                                                    activeStreamCount);
                                            Debug.WriteLine(
                                                $"[RTSP] Staggered start: {device.Name} delay={delayMs}ms");
                                        });
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine(
                                    $"[RTSP] Staggered start failed: {device.Name} {ex.Message}");
                            }
                        }
                    },
                    // Allow DataTemplate construction, layout and the video HWND to attach first.
                    DispatcherPriority.Background,
                    cancellation.Token);
            }
            catch (OperationCanceledException)
                when (cancellation.IsCancellationRequested)
            {
            }
            finally
            {
                _rtspRecoveryEpochs.ReleaseStaggeredStart(
                    device,
                    cancellation);
                cancellation.Dispose();
            }
        }

        private Device? FindDeviceByAgentHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return null;

            return Devices.FirstOrDefault(d =>
                string.Equals(GetHostOnly(d.Ip), host, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.AgentHost, host, StringComparison.OrdinalIgnoreCase));
        }

        private static string DiscoveryEndpoint(QuestAgentInfo agent) =>
            $"{NormalizeAgentHost(agent)}:{(agent.StatusPort > 0 ? agent.StatusPort : 18080)}";

        private Device? FindDeviceByAgentInfo(QuestAgentInfo agent, out bool collision)
        {
            collision = false;
            if (agent == null) return null;

            var snapshots = Devices
                .Select((device, index) =>
                    new AgentIdentitySnapshot
                    {
                        Key = index.ToString(),
                        DeviceId = device.AgentDeviceId,
                        Serial = device.Serial,
                        Host = device.AgentHost ?? device.Ip,
                        AllowTemporaryHostPromotion =
                            device.IsIdentityPending
                    })
                .ToArray();

            AgentIdentityMatch match = AgentIdentity.FindMatch(
                snapshots,
                new AgentIdentitySnapshot
                {
                    DeviceId = agent.DeviceId,
                    Serial = agent.Serial,
                    Host = NormalizeAgentHost(agent)
                });

            if (match.Kind == AgentIdentityMatchKind.Collision)
            {
                collision = true;
                Debug.WriteLine(
                    $"[IdentityConflict] discovery: {match.Message} " +
                    $"host={NormalizeAgentHost(agent)}");
                return null;
            }

            if (match.Snapshot?.Key != null &&
                int.TryParse(
                    match.Snapshot.Key,
                    out int index) &&
                index >= 0 &&
                index < Devices.Count)
            {
                return Devices[index];
            }

            return null;
        }

        private Device? ResolveDeviceForStatus(
            Device queriedDevice,
            string queriedHost,
            QuestAgentInfo status,
            bool recordNotices = true)
        {
            var snapshots = Devices
                .Select((device, index) =>
                    new AgentIdentitySnapshot
                    {
                        Key = index.ToString(),
                        DeviceId = device.AgentDeviceId,
                        Serial = device.Serial,
                        Host = device.AgentHost ?? device.Ip,
                        AllowTemporaryHostPromotion =
                            device.IsIdentityPending
                    })
                .ToArray();

            AgentIdentityMatch match = AgentIdentity.FindMatch(
                snapshots,
                new AgentIdentitySnapshot
                {
                    DeviceId = status.DeviceId,
                    Serial = status.Serial,
                    Host = queriedHost
                });

            if (match.Kind == AgentIdentityMatchKind.Collision)
            {
                if (recordNotices)
                {
                    queriedDevice.IdentityConflictMessage =
                        match.Message;
                }
                return null;
            }

            Device? resolved = null;
            if (match.Snapshot?.Key != null &&
                int.TryParse(
                    match.Snapshot.Key,
                    out int index) &&
                index >= 0 &&
                index < Devices.Count)
            {
                resolved = Devices[index];
            }

            if (resolved != null)
            {
                if (!ReferenceEquals(resolved, queriedDevice) &&
                    AgentIdentity.IsValidDeviceId(
                        queriedDevice.AgentDeviceId) &&
                    AgentIdentity.IsValidDeviceId(status.DeviceId) &&
                    !string.Equals(
                        queriedDevice.AgentDeviceId,
                        status.DeviceId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    if (recordNotices)
                    {
                        queriedDevice.IdentityConflictMessage =
                            $"주소 {queriedHost}에서 다른 DeviceId " +
                            $"{status.DeviceId} 응답";
                    }
                    Debug.WriteLine(
                        $"[Identity] late/swapped response ignored for " +
                        $"{queriedDevice.Name}; target={status.DeviceId}");
                }

                return resolved;
            }

            if (!AgentIdentity.IsValidDeviceId(status.DeviceId))
            {
                if (recordNotices)
                {
                    queriedDevice.IdentityPendingMessage =
                        $"고유 ID 확인 대기: " +
                        $"{status.DeviceIdReason ?? status.DeviceIdState}";
                }
                return AgentIdentity.IsValidDeviceId(
                    queriedDevice.AgentDeviceId)
                    ? null
                    : queriedDevice;
            }

            if (AgentIdentity.IsValidDeviceId(
                    queriedDevice.AgentDeviceId) &&
                !string.Equals(
                    queriedDevice.AgentDeviceId,
                    status.DeviceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                if (recordNotices)
                {
                    queriedDevice.IdentityConflictMessage =
                        $"기존 {queriedDevice.AgentDeviceId}와 응답 " +
                        $"{status.DeviceId} 불일치";
                }
                return null;
            }

            return queriedDevice;
        }

        private bool TryApplyAgentIdentityStatus(
            Device device,
            QuestAgentInfo status,
            string queriedHost,
            string source)
        {
            if (device == null || status == null)
                return false;

            string previousDeviceId =
                device.AgentDeviceId;
            string previousHost =
                device.AgentHost;
            int previousPort =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            QuestAgentInfo? previousStatus =
                device.LastAgentStatus;
            int queriedPort =
                status.StatusPort > 0
                    ? status.StatusPort
                    : previousPort;

            if (!AgentIdentity.IsValidDeviceId(status.DeviceId))
            {
                if (AgentIdentity.IsValidDeviceId(
                        previousDeviceId))
                {
                    device.IdentityPendingMessage =
                        $"고유 ID 확인 대기: " +
                        $"{status.DeviceIdReason ?? status.DeviceIdState}";
                    return false;
                }

                if (!string.Equals(
                        previousHost,
                        queriedHost,
                        StringComparison.OrdinalIgnoreCase) ||
                    previousPort != queriedPort)
                {
                    InvalidateRtspRecovery(
                        device,
                        "network:endpoint-changed");
                }

                device.IdentityConflictMessage = null;
                device.IdentityPendingMessage =
                    $"고유 ID 확인 대기: " +
                    $"{status.DeviceIdReason ?? status.DeviceIdState}";
                device.AgentHost = queriedHost;
                device.Ip = queriedHost;
                if (status.StatusPort > 0)
                    device.AgentStatusPort = status.StatusPort;
                return true;
            }

            if (AgentIdentity.IsValidDeviceId(
                    previousDeviceId) &&
                !string.Equals(
                    previousDeviceId,
                    status.DeviceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                device.IdentityConflictMessage =
                    $"기존 {previousDeviceId}와 응답 " +
                    $"{status.DeviceId} 불일치";
                return false;
            }

            bool identityChanged =
                !AgentIdentity.IsValidDeviceId(
                    previousDeviceId) ||
                !string.Equals(
                    previousDeviceId,
                    status.DeviceId,
                    StringComparison.OrdinalIgnoreCase);
            bool networkChanged =
                !string.Equals(
                    previousHost,
                    queriedHost,
                    StringComparison.OrdinalIgnoreCase) ||
                previousPort != queriedPort ||
                previousStatus?.ManagementNetworkRevision !=
                    status.ManagementNetworkRevision ||
                previousStatus?.ManagementNetworkAvailable !=
                    status.ManagementNetworkAvailable ||
                !string.Equals(
                    previousStatus?.ManagementIpv4,
                    status.ManagementIpv4,
                    StringComparison.OrdinalIgnoreCase);
            if (identityChanged || networkChanged)
            {
                InvalidateRtspRecovery(
                    device,
                    identityChanged
                        ? "identity:changed"
                        : "network:changed");
            }

            device.AgentDeviceId = status.DeviceId.Trim();
            device.IdentityConflictMessage = null;
            device.IdentityPendingMessage = null;
            device.AgentHost = queriedHost;
            if (!string.IsNullOrWhiteSpace(queriedHost))
                device.Ip = queriedHost;
            if (status.StatusPort > 0)
                device.AgentStatusPort = status.StatusPort;
            device.ObservePowerPoll(
                status);
            device.LastAgentStatus = status;

            _agentNameRecoveryStore.ObserveConnection(
                device.AgentDeviceId,
                status.Serial,
                queriedHost,
                DateTime.UtcNow);

            Debug.WriteLine(
                $"[Identity] accepted. source={source} " +
                $"device={device.Name} id={device.AgentDeviceId} " +
                $"host={queriedHost}");
            return true;
        }

        internal bool ApplyAgentIdentityStatusFromDeviceWindow(
            Device queriedDevice,
            QuestAgentInfo status,
            long sequence,
            string queriedHost,
            long expectedRecoveryEpoch)
        {
            if (queriedDevice == null || status == null)
                return false;

            lock (_rtspHealthLock)
            {
                if (!_rtspRecoveryEpochs
                        .TryAcceptStatusSequence(
                            queriedDevice,
                            expectedRecoveryEpoch,
                            sequence))
                {
                    return false;
                }

                Device resolved =
                    ResolveDeviceForStatus(
                        queriedDevice,
                        queriedHost,
                        status);
                if (!ReferenceEquals(resolved, queriedDevice) ||
                    !TryApplyAgentIdentityStatus(
                        queriedDevice,
                        status,
                        queriedHost,
                        "DEVICE_WINDOW"))
                {
                    return false;
                }

                queriedDevice.LastAgentStatus = status;
                ApplyResolvedAgentName(status, queriedDevice);
                return true;
            }
        }

        private bool CanAcceptAgentStatusResult(
            AgentStatusResultRequestContext request,
            Device device,
            long statusSequence = -1)
        {
            if (request == null ||
                device == null ||
                !IsAgentStatusResultRequestCurrent(
                    request))
            {
                return false;
            }

            long sequence =
                statusSequence >= 0
                    ? statusSequence
                    : request.StatusSequence;
            long expectedEpoch =
                request.GetExpectedRecoveryEpoch(device);
            return AgentRtspRecoveryPolicy
                    .IsRequestContextCurrent(
                        expectedEpoch,
                        _rtspRecoveryEpochs
                            .Capture(device),
                        request.DiscoveryGeneration,
                        Interlocked.Read(
                            ref _agentDiscoveryGeneration),
                        request.CancellationToken
                            .IsCancellationRequested) &&
                Interlocked.Read(
                    ref device.LastAgentStatusSequence) <
                sequence;
        }

        private bool TryAcceptAgentStatusResult(
            AgentStatusResultRequestContext request,
            params Device?[] devices)
        {
            if (request == null || devices == null)
                return false;

            lock (_rtspHealthLock)
            {
                Device[] uniqueDevices =
                    devices
                        .Where(device => device != null)
                        .Distinct()
                        .Cast<Device>()
                        .ToArray();
                if (uniqueDevices.Length == 0 ||
                    !IsAgentStatusResultRequestCurrent(
                        request))
                {
                    return false;
                }

                foreach (Device device in uniqueDevices)
                {
                    if (!CanAcceptAgentStatusResult(
                            request,
                            device))
                    {
                        return false;
                    }
                }

                foreach (Device device in uniqueDevices)
                {
                    if (!_rtspRecoveryEpochs
                            .TryAcceptStatusSequence(
                                device,
                                request
                                    .GetExpectedRecoveryEpoch(
                                        device),
                                request.StatusSequence))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private bool IsAgentStatusResultRequestCurrent(
            AgentStatusResultRequestContext request)
        {
            if (request == null ||
                _isShuttingDown ||
                request.CancellationToken
                    .IsCancellationRequested ||
                request.DiscoveryGeneration !=
                    Interlocked.Read(
                        ref _agentDiscoveryGeneration))
            {
                return false;
            }

            return !request.NetworkGeneration.HasValue ||
                request.NetworkGeneration.Value ==
                    Volatile.Read(
                        ref _automaticDiscoveryNetworkGeneration);
        }

        private AgentStatusResultRequestContext
            BeginAgentStatusResultRequest(
                bool startsDiscovery,
                CancellationToken cancellationToken,
                int? networkGeneration = null)
        {
            lock (_rtspHealthLock)
            {
                if (startsDiscovery)
                {
                    Interlocked.Increment(
                        ref _agentDiscoveryGeneration);
                }

                var recoveryEpochs =
                    new Dictionary<Device, long>(
                        ReferenceEqualityComparer.Instance);
                foreach (Device device in Devices)
                {
                    recoveryEpochs[device] =
                        _rtspRecoveryEpochs.Capture(
                            device);
                }

                return new AgentStatusResultRequestContext
                {
                    StatusSequence =
                        Interlocked.Increment(
                            ref _agentStatusRequestSequence),
                    DiscoveryGeneration =
                        Interlocked.Read(
                            ref _agentDiscoveryGeneration),
                    NetworkGeneration =
                        networkGeneration,
                    CancellationToken =
                        cancellationToken,
                    RecoveryEpochs =
                        recoveryEpochs
                };
            }
        }

        private AgentStatusResultRequestContext?
            WithNextAgentStatusSequence(
                AgentStatusResultRequestContext request)
        {
            if (request == null)
                return null;

            lock (_rtspHealthLock)
            {
                if (!IsAgentStatusResultRequestCurrent(
                        request))
                {
                    return null;
                }

                return new AgentStatusResultRequestContext
                {
                    StatusSequence =
                        Interlocked.Increment(
                            ref _agentStatusRequestSequence),
                    DiscoveryGeneration =
                        request.DiscoveryGeneration,
                    NetworkGeneration =
                        request.NetworkGeneration,
                    CancellationToken =
                        request.CancellationToken,
                    RecoveryEpochs =
                        request.RecoveryEpochs
                };
            }
        }

        internal long BeginAgentStatusRequest(
            Device device,
            out long recoveryEpoch)
        {
            ArgumentNullException.ThrowIfNull(device);

            lock (_rtspHealthLock)
            {
                recoveryEpoch =
                    _rtspRecoveryEpochs.Capture(
                        device);
                return Interlocked.Increment(
                    ref _agentStatusRequestSequence);
            }
        }

        internal bool TryAcceptAgentStatusSequence(
            Device device,
            long sequence,
            long expectedRecoveryEpoch)
        {
            if (device == null)
                return false;

            lock (_rtspHealthLock)
            {
                return _rtspRecoveryEpochs
                    .TryAcceptStatusSequence(
                        device,
                        expectedRecoveryEpoch,
                        sequence);
            }
        }

        private static bool IsAgentStatusEndpointCurrent(
            Device device,
            string queriedHost,
            int queriedPort)
        {
            if (device == null)
                return false;

            int currentPort =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            return string.Equals(
                       device.AgentHost,
                       queriedHost,
                       StringComparison.OrdinalIgnoreCase) &&
                currentPort == queriedPort;
        }

        private static string NormalizeAgentHost(QuestAgentInfo agent)
        {
            if (agent == null)
                return null;

            if (!string.IsNullOrWhiteSpace(agent.Host))
                return agent.Host.Trim();

            if (!string.IsNullOrWhiteSpace(agent.Ip))
                return agent.Ip.Trim();

            return null;
        }

        private static string GetHostOnly(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return value;

            var s = value.Trim();

            int idx = s.LastIndexOf(':');
            if (idx > 0 && idx < s.Length - 1)
            {
                string host = s.Substring(0, idx);
                if (IPAddress.TryParse(host, out _))
                    return host;
            }

            return s;
        }

        private static string GetDeviceOperationKey(
            Device device)
        {
            if (device == null)
                return string.Empty;
            if (AgentIdentity.IsValidDeviceId(
                    device.AgentDeviceId))
            {
                return device.AgentDeviceId;
            }
            string host =
                device.AgentHost ??
                GetHostOnly(device.Ip) ??
                string.Empty;
            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            return $"{host}:{port}";
        }

        private bool IsRtspRecoveryTargetCurrent(
            Device device,
            string expectedDeviceId,
            string expectedHost,
            int expectedPort,
            string expectedRtspUrl,
            int expectedPlayerGeneration,
            long? expectedNetworkRevision,
            bool requireRunning)
        {
            return IsRtspRecoveryTargetCurrent(
                device,
                new AgentRtspRecoveryTarget(
                    expectedDeviceId,
                    expectedHost,
                    expectedPort,
                    expectedRtspUrl,
                    expectedPlayerGeneration,
                    expectedNetworkRevision),
                requireRunning);
        }

        private bool IsRtspRecoveryTargetCurrent(
            Device device,
            AgentRtspRecoveryTarget expected,
            bool requireRunning)
        {
            if (device == null ||
                !Devices.Any(candidate =>
                    ReferenceEquals(candidate, device)) ||
                device.HasIdentityNotice)
            {
                return false;
            }

            QuestAgentInfo? status =
                device.LastAgentStatus;
            if (status == null ||
                !RtspQualityProductionFeedPolicy
                    .IsStatusEvidenceCurrent(
                        status,
                        device.ConnectionDiagnostic
                            .Snapshot,
                        DateTimeOffset.UtcNow) ||
                !AgentRtspRecoveryPolicy.IsStartAllowed(
                    status.StreamState,
                    status.ManagementNetworkAvailable,
                    status.ManagementIpv4,
                    device.RtspUrl,
                    requireRunning,
                    ConnectionDiagnosticPolicy
                        .IsManualStop(status)))
            {
                return false;
            }

            string currentHost =
                device.AgentHost ??
                GetHostOnly(device.Ip) ??
                string.Empty;
            int currentPort =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            var current =
                new AgentRtspRecoveryTarget(
                    device.AgentDeviceId,
                    currentHost,
                    currentPort,
                    device.RtspUrl,
                    device.Rtsp?
                        .PlayerSessionGeneration ?? 0,
                    status.ManagementNetworkRevision);

            return AgentRtspRecoveryPolicy
                .IsTargetCurrent(
                    expected,
                    current);
        }

        private void DeleteDeviceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CardDevice(sender) is Device device)
            {
                if (IntegrationTestRuntime.UsesProductTile)
                {
                    PauseDeviceRtspReceive(device);
                    return;
                }

                // 컨렉션에서 제거 (→ UnhookDevice 자동 호출)
                if (MessageBox.Show(this, $"{device.Name} 기기를 미러링 목록에서 제거할까요?",
                    "목록에서 제거", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                int removeIndex=Devices.ToList().FindIndex(item=>ReferenceEquals(item,device));
                if(removeIndex>=0)Devices.RemoveAt(removeIndex);
            }
        }

        private void PauseDeviceRtspReceive(Device device)
        {
            if (device == null)
                return;

            string deviceId =
                device.AgentDeviceId?.Trim() ?? string.Empty;
            _receiveGuard.Block(deviceId, Interlocked.Read(ref _agentStatusRequestSequence), removed: false);
            IntegrationTestRuntime.TraceIsolation($"block=receive-pause device={deviceId} sequence={_agentStatusRequestSequence}");
            InvalidateRtspRecovery(
                device,
                "integration:receive-paused");
            try
            {
                DisposeDeviceTile(device);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Integration] Pause receive failed: " +
                    $"{ex.GetType().Name}");
            }

            if (deviceId.Length > 0 &&
                _integrationVideoProbes.Remove(
                    deviceId,
                    out IntegrationVideoProbeWindow? probe) &&
                probe != null)
            {
                try { probe.Close(); }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[Integration] Pause probe close failed: " +
                        $"{ex.GetType().Name}");
                }
            }
        }

        private void OnClose(object? sender, EventArgs e)
        {
            TestExitDiagnostics.Write(
                "main-window-closed",
                $"closeAfterRegistryFlush={_closeAfterRegistryFlush};closing={_closing31C}",
                Environment.StackTrace);
            foreach(var device in _trackedDevices) device.PropertyChanged-=ClassroomChanged;
            _classTargets.Clear();
            // Return the shared output before the tile releases its player.
            try
            {
                foreach(var viewer in _viewers31V.Values.ToArray())
                {
                    try { viewer.Close(); }
                    catch(Exception ex){Debug.WriteLine(ex);}
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[MainWindow] DeviceWindow close during shutdown ignored: {ex.Message}");
            }

            // 이벤트 구독 해제 및 타이머 정지
            try { SettingsService.Instance.Changed -= OnChangeSerialName; } catch { }
            try { _statusCheckTimer?.Stop(); } catch { }
            try { _qualityInfoTimer?.Stop(); } catch { }
            try { _integrationVideoSnapshotTimer?.Stop(); } catch { }
            foreach (IntegrationVideoProbeWindow probe
                     in _integrationVideoProbes.Values.ToArray())
            {
                try { probe.Close(); } catch { }
            }
            _integrationVideoProbes.Clear();
            _autoSamples436.Clear();
            try { _profileAutoTimer?.Stop(); } catch { }
            try { _cpuSampleTimer?.Dispose(); } catch { }
            try { _cpuCounter?.Dispose(); } catch { }
            try { _fleetLaunchCancelSource?.Cancel(); } catch { }
            try { _fleetLaunchCancelSource?.Dispose(); } catch { }
            try { _fleetLaunchGate?.Dispose(); } catch { }
            try { _fleetContentGate?.Dispose(); } catch { }
            try { _recoveryLifetimeCts.Cancel(); } catch { }
            try { _recoveryLifetimeCts.Dispose(); } catch { }
            try { _automaticDiscoveryUiTimer?.Stop(); } catch { }
            try { _automaticDiscoveryWake.Dispose(); } catch { }

            // RTSP 정리
            foreach (var device in Devices)
            {
                try { DisposeDeviceTile(device); }
                catch (Exception ex) { Debug.WriteLine($"[RTSP] shutdown: {ex}"); }
            }

            // Dispose the player before destroying its native drawing target.
            ShutdownSurfaces();

            if (IntegrationTestRuntime.IsEnabled)
            {
                try
                {
                    string lifetimeDirectory =
                        Path.Combine(
                            IntegrationTestRuntime.DataRoot,
                            "Video");
                    Directory.CreateDirectory(
                        lifetimeDirectory);
                    File.WriteAllText(
                        Path.Combine(
                            lifetimeDirectory,
                            "rtsp-lifetime-final.json"),
                        JsonSerializer.Serialize(
                            RtspTileViewModel
                                .LifetimeMetrics,
                            new JsonSerializerOptions
                            {
                                WriteIndented = true
                            }));
                }
                catch (IOException ex)
                {
                    Debug.WriteLine(
                        $"[RtspLifetime] final write failed: {ex.Message}");
                }
                catch (UnauthorizedAccessException ex)
                {
                    Debug.WriteLine(
                        $"[RtspLifetime] final write denied: {ex.Message}");
                }
            }

            try { _rtspQualityManager?.Dispose(); } catch { }
            try { _rtspLibVlc?.Dispose(); } catch { }
        }

        private bool _closing31C;
        private async void Window_Closing(
            object? sender,
            CancelEventArgs e)
        {
            TestExitDiagnostics.Write(
                "main-window-closing-enter",
                $"cancel={e.Cancel};closeAfterRegistryFlush={_closeAfterRegistryFlush};closing={_closing31C}",
                Environment.StackTrace);
            if (IntegrationTestRuntime.IsEnabled &&
                !IntegrationTestRuntime.DeskUiEnabled &&
                !IntegrationTestRuntime.ConsumeExpectedTestClose() &&
                !_closeAfterRegistryFlush)
            {
                MessageBoxResult keepRunning = MessageBox.Show(
                    this,
                    "12시간 안정성 시험이 진행 중입니다.\n" +
                    "창을 닫으면 시험이 중단됩니다.\n\n" +
                    "시험을 계속하시겠습니까?",
                    "안정성 시험 진행 중",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Yes);
                if (keepRunning == MessageBoxResult.Yes)
                {
                    TestExitDiagnostics.Write(
                        "user-close-rejected",
                        "continue");
                    e.Cancel = true;
                    return;
                }
                TestExitDiagnostics.Write(
                    "user-close-confirmed",
                    "stop");
            }
            if (_closeAfterRegistryFlush)
                return;

            e.Cancel = true;
            if (_closing31C) return;
            _closing31C = true;
            _isShuttingDown = true;
            _repairLifetime31Z.Cancel();
            IsEnabled = false;
            // Start draining synchronously. Never re-enter Close inside the first Closing callback.
            var preferences31V = FinishDesk31V();
            var end31P = End31P();
            var recorder31C = FlushRecorder31CAsync();
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Normal);
            try
            {
                await end31P;
                _fleetReport?.Close();
                _batteryWindow?.Close();
                _recoveryLifetimeCts.Cancel();
                _scanCancelSource?.Cancel();
                _automaticDiscoveryUiTimer?.Stop();
                try
                {
                    NetworkChange.NetworkAddressChanged -=
                        NetworkAddressChanged;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[Discovery] Network callback detach failed: " +
                        $"{ex.GetType().Name}");
                }
                try
                {
                    if (_perf != null) await _perf.CloseAsync();
                    if (_lessonLedger != null)
                        await _lessonLedger.StopAsync();
                    await _automaticDiscoveryTask.WaitAsync(
                        TimeSpan.FromSeconds(3.5));
                }
                catch (TimeoutException)
                {
                    Debug.WriteLine(
                        "[Discovery] Automatic discovery did not finish before shutdown timeout.");
                }
                catch (OperationCanceledException)
                {
                }

                await _agentNameRecoveryStore
                    .FlushAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[AgentRegistry] shutdown flush failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                MessageBox.Show(
                    "등록 데이터 저장에 실패했습니다.\n" +
                    "마지막 정상 백업은 유지되며 프로그램을 종료합니다.",
                    "등록 데이터 저장 오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                TestExitDiagnostics.Write(
                    "main-window-closing-finally",
                    $"closing={_closing31C}",
                    Environment.StackTrace);
                await preferences31V;
                try { await recorder31C; }
                catch (Exception ex) { Debug.WriteLine("[Recorder] "+ex.GetType().Name); }
                _closeAfterRegistryFlush = true;
                Close();
            }
        }

        // ================== Window 제어 버튼 이벤트 핸들러 ==================
        private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private System.Windows.Rect? _normalClientBounds;
        private bool _applyingWorkArea;
        private bool _sizedToWorkArea;

        private System.Windows.Rect CurrentMonitorWorkArea()
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
            if (hwnd == IntPtr.Zero || source?.CompositionTarget is not { } target)
                return SystemParameters.WorkArea;

            // WPF uses DIPs, including for Left/Top. The monitor may have a negative origin.
            var work = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            var fromPixels = target.TransformFromDevice;
            return new System.Windows.Rect(
                fromPixels.Transform(new System.Windows.Point(work.Left, work.Top)),
                fromPixels.Transform(new System.Windows.Point(work.Right, work.Bottom)));
        }

        private void FitToMonitor(System.Windows.Rect work, bool fill)
        {
            if (_applyingWorkArea || work.IsEmpty || work.Width <= 0 || work.Height <= 0) return;
            _applyingWorkArea = true;
            try
            {
                WindowState = WindowState.Normal;
                // Keep every edge accessible on 720p and high-DPI displays.
                MinWidth = Math.Min(820d, work.Width * 0.90);
                MinHeight = Math.Min(500d, work.Height * 0.90);
                var saved = _normalClientBounds;
                var horizontal = RestoreAxis31Z(work.Width, MinWidth, saved?.Width, saved?.Left);
                var vertical = RestoreAxis31Z(work.Height, MinHeight, saved?.Height, saved?.Top);
                Width = fill ? work.Width : horizontal.Size;
                Height = fill ? work.Height : vertical.Size;
                double x = horizontal.Position;
                double y = vertical.Position;
                Left = work.Left + (fill ? 0 : Math.Clamp(x, 0d, work.Width - Width));
                Top = work.Top + (fill ? 0 : Math.Clamp(y, 0d, work.Height - Height));
                _sizedToWorkArea = fill;
                MaximizeRestoreButton.Content = fill ? "❐" : "□";
            }
            finally
            {
                _applyingWorkArea = false;
            }
        }

        internal static (double Size, double Position) RestoreAxis31Z(
            double extent, double minimum, double? saved, double? offset)
        {
            bool valid = saved is double value && double.IsFinite(value) && value > 0 && value < extent - 2;
            double size = Math.Clamp(valid ? saved.GetValueOrDefault() : extent * 0.85,
                Math.Min(minimum, extent), extent);
            double position = valid && offset is double origin && double.IsFinite(origin)
                ? origin : (extent - size) / 2;
            return (size, Math.Clamp(position, 0, extent - size));
        }

        private void MaximizeRestoreWindow_Click(object sender, RoutedEventArgs e) => ToggleBounds31Z();

        private void ToggleBounds31Z()
        {
            var work = CurrentMonitorWorkArea();
            if (WindowState == WindowState.Maximized || _sizedToWorkArea)
            {
                FitToMonitor(work, fill: false);
                return;
            }
            MaximizeToWorkArea();
        }

        private void CloseWindow_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // ====================== RTSP 하드 재시작 로직 ======================

        /// <summary>
        /// RTSP 하드 재시작 쿨다운 체크 (과도한 재시작 방지)
        /// </summary>
        private bool CanHardRestartRtsp(string key, int cooldownMs = 5000)
        {
            lock (_rtspHealthLock)
            {
                if (_lastRtspHardRestartUtc.TryGetValue(key, out var last))
                {
                    if ((DateTime.UtcNow - last).TotalMilliseconds < cooldownMs)
                        return false;
                }

                _lastRtspHardRestartUtc[key] = DateTime.UtcNow;
                return true;
            }
        }

        /// <summary>
        /// RTSP/VLC 프리즈 감지 시 호출 - Android Agent StreamState는 변경하지 않음.
        /// WPF 타일 상태(MirrorError)만 갱신하여 복구 조건이 꼬이지 않게 합니다.
        /// </summary>
        private void DisposeDeviceTile(Device device)
        {
            var tile = device.Rtsp;
            if (tile == null)
                return;
            tile.FrozenDetected -= OnRtspFrozen;
            device.Rtsp = null;
            tile.Dispose();
        }

        private void OnRtspFrozen(object? sender, EventArgs args)
        {
            if (sender is not RtspTileViewModel tile)
                return;
            int generation = tile.PlayerSessionGeneration;
            var app = System.Windows.Application.Current;
            if (app is null) return;

            app.Dispatcher.InvokeAsync(() =>
            {
                Device? device = Devices.FirstOrDefault(d => ReferenceEquals(d.Rtsp, tile));
                if (_isShuttingDown || device == null || !tile.IsFrozen ||
                    !AgentRtspRecoveryPolicy.IsCurrentPlayer(device.Rtsp, tile, tile.PlayerSessionGeneration, generation) ||
                    _receiveGuard.IsBlocked(device.AgentDeviceId) ||
                    !string.Equals(device.StreamState, "RUNNING", StringComparison.OrdinalIgnoreCase))
                    return;
                // RTSP/VLC 프리즈는 Android Agent StreamState가 아닙니다.
                // 여기서 StreamState를 FROZEN으로 바꾸면
                // RUNNING 상태 기반 자동 복구 로직이 막힐 수 있습니다.
                device.MirrorError = "RTSP 영상 정지 감지 - 타일 재연결 대기 중";

                Debug.WriteLine(
                    $"[RtspFrozen] {device.Name} WPF RTSP frozen. " +
                    $"Agent StreamState는 변경하지 않음. current={device.StreamState}");
            });
        }

        /// <summary>
        /// RTSP 타일을 완전히 재생성하여 죽은 MediaPlayer 연결 복구
        /// (공유 재시작 시 URL은 같지만 세션이 끊긴 경우)
        /// </summary>
        private void HardRestartRtspTile(Device device, string reason)
        {
            // 동기 버전: 백그라운드 작업 시작 후 반환
            _ = HardRestartRtspTileAsync(device, reason);
        }

        /// <summary>
        /// RTSP 타일을 완전히 재생성하여 죽은 MediaPlayer 연결 복구 (비동기 버전)
        /// (공유 재시작 시 URL은 같지만 세션이 끊긴 경우)
        /// </summary>
        private async Task<bool> HardRestartRtspTileAsync(
            Device device,
            string reason,
            CancellationToken cancellationToken = default,
            long? recoveryEpoch = null,
            AutoPlayer31Z? automatic31Z = null)
        {
            RtspRecoveryRequest? request =
                CaptureRtspRecoveryRequest(
                    device,
                    RtspRecoveryOperation.HardRestart,
                    reason,
                    cancellationToken,
                    recoveryEpoch);
            if (request == null)
                return false;

            if (automatic31Z!=null) automatic31Z.Reason="queue";
            request.Automatic31Z=automatic31Z;
            return await QueueRtspRecoveryAsync(request);
        }

        /// <summary>
        /// RTSP URL 변경 또는 세션 완전 사망 시 호출.
        /// 기존 플레이어를 정지하고 700ms 후 새 URL로 재시작합니다.
        /// 동일 기기 복구 슬롯에서 latest-wins로 직렬화합니다.
        /// </summary>
        private async Task<bool> ForceRecreateRtspTileAsync(
            Device device,
            string reason)
        {
            RtspRecoveryRequest? request =
                CaptureRtspRecoveryRequest(
                    device,
                    RtspRecoveryOperation.ForceRecreate,
                    reason,
                    CancellationToken.None);
            if (request == null)
                return false;

            return await QueueRtspRecoveryAsync(request);
        }

        private RtspRecoveryRequest? CaptureRtspRecoveryRequest(
            Device device,
            RtspRecoveryOperation operation,
            string reason,
            CancellationToken cancellationToken,
            long? recoveryEpoch = null)
        {
            if (device == null ||
                string.IsNullOrWhiteSpace(device.RtspUrl))
            {
                return null;
            }

            bool manualRecovery =
                reason?.StartsWith(
                    "manual refresh:",
                    StringComparison.OrdinalIgnoreCase) ==
                true;
            if (!manualRecovery &&
                reason != ParkedJoin &&
                !device.CanAutoRetry) return null;
            if (!manualRecovery &&
                _rtspMirroringControl
                    .IsReceivingSuppressed(
                        GetDeviceOperationKey(device)))
            {
                Debug.WriteLine(
                    $"[LAN Quality] {device.Name} automatic RTSP recovery suppressed. reason={reason}");
                return null;
            }

            string host =
                !string.IsNullOrWhiteSpace(device.AgentHost)
                    ? device.AgentHost
                    : GetHostOnly(device.Ip);
            if (string.IsNullOrWhiteSpace(host))
                return null;

            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            if (IntegrationTestRuntime.UsesProductTile &&
                !IntegrationTestRuntime.IsVideoTarget(
                    host,
                    port))
            {
                return null;
            }

            bool allowDuringManualRecovery =
                manualRecovery;
            if (IntegrationTestRuntime.UsesLocalVideoTargets)
            {
                Console.Error.WriteLine(
                    $"{DateTime.UtcNow:O} local-video-recovery " +
                    $"device={device.AgentDeviceId} " +
                    $"operation={operation} reason={reason}");
            }
            return new RtspRecoveryRequest
            {
                MirrorEpoch = device.MirrorGuard.Epoch(),
                Device = device,
                OperationKey =
                    GetDeviceOperationKey(device),
                Target =
                    new AgentRtspRecoveryTarget(
                        device.AgentDeviceId,
                        host,
                        port,
                        device.RtspUrl,
                        device.Rtsp?
                            .PlayerSessionGeneration ?? 0,
                        device.LastAgentStatus?
                            .ManagementNetworkRevision),
                Player = device.Rtsp,
                Operation = operation,
                Reason =
                    reason ?? string.Empty,
                RequireRunning =
                    !allowDuringManualRecovery,
                AllowDuringManualRecovery =
                    allowDuringManualRecovery,
                RecoveryEpoch =
                    recoveryEpoch ??
                    _rtspRecoveryEpochs.Capture(device),
                CancellationToken =
                    cancellationToken
            };
        }

        private Task<bool> QueueRtspRecoveryAsync(
            RtspRecoveryRequest request)
        {
            TraceRecovery(request, "attempt");
            bool rejected = false;
            bool startNow = false;
            RtspRecoveryRequest? superseded = null;

            lock (_rtspHealthLock)
            {
                if (_isShuttingDown ||
                    !_rtspRecoveryEpochs.IsCurrent(
                        request.Device,
                        request.RecoveryEpoch) ||
                    (_deviceRecoveryInProgress.Contains(
                         request.OperationKey) &&
                     !request.AllowDuringManualRecovery))
                {
                    rejected = true;
                }
                else
                {
                    startNow =
                        _rtspRecoveryPending.TrySubmitOrReplace(
                            request.OperationKey,
                            request,
                            out superseded);
                }
            }

            if (rejected)
            {
                TraceRecovery(request, "blocked:invalidated-or-manual");
                request.Completion.TrySetResult(false);
                Debug.WriteLine(
                    $"[RTSP] {request.Operation} 무시: " +
                    $"{request.Device.Name} 명시적 복구 진행 중");
                return request.Completion.Task;
            }

            if (superseded != null)
            {
                TraceRecovery(superseded, "blocked:superseded");
                superseded.Completion.TrySetResult(false);
                Debug.WriteLine(
                    $"[RTSP] latest-wins replace: " +
                    $"{request.Device.Name} " +
                    $"{superseded.Operation}/{superseded.Target.RtspUrl} → " +
                    $"{request.Operation}/{request.Target.RtspUrl}");
            }

            if (startNow)
            {
                _ = DrainRtspRecoveryAsync(request);
            }
            else
            {
                Debug.WriteLine(
                    $"[RTSP] pending: {request.Device.Name} " +
                    $"operation={request.Operation} " +
                    $"url={request.Target.RtspUrl}");
            }

            return request.Completion.Task;
        }

        private async Task DrainRtspRecoveryAsync(
            RtspRecoveryRequest first)
        {
            RtspRecoveryRequest? request = first;

            while (request != null)
            {
                bool executed = false;
                try
                {
                    executed =
                        request.Operation switch
                        {
                            RtspRecoveryOperation.ForceRecreate =>
                                await ExecuteForceRecreateAsync(
                                    request),
                            _ =>
                                await ExecuteHardRestartAsync(
                                    request)
                        };
                    TraceRecovery(request, executed ? "executed" : "not-executed");
                    request.Completion.TrySetResult(executed);
                }
                catch (OperationCanceledException exception)
                {
                    request.Completion.TrySetCanceled(
                        exception.CancellationToken);
                }
                catch (Exception exception)
                {
                    request.Completion.TrySetResult(false);
                    Debug.WriteLine(
                        $"[RTSP] recovery failed: " +
                        $"{request.Operation} " +
                        $"{request.Device.Name} " +
                        $"{exception}");
                }

                RtspRecoveryRequest? next = null;
                string operationKey =
                    request.OperationKey;
                lock (_rtspHealthLock)
                {
                    _rtspRecoveryPending.Complete(
                        operationKey,
                        request,
                        out next);
                    if (executed &&
                        next != null &&
                        next.AllowDuringManualRecovery &&
                        ReferenceEquals(
                            next.Device,
                            request.Device) &&
                        (ReferenceEquals(
                             next.Player,
                             request.Player) ||
                         ReferenceEquals(
                             next.Player,
                             request.Device.Rtsp)))
                    {
                        next.Player =
                            request.Device.Rtsp;
                        next.Target =
                            next.Target with
                            {
                                PlayerGeneration =
                                    request.Device.Rtsp?
                                        .PlayerSessionGeneration ?? 0
                            };
                    }
                }

                request = next;
            }
        }

        private async Task<bool> ExecuteHardRestartAsync(
            RtspRecoveryRequest request)
        {
            using var linkedCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    request.CancellationToken,
                    _recoveryLifetimeCts.Token);
            linkedCancellation.Token
                .ThrowIfCancellationRequested();

            bool started = false;
            await Dispatcher.InvokeAsync(
                () =>
                {
                    lock (_rtspHealthLock)
                    {
                        if (!IsRtspRecoveryRequestCurrent(
                                request))
                        {
                            return;
                        }

                        linkedCancellation.Token
                            .ThrowIfCancellationRequested();

                        QuestAgentInfo agent =
                            CreateRtspRecoveryAgent(request);
                        RtspTileViewModel? tile =
                            request.Device.Rtsp;
                        if (request.Automatic31Z?.Current()==false || !TryReserveRestart(request))
                            return;

                        if (tile == null)
                        {
                            tile =
                                CreateRtspTile(agent);
                            AssignRtspTile(
                                request.Device,
                                tile);
                        }
                        else
                        {
                            tile.UpdateAgent(agent);
                        }

                        int activeStreams =
                            Math.Max(
                                1,
                                Devices.Count(
                                    device =>
                                        device.Rtsp != null));
                        linkedCancellation.Token.ThrowIfCancellationRequested();
                        if (request.Automatic31Z?.Begin(Environment.TickCount64)==false)
                            return;
                        tile.Start(
                            activeStreams,
                            forceRestart: true);
                        started = true;

                        Debug.WriteLine(
                            $"[RTSP] HardRestart: " +
                            $"{request.Device.Name}, reason={request.Reason}, " +
                            $"url={request.Target.RtspUrl}");
                    }
                },
                DispatcherPriority.Normal,
                linkedCancellation.Token);

            return started;
        }

        private async Task<bool> ExecuteForceRecreateAsync(
            RtspRecoveryRequest request)
        {
            using var linkedCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    request.CancellationToken,
                    _recoveryLifetimeCts.Token);
            linkedCancellation.Token
                .ThrowIfCancellationRequested();

            bool stopped = false;
            await Dispatcher.InvokeAsync(
                () =>
                {
                    lock (_rtspHealthLock)
                    {
                        if (!IsRtspRecoveryRequestCurrent(
                                request))
                        {
                            return;
                        }

                        linkedCancellation.Token
                            .ThrowIfCancellationRequested();
                        if (!TryReserveRestart(request))
                            return;
                        request.Player?.Stop();
                        stopped = true;

                        Debug.WriteLine(
                            $"[RTSP] ForceRecreate: " +
                            $"{request.Device.Name}, reason={request.Reason}, " +
                            $"url={request.Target.RtspUrl}");
                    }
                },
                DispatcherPriority.Normal,
                linkedCancellation.Token);

            if (!stopped)
                return false;

            await Task.Delay(
                700,
                linkedCancellation.Token);

            bool started = false;
            await Dispatcher.InvokeAsync(
                () =>
                {
                    lock (_rtspHealthLock)
                    {
                        if (!IsRtspRecoveryRequestCurrent(
                                request))
                        {
                            return;
                        }

                        linkedCancellation.Token
                            .ThrowIfCancellationRequested();

                        QuestAgentInfo agent =
                            CreateRtspRecoveryAgent(request);

                        RtspTileViewModel? tile =
                            request.Device.Rtsp;
                        if (tile == null)
                        {
                            tile =
                                CreateRtspTile(agent);
                            AssignRtspTile(
                                request.Device,
                                tile);
                        }
                        else
                        {
                            tile.UpdateAgent(agent);
                        }

                        int activeStreams =
                            Math.Max(
                                1,
                                Devices.Count(
                                    device =>
                                        device.Rtsp != null));
                        tile.Start(
                            activeStreams,
                            forceRestart: true);
                        started = true;
                    }
                },
                DispatcherPriority.Normal,
                linkedCancellation.Token);

            return started;
        }

        private bool TryReserveRestart(RtspRecoveryRequest request)
        {
            if (request.AllowDuringManualRecovery) return true;
            if (request.Reason == ParkedJoin)
            {
                if (!request.Device.MirrorGuard.Current(request.MirrorEpoch, Environment.TickCount64) ||
                    !request.Device.ParkedConfirmed || request.Device.HasIdentityNotice ||
                    request.Device.Rtsp?.PlayerAgeMilliseconds is >= 0 and < 5000 ||
                    !Device.CanJoinParkedStream(request.Device.LastAgentStatus) ||
                    _rtspMirroringControl.IsControlActive(request.OperationKey) ||
                    _rtspMirroringControl.IsReceivingSuppressed(request.OperationKey) ||
                    _deviceRecoveryInProgress.Contains(request.OperationKey)) return false;
                return request.Device.MirrorGuard.ReserveParked(Environment.TickCount64);
            }
            if (!request.Device.CanAutoRetry || request.MirrorEpoch != request.Device.MirrorGuard.Epoch()) return false;
            if (request.Reason == PictureReason31O) return ReservePicture31O(request);
            if (request.Reason == "url-changed")
                return request.Device.MirrorGuard.Reserve(Environment.TickCount64);

            // Preserve reconnect and stream-up requests. Only stale-frame retries wait for wake.
            if (request.Player != null && request.Device.DeferIdleStall &&
                request.Reason is not ("reconnected" or "RTSP recovered by Agent streamState"))
                return false;

            var tile = request.Player;
            if (tile != null && (tile.Receiving436 || AgentRtspRecoveryPolicy.HasRecentVideo(
                    tile.HasVideoOutputEvidence, tile.VideoEvidenceAgeMilliseconds)))
            {
                TraceRecovery(request, "blocked:recent-video");
                return false;
            }

            if (!_restartWindows.TryGetValue(request.OperationKey, out var window))
                _restartWindows[request.OperationKey] = window = new RtspRestartWindow();
            if (window.TryReserve(Environment.TickCount64))
                return request.Device.MirrorGuard.Reserve(Environment.TickCount64);

            TraceRecovery(request, "blocked:restart-window");
            return false;
        }

        private static void TraceRecovery(RtspRecoveryRequest request, string result)
        {
            if (IntegrationTestRuntime.UsesProductTile)
                Console.Error.WriteLine($"{DateTime.UtcNow:O} recovery {request.OperationKey} {result} " +
                    $"epoch={request.RecoveryEpoch} generation={request.Target.PlayerGeneration} reason={request.Reason}");
        }

        private bool IsRtspRecoveryRequestCurrent(
            RtspRecoveryRequest request)
        {
            long currentEpoch =
                _rtspRecoveryEpochs.Capture(
                    request.Device);
            return (request.AllowDuringManualRecovery ||
                    request.Device.MirrorGuard.Current(request.MirrorEpoch, Environment.TickCount64)) &&
                !_receiveGuard.IsBlocked(request.Device.AgentDeviceId) &&
                AgentRtspRecoveryPolicy.IsEpochCurrent(
                       request.RecoveryEpoch,
                       currentEpoch) &&
                ReferenceEquals(
                       request.Player,
                       request.Device.Rtsp) &&
                IsRtspRecoveryTargetCurrent(
                    request.Device,
                    request.Target,
                    request.RequireRunning);
        }

        private QuestAgentInfo CreateRtspRecoveryAgent(
            RtspRecoveryRequest request)
        {
            int rtspPort = 8554;
            string rtspUrl =
                request.Target.RtspUrl ??
                string.Empty;
            if (AgentRtspEndpointPolicy.TryParse(
                    rtspUrl,
                    out _,
                    out int parsedRtspPort))
            {
                rtspPort = parsedRtspPort;
            }

            return new QuestAgentInfo
            {
                Host =
                    request.Target.Host ??
                    string.Empty,
                Ip =
                    request.Target.Host ??
                    string.Empty,
                DeviceId =
                    request.Target.DeviceId ??
                    string.Empty,
                StatusPort = request.Target.Port,
                RtspUrl = rtspUrl,
                RtspPort = rtspPort,
                Model = request.Device.Name,
                StreamState = "RUNNING",
                Battery = request.Device.BatteryLevel
            };
        }

        internal void InvalidateRtspRecovery(
            Device device,
            string reason)
        {
            if (device == null)
                return;

            InvalidateRtspRecovery(
                [device],
                reason);
        }

        private void InvalidateRtspRecovery(
            IReadOnlyList<Device> devices,
            string reason)
        {
            Device[] targets = devices
                .Where(device => device != null)
                .Distinct<Device>(
                    ReferenceEqualityComparer.Instance)
                .ToArray();
            if (targets.Length == 0)
                return;

            var targetSet =
                new HashSet<Device>(
                    targets,
                    ReferenceEqualityComparer.Instance);
            var activeManualRecoveries =
                new List<CancellationTokenSource>(
                    targets.Length);
            IReadOnlyList<RtspRecoveryRequest> invalidated;
            lock (_rtspHealthLock)
            {
                foreach (Device target in targets)
                {
                    _rtspRecoveryEpochs.Invalidate(
                        target,
                        out CancellationTokenSource?
                            activeManualRecovery);
                    if (activeManualRecovery != null)
                    {
                        activeManualRecoveries.Add(
                            activeManualRecovery);
                    }
                }

                invalidated =
                    _rtspRecoveryPending
                        .InvalidateWhere(
                            request =>
                                targetSet.Contains(
                                    request.Device));
            }

            foreach (CancellationTokenSource cancellation
                     in activeManualRecoveries)
            {
                cancellation.Cancel();
            }

            foreach (RtspRecoveryRequest request
                     in invalidated)
            {
                request.Completion.TrySetResult(false);
                Debug.WriteLine(
                    $"[RTSP] recovery invalidated: " +
                    $"{request.Device.Name} " +
                    $"operation={request.Operation} " +
                    $"url={request.Target.RtspUrl} " +
                    $"reason={reason}");
            }
        }

        internal long CaptureRtspRecoveryEpoch(
            Device device)
        {
            ArgumentNullException.ThrowIfNull(device);
            return _rtspRecoveryEpochs.Capture(device);
        }

        internal bool IsRtspRecoveryEpochCurrent(
            Device device,
            long recoveryEpoch)
        {
            ArgumentNullException.ThrowIfNull(device);
            return _rtspRecoveryEpochs.IsCurrent(
                device,
                recoveryEpoch);
        }


        private const string PictureReason31O = "PC display counter stalled";
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Device,PictureStall31O>
            _picture31O = new();
        private int _pictureBusy31O;
        private long _nextPicture31O;

        private bool PictureEligible31O(Device d)
        {
            var s = d.LastAgentStatus;
            if (_isShuttingDown || WindowState == WindowState.Minimized || !IsVisible ||
                !Devices.Contains(d) || d.InViewer || d.HasIdentityConflict || d.HasIdentityNotice ||
                !d.IsConnected || !d.AutoMirrorReady || !d.HasFreshSource ||
                !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) || _receiveGuard.IsBlocked(d.AgentDeviceId) ||
                s == null || !string.Equals(s.DeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase) ||
                s.StreamState!="RUNNING" || s.RtspClientCount!=1 || !s.CaptureServiceAlive ||
                s.CaptureCleanupInProgress || s.ManagementNetworkAvailable==false ||
                s.StreamGeneration is not >=0 || s.EncodedFrameCount is not >0 ||
                !s.Interactive || s.DeviceIdle || s.MirrorDisplayState!=2 ||
                s.PowerSampleValid!=true || s.PowerSampleAgeMs is not (>=0 and <7000) ||
                s.FrameAgeMs is not (>=0 and <2000) || ConnectionDiagnosticPolicy.IsManualStop(s) ||
                !string.Equals(d.RtspUrl,s.RtspUrl,StringComparison.Ordinal) ||
                !TryGetRtspEndpoint(d.RtspUrl,out string host,out _) ||
                !string.Equals(host,d.AgentHost,StringComparison.OrdinalIgnoreCase) ||
                d.Rtsp is not { Receiving436:true, DisplayRecent436:false,
                    PlayerAgeMilliseconds: >=5000 } t) return false;
            // Also cover never-presented video after wake. Require a live decoder,
            // a visible attached surface and the same 31O byte/frame growth gate.
            if (!(t.DisplayMeter436 && t.DisplayedPictures>0) &&
                !(t.DisplayedPictures==0 && t.DecodedVideoBlocks>0 &&
                  t.PlayerAgeMilliseconds>=12000 && t.LostPictures>0)) return false;
            var surface=FindSurface(d);
            return surface!=null && surface.IsVisible && ReferenceEquals(surface.Player,t.MediaPlayer) &&
                surface.Parent is System.Windows.Controls.Border site && surface.IsAttached(site);
        }

        private void CheckPicture31O(Device d)
        {
            if (!PictureEligible31O(d)) { _picture31O.Remove(d); return; }
            var t=d.Rtsp!;
            var s=d.LastAgentStatus!;
            long now=Environment.TickCount64;
            var gate=_picture31O.GetValue(d,_=>new PictureStall31O());
            if (!gate.Observe(now,t,t.PlayerSessionGeneration,s.StreamGeneration!.Value,
                d.MirrorGuard.Epoch(),s.EncodedFrameCount!.Value,t.DemuxReadBytes,t.DisplayedPictures) ||
                !d.CanAutoRetry || _pictureBusy31O>=4 || now<_nextPicture31O) return;
            var key=GetDeviceOperationKey(d);
            lock(_rtspHealthLock)
                if (_deviceRecoveryInProgress.Contains(key) || _rtspRecoveryPending.IsActive(key)) return;
            _nextPicture31O=now+250;
            _ = RestartPicture31O(d);
        }

        private async Task RestartPicture31O(Device d)
        {
            _pictureBusy31O++;
            try
            {
                bool started=await HardRestartRtspTileAsync(d,PictureReason31O);
                Debug.WriteLine($"[HF31O] slot={d.DisplayNumber} restartStarted={started}");
#if MQ_FIELD_31K
                _mark31K?.Invoke($"picture31o slot={d.DisplayNumber} started={started}");
#endif
            }
            catch(Exception ex) { Debug.WriteLine("[HF31O] "+ex.GetType().Name); }
            finally { _pictureBusy31O--; }
        }

        private bool ReservePicture31O(RtspRecoveryRequest request)
        {
            var d=request.Device;
            long now=Environment.TickCount64;
            if (!PictureEligible31O(d) || !_picture31O.TryGetValue(d,out var gate) ||
                d.Rtsp is not { } t || !gate.Current(now,t,t.PlayerSessionGeneration,
                    d.LastAgentStatus!.StreamGeneration!.Value,d.MirrorGuard.Epoch(),t.DisplayedPictures) ||
                _rtspMirroringControl.IsControlActive(request.OperationKey) ||
                _rtspMirroringControl.IsReceivingSuppressed(request.OperationKey) ||
                _deviceRecoveryInProgress.Contains(request.OperationKey)) return false;
            if (!_restartWindows.TryGetValue(request.OperationKey,out var window))
                _restartWindows[request.OperationKey]=window=new RtspRestartWindow();
            if (!window.TryReserve(now) || !d.MirrorGuard.Reserve(now)) return false;
            _picture31O.Remove(d);
            return true;
        }

        private const string ParkedJoin = "zero subscribers: PC player only";

        private void CheckParkedStream(Device d, QuestAgentInfo status)
        {
            if (status.RtspClientCount == 0 && status.Interactive && !status.DeviceIdle)
            {
                Debug.WriteLine($"[MQ437] t={Environment.TickCount64} epoch={d.MirrorGuard.Epoch()} " +
                    $"parked={d.ParkedConfirmed} power={d.AutoMirrorReady} grace={d.JoinGraceActive(Environment.TickCount64)} " +
                    $"budget={d.MirrorGuard.ParkedDelay437(Environment.TickCount64)} exhausted={d.MirrorGuard.Exhausted()} " +
                    $"rx={d.Rtsp?.Receiving436} playerAge={d.Rtsp?.PlayerAgeMilliseconds}");
            }
            if (!d.ParkedConfirmed || !d.AutoMirrorReady || d.JoinGraceActive(Environment.TickCount64) || _isShuttingDown ||
                !ReferenceEquals(d.LastAgentStatus, status) || !Device.CanJoinParkedStream(status) ||
                d.HasIdentityNotice || !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) ||
                !string.Equals(status.DeviceId, d.AgentDeviceId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(status.RtspUrl, d.RtspUrl, StringComparison.Ordinal) ||
                !TryGetRtspEndpoint(d.RtspUrl, out string host, out _) ||
                !string.Equals(host, d.AgentHost, StringComparison.OrdinalIgnoreCase) ||
                _receiveGuard.IsBlocked(d.AgentDeviceId)) return;

            string key = GetDeviceOperationKey(d);
            if (_rtspMirroringControl.IsControlActive(key) ||
                _rtspMirroringControl.IsReceivingSuppressed(key)) return;
            lock (_rtspHealthLock)
            {
                if (_deviceRecoveryInProgress.Contains(key) || _rtspRecoveryPending.IsActive(key)) return;
            }
            if (d.Rtsp is { } tile &&
                (tile.Receiving436 || tile.PlayerAgeMilliseconds is >= 0 and < 5000 ||
                 AgentRtspRecoveryPolicy.HasRecentVideo(tile.HasVideoOutputEvidence,
                     tile.VideoEvidenceAgeMilliseconds))) return;
            // Same queue, budget, target, epoch and first-output checks as normal recovery.
            Debug.WriteLine($"[MQ432] player-only join session={d.Rtsp?.PlayerSessionGeneration} " +
                $"generation={status.StreamGeneration} clients={status.RtspClientCount} frames={status.EncodedFrameCount}");
            HardRestartRtspTile(d, ParkedJoin);
        }

        private async Task CheckRtspClientStallAsync(Device device)
        {
            if (device?.Rtsp == null) return;
            if (device.ParkedConfirmed && Device.CanJoinParkedStream(device.LastAgentStatus) &&
                device.Rtsp.PlayerSessionGeneration == 0) return;
            var player = device.Rtsp;
            int generation = player.PlayerSessionGeneration;
            long epoch = _rtspRecoveryEpochs.Capture(device);
            if (string.IsNullOrWhiteSpace(device.RtspUrl)) return;

            // RUNNING일 때만 stall 감지.
            // STARTING: 아직 준비 중이므로 stall 감지 대상 아님.
            // FROZEN/ERROR: Agent가 직접 restartCapture 하므로 WPF stall 감지 제외.
            bool streamRunning =
                string.Equals(device.StreamState, "RUNNING", StringComparison.OrdinalIgnoreCase);

            if (!streamRunning)
                return;

            string operationKey =
                GetDeviceOperationKey(device);
            string recoveryControlKey =
                operationKey;
            QuestAgentInfo? status =
                device.LastAgentStatus;
            bool statusCurrent =
                status != null &&
                RtspQualityProductionFeedPolicy
                    .IsStatusEvidenceCurrent(
                        status,
                        device.ConnectionDiagnostic
                            .Snapshot,
                        DateTimeOffset.UtcNow);
            bool manualStop =
                status != null &&
                ConnectionDiagnosticPolicy
                    .IsManualStop(status);
            if (!device.CanAutoRetry || !statusCurrent || manualStop || device.DeferIdleStall || _receiveGuard.IsBlocked(device.AgentDeviceId))
                return;
            bool receivingSuppressed =
                _rtspMirroringControl
                    .IsControlActive(
                        recoveryControlKey);
            bool missingClientCandidate =
                AgentRtspRecoveryPolicy
                    .ShouldReconnectMissingClient(
                        status?.StreamState,
                        status?.RtspClientCount,
                        statusCurrent,
                        manualStop,
                        false,
                        device.Rtsp
                            .PlayerAgeMilliseconds,
                        device.Rtsp
                            .VideoEvidenceAgeMilliseconds);
            bool regularStall =
                device.Rtsp.IsProbablyStalled();
            // A black frame alone is never a restart signal. Require both previously
            // progressing player counters to stop while the source is still advancing.
            bool darkStall = !missingClientCandidate && !regularStall &&
                !receivingSuppressed && device.ShowDarkWarning && device.HasFreshSource &&
                player.DarkStall && !device.HasIdentityNotice && !device.HasIdleHint &&
                !_rtspRecoveryPending.IsActive(operationKey);
            if (!missingClientCandidate && !regularStall && !darkStall)
                return;

            string restartCountKey =
                $"stall:{GetDeviceOperationKey(device)}";
            string cooldownKey =
                missingClientCandidate
                    ? $"missing-client:{operationKey}"
                    : restartCountKey;

            bool endpointRecovered = false;
            bool endpointReachable = true;
            if (missingClientCandidate)
            {
                endpointReachable =
                    await ProbeRtspEndpointAsync(
                        device.RtspUrl,
                        _recoveryLifetimeCts.Token);
                if (!_rtspRecoveryEpochs.IsCurrent(device, epoch) ||
                    !AgentRtspRecoveryPolicy.IsCurrentPlayer(device.Rtsp, player, player.PlayerSessionGeneration, generation))
                    return;
                lock (_rtspHealthLock)
                {
                    bool hadPrevious =
                        _lastRtspProbeReachable
                            .TryGetValue(
                                operationKey,
                                out bool previous);
                    endpointRecovered =
                        AgentRtspRecoveryPolicy
                            .DidRtspEndpointBecomeReachable(
                                hadPrevious,
                                previous,
                                endpointReachable);
                    _lastRtspProbeReachable[
                        operationKey] =
                        endpointReachable;
                }

                if (!endpointReachable)
                {
                    return;
                }
            }

            if (
                receivingSuppressed &&
                (!missingClientCandidate ||
                 !endpointRecovered))
            {
                return;
            }
            if (
                receivingSuppressed &&
                _rtspMirroringControl
                    .TryStartReachabilityRecoveryProbe(
                        recoveryControlKey,
                        DateTimeOffset.UtcNow,
                        "RtspEndpointReachable"))
            {
                device.AdaptiveMirroringPhase =
                    RtspMirroringControlPhase
                        .RecoveryProbe;
                device.MirrorError =
                    "화면 연결을 다시 확인하고 있습니다.";
            }

            if (darkStall && !CanHardRestartRtsp("dark:" + operationKey, cooldownMs: 300000))
                return;
            if (!CanHardRestartRtsp(
                    cooldownKey,
                    cooldownMs:
                            missingClientCandidate
                            ? 8_000
                            : 20_000))
            {
                return;
            }

            Debug.WriteLine(
                $"[StallRecovery] {device.Name} WPF player stalled. " +
                $"missingClient={missingClientCandidate} " +
                $"endpointRecovered={endpointRecovered} " +
                $"ageMs={device.Rtsp.VideoEvidenceAgeMilliseconds:F0} " +
                "HardRestart only (Agent capture 재시작 안 함)");

            // WPF 플레이어 문제와 Agent Capture 문제를 분리.
            // RestartCaptureAsync를 여기서 호출하면:
            //   RTSP 서버 재생성 → VLC 재연결 → stall 재감지 → 무한 루프
            // WPF 타일만 재생성하여 VLC가 현재 RTSP 세션에 다시 붙게 합니다.
            await HardRestartRtspTileAsync(
                device,
                darkStall ? "dark with stalled transport: WPF player only" :
                endpointRecovered
                    ? "client reachability: RTSP endpoint restored"
                    : "client stall: WPF player restart only",
                recoveryEpoch: epoch);
        }

        private static async Task<bool> ProbeRtspEndpointAsync(
            string rtspUrl,
            CancellationToken cancellationToken)
        {
            if (!TryGetRtspEndpoint(
                    rtspUrl,
                    out string host,
                    out int port))
            {
                return false;
            }

            using var timeout =
                CancellationTokenSource
                    .CreateLinkedTokenSource(
                        cancellationToken);
            timeout.CancelAfter(
                TimeSpan.FromMilliseconds(750));
            try
            {
                using var client =
                    new TcpClient();
                await client.ConnectAsync(
                    host,
                    port,
                    timeout.Token);
                return client.Connected;
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            catch (SocketException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        /// <summary>
        /// Agent streamState 복구 감지 시 RTSP 타일 자동 하드 재시작
        /// RTSP 포트에 직접 TCP 접속하지 않고 Agent 상태값만 사용합니다.
        /// </summary>
        private async Task CheckRtspRecoveryAsync(
            Device device,
            string? streamState)
        {
            if (device == null ||
                device.HasIdentityNotice ||
                string.IsNullOrWhiteSpace(device.RtspUrl))
                return;

            if (!TryGetRtspEndpoint(
                    device.RtspUrl,
                    out _,
                    out _))
                return;

            string key =
                GetDeviceOperationKey(device);
            string expectedDeviceId =
                device.AgentDeviceId;
            string expectedHost =
                device.AgentHost ??
                GetHostOnly(device.Ip) ??
                string.Empty;
            int expectedPort =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            string expectedRtspUrl =
                device.RtspUrl;
            int expectedPlayerGeneration =
                device.Rtsp?.PlayerSessionGeneration ?? 0;
            long? expectedNetworkRevision =
                device.LastAgentStatus?
                    .ManagementNetworkRevision;

            // RUNNING만 활성 상태로 간주.
            // STARTING: 아직 준비 중이므로 down으로 기록합니다. RUNNING으로 전환될 때 HardRestart합니다.
            // FROZEN, ERROR, STOPPED, IDLE 시에는 _rtspWasDown에 등록 →
            // Agent가 RUNNING으로 복구될 때 HardRestart를 합니다.
            bool isStreaming =
                string.Equals(streamState, "RUNNING", StringComparison.OrdinalIgnoreCase);

            // RTSP 포트에 직접 TCP 연결하지 않습니다.
            // Agent가 RUNNING이 아니면 down으로 기록만 합니다.
            if (!isStreaming)
            {
                lock (_rtspHealthLock)
                {
                    _rtspWasDown.Add(key);
                }

                return;
            }

            bool shouldRestart = false;

            lock (_rtspHealthLock)
            {
                shouldRestart =
                    _rtspWasDown.Contains(key);
            }

            // A power transition alone is not a failure. Let the existing renderer recover.
            if (!shouldRestart && device.MirrorGuard.NeedsResume() &&
                device.Rtsp is {IsPlaying:true,IsFrozen:false} running &&
                (running.Receiving436 || AgentRtspRecoveryPolicy.HasRecentVideo(running.HasVideoOutputEvidence,running.VideoEvidenceAgeMilliseconds)))
                return;
            // A missed staggered start has neither player age nor a down marker.
            // The post-poll join below owns this case, even after a sleep.
            if (Device.CanJoinParkedStream(device.LastAgentStatus) &&
                (device.Rtsp == null || device.Rtsp.PlayerSessionGeneration == 0) && !shouldRestart) return;
            if (!device.CanAutoRetry || (!shouldRestart && !device.MirrorGuard.NeedsResume()))
                return;

            if (!CanHardRestartRtsp(key, cooldownMs: 12000))
                return;

            long recoveryEpoch =
                _rtspRecoveryEpochs.Capture(device);
            bool targetCurrent =
                await Dispatcher.InvokeAsync(
                    () =>
                        IsRtspRecoveryTargetCurrent(
                            device,
                            expectedDeviceId,
                            expectedHost,
                            expectedPort,
                            expectedRtspUrl,
                            expectedPlayerGeneration,
                            expectedNetworkRevision,
                            requireRunning: true),
                    DispatcherPriority.Normal);
            if (!targetCurrent)
            {
                return;
            }

            bool restartCompleted =
                await HardRestartRtspTileAsync(
                    device,
                    "RTSP recovered by Agent streamState",
                    recoveryEpoch: recoveryEpoch);

            if (AgentRtspRecoveryPolicy
                    .ShouldConsumeDownMarker(
                        cooldownPassed: true,
                        restartCompleted))
            {
                lock (_rtspHealthLock)
                {
                    _rtspWasDown.Remove(key);
                }
            }
        }


        public async Task<List<(string ip, int port)>> ScanPortsAsync(
            List<string> ips, int portStart, int portEnd, IProgress<int>? progress = null, CancellationToken token = default)
        {
            var openPorts = new ConcurrentBag<(string, int)>();
            int maxParallel = 400;
            var throttler = new SemaphoreSlim(maxParallel);
            var tasks = new List<Task>();
            int completed = 0, totalPort = ips.Count * (portEnd - portStart + 1);
            int reportInterval = Math.Max(totalPort / 100, 1);

            try
            {
                // 가능성 높은 5555 선탐색
                foreach (var ip in ips)
                {
                    if (token.IsCancellationRequested) break;
                    await throttler.WaitAsync(token);
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            if (await TryConnectPort(ip, 5555, token))
                                openPorts.Add((ip, 5555));
                        }
                        catch { }
                        finally
                        {
                            int done = Interlocked.Increment(ref completed);
                            if (done % reportInterval == 0 || done == totalPort)
                                progress?.Report(done);
                            throttler.Release();
                        }
                    }, token));
                }

                // 범위 스캔
                foreach (var ip in ips)
                {
                    for (int port = portStart; port <= portEnd; port++)
                    {
                        if (port == 5555) continue;
                        if (token.IsCancellationRequested) break;
                        await throttler.WaitAsync(token);
                        var t = ScanPortAsync(ip, port, openPorts, throttler, () =>
                        {
                            int done = Interlocked.Increment(ref completed);
                            if (done % reportInterval == 0 || done == totalPort)
                                progress?.Report(done);
                        }, token);
                        tasks.Add(t);
                    }
                }
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException) { }
            return openPorts.ToList();
        }

        private async Task ScanPortAsync(string ip, int port, ConcurrentBag<(string, int)> openPorts, SemaphoreSlim throttler, Action onComplete, CancellationToken token)
        {
            try
            {
                if (token.IsCancellationRequested) return;
                if (await TryConnectPort(ip, port, token))
                    openPorts.Add((ip, port));
            }
            catch { }
            finally
            {
                onComplete?.Invoke();
                throttler.Release();
            }
        }

        private static async Task<bool> TryConnectPort(string ip, int port, CancellationToken token)
        {
            try
            {
                using var client = new TcpClient();
                var connectTask = client.ConnectAsync(ip, port);
                var timeoutTask = Task.Delay(200, token); // 150→200ms: 포트 탄지 실패륙 감소
                var completedTask = await Task.WhenAny(connectTask, timeoutTask);
                return completedTask == connectTask && client.Connected;
            }
            catch { return false; }
        }

        private bool TryGetPkgIndex(object sender, out int index)
        {
            index = -1;
            var button = sender as Button;
            if (button == null || !int.TryParse(button.Tag as string, out index) || index < 0 || index >= _pkgNames.Length)
            {
                ShowMsg("패키지명이 올바르지 않습니다.");
                return false;
            }
            return true;
        }

        private void ShowMsg(string msg)
        {
            if (_isShuttingDown) return; // 종료 중에는 표시하지 않음

            void ShowInternal()
            {
                try
                {
                    if (this.IsLoaded && this.IsVisible)
                        MessageBox.Show(this, msg, "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                    else
                        MessageBox.Show(msg, "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"MessageBox 표시 중 오류: {ex.Message}");
                }
            }

            if (Dispatcher.CheckAccess()) ShowInternal();
            else Dispatcher.BeginInvoke((Action)ShowInternal);
        }

        private void AddDeviceButton_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();
            if (_scanCancelSource != null && !_scanCancelSource.IsCancellationRequested)
            {
                ShowMsg("다른 작업을 진행중입니다.");
                return;
            }

            AddDeviceWindow addDeviceWindow = new AddDeviceWindow(this);
            addDeviceWindow.Owner = this;
            addDeviceWindow.ShowInTaskbar = true;
            addDeviceWindow.Show();
        }

        public async void AddDevice(string name, string ip)
        {
            this.IsEnabled = false;
            if (_scanCancelSource != null && !_scanCancelSource.IsCancellationRequested)
            {
                ShowMsg("다른 작업을 진행중입니다.");
                this.IsEnabled = true;
                return;
            }

            // 사용자가 IP가 아닌 시리얼/텍스트를 입력한 경우 추가하지 않음
            if (!IsValidIpEndpoint(ip))
            {
                ShowMsg("IP 형식이 올바르지 않습니다. 예) 192.168.0.10:5555");
                this.IsEnabled = true;
                return;
            }

            if (Devices.Any(d => d.Ip.Split(':')[0] == ip))
            {
                ShowMsg($"{ip} 기기는 이미 연결되어 있습니다.");
                this.IsEnabled = true;
                return;
            }

            int portStart = 30000, portEnd = 49999;
            int totalPort = portEnd - portStart + 1;
            var progress = new ProgressWindow(this);
            progress.Owner = this;
            progress.ShowInTaskbar = true;
            progress.Show();

            try
            {
                var openPorts = await ScanPortsAsync(
                    new List<string> { ip }, portStart, portEnd,
                    new Progress<int>((done) => progress.SetProgress(done, totalPort)));

                // HTTP Agent only - manual ADB connection removed
                bool connected = false;
                foreach (var (openIp, port) in openPorts)
                {
                    string addr = $"{openIp}:{port}";
                    // Check if Agent is available
                    var status = await AgentApi.GetStatusAsync(openIp, port);
                    if (status != null && !string.IsNullOrEmpty(status.Serial))
                    {
                        connected = true;
                        AddDevice(new Device { Serial = status.Serial, Ip = addr, Status = "Connected", AgentHost = openIp, AgentStatusPort = port });
                        ShowMsg($"{name} 기기가 성공적으로 연결되었습니다.\nIP: {addr}");
                        break;
                    }
                }

                if (!connected) ShowMsg($"{name} 기기 연결 실패: 열려있는 포트가 없거나 연결에 실패했습니다.");
            }
            catch (Exception ex)
            {
                ShowMsg("기기 추가 중 오류가 발생했습니다: " + ex.Message);
            }
            finally
            {
                progress.Close();
                this.IsEnabled = true;
            }
        }

        private void AddDevice(Device device)
        {
            if (device == null || string.IsNullOrEmpty(device.Ip)) { ShowMsg("유효하지 않은 기기 정보입니다."); return; }

            // 같은 시리얼이 이미 컬렉션에 있으면 추가하지 않음 (UnknownSerial 제외)
            if (!string.IsNullOrWhiteSpace(device.Serial) &&
                !string.Equals(device.Serial, "UnknownSerial", StringComparison.OrdinalIgnoreCase) &&
                Devices.Any(d => string.Equals(d.Serial, device.Serial, StringComparison.OrdinalIgnoreCase)))
                return;

            // IP 대상인 경우에만: USB(비-IP)로 이미 연결된 Quest면 중복 추가 방지
            if (Devices.Any(d => d.Ip == device.Ip)) { ShowMsg($"{device.Name} 기기는 이미 목록에 있습니다."); return; }
            if (device.Status != "Connected") { ShowMsg($"{device.Name} 기기가 연결되어 있지 않습니다."); return; }

            if (!Hf31T.CanAdd(Devices.Count))
            {
                ShowMsg("목록에 20대가 있습니다. 사용하지 않는 기기를 목록에서 빼고 다시 추가하세요.");
                return;
            }
            device.BatteryLevel = 0; // Will be updated by status polling
            device.Name = _serialNameDic.TryGetValue(device.Serial, out string name) ? name : device.Serial;

            Devices.Add(device);
            AddDeviceEvent?.Invoke(device);
        }

        // ====================== 자동 미러링 (ItemsControl 타일 안) ======================
        private void Devices_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (Device d in _trackedDevices.Where(old =>
                         !Devices.Any(current => ReferenceEquals(current, old))).ToArray())
            {
                WatchClassroom(d,false);
                _trackedDevices.Remove(d);
                UnhookDevice(d);
                lock (_missLock)
                    _missCounts.Remove(GetDeviceOperationKey(d));
            }
            foreach (Device d in Devices)
            {
                if (!_trackedDevices.Add(d))
                    continue;
                WatchClassroom(d,true);
                lock (_missLock)
                    _missCounts[GetDeviceOperationKey(d)] = 0;
            }
            for (int index = 0; index < Devices.Count; index++)
                Devices[index].ManagementNumber = index + 1;
        }

        private void UnhookDevice(Device d)
        {
            if (d == null)
                return;

            if (_viewers31V.TryGetValue(d, out var removedViewer))
            {
                try
                {
                    removedViewer.Close();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[Device] Device window close failed: " +
                        $"{ex.GetType().Name}");
                }
            }
            InvalidateRtspRecovery(
                d,
                "device:removed");
            try
            {
                DisposeDeviceTile(d);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Device] RTSP dispose after removal failed: " +
                    $"{ex.GetType().Name}");
            }

            try { ReleaseSurface(d); }
            catch(Exception ex) { Debug.WriteLine($"[Mirror] Surface cleanup: {ex.GetType().Name}"); }
            string deviceId = d.AgentDeviceId?.Trim() ?? string.Empty;
            bool removed = !Devices.Any(current => string.Equals(current.AgentDeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (removed)
            {
                _receiveGuard.Block(deviceId, Interlocked.Read(ref _agentStatusRequestSequence), removed: true);
                lock (_rtspHealthLock)
                {
                    string key = GetDeviceOperationKey(d);
                    _rtspWasDown.Remove(key);
                    _lastRtspProbeReachable.Remove(key);
                    _restartWindows.Remove(key);
                }
            }
            if (removed && deviceId.Length > 0 &&
                _integrationVideoProbes.Remove(
                    deviceId,
                    out IntegrationVideoProbeWindow? probe) &&
                probe != null)
            {
                try
                {
                    probe.Close();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[Device] Integration probe close failed: " +
                        $"{ex.GetType().Name}");
                }
            }
        }

        private void Window_SourceInitialized(object? sender, EventArgs e)
        {
            if (System.Windows.PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source)
            {
                if (source.CompositionTarget is { } target)
                    target.BackgroundColor = System.Windows.Media.Color.FromRgb(11, 13, 27);
                MaximizeRestoreButton.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2) e.Handled = true;
                };
                source.AddHook(CaptionHook31Z);
                Closed += (_, _) =>
                {
                    if (ReferenceEquals(System.Windows.PresentationSource.FromVisual(this), source))
                        source.RemoveHook(CaptionHook31Z);
                };
            }
        }

        private IntPtr CaptionHook31Z(IntPtr hwnd, int message, IntPtr hit, IntPtr data, ref bool handled)
        {
            const int NonClientDoubleClick = 0x00A3;
            const int Caption = 2;
            if (message == NonClientDoubleClick && hit == (IntPtr)Caption &&
                IsLoaded && !_isShuttingDown && !_applyingWorkArea && WindowState != WindowState.Minimized)
            {
                handled = true;
                ToggleBounds31Z();
            }
            return IntPtr.Zero;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            StartupTimeline.Record("main-window-loaded");
            if (!_initialProfileStarted)
            {
                _initialProfileStarted = true;
                _initialProfileTask = DetectInitialProfileAsync();
            }

            StartDesk31V();
        }

        private void Window_ContentRendered(object? sender, EventArgs e)
        {
            ContentRendered -= Window_ContentRendered;
            StartupTimeline.Record("main-window-content-rendered");
            _ = StartupTimeline.FlushAsync();
            _ = EnsureRtspComponentsAsync();
            _ = InitializeCpuSamplingAsync();
            _ = ShowCapacityGuide31Async();

            _automaticDiscoveryUiTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(125)
            };
            _automaticDiscoveryUiTimer.Tick +=
                AutomaticDiscoveryUiTimer_Tick;
            _automaticDiscoveryUiTimer.Start();

            NetworkChange.NetworkAddressChanged +=
                NetworkAddressChanged;
            _automaticDiscoveryTask =
                AutomaticDiscoveryLoopAsync(
                    _recoveryLifetimeCts.Token);
        }

        private void NetworkAddressChanged(object? sender, EventArgs e)
        {
            lock (_rtspHealthLock)
            {
                Interlocked.Increment(
                    ref _automaticDiscoveryNetworkGeneration);
                Interlocked.Increment(
                    ref _agentDiscoveryGeneration);
            }
            _automaticDiscoveryBackoff.Reset();

            try
            {
                _automaticDiscoveryWake.Release();
            }
            catch (SemaphoreFullException)
            {
            }

            Debug.WriteLine(
                "[Discovery] Network address change queued for automatic rediscovery");
        }

        private async Task AutomaticDiscoveryLoopAsync(
            CancellationToken cancellationToken)
        {
            StartupTimeline.Record("automatic-discovery-loop-start");

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    int generation =
                        Volatile.Read(
                            ref _automaticDiscoveryNetworkGeneration);
                    try
                    {
                        await RunAutomaticDiscoveryCycleAsync(
                            generation,
                            cancellationToken);
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(
                            $"[Discovery] Automatic cycle failed: " +
                            $"{ex.GetType().Name}: {ex.Message}");
                    }

                    try
                    {
                        bool networkChanged =
                            await _automaticDiscoveryWake.WaitAsync(
                                TimeSpan.FromSeconds(5),
                                cancellationToken);
                        if (networkChanged)
                        {
                            await Task.Delay(
                                350,
                                cancellationToken);
                        }
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Discovery] Automatic loop failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                StartupTimeline.Record("automatic-discovery-loop-stop");
            }
        }

        private async Task RunAutomaticDiscoveryCycleAsync(
            int networkGeneration,
            CancellationToken cancellationToken)
        {
            await _agentDiscoveryGate.WaitAsync(
                cancellationToken);
            try
            {
                // During injected outages UpdateStatus still polls both pinned agents.
                if (IntegrationTestRuntime.ReceiveIsolation &&
                    _receiveGuard.IsBlocked(IntegrationTestRuntime.LoadInjectedTargets()[1].DeviceId))
                    return;

                if (cancellationToken.IsCancellationRequested ||
                    networkGeneration !=
                        Volatile.Read(
                            ref _automaticDiscoveryNetworkGeneration))
                {
                    return;
                }

                var registrations = _agentNameRecoveryStore
                    .ExportDocument()
                    .Registrations
                    .Where(record =>
                        AgentIdentity.IsValidDeviceId(
                            record.DeviceId) &&
                        !string.IsNullOrWhiteSpace(
                            record.LastKnownIp))
                    .Select(record => new RegisteredAgentTarget
                    {
                        DeviceId = record.DeviceId,
                        Host = record.LastKnownIp!,
                        Port = 18080
                    })
                    .ToArray();

                double now = StartupTimeline.MonotonicMilliseconds;
                RegisteredAgentTarget[] dueTargets = registrations
                    .Where(target =>
                        _automaticDiscoveryBackoff.ShouldAttempt(
                            target.DeviceId,
                            (long)now))
                    .ToArray();

                AgentStatusResultRequestContext request =
                    await Dispatcher.InvokeAsync(
                        () =>
                            BeginAgentStatusResultRequest(
                                startsDiscovery: true,
                                cancellationToken,
                                networkGeneration),
                        DispatcherPriority.Normal,
                        cancellationToken);
                IReadOnlyList<QuestAgentInfo> discovered =
                    await AgentMdnsDiscovery
                        .DiscoverAutomaticallyAsync(
                            dueTargets,
                            mdnsTimeoutMs: 3_000,
                            registeredProbeTimeoutMs: 1_000,
                            onDiscovered: agent =>
                                QueueAutomaticAgent(
                                    agent,
                                    request),
                            cancellationToken);

                if (!IsAgentStatusResultRequestCurrent(
                        request))
                {
                    return;
                }

                AgentStatusResultRequestContext? collisionRequest =
                    WithNextAgentStatusSequence(request);
                if (collisionRequest == null)
                    return;
                foreach (IGrouping<string, QuestAgentInfo> collision in
                         discovered
                             .Where(agent =>
                                 AgentIdentity.IsValidDeviceId(
                                     agent.DeviceId))
                             .GroupBy(
                                 agent => agent.DeviceId,
                                 StringComparer.OrdinalIgnoreCase)
                             .Where(group =>
                                 group.Select(DiscoveryEndpoint)
                                     .Distinct(
                                         StringComparer.OrdinalIgnoreCase)
                                     .Count() > 1))
                {
                    foreach (QuestAgentInfo agent in collision)
                    {
                        QueueAutomaticAgent(
                            agent,
                            collisionRequest);
                    }
                }

                var foundIds = discovered
                    .Where(agent =>
                        AgentIdentity.IsValidDeviceId(
                            agent.DeviceId))
                    .Select(agent => agent.DeviceId.Trim())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                long completedAt =
                    (long)StartupTimeline.MonotonicMilliseconds;
                foreach (RegisteredAgentTarget target in dueTargets)
                {
                    if (foundIds.Contains(target.DeviceId))
                        _automaticDiscoveryBackoff.RecordSuccess(
                            target.DeviceId);
                    else
                        _automaticDiscoveryBackoff.RecordFailure(
                            target.DeviceId,
                            completedAt);
                }
            }
            finally
            {
                _agentDiscoveryGate.Release();
            }
        }

        private void QueueAutomaticAgent(
            QuestAgentInfo agent,
            AgentStatusResultRequestContext request)
        {
            if (agent == null ||
                request == null ||
                !AgentIdentity.IsValidDeviceId(agent.DeviceId) ||
                !IsAgentStatusResultRequestCurrent(request) ||
                string.IsNullOrWhiteSpace(agent.RtspUrl))
            {
                return;
            }

            if (Interlocked.CompareExchange(
                    ref _firstAgentDiscoveryRecorded,
                    1,
                    0) == 0)
            {
                StartupTimeline.Record(
                    "first-agent-discovered",
                    agent.DeviceId);
            }

            if (IntegrationTestRuntime.IsDiscoveryInjectionEnabled)
            {
                _agentNameRecoveryStore.ObserveConnection(
                    agent.DeviceId,
                    agent.Serial,
                    agent.Host,
                    DateTime.UtcNow);
                StartupTimeline.Record(
                    "test-agent-registered",
                    $"{agent.DeviceId}|{agent.Host}:{agent.StatusPort}");
            }

            _pendingAutomaticAgents.Enqueue(
                (agent,
                 request,
                 request.StatusSequence));
        }

        private async void AutomaticDiscoveryUiTimer_Tick(
            object? sender,
            EventArgs e)
        {
            if (_isShuttingDown ||
                _pendingAutomaticAgents.IsEmpty)
            {
                return;
            }

            _automaticDiscoveryUiTimer?.Stop();
            var batch =
                new Dictionary<
                    string,
                    (QuestAgentInfo Agent,
                     AgentStatusResultRequestContext Request,
                     long StatusSequence)>(
                    StringComparer.OrdinalIgnoreCase);

            while (_pendingAutomaticAgents.TryDequeue(
                       out (QuestAgentInfo Agent,
                            AgentStatusResultRequestContext Request,
                            long StatusSequence) item))
            {
                if (!IsAgentStatusResultRequestCurrent(
                        item.Request))
                {
                    continue;
                }

                string key =
                    $"{item.Agent.DeviceId}|" +
                    DiscoveryEndpoint(item.Agent);
                if (!batch.TryGetValue(
                        key,
                        out (QuestAgentInfo Agent,
                             AgentStatusResultRequestContext Request,
                             long StatusSequence) existing) ||
                    item.StatusSequence >=
                        existing.StatusSequence)
                {
                    batch[key] =
                        (item.Agent,
                         item.Request,
                         item.StatusSequence);
                }
            }

            try
            {
                await EnsureRtspComponentsAsync();
                if (_isShuttingDown)
                    return;

                int connectedCount = 0;
                if (IntegrationTestRuntime.IsEnabled &&
                    !IntegrationTestRuntime.UsesProductTile)
                {
                    connectedCount =
                        StartIntegrationVideoProbes(
                            batch.Values
                                .Where(item =>
                                    IsAgentStatusResultRequestCurrent(
                                        item.Request))
                                .Select(item => item.Agent)
                                .ToArray());
                }
                else
                {
                    foreach (IGrouping<
                                     long,
                                     (QuestAgentInfo Agent,
                                      AgentStatusResultRequestContext Request,
                                      long StatusSequence)>
                                 group in batch.Values
                                     .Where(item =>
                                         IsAgentStatusResultRequestCurrent(
                                             item.Request))
                                     .GroupBy(
                                         item =>
                                             item.StatusSequence)
                                     .OrderBy(
                                         group =>
                                             group.Key))
                    {
                        connectedCount +=
                            ApplyRtspAgentsToDeviceTiles(
                                group
                                    .Select(
                                        item =>
                                            item.Agent)
                                    .ToArray(),
                                group.First().Request,
                                stopMissingAgents: false);
                    }
                }

                if (IntegrationTestRuntime.UsesProductTile &&
                    string.Equals(
                        IntegrationTestRuntime.ProductTileStage,
                        IntegrationTestRuntime.ProductTileStageDiagnostic,
                        StringComparison.OrdinalIgnoreCase))
                {
                    ApplyIntegrationDiagnosticOverlay();
                }

                if (connectedCount > 0 &&
                    Interlocked.CompareExchange(
                        ref _firstAgentConnectionRecorded,
                        1,
                        0) == 0)
                {
                    StartupTimeline.Record(
                        "first-agent-connected",
                        $"count={connectedCount}");
                    _ = StartupTimeline.FlushAsync();
                }
            }
            catch (OperationCanceledException)
                when (_isShuttingDown)
            {
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Discovery] Automatic UI apply failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                if (!_isShuttingDown)
                    _automaticDiscoveryUiTimer?.Start();
            }
        }

        private int StartIntegrationVideoProbes(
            IReadOnlyList<QuestAgentInfo> agents)
        {
            if (_rtspLibVlc == null ||
                _rtspQualityManager == null)
                return 0;

            foreach (QuestAgentInfo agent in agents)
            {
                if (_integrationVideoProbes.ContainsKey(
                        agent.DeviceId))
                    continue;

                var probe =
                    new IntegrationVideoProbeWindow(
                        _rtspLibVlc,
                        agent,
                        _rtspQualityManager,
                        _operationProfile);
                _integrationVideoProbes[
                    agent.DeviceId] = probe;
                probe.Start(
                    Math.Max(
                        1,
                        agents.Count));
            }
            return _integrationVideoProbes.Count;
        }

        private void ApplyIntegrationDiagnosticOverlay()
        {
            ConnectionDiagnosticSnapshot[] samples =
            [
                LayoutDiagnostic("화면 연결 복구 중", "↻", ConnectionDiagnosticSeverity.Warning),
                LayoutDiagnostic("신규 영상 미확인", "◔", ConnectionDiagnosticSeverity.Warning),
                LayoutDiagnostic("화면 공유가 중지됨", "■", ConnectionDiagnosticSeverity.Critical),
                LayoutDiagnostic("화면 공유 확인 필요", "◇", ConnectionDiagnosticSeverity.Warning),
                LayoutDiagnostic("연결 끊김", "⌁", ConnectionDiagnosticSeverity.Critical),
                LayoutDiagnostic("기기 등록 확인 필요", "⚠", ConnectionDiagnosticSeverity.Critical),
                LayoutDiagnostic("기기 정보 확인 중", "…", ConnectionDiagnosticSeverity.Information),
                LayoutDiagnostic("절전 추정", "◐", ConnectionDiagnosticSeverity.Information),
                LayoutDiagnostic("화면 연결 준비 중", "◌", ConnectionDiagnosticSeverity.Information),
                LayoutDiagnostic("화면 공유를 잠시 멈춤", "Ⅱ", ConnectionDiagnosticSeverity.Information),
                LayoutDiagnostic("Agent에서 화면 공유 확인 필요", "◇", ConnectionDiagnosticSeverity.Warning)
            ];
            int sampleIndex = 0;
            foreach (Device device in Devices)
            {
                device.ApplyConnectionDiagnostic(
                    samples[sampleIndex % samples.Length]);
                sampleIndex++;
            }

            QueueIntegrationDiagnosticScreenshot();
        }

        private static ConnectionDiagnosticSnapshot LayoutDiagnostic(
            string title,
            string icon,
            ConnectionDiagnosticSeverity severity) =>
            new()
            {
                Code = "MQ-TEST-LAYOUT",
                Title = title,
                Guidance =
                    "한글과 긴 문장을 포함한 제품 타일 진단 오버레이입니다. " +
                    "영상 경로와 레이아웃 반복 전환을 검증합니다.",
                ActionText = "다시 연결",
                Icon = icon,
                Severity = severity,
                IsVisible = true,
                IsRecovering = title.Contains("중", StringComparison.Ordinal),
                CanRequestReconnect = true
            };

        private void QueueIntegrationDiagnosticScreenshot()
        {
            int expectedDeviceCount =
                IntegrationTestRuntime.LoadInjectedTargets().Count;
            if (!IntegrationTestRuntime.IsEnabled ||
                Devices.Count == 0 ||
                (expectedDeviceCount > 0 &&
                    Devices.Count != expectedDeviceCount) ||
                _integrationDiagnosticScreenshotPending ||
                _integrationDiagnosticScreenshotSaved)
            {
                return;
            }

            _integrationDiagnosticScreenshotPending = true;
            _ = Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle,
                new Action(SaveIntegrationDiagnosticScreenshot));
        }

        private void SaveIntegrationDiagnosticScreenshot()
        {
            _integrationDiagnosticScreenshotPending = false;
            if (_integrationDiagnosticScreenshotSaved)
            {
                return;
            }

            try
            {
                UpdateLayout();
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                int pixelWidth = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
                int pixelHeight = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
                if (pixelWidth <= 0 || pixelHeight <= 0)
                {
                    Console.Error.WriteLine(
                        "Integration diagnostic screenshot skipped: window has no renderable area.");
                    return;
                }

                var bitmap = new RenderTargetBitmap(
                    pixelWidth,
                    pixelHeight,
                    96 * dpi.DpiScaleX,
                    96 * dpi.DpiScaleY,
                    PixelFormats.Pbgra32);
                bitmap.Render(this);

                string directory =
                    Path.Combine(
                        IntegrationTestRuntime.DataRoot,
                        "Screenshots");
                Directory.CreateDirectory(directory);
                string path =
                    Path.Combine(
                        directory,
                        "diagnostic-layout.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(path);
                encoder.Save(stream);
                _integrationDiagnosticScreenshotSaved = true;
                Console.Error.WriteLine(
                    $"Integration diagnostic screenshot saved. pixels={pixelWidth}x{pixelHeight}");
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine(
                    $"Integration diagnostic screenshot failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine(
                    $"Integration diagnostic screenshot failed: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine(
                    $"Integration diagnostic screenshot failed: {ex.Message}");
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(
                    $"Integration diagnostic screenshot failed: {ex.Message}");
            }
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            if (_applyingWorkArea) return;
            if (WindowState == WindowState.Maximized) MaximizeToWorkArea();
            if (MaximizeRestoreButton != null)
                MaximizeRestoreButton.Content = _sizedToWorkArea ? "❐" : "□";
        }

        private void MaximizeToWorkArea()
        {
            var work = CurrentMonitorWorkArea();
            var restore = WindowState == WindowState.Maximized ? RestoreBounds :
                new System.Windows.Rect(Left, Top, ActualWidth, ActualHeight);
            if (!_sizedToWorkArea && !restore.IsEmpty &&
                double.IsFinite(restore.X) && double.IsFinite(restore.Y) &&
                restore.Width > 0 && restore.Height > 0)
            {
                _normalClientBounds = new System.Windows.Rect(
                    restore.X - work.Left, restore.Y - work.Top, restore.Width, restore.Height);
            }
            FitToMonitor(work, fill: true);
        }

        // ========== 안정화된 FindInItemTemplate ==========

        public T FindInItemTemplate<T>(ItemsControl itemsControl, object item, string elementName)
            where T : FrameworkElement
        {
            var container = itemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
            if (container == null)
            {
                // UpdateLayout은 전체 레이아웃 트리를 강제 재계산하므로 꼭 필요할 때만 호출
                if (itemsControl.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
                    itemsControl.UpdateLayout();
                container = itemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                if (container == null) return null;
            }

            container.ApplyTemplate();

            if (container is ContentPresenter cp)
            {
                var tpl = cp.ContentTemplate ?? itemsControl.ItemTemplate;
                if (tpl != null)
                {
                    try
                    {
                        var el = tpl.FindName(elementName, cp) as T;
                        if (el != null) return el;
                    }
                    catch (InvalidOperationException)
                    {
                        // 템플릿 미적용 예외 → fallback
                    }
                }
            }

            return FindVisualChildByName<T>(container, elementName);
        }

        private static T FindVisualChildByName<T>(DependencyObject parent, string name)
            where T : FrameworkElement
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T fe && fe.Name == name)
                    return fe;

                var result = FindVisualChildByName<T>(child, name);
                if (result != null) return result;
            }
            return null;
        }

        // =============== 타일 내부 수동 버튼 ===============
        private async void RefreshTile_Click(object sender, RoutedEventArgs e)
        {
            if (CardDevice(sender) is not Device device)
                return;

            await RequestManualReconnectAsync(device);
        }

        internal Task RequestManualReconnectAsync(Device device) => Reconnect31KAsync(device, false);

        private async void Field31K_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem item || item.CommandParameter is not Device d ||
                !Devices.Contains(d) || _isShuttingDown || d.HasIdentityNotice ||
                !AgentIdentity.IsValidDeviceId(d.AgentDeviceId)) return;
            string action = item.Tag as string ?? "";
            _mark31K?.Invoke($"slot={d.DisplayNumber} {action}");
            if (action == "player")
            {
                await Reconnect31KAsync(d, true);
                if (!_isShuttingDown && Devices.Contains(d) && d.LastManualRecoveryState != "REQUESTED")
                    MessageBox.Show(this, d.LastManualRecoveryMessage+"\n실제 영상이 정상이라면 ⋯에서 정상 확인을 선택하세요.", "PC 영상 다시 열기");
                return;
            }
            d.Mark31K(action switch {
                "black" => "검은 화면 신고", "freeze" => "정지 화면 신고",
                "headset" => "기기도 가상 배경", "capture" => "PC만 가상 배경", _ => null });
        }

        private async Task Reconnect31KAsync(Device device, bool pcOnly, AutoPlayer31Z? automatic31Z=null)
        {
            ArgumentNullException.ThrowIfNull(device);
            ConnectionDiagnosticSnapshot captureIntentDiagnostic =
                device.ConnectionDiagnostic.Snapshot;
            CaptureIntentCommandContext captureIntentContext =
                CaptureIntentCommandContext.Create(
                    device.LastAgentStatus?.AutoCapturePause,
                    RtspQualityProductionFeedPolicy
                        .IsStatusEvidenceCurrent(
                            device.LastAgentStatus,
                            captureIntentDiagnostic,
                            DateTimeOffset.UtcNow));
            if (automatic31Z==null)
            {
                device.LastManualRecoveryState = "REQUESTED";
                device.LastManualRecoveryMessage = string.Empty;
                device.LastManualRecoveryDurationMs = 0;
            }

            if (automatic31Z!=null && !automatic31Z.Current()) return;
            if (device.HasIdentityConflict)
            {
                MessageBox.Show(
                    "DeviceId 충돌 상태입니다. 다른 기기의 응답으로 " +
                    "복구 명령을 보내지 않습니다.");
                return;
            }

            CancelAdaptiveMirroringControl(
                device,
                "manual-reconnect");

            string host = !string.IsNullOrWhiteSpace(device.AgentHost)
                ? device.AgentHost
                : GetHostOnly(device.Ip);

            if (string.IsNullOrWhiteSpace(host))
            {
                if (automatic31Z!=null) return;
                MessageBox.Show("Agent 주소를 찾을 수 없습니다.");
                return;
            }
            string operationKey =
                GetDeviceOperationKey(device);

            using var recoveryCts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    _recoveryLifetimeCts.Token);
            recoveryCts.CancelAfter(TimeSpan.FromSeconds(90));
            long recoveryEpoch = 0;
            bool recoveryStarted = false;
            lock (_rtspHealthLock)
            {
                if (automatic31Z!=null) automatic31Z.Reason="busy";
                if (_rtspRecoveryPending.IsActive(
                        operationKey))
                {
                    return;
                }

                if (_deviceRecoveryInProgress.Add(operationKey))
                {
                    if (_rtspRecoveryEpochs
                        .TryRegisterManualRecovery(
                            device,
                            recoveryCts,
                            out recoveryEpoch))
                    {
                        recoveryStarted = true;
                    }
                    else
                    {
                        _deviceRecoveryInProgress.Remove(
                            operationKey);
                    }
                }
            }

            if (!recoveryStarted)
            {
                if (automatic31Z==null) MessageBox.Show("이 기기는 이미 새로고침 중입니다.");
                return;
            }
            device.SetManualReconnectInProgress(true);

            int port =
                device.AgentStatusPort > 0
                    ? device.AgentStatusPort
                    : 18080;
            var stopwatch = Stopwatch.StartNew();
            MirroringRecoveryResult? result = null;
            bool recoverySlotAcquired = false;

            try
            {
                if (automatic31Z!=null) automatic31Z.Reason="gate";
                await _deviceRecoveryGate.WaitAsync(
                    recoveryCts.Token);
                recoverySlotAcquired = true;

                if (automatic31Z!=null && !automatic31Z.Current()) return;
                if (automatic31Z!=null) automatic31Z.Reason="preflight";
                result = pcOnly
                    ? await LocalPlayer31KAsync(device, host, port, recoveryCts.Token, recoveryEpoch, automatic31Z)
                    : await RecoverMirroringAsync(
                    device,
                    host,
                    port,
                    recoveryCts.Token,
                    recoveryEpoch,
                    captureIntentContext);

                if (_isShuttingDown)
                    return;

                if (automatic31Z!=null)
                {
                    automatic31Z.Verified=result.Success;
                    if (automatic31Z.Started)
                        automatic31Z.Reason=result.Success ? "output_verified" : "restart_unverified";
                    return;
                }
                if (result.Success)
                {
                    device.MirrorError = null;
                }
                else
                {
                    device.MirrorError = result.Message;
                }
            }
            catch (OperationCanceledException)
                when (!_isShuttingDown &&
                      !_rtspRecoveryEpochs.IsCurrent(
                          device,
                          recoveryEpoch))
            {
                result = MirroringRecoveryResult.Failure(
                    "중지 또는 기기 연결 변경으로 복구가 취소되었습니다.",
                    operationId: null,
                    streamGeneration: null,
                    level: 0);
            }
            catch (OperationCanceledException)
                when (_isShuttingDown ||
                      _recoveryLifetimeCts.IsCancellationRequested)
            {
            }
            catch (OperationCanceledException)
            {
                result = MirroringRecoveryResult.Failure(
                    "복구 제한 시간 초과",
                    operationId: null,
                    streamGeneration: null,
                    level: 0);
                if (automatic31Z==null && !_isShuttingDown)
                    device.MirrorError = result.Message;
            }
            catch (Exception ex)
            {
                result = MirroringRecoveryResult.Failure(
                    $"복구 처리 오류: {ex.Message}",
                    operationId: null,
                    streamGeneration: null,
                    level: 0);
                Debug.WriteLine($"[Recovery] {device.Name} unexpected: {ex}");
                if (automatic31Z==null && !_isShuttingDown)
                    device.MirrorError = result.Message;
            }
            finally
            {
                device.SetManualReconnectInProgress(false);
                if (recoverySlotAcquired)
                    _deviceRecoveryGate.Release();

                stopwatch.Stop();
                if (automatic31Z!=null && !automatic31Z.Verified &&
                    recoveryCts.IsCancellationRequested) automatic31Z.Reason="cancelled_or_timeout";
                if (automatic31Z==null)
                {
                    device.LastManualRecoveryDurationMs =
                        stopwatch.ElapsedMilliseconds;
                    device.LastManualRecoveryState =
                        result?.Success == true
                            ? "PASSED"
                            : "FAILED";
                    device.LastManualRecoveryMessage =
                        result?.Message ??
                        "복구 결과가 생성되지 않았습니다.";
                    device.LastManualRecoveryLevel =
                        result?.Level ?? 0;
                }
                lock (_rtspHealthLock)
                {
                    _rtspRecoveryEpochs
                        .ReleaseManualRecovery(
                            device,
                            recoveryCts);
                    _deviceRecoveryInProgress.Remove(
                        operationKey);
                }

                if (result != null && !_isShuttingDown)
                {
                    Debug.WriteLine(
                        $"[Recovery] device={device.Name} host={host} trigger={(automatic31Z==null ? "MANUAL" : "AUTO31Z")} " +
                        $"level={result.Level} success={result.Success} " +
                        $"operationId={result.OperationId ?? "-"} " +
                        $"generation={result.StreamGeneration?.ToString() ?? "-"} " +
                        $"elapsedMs={stopwatch.ElapsedMilliseconds} " +
                        $"message={result.Message}");
                }
            }
        }

        private sealed class MirroringRecoveryResult
        {
            public bool Success { get; init; }
            public int Level { get; init; }
            public string? OperationId { get; init; }
            public long? StreamGeneration { get; init; }
            public string Message { get; init; }

            public static MirroringRecoveryResult Completed(
                int level,
                string? operationId,
                long? streamGeneration,
                string message)
            {
                return new MirroringRecoveryResult
                {
                    Success = true,
                    Level = level,
                    OperationId = operationId,
                    StreamGeneration = streamGeneration,
                    Message = message
                };
            }

            public static MirroringRecoveryResult Failure(
                string message,
                string? operationId,
                long? streamGeneration,
                int level)
            {
                return new MirroringRecoveryResult
                {
                    Success = false,
                    Level = level,
                    OperationId = operationId,
                    StreamGeneration = streamGeneration,
                    Message = message
                };
            }
        }

        private static MirroringRecoveryResult DirectStopPreserved(QuestAgentInfo status) =>
            MirroringRecoveryResult.Failure(
                "화면 공유가 중지됐어요. 기기 Agent에서 수동 시작을 눌러 주세요.",
                operationId: null, streamGeneration: status.StreamGeneration, level: 0);

        private async Task<MirroringRecoveryResult> RecoverMirroringAsync(
            Device device,
            string host,
            int port,
            CancellationToken cancellationToken,
            long recoveryEpoch,
            CaptureIntentCommandContext captureIntentContext)
        {
            QuestAgentInfo? initialStatus =
                await GetStatusForRecoveryAsync(
                    device,
                    host,
                    port,
                    cancellationToken);

            if (initialStatus == null)
            {
                return MirroringRecoveryResult.Failure(
                    "Agent 상태를 확인할 수 없습니다.",
                    operationId: null,
                    streamGeneration: null,
                    level: 0);
            }

            Debug.WriteLine(
                $"[Recovery] device={device.Name} initial_state={initialStatus.StreamState} " +
                $"interactive={initialStatus.Interactive} idle={initialStatus.DeviceIdle} " +
                $"captureServiceAlive={initialStatus.CaptureServiceAlive} " +
                $"cleanup={initialStatus.CaptureCleanupInProgress} " +
                $"activeOperationId={initialStatus.ActiveCaptureOperationId ?? "-"} " +
                $"generation={initialStatus.StreamGeneration?.ToString() ?? "-"} " +
                $"frames={initialStatus.EncodedFrameCount?.ToString() ?? "-"} " +
                $"frameAgeMs={initialStatus.FrameAgeMs?.ToString() ?? "-"}");

            if (ConnectionDiagnosticPolicy.IsManualStop(initialStatus))
                return DirectStopPreserved(initialStatus);

            QuestAgentInfo? interactiveStatus = initialStatus;
            if (!IsInteractiveReady(
                    initialStatus,
                    legacyWakeCompleted: false))
            {
                EnsureManualRecoveryCurrent(
                    device,
                    recoveryEpoch,
                    cancellationToken);
                AgentCommandReply wakeReply =
                    await AgentApi.WakeScreenDetailedAsync(
                        host,
                        port,
                        keepAwake: true,
                        cancellationToken,
                        device.AgentDeviceId);

                AgentOperationInfo wakeOperation =
                    await ResolveCommandCompletionAsync(
                        host,
                        port,
                        wakeReply,
                        TimeSpan.FromSeconds(7),
                        allowAcceptedWithoutOperationId: initialStatus.ApiVersion < 7,
                        cancellationToken);

                if (wakeOperation?.Completed != true)
                {
                    return MirroringRecoveryResult.Failure(
                        $"화면 깨우기 실패: {wakeOperation?.Message ?? wakeReply?.Error}",
                        wakeOperation?.OperationId,
                        initialStatus.StreamGeneration,
                        level: 0);
                }

                interactiveStatus =
                    await WaitForInteractiveStatusAsync(
                        device,
                        host,
                        port,
                        TimeSpan.FromSeconds(8),
                        legacyWakeCompleted: true,
                        cancellationToken);
            }

            if (interactiveStatus == null ||
                !IsInteractiveReady(
                    interactiveStatus,
                    legacyWakeCompleted:
                        initialStatus.ApiVersion < 7))
            {
                return MirroringRecoveryResult.Failure(
                    "화면이 활성화되지 않았습니다.",
                    operationId: null,
                    streamGeneration: initialStatus.StreamGeneration,
                    level: 0);
            }

            if (ConnectionDiagnosticPolicy.IsManualStop(interactiveStatus))
                return DirectStopPreserved(interactiveStatus);

            QuestAgentInfo? statusBeforePlayer =
                await GetStatusForRecoveryAsync(
                    device,
                    host,
                    port,
                    cancellationToken) ??
                interactiveStatus;

            if (statusBeforePlayer == null ||
                !string.Equals(
                    statusBeforePlayer.DeviceId,
                    device.AgentDeviceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return MirroringRecoveryResult.Failure(
                    "등록된 기기 ID를 다시 확인하지 못했습니다.",
                    operationId: null,
                    streamGeneration: null,
                    level: 0);
            }

            if (ConnectionDiagnosticPolicy.IsManualStop(statusBeforePlayer))
                return DirectStopPreserved(statusBeforePlayer);
            // A detached output is intentional when the Agent has no RTSP subscriber.
            // Try PLAY first. This does not count as proof of fresh video.
            if (IsCaptureHealthy(statusBeforePlayer) ||
                (Device.CanJoinParkedStream(statusBeforePlayer) &&
                 TryGetRtspEndpoint(statusBeforePlayer.RtspUrl, out string parkedHost, out _) &&
                 string.Equals(parkedHost,host,StringComparison.OrdinalIgnoreCase)))
            {
                if (!_rtspRecoveryEpochs.IsCurrent(
                        device,
                        recoveryEpoch))
                {
                    return MirroringRecoveryResult.Failure(
                        "복구 도중 기기 세션이 변경되었습니다.",
                        operationId: null,
                        statusBeforePlayer.StreamGeneration,
                        level: 1);
                }

                EnsureManualRecoveryCurrent(
                    device,
                    recoveryEpoch,
                    cancellationToken);
                ApplyAgentRecoveryStatus(
                    device,
                    statusBeforePlayer);
                return await RecoverPlayerOnlyAsync(
                    host,
                    port,
                    device,
                    statusBeforePlayer,
                    cancellationToken,
                    recoveryEpoch);
            }

            EnsureManualRecoveryCurrent(
                device,
                recoveryEpoch,
                cancellationToken);
            AgentCommandReply restartReply =
                await AgentApi.RestartCaptureDetailedAsync(
                    host,
                    port,
                    cancellationToken,
                    device.AgentDeviceId,
                    allowManualStopResume: false,
                    captureIntentContext:
                        captureIntentContext);

            if (restartReply != null && string.Equals(
                    restartReply.Error,
                    "device_asleep",
                    StringComparison.OrdinalIgnoreCase))
            {
                EnsureManualRecoveryCurrent(
                    device,
                    recoveryEpoch,
                    cancellationToken);
                AgentCommandReply retryWakeReply =
                    await AgentApi.WakeScreenDetailedAsync(
                        host,
                        port,
                        keepAwake: true,
                        cancellationToken,
                        device.AgentDeviceId);

                AgentOperationInfo retryWakeOperation =
                    await ResolveCommandCompletionAsync(
                        host,
                        port,
                        retryWakeReply,
                        TimeSpan.FromSeconds(7),
                        allowAcceptedWithoutOperationId:
                            statusBeforePlayer.ApiVersion < 7,
                        cancellationToken);

                if (retryWakeOperation?.Completed != true)
                {
                    return MirroringRecoveryResult.Failure(
                        $"device_asleep 후 화면 깨우기 실패: " +
                        retryWakeOperation?.Message,
                        retryWakeOperation?.OperationId,
                        statusBeforePlayer.StreamGeneration,
                        level: 3);
                }

                interactiveStatus =
                    await WaitForInteractiveStatusAsync(
                        device,
                        host,
                        port,
                        TimeSpan.FromSeconds(
                            Math.Max(
                                8,
                                (restartReply.RetryAfterMs + 999) /
                                    1000)),
                        legacyWakeCompleted:
                            retryWakeOperation?.Completed == true,
                        cancellationToken);

                if (interactiveStatus != null && ConnectionDiagnosticPolicy.IsManualStop(interactiveStatus))
                    return DirectStopPreserved(interactiveStatus);
                if (interactiveStatus != null &&
                    retryWakeOperation is { Completed: true } &&
                    IsInteractiveReady(
                        interactiveStatus,
                        legacyWakeCompleted: true))
                {
                    EnsureManualRecoveryCurrent(
                        device,
                        recoveryEpoch,
                        cancellationToken);
                    restartReply =
                        await AgentApi.RestartCaptureDetailedAsync(
                            host,
                            port,
                            cancellationToken,
                            device.AgentDeviceId,
                            allowManualStopResume: false,
                            captureIntentContext:
                                captureIntentContext);
                }
            }

            AgentOperationInfo restartOperation =
                await ResolveCommandCompletionAsync(
                    host,
                    port,
                    restartReply,
                    TimeSpan.FromSeconds(45),
                    allowAcceptedWithoutOperationId:
                        statusBeforePlayer.ApiVersion < 7,
                    cancellationToken);

            if (restartOperation?.Completed != true)
            {
                return MirroringRecoveryResult.Failure(
                    $"Agent 캡처 복구 실패: " +
                    $"{restartOperation?.Message ?? restartReply?.Message ?? restartReply?.Error}",
                    restartOperation?.OperationId,
                    statusBeforePlayer.StreamGeneration,
                    level: 3);
            }

            QuestAgentInfo? readyStatus =
                await WaitForCaptureReadyAsync(
                    device,
                    host,
                    port,
                    statusBeforePlayer,
                    restartOperation,
                    TimeSpan.FromSeconds(12),
                    cancellationToken);

            if (readyStatus == null)
            {
                return MirroringRecoveryResult.Failure(
                    "Agent가 새 캡처 세션의 첫 프레임을 확인하지 못했습니다.",
                    restartOperation.OperationId,
                    TryGetOperationStreamGeneration(restartOperation),
                    level: 3);
            }

            if (!_rtspRecoveryEpochs.IsCurrent(
                    device,
                    recoveryEpoch))
            {
                return MirroringRecoveryResult.Failure(
                    "복구 도중 기기 세션이 변경되었습니다.",
                    restartOperation.OperationId,
                    readyStatus.StreamGeneration,
                    level: 3);
            }

            EnsureManualRecoveryCurrent(
                device,
                recoveryEpoch,
                cancellationToken);
            ApplyAgentRecoveryStatus(
                device,
                readyStatus);

            EnsureManualRecoveryCurrent(
                device,
                recoveryEpoch,
                cancellationToken);
            bool playerRestarted =
                await HardRestartRtspTileAsync(
                    device,
                    "manual refresh: capture session recovered",
                    cancellationToken,
                    recoveryEpoch);
            if (!playerRestarted)
            {
                return MirroringRecoveryResult.Failure(
                    "복구 세션이 변경되어 PC 플레이어를 시작하지 않았습니다.",
                    restartOperation.OperationId,
                    readyStatus.StreamGeneration,
                    level: 3);
            }

            bool playerReady =
                await WaitForPlayerReadyAsync(
                    device,
                    TimeSpan.FromSeconds(22),
                    cancellationToken);

            return playerReady
                ? MirroringRecoveryResult.Completed(
                    level: 3,
                    restartOperation.OperationId,
                    readyStatus.StreamGeneration,
                    "새 캡처 세션과 PC 플레이어가 정상화되었습니다.")
                : MirroringRecoveryResult.Failure(
                    "Agent 송출은 시작됐지만 PC 플레이어가 첫 영상을 받지 못했습니다.",
                    restartOperation.OperationId,
                    readyStatus.StreamGeneration,
                    level: 3);
        }

        internal static bool LiveSessionMatches(QuestAgentInfo? s, QuestAgentInfo baseline) =>
            s != null && s.StreamGeneration == baseline.StreamGeneration &&
            !string.IsNullOrEmpty(s.DeviceId) &&
            string.Equals(s.DeviceId, baseline.DeviceId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.RtspUrl, baseline.RtspUrl, StringComparison.Ordinal) &&
            s.StreamState == "RUNNING" && s.CaptureServiceAlive && !s.CaptureCleanupInProgress &&
            s.Interactive && !s.DeviceIdle && s.PowerSampleValid == true &&
            s.PowerSampleAgeMs is >= 0 and < 10000 &&
            (s.MirrorDisplayState is null or 2) && s.LastScreenEvent != "SCREEN_OFF" &&
            !ConnectionDiagnosticPolicy.IsManualStop(s);

        internal static bool FreshOutput(QuestAgentInfo s, QuestAgentInfo baseline) =>
            s.StreamGeneration is > 0 && s.StreamGeneration == baseline.StreamGeneration &&
            baseline.EncoderCadence?.Generation == baseline.StreamGeneration &&
            s.EncodedFrameCount > baseline.EncodedFrameCount && s.FrameAgeMs is >= 0 and < 2000 &&
            s.RtspClientCount > 0 && s.EncoderCadence?.Generation == s.StreamGeneration &&
            s.EncoderCadence?.OutputBuffers > baseline.EncoderCadence?.OutputBuffers &&
            s.EncoderCadence?.SyncFrames > baseline.EncoderCadence?.SyncFrames &&
            (s.EncoderCadence?.WakeGuard != 435 ||
             (s.EncoderCadence.LiveWriteAgeMs is >= 0 and < 2000 &&
              s.EncoderCadence.PushBusyMs is >= 0 and < 1500 &&
              s.EncoderCadence.WriteTimeouts == baseline.EncoderCadence?.WriteTimeouts));

        private async Task<MirroringRecoveryResult> LocalPlayer31KAsync(
            Device device, string host, int port, CancellationToken token, long epoch, AutoPlayer31Z? automatic31Z=null)
        {
            var original = device.LastAgentStatus;
            var tile = device.Rtsp;
            var session = tile?.PlayerSessionGeneration;
            var s = await GetStatusForRecoveryAsync(device, host, port, token);
            EnsureManualRecoveryCurrent(device, epoch, token);
            string key = GetDeviceOperationKey(device);
            if (s == null || original == null || !LiveSessionMatches(s, original) ||
                !AgentIdentity.IsValidDeviceId(device.AgentDeviceId) || device.HasIdentityNotice ||
                !string.Equals(device.AgentDeviceId, s.DeviceId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(s.RtspUrl, device.RtspUrl, StringComparison.Ordinal) ||
                !TryGetRtspEndpoint(s.RtspUrl, out string target, out _) ||
                !string.Equals(target, host, StringComparison.OrdinalIgnoreCase) ||
                !ReferenceEquals(tile,device.Rtsp) || session != device.Rtsp?.PlayerSessionGeneration ||
                s.StreamGeneration is not > 0 || s.RtspClientCount is not >= 0 ||
                _receiveGuard.IsBlocked(device.AgentDeviceId) || _rtspMirroringControl.IsReceivingSuppressed(key) ||
                _rtspMirroringControl.IsControlActive(key) || device.HasIdleHint ||
                !Devices.Contains(device) || _isShuttingDown ||
                (s.AutoCapturePause is JsonElement pause && pause.ValueKind == JsonValueKind.Object &&
                 pause.TryGetProperty("paused", out var paused) && paused.ValueKind != JsonValueKind.False))
                return MirroringRecoveryResult.Failure("기기·전원·공유 상태를 확인하세요. PC 재연결을 보류했어요.",null,s?.StreamGeneration,1);
            if (automatic31Z!=null && (!automatic31Z.Current() || s.ThermalStatus>=3 || !s.Interactive ||
                s.DeviceIdle || s.PowerSampleValid!=true || s.PowerSampleAgeMs is not (>=0 and <7000) ||
                s.FrameAgeMs is not (>=0 and <2000) || s.StreamGeneration!=original?.StreamGeneration ||
                ConnectionDiagnosticPolicy.IsManualStop(s)))
                return MirroringRecoveryResult.Failure("영상 자동 복구를 보류했어요.",null,s.StreamGeneration,1);
            if (automatic31Z!=null) automatic31Z.ValidatedAt=Environment.TickCount64;
            return await RecoverPlayerOnlyAsync(host,port,device,s,token,epoch,true,automatic31Z);
        }

        private async Task<MirroringRecoveryResult> RecoverPlayerOnlyAsync(
            string host, int port,
            Device device,
            QuestAgentInfo healthyStatus,
            CancellationToken cancellationToken,
            long recoveryEpoch, bool pcOnly = false, AutoPlayer31Z? automatic31Z=null)
        {
            EnsureManualRecoveryCurrent(
                device,
                recoveryEpoch,
                cancellationToken);
            var initial = healthyStatus;
            var tile = device.Rtsp;
            var meter = initial.EncoderCadence;
            bool measured = meter?.Generation is > 0 && meter.Generation == initial.StreamGeneration &&
                meter.OutputBuffers.HasValue && meter.SyncFrames.HasValue && initial.EncodedFrameCount.HasValue;
            MirroringRecoveryResult Inconclusive() => MirroringRecoveryResult.Failure(
                "PC 화면 갱신을 확인할 수 없어요. 움직임이 보이면 그대로 사용하세요.",
                null, initial.StreamGeneration, 1);
            if (measured && (!LiveSessionMatches(initial, initial) ||
                !TryGetRtspEndpoint(initial.RtspUrl, out string streamHost, out _) ||
                !string.Equals(host, streamHost, StringComparison.OrdinalIgnoreCase))) return Inconclusive();
            if (!pcOnly && !measured && initial.RtspClientCount > 0 && tile is { IsPlaying:true, IsFrozen:false })
                return Inconclusive();
            if (!pcOnly && measured && initial.RtspClientCount > 0 && tile != null && tile.IsPlaying)
            {
                var playerSession = tile.PlayerSessionGeneration;
                if (initial.LiveSyncSupported)
                {
                    var reply = await AgentApi.RequestLiveSyncAsync(host, port,
                        initial.StreamGeneration!.Value, initial.DeviceId, cancellationToken);
                    EnsureManualRecoveryCurrent(device, recoveryEpoch, cancellationToken);
                    if (reply?.IsAcceptedSuccess != true) return Inconclusive();
                }
                if (!ReferenceEquals(tile, device.Rtsp) || tile.PlayerSessionGeneration != playerSession)
                    return Inconclusive();
                var baseline436 = tile.DisplayRevision436;
                for (int probe = 0; probe < 6; probe++)
                {
                    await Task.Delay(800, cancellationToken);
                    EnsureManualRecoveryCurrent(device, recoveryEpoch, cancellationToken);
                    var next = await GetStatusForRecoveryAsync(device, host, port, cancellationToken);
                    EnsureManualRecoveryCurrent(device, recoveryEpoch, cancellationToken);
                    if (next == null || !LiveSessionMatches(next, initial) ||
                        !ReferenceEquals(tile, device.Rtsp) || tile.PlayerSessionGeneration != playerSession)
                        return Inconclusive();
                    healthyStatus = next;
                    if (FreshOutput(next, initial) && tile.IsPlaying && !tile.IsFrozen &&
                        tile.HasVideoOutputEvidence &&
                        tile.Receiving436 && tile.DarkOutput is false && tile.DisplayRecent436 && tile.DisplayRevision436 >= baseline436 + 2)
                        return MirroringRecoveryResult.Completed(1, null, initial.StreamGeneration,
                            "연결을 유지하고 새 영상과 재생 진행을 확인했습니다.");
                }
                // No restart on unavailable native counters or borderline progress.
                if (healthyStatus.RtspClientCount > 0 &&
                    (!FreshOutput(healthyStatus, initial) ||
                     (tile.IsPlaying && !tile.IsFrozen &&
                      (!tile.DisplayMeter436 || tile.DisplayRecent436 ||
                       tile.DisplayRevision436 != baseline436))))
                    return Inconclusive();
                if (healthyStatus.EncoderCadence?.Generation != initial.StreamGeneration ||
                    healthyStatus.EncoderCadence?.SyncFrames == null ||
                    healthyStatus.EncoderCadence?.OutputBuffers == null) return Inconclusive();
            }
            bool playerRestarted =
                await HardRestartRtspTileAsync(
                    device,
                    "manual refresh: player only",
                    cancellationToken,
                    recoveryEpoch,
                    automatic31Z);
            if (!playerRestarted)
            {
                return MirroringRecoveryResult.Failure(
                    "복구 세션이 변경되어 PC 플레이어를 시작하지 않았습니다.",
                    operationId: null,
                    healthyStatus.StreamGeneration,
                    level: 1);
            }

            bool playerReady =
                await WaitForPlayerReadyAsync(
                    device,
                    TimeSpan.FromSeconds(22),
                    cancellationToken);

            if (playerReady && !measured) return Inconclusive();
            if (playerReady && measured)
            {
                var replacement436 = device.Rtsp;
                if (replacement436 == null) return Inconclusive();
                var session436 = replacement436.PlayerSessionGeneration;
                var revision436 = replacement436.DisplayRevision436;
                bool verified = false;
                for (int i = 0; i < 6; i++)
                {
                    await Task.Delay(750, cancellationToken);
                    EnsureManualRecoveryCurrent(device, recoveryEpoch, cancellationToken);
                    var next = await GetStatusForRecoveryAsync(device, host, port, cancellationToken);
                    EnsureManualRecoveryCurrent(device, recoveryEpoch, cancellationToken);
                    if (next == null || !LiveSessionMatches(next, initial)) return Inconclusive();
                    if (!ReferenceEquals(device.Rtsp, replacement436) ||
                        replacement436.PlayerSessionGeneration != session436) return Inconclusive();
                    if (FreshOutput(next, healthyStatus) && replacement436.GetReadinessSnapshot().IsReady &&
                        replacement436.Receiving436 && replacement436.DarkOutput is false && replacement436.DisplayRecent436 && replacement436.DisplayRevision436 >= revision436 + 2)
                    {
                        verified = true;
                        break;
                    }
                }
                if (!verified) return Inconclusive();
            }
            return playerReady
                ? MirroringRecoveryResult.Completed(
                    level: 1,
                    operationId: null,
                    healthyStatus.StreamGeneration,
                    "Agent 송출을 유지한 채 PC 플레이어를 재연결했습니다.")
                : MirroringRecoveryResult.Failure(
                    "PC 플레이어에서 첫 영상을 확인하지 못했습니다. 기기의 화면 공유 상태를 확인하세요.",
                    operationId: null,
                    healthyStatus.StreamGeneration,
                    level: 1);
        }

        private void EnsureManualRecoveryCurrent(
            Device device,
            long recoveryEpoch,
            CancellationToken cancellationToken)
        {
            _rtspRecoveryEpochs.ThrowIfManualRecoveryInvalid(
                device,
                cancellationToken,
                recoveryEpoch);
        }

        private static async Task<AgentOperationInfo> ResolveCommandCompletionAsync(
            string host,
            int port,
            AgentCommandReply? reply,
            TimeSpan timeout,
            bool allowAcceptedWithoutOperationId,
            CancellationToken cancellationToken)
        {
            if (reply?.IsAcceptedSuccess != true)
            {
                return new AgentOperationInfo
                {
                    Exists = !string.IsNullOrWhiteSpace(reply?.OperationId),
                    Accepted = false,
                    Failed = true,
                    Retryable = reply?.Retryable == true,
                    OperationId = reply?.OperationId,
                    State = reply?.TimedOut == true
                        ? "TIMEOUT"
                        : "REJECTED",
                    Message = reply?.Message ?? reply?.Error ?? "Agent 명령이 거절되었습니다."
                };
            }

            if (reply.Completed)
            {
                return new AgentOperationInfo
                {
                    Exists = true,
                    Accepted = true,
                    Completed = true,
                    OperationId = reply.OperationId,
                    State = "COMPLETED",
                    Message = reply.Message
                };
            }

            if (string.IsNullOrWhiteSpace(reply.OperationId))
            {
                return allowAcceptedWithoutOperationId
                    ? new AgentOperationInfo
                    {
                        Exists = false,
                        Accepted = true,
                        Completed = true,
                        State = "COMPLETED",
                        Message = "legacy Agent accepted command"
                    }
                    : new AgentOperationInfo
                    {
                        Failed = true,
                        Retryable = false,
                        State = "PROTOCOL_ERROR",
                        Message = "Agent가 operationId 없이 명령을 접수했습니다."
                    };
            }

            return await AgentApi.WaitForOperationAsync(
                host,
                port,
                reply.OperationId,
                timeout,
                cancellationToken);
        }

        private static async Task<QuestAgentInfo?> WaitForInteractiveStatusAsync(
            Device device,
            string host,
            int port,
            TimeSpan timeout,
            bool legacyWakeCompleted,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();

            while (stopwatch.Elapsed < timeout)
            {
                cancellationToken.ThrowIfCancellationRequested();

                QuestAgentInfo? status =
                    await GetStatusForRecoveryAsync(
                        device,
                        host,
                        port,
                        cancellationToken);

                if (status != null &&
                    IsInteractiveReady(
                        status,
                        legacyWakeCompleted))
                    return status;

                await Task.Delay(250, cancellationToken);
            }

            return null;
        }

        private static async Task<QuestAgentInfo?> WaitForCaptureReadyAsync(
            Device device,
            string host,
            int port,
            QuestAgentInfo baseline,
            AgentOperationInfo operation,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            long? operationGeneration =
                TryGetOperationStreamGeneration(operation);

            while (stopwatch.Elapsed < timeout)
            {
                cancellationToken.ThrowIfCancellationRequested();

                QuestAgentInfo? status =
                    await GetStatusForRecoveryAsync(
                        device,
                        host,
                        port,
                        cancellationToken);

                if (IsNewCaptureReady(
                        status,
                        baseline,
                        operationGeneration))
                {
                    return status;
                }

                await Task.Delay(300, cancellationToken);
            }

            return null;
        }

        private static async Task<QuestAgentInfo?>
            GetStatusForRecoveryAsync(
                Device device,
                string host,
                int port,
                CancellationToken cancellationToken)
        {
            AgentStatusResult result =
                await AgentApi.GetStatusDetailedAsync(
                    host,
                    port,
                    TimeSpan.FromSeconds(2),
                    device.AgentDeviceId,
                    cancellationToken,
                    managerConnectionEvidence:
                        AgentIdentity.IsValidDeviceId(
                            device.AgentDeviceId));
            if (!result.IsSuccess)
                return null;
            return result.Status;
        }

        private static async Task<bool> WaitForPlayerReadyAsync(
            Device device,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            TimeSpan deadline = timeout;
            bool verificationGraceUsed = false;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                RtspTileViewModel player = device.Rtsp;
                RtspVideoReadiness readiness =
                    player?.GetReadinessSnapshot() ??
                    default;
                if (readiness.IsReady)
                {
                    return true;
                }

                if (player?.IsPlaying == true)
                {
                    player
                        .CaptureOutputSnapshotForVerification();
                }

                if (stopwatch.Elapsed >= deadline)
                {
                    if (!verificationGraceUsed &&
                        player?.IsOutputVerificationPending ==
                            true)
                    {
                        verificationGraceUsed = true;
                        deadline +=
                            TimeSpan.FromSeconds(2);
                    }
                    else
                    {
                        return false;
                    }
                }

                await Task.Delay(250, cancellationToken);
            }
        }

        private static bool IsInteractiveReady(
            QuestAgentInfo? status,
            bool legacyWakeCompleted)
            => MirroringReadinessPolicy.IsInteractiveReady(
                status,
                legacyWakeCompleted);

        private static bool IsCaptureHealthy(QuestAgentInfo status)
            => MirroringReadinessPolicy.IsCaptureHealthy(status);

        private static bool IsNewCaptureReady(
            QuestAgentInfo? status,
            QuestAgentInfo baseline,
            long? operationGeneration)
            => MirroringReadinessPolicy.IsNewCaptureReady(
                status,
                baseline,
                operationGeneration);

        private static long? TryGetOperationStreamGeneration(
            AgentOperationInfo? operation)
        {
            if (operation?.Details.ValueKind != JsonValueKind.Object)
                return null;

            if (!operation.Details.TryGetProperty(
                    "streamGeneration",
                    out JsonElement generationElement))
            {
                return null;
            }

            if (generationElement.ValueKind == JsonValueKind.Number &&
                generationElement.TryGetInt64(out long generation))
            {
                return generation;
            }

            if (generationElement.ValueKind == JsonValueKind.String &&
                long.TryParse(
                    generationElement.GetString(),
                    out generation))
            {
                return generation;
            }

            return null;
        }

        private static void ApplyAgentRecoveryStatus(
            Device device,
            QuestAgentInfo? status)
        {
            if (status == null)
                return;

            if (!string.IsNullOrWhiteSpace(status.RtspUrl) &&
                TryGetRtspEndpoint(
                    status.RtspUrl,
                    out _,
                    out _))
                device.RtspUrl = status.RtspUrl;

            if (!string.IsNullOrWhiteSpace(status.StreamState))
                device.StreamState = status.StreamState;
        }

        private void StopTile_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.CommandParameter is not Device device)
                return;

            InvalidateRtspRecovery(
                device,
                "tile:STOP");

            try
            {
                device.Rtsp?.Stop();
            }
            catch { }
        }

        private void OpenDiagnosticDetails_Click(
            object sender,
            RoutedEventArgs e)
        {
            if ((sender as Button)?.CommandParameter is not Device device)
                return;

            new ConnectionDiagnosticWindow(device)
            {
                Owner = this
            }.ShowDialog();
        }

        //====================== 디바이스 윈도우 영역 ======================

        private readonly Dictionary<Device,DeviceWindow> _viewers31V=new(ReferenceEqualityComparer.Instance);
        private DeviceWindow? _deviceWindow=>_viewers31V.Values.FirstOrDefault();
        private bool ViewerBusy31V=>_viewers31V.Values.Any(v=>v.HasActiveCommand);

        private void OpenPicked31V(object sender,RoutedEventArgs e)
        {
            if(_classTargets.Count==0 || !SelectionAgrees() || ScopeBlocked)return;
            var scope=_displayedScope;
            if(!ScopeUnchanged(scope,false))return;
            ClearBoard31U();
            foreach(var t in scope)
            {
                if(!ScopeUnchanged(scope,false))break;
                OpenDeviceWindow(t.Row);
            }
        }
        private void OpenDeviceWindow(Device device)
        {
            if (device == null || _isShuttingDown || !Devices.Any(d=>ReferenceEquals(d,device))) return;
            if (_viewers31V.TryGetValue(device,out var previous))
            {
                if (ReferenceEquals(previous.CurrentDevice,device) && previous.IdentityUnchanged)
                {
                    if (previous.WindowState==WindowState.Minimized) previous.WindowState=WindowState.Normal;
                    previous.Activate();
                    return;
                }
                if (previous.IsPresenting || previous.HasActiveCommand)
                {
                    ShowMsg("별도 창에서 발표 또는 기기 명령을 마친 뒤 다른 기기를 열어 주세요.");
                    return;
                }
                previous.Close();
                if (_viewers31V.ContainsKey(device))return;
            }

            if(_viewers31V.Count>=ClassroomScopeText.CommandLimit)return;
            EnsureRtspVideoViewAttachment(device);
            // Keep the teacher's projector alive when the manager is minimized.
            // OnClose and row removal still close this window before releasing LibVLC.
            var win = new DeviceWindow(this, device) { ShowInTaskbar = true };
            if(!IntegrationTestRuntime.IsEnabled)
            {
                var work=CurrentMonitorWorkArea();
                int slot=Enumerable.Range(0,ClassroomScopeText.CommandLimit)
                    .First(n=>!_viewers31V.Values.Any(other=>other.PlacementSlot31V==n));
                win.PlacementSlot31V=slot;
                var w=Math.Clamp(work.Width/2,win.MinWidth,1216);
                var h=Math.Clamp(work.Height/2,win.MinHeight,760);
                win.WindowStartupLocation=System.Windows.WindowStartupLocation.Manual;
                win.Width=w;win.Height=h;
                var dx=Math.Max(0,work.Width-w);
                var dy=Math.Max(0,work.Height-h);
                var step=slot/4;
                win.Left=work.Left+(slot%2==0?1:-1)*Math.Min(step*24,dx*.45)+dx*(slot%2);
                win.Top=work.Top+(slot/2%2==0?1:-1)*Math.Min(step*24,dy*.45)+dy*(slot/2%2);
            }
            _viewers31V.Add(device,win);
            win.Closed+=DeviceWindow_Closed;
            try { win.Show(); }
            catch(Exception ex)
            {
                Debug.WriteLine($"[Classroom] Detail open failed: {ex}");
                try { win.Close(); }
                catch(Exception closeError) { Debug.WriteLine(closeError); }
                DeviceWindow_Closed(win,EventArgs.Empty);
                ShowMsg("별도 창을 열 수 없습니다. 미러링 연결을 확인해 주세요.");
            }
        }

        private void DeviceWindow_Closed(object? sender, EventArgs e)
        {
            // 빠르게 연달아 열었을 때 새 인스턴스를 건드리지 않게 보호
            if(sender is DeviceWindow closed)
            {
                closed.Closed-=DeviceWindow_Closed;
                if(_viewers31V.TryGetValue(closed.CurrentDevice,out var current) && ReferenceEquals(current,closed))
                    _viewers31V.Remove(closed.CurrentDevice);
            }
        }

        // 오버레이 버튼 클릭(항상 동작)
        private void OpenDeviceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CardDevice(sender) is Device device)
                OpenDeviceWindow(device);
        }

        //====================== 상단 영역 ======================
        // 패널 전환
        private static readonly SolidColorBrush _sideActive = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#685AF7"));
        private static readonly SolidColorBrush _sideNormal = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#20243E"));

        private void SetSideButtonActive(Button active)
        {
            if (!ReferenceEquals(active,BtnMetaDevice))
            {
                ClassToolbar.Visibility=Visibility.Visible;
                SecondaryTools.Visibility=Visibility.Visible;
                CinemaButton.Content=ButtonLabels31X.Simple;
                SupportPane.Visibility=Visibility.Collapsed;
            }
            if (!ReferenceEquals(active,BtnXrGarden)) PanelXrGarden.Visibility=Visibility.Collapsed;
            PanelXrBrain.Visibility=Visibility.Collapsed;
            BtnXrGarden.Background=ReferenceEquals(active,BtnXrGarden)?_sideActive:_sideNormal;
            BtnMetaDevice.Background = ReferenceEquals(active, BtnMetaDevice) ? _sideActive : _sideNormal;
            BtnXrExperience.Background = ReferenceEquals(active, BtnXrExperience) ? _sideActive : _sideNormal;
            BtnXrCoding.Background = ReferenceEquals(active, BtnXrCoding) ? _sideActive : _sideNormal;
            BtnXrEnglish.Background = ReferenceEquals(active, BtnXrEnglish) ? _sideActive : _sideNormal;
            BtnMindStep.Background = ReferenceEquals(active, BtnMindStep) ? _sideActive : _sideNormal;
            PanelMindStep.Visibility = ReferenceEquals(active, BtnMindStep)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void BtnMetaDevice_Click(object sender, RoutedEventArgs e)
        {
            if(_catalogVisible)ShowAdventure(false);
            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;
            PanelMetaDevice.Visibility = Visibility.Visible;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnMetaDevice);
        }

        private void BtnXrExperience_Click(object sender, RoutedEventArgs e)
        {
            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;
            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelXrExperience.Visibility = Visibility.Visible;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnXrExperience);
        }

        private void BtnXrCoding_Click(object sender, RoutedEventArgs e)
        {
            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;
            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Visible;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnXrCoding);
        }

        private void BtnXrEnglish_Click(object sender, RoutedEventArgs e)
        {
            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;
            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Visible;
            SetSideButtonActive(BtnXrEnglish);
        }

        private void BtnMindStep_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;
            PanelMetaDevice.Visibility = Visibility.Collapsed;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            if (PanelXrGarden != null) PanelXrGarden.Visibility = Visibility.Collapsed;
            if (PanelXrBrain != null) PanelXrBrain.Visibility = Visibility.Collapsed;
            SetSideButtonActive(BtnMindStep);
        }

        private async void MindStepAppBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (sender is not Button button) return;
            if (!int.TryParse(button.Tag as string, out int scene) || scene < 0 || scene > PaintBattleScene) return;

            if (scene == PaintBattleScene)
            {
                if (ActivityPaintBattleOverlayElement != null)
                    ActivityPaintBattleOverlayElement.Visibility = Visibility.Visible;
                return;
            }

            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;

            await DispatchActivitySceneToFleetAsync(scene, null);
        }

        private async void ActivityPaintBattleLevelBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (sender is not Button button) return;
            if (!int.TryParse(button.Tag as string, out int level) || level < 0 || level > 2) return;

            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;

            await DispatchActivitySceneToFleetAsync(PaintBattleScene, level);
        }

        private async Task DispatchActivitySceneToFleetAsync(int scene, int? level, ClassroomTarget[]? reviewed = null)
        {
            if (scene < 0 || scene > PaintBattleScene) return;

            var scope = reviewed ?? ClassroomTargets();
            if (scope == null) return;
            if (reviewed == null && !IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.Activity,scene,level));
                return;
            }
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg("Agent로 연결된 기기가 없습니다. 먼저 Agent 검색을 실행하세요.");
                return;
            }

            await ExecuteReliableContentFleetAsync(
                targetDevices,
                MindStepPackages,
                command: "set_content",
                payload: CreateMindStepPayload(scene, level),
                resultTitle: $"액티비티: {GetMindStepSceneLabel(scene)}");

            if (!_isShuttingDown && !_isFleetLaunchRunning)
                NavigateToMultiScreenPanel();
        }

        public void NavigateToMultiScreenPanel()
        {
            if (_isShuttingDown || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke((Action)NavigateToMultiScreenPanel);
                return;
            }

            if (ActivityPaintBattleOverlayElement != null)
                ActivityPaintBattleOverlayElement.Visibility = Visibility.Collapsed;

            PanelMetaDevice.Visibility = Visibility.Visible;
            PanelXrExperience.Visibility = Visibility.Collapsed;
            PanelXrCoding.Visibility = Visibility.Collapsed;
            PanelXrEnglish.Visibility = Visibility.Collapsed;
            if (PanelMindStep != null)
                PanelMindStep.Visibility = Visibility.Collapsed;

            SetSideButtonActive(BtnMetaDevice);
            Activate();
        }

        internal static string GetMindStepSceneLabel(int scene)
        {
            return scene switch
            {
                0 => "색깔맞추기",
                1 => "타겟맞추기",
                2 => "강아지와 놀기",
                3 => "강아지 교감놀이",
                4 => "페인트 놀이",
                5 => "페인트 대결",
                _ => throw new ArgumentOutOfRangeException(nameof(scene))
            };
        }

        private static Dictionary<string, object> CreateMindStepPayload(int scene, int? level = null)
        {
            int normalizedLevel = level ?? scene;

            return new Dictionary<string, object>
            {
                ["scene"] = scene,
                ["stage"] = scene,
                ["level"] = normalizedLevel,
                ["lesson"] = -1,
                ["unit"] = -1,
                ["contentType"] = "mindsteps"
            };
        }

        public Task<DeviceContentLaunchResult> StartMindStepAppForDeviceAsync(
            Device device,
            int scene,
            int? level = null,
            CancellationToken cancellationToken = default)
        {
            if (!UpdateService.IsActivityEnabled())
            {
                return Task.FromResult(CreateDeviceContentFailure(
                    "FEATURE_NOT_ENABLED", "edition.txt에 Activity 옵션이 있어야 사용할 수 있습니다."));
            }

            if (scene < 0 || scene > PaintBattleScene)
            {
                return Task.FromResult(CreateDeviceContentFailure(
                    "INVALID_MINDSTEP_SCENE", "액티비티 Scene은 0~5 범위여야 합니다."));
            }

            if (device == null || string.IsNullOrWhiteSpace(device.AgentHost))
            {
                return Task.FromResult(CreateDeviceContentFailure(
                    "INVALID_DEVICE", "Agent로 연결된 기기가 없습니다."));
            }

            return ExecuteSingleDeviceContentAsync(
                device,
                MindStepPackages,
                command: "set_content",
                payload: CreateMindStepPayload(scene, level),
                cancellationToken: cancellationToken);
        }

        // ====================== 영어 앱 전용 버튼 ======================
        // 아이콘(Tag=0~9) 클릭 → --ei stage {Tag} 전달
        // Unity 수신: getIntExtra("stage", 0)
        private async void EnglishAppBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button)
            {
                return;
            }

            if (!int.TryParse(
                    button.Tag as string,
                    out int stage) ||
                stage < 0 ||
                stage > 9)
            {
                return;
            }

            await StartEnglishLessonAsync(stage);
        }

        private async Task StartEnglishLessonAsync(int stage, ClassroomTarget[]? reviewed = null)
        {
            var scope = reviewed ?? ClassroomTargets();
            if (scope == null) return;
            if (reviewed == null && !IntegrationTestRuntime.IsEnabled)
            {
                await ReviewLaunchAsync(scope, new ClassroomChoice(LessonGroup.English,stage));
                return;
            }
            var targetDevices = scope.ToList();

            if (targetDevices.Count == 0)
            {
                ShowMsg(
                    "Agent로 연결된 기기가 없습니다. " +
                    "먼저 Agent 검색을 실행하세요.");
                return;
            }

            PanelMetaDevice.Visibility =
                Visibility.Visible;
            PanelXrExperience.Visibility =
                Visibility.Collapsed;
            PanelXrCoding.Visibility =
                Visibility.Collapsed;
            PanelXrEnglish.Visibility =
                Visibility.Collapsed;
            SetSideButtonActive(BtnMetaDevice);

            string[] candidates =
                _pkgNames[13];

            var extras =
                new Dictionary<string, object>
                {
                    ["stage"] = stage,
                    ["level"] = stage,
                    ["contentType"] = "english"
                };

            await ExecuteReliableContentFleetAsync(
                targetDevices,
                candidates,
                command: "set_content",
                payload: extras,
                resultTitle: $"영어 앱 Stage {stage + 1}");
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            var settingsWin = new SettingWindow(
                this,
                SettingsService.Instance,
                Devices);
            settingsWin.Owner = this;
            settingsWin.ShowDialog();
        }

        // ====================== 공간 설정 초기화 ======================
        // Meta Quest OS v62+ 기준 실제 동작하는 방법 순서대로 시도:
        //
        // [방법 A] Guardian 데이터 파일 직접 삭제 (루트 불필요, ADB shell 권한으로 가능)
        //   - /data/data/com.oculus.guardian  (앱 데이터)
        //   - /sdcard/Android/data/com.oculus.guardian  (외부 저장소)
        //   삭제 후 com.oculus.guardian 프로세스를 kill → 재시작 시 빈 guardian으로 초기화됨
        //
        // [방법 B] Guardian 앱 데이터 클리어 (pm clear)
        //   adb shell pm clear com.oculus.guardian
        //   → 앱 데이터/캐시 전체 삭제, 공간 경계 초기화됨
        //
        // [방법 C] 시스템 재부팅
        //   adb shell reboot
        //   → 가장 확실, 단 재연결 필요
        //
        // 버튼 클릭 시 A → B 순서로 시도, 실패 시 C(재부팅) 여부를 사용자에게 묻는다
        private async void ResetGuardianBtn_Click(object sender, RoutedEventArgs e)
        {
            PlayClickSound();

            var connected = Devices
                .Where(d =>
                    d.Status == "Connected" &&
                    !d.HasIdentityConflict)
                .ToList();
            if (connected.Count == 0) { ShowMsg("연결된 기기가 없습니다."); return; }

            const string resetAppPkg = "com.StoryWing.ResetRoomDataApp";
            const string resetAppActivity = "com.unity3d.player.UnityPlayerActivity";

            var appResults = new ConcurrentBag<(string name, bool launched)>();

            // Use HTTP Agent launch instead
            var tasks = connected.Select(async device =>
            {
                try
                {
                    await AgentApi.LaunchAppAsync(
                        device.AgentHost,
                        device.AgentStatusPort,
                        resetAppPkg,
                        resetAppActivity,
                        expectedDeviceId:
                            device.AgentDeviceId);
                    appResults.Add((device.Name, true));
                }
                catch
                {
                    appResults.Add((device.Name, false));
                }
            }).ToList();
            await Task.WhenAll(tasks);

            int successCount = appResults.Count(r => r.launched);
            int failCount = appResults.Count(r => !r.launched);

            string summary = string.Join("\n", appResults
                .OrderBy(r => r.name)
                .Select(r => $"  {(r.launched ? "✅" : "❌")} {r.name}"));

            ShowMsg($"=== ResetRoomDataApp 실행 결과 ===\n\n{summary}\n\n" +
                    $"성공: {successCount}개  /  실패: {failCount}개");
        }

    }

    public sealed class BoolToVisibilityConverter : System.Windows.Data.IValueConverter
    {
        public static readonly BoolToVisibilityConverter Instance = new();
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c)
            => value is true ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c)
            => throw new NotImplementedException();
    }

    // ====================== Quest Agent Info ======================
    public sealed class LiveEncoderSample
    {
        [JsonPropertyName("adaptive441")] public JsonElement? Adaptive441 { get; set; }
        public long? WakeGuard { get; set; }
        public long? PushBusyMs { get; set; }
        public long? LastPushMs { get; set; }
        public long? MaxPushMs { get; set; }
        public long? SlowPushes { get; set; }
        public long? LiveWriteAgeMs { get; set; }
        public long? WriteTimeouts { get; set; }
        public long? OffSkips { get; set; }
        public long? WakeRequests { get; set; }
        public long? Generation { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? TargetFps { get; set; }
        public int? Bitrate { get; set; }
        public double? OutputFps { get; set; }
        public long? SyncFrames { get; set; }
        public long? OutputBuffers { get; set; }
        // Only optional profile metadata is polymorphic. Never coerce identity, grants or counters.
        [JsonIgnore]
        public bool Classroom { get; set; }
        [JsonIgnore]
        public string ClassroomMode { get; private set; } = "absent";
        [JsonPropertyName("classroom")]
        public JsonElement WireClassroom
        {
            get => JsonSerializer.SerializeToElement(
                Classroom ? "lesson" : ClassroomMode);
            set
            {
                ClassroomMode = value.ValueKind switch
                {
                    JsonValueKind.True => "lesson",
                    JsonValueKind.False => "legacy_off",
                    JsonValueKind.String => value.GetString() switch
                    {
                        "lesson" => "lesson",
                        "unsupported" => "unsupported",
                        "setup_fallback" => "setup_fallback",
                        "original" => "original",
                        "off" => "off",
                        "absent" => "absent",
                        _ => "unknown"
                    },
                    _ => "unknown"
                };
                Classroom = ClassroomMode == "lesson";
            }
        }
    }

    // One optional meter must not prevent discovery. Never relax the device identity contract.
    public sealed class OptionalEncoderConverter : JsonConverter<LiveEncoderSample>
    {
        public override LiveEncoderSample? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            try
            {
                return doc.RootElement.Deserialize<LiveEncoderSample>(options);
            }
            catch (JsonException error)
            {
                Debug.WriteLine($"[Status] Invalid encoderCadence at {error.Path}");
                return new LiveEncoderSample { WireClassroom = JsonSerializer.SerializeToElement("unknown") };
            }
        }

        public override void Write(Utf8JsonWriter writer, LiveEncoderSample value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }

    public sealed class QuestAgentInfo
    {
        public string Host { get; set; }
        public int StatusPort { get; set; }

        public string DeviceId { get; set; }
        public string Model { get; set; }
        public string Ip { get; set; }
        public string? DeviceName { get; set; }  // Quest Agent가 설정한 고유 식별 이름
        public string DeviceNameSource { get; set; } // custom / generated
        public long DeviceNameUpdatedAtMs { get; set; }
        public long DeviceNameRevision { get; set; }
        public bool DeviceNameExplicitlyCleared { get; set; }
        public bool DeviceIdAvailable { get; set; }
        public string DeviceIdState { get; set; }
        public string DeviceIdReason { get; set; }

        public int RtspPort { get; set; }
        public string RtspUrl { get; set; }
        [JsonIgnore]
        public bool IntegrationVideoEnabled { get; set; } = true;

        public int Battery { get; set; }
        public string StreamState { get; set; }
        public string AgentVersion { get; set; }

        // 추가 디바이스 정보
        public bool IsCharging { get; set; }
        public string ChargingStatus { get; set; }  // "Charging", "Not charging", "Full", etc.
        public int? Temperature { get; set; }       // 배터리 온도 (0.1도 단위)
        public bool? BatterySampleValid { get; set; }
        public long? BatterySampleAtElapsedMs { get; set; }
        public long? BatterySampleAgeMs { get; set; }
        public JsonElement? BatteryTrend { get; set; }
        public string Serial { get; set; }          // 시리얼 넘버
        public string AndroidVersion { get; set; }  // Android 버전
        public string BuildNumber { get; set; }     // 빌드 넘버

        public string DiscoverySource { get; set; }

        // 프레임 상태 (Agent가 제공 시, 없으면 null)
        public long? StreamGeneration { get; set; }
        public long? EncodedFrameCount { get; set; }
        public long? LastFrameAtMs { get; set; }
        public long? FrameAgeMs { get; set; }       // Agent가 직접 계산한 frameAge (ms)
        public long? StaticFrameReplayAgeMs { get; set; }
        public long? StateDurationMs { get; set; }  // 현재 상태가 지속된 시간 (ms)
        public int? RtspClientCount { get; set; }

        // 새로운 Agent API 속성 (선택적)
        public int ApiVersion { get; set; }
        public bool Interactive { get; set; }
        public int? MirrorDisplayState { get; set; }
        public bool DeviceIdle { get; set; }
        public bool? PowerSampleValid { get; set; }
        public long? PowerSampleAtElapsedMs { get; set; }
        public long? PowerSampleAgeMs { get; set; }
        public string LastScreenEvent { get; set; }
        public long? LastScreenEventAtElapsedMs { get; set; }
        public long? LastScreenEventAgeMs { get; set; }
        public string LastDeviceIdleEvent { get; set; }
        public long? LastDeviceIdleEventAtElapsedMs { get; set; }
        public long? LastDeviceIdleEventAgeMs { get; set; }
        public string LastPowerEvent { get; set; }
        public long? LastPowerEventAtElapsedMs { get; set; }
        public long? LastPowerEventAgeMs { get; set; }
        public string LastScreenPowerEvent { get; set; }
        public long? LastScreenPowerEventAtElapsedMs { get; set; }
        public long? LastScreenPowerEventAgeMs { get; set; }
        public long DeviceUptimeMs { get; set; }
        public JsonElement? LastApp { get; set; }
        public bool? ExternalPower { get; set; }
        public JsonElement? PerfPackage { get; set; }
        public JsonElement? LessonActiveSinceMs { get; set; }

        public int ThermalStatus { get; set; }
        public string ThermalStatusName { get; set; }
        public double? ThermalHeadroom { get; set; }
        public double BatteryTemperatureC { get; set; }

        public bool CaptureServiceAlive { get; set; }
        public bool CaptureCleanupInProgress { get; set; }

        public string ActiveCaptureOperationId { get; set; }
        public string LastCaptureError { get; set; }

        public int StreamWidth { get; set; }
        public int StreamHeight { get; set; }
        public int StreamFps { get; set; }
        public int StreamBitrate { get; set; }

        public bool KeepAliveEnabled { get; set; }
        public bool CpuWakeLockHeld { get; set; }
        public bool WifiLockHeld { get; set; }
        [JsonConverter(typeof(OptionalEncoderConverter))]
        public LiveEncoderSample? EncoderCadence { get; set; }
        [JsonIgnore]
        public bool EncoderMetadataInvalid => EncoderCadence?.ClassroomMode == "unknown";
        public bool LiveSyncSupported { get; set; }
        public JsonElement? ClassroomDisplay { get; set; }
        public bool? KeepAliveSampleValid { get; set; }
        public long? KeepAliveSampleAtElapsedMs { get; set; }
        public long? KeepAliveSampleAgeMs { get; set; }
        public bool? ManagementServerReady { get; set; }
        public string ManagementServerState { get; set; }
        public bool? ManagementNetworkAvailable { get; set; }
        public string ManagementIpv4 { get; set; }
        public long? ManagementNetworkRevision { get; set; }
        public bool? ManagerConnected { get; set; }
        public long? LastManagerRequestAtElapsedMs { get; set; }
        public bool CommandTargetValidationSupported { get; set; }
        public JsonElement? CaptureRecovery { get; set; }
        public JsonElement? AutoCapturePause { get; set; }
        [JsonIgnore]
        public DateTimeOffset? ReceivedAtUtc { get; set; }

        [JsonIgnore]
        public HashSet<string> ReportedFields { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public override string ToString()
        {
            return
                $"[{DiscoverySource}]\n" +
                $"Model: {Model}\n" +
                $"Host: {Host}:{StatusPort}\n" +
                $"IP: {Ip}\n" +
                $"Battery: {Battery}%{(IsCharging ? " (충전중)" : "")}\n" +
                $"Stream: {StreamState}\n" +
                $"RTSP: {RtspUrl}\n" +
                $"Version: {AgentVersion}\n" +
                $"Serial: {Serial}";
        }
    }

    public sealed class RegisteredAgentTarget
    {
        public string DeviceId { get; init; } = string.Empty;
        public string Host { get; init; } = string.Empty;
        public int Port { get; init; } = 18080;
        public string RtspHost { get; init; } = string.Empty;
        public int RtspPort { get; init; }
        public string Source { get; init; } = string.Empty;
    }

    // ====================== Agent mDNS Discovery ======================
    public static class AgentMdnsDiscovery
    {
        private const int FixedStatusPort = 18080;
        private const int AutomaticMaxConcurrentRequests = 8;
        private const int ManualMaxConcurrentRequests = 16;
        private const int ManualConnectTimeoutMs = 600;

        public static Task<List<QuestAgentInfo>>
            DiscoverAutomaticallyAsync(
                IReadOnlyList<RegisteredAgentTarget> registeredTargets,
                int mdnsTimeoutMs = 3_000,
                int registeredProbeTimeoutMs = 1_000,
                Action<QuestAgentInfo>? onDiscovered = null,
                CancellationToken cancellationToken = default)
            => DiscoverAutomaticallyWithEnvironmentAsync(
                registeredTargets,
                mdnsTimeoutMs,
                registeredProbeTimeoutMs,
                onDiscovered,
                cancellationToken,
                AgentDiscoveryEnvironment.Default);

        internal static async Task<List<QuestAgentInfo>>
            DiscoverAutomaticallyWithEnvironmentAsync(
                IReadOnlyList<RegisteredAgentTarget> registeredTargets,
                int mdnsTimeoutMs,
                int registeredProbeTimeoutMs,
                Action<QuestAgentInfo>? onDiscovered,
                CancellationToken cancellationToken,
                AgentDiscoveryEnvironment environment)
        {
            var found = new Dictionary<string, QuestAgentInfo>(
                StringComparer.OrdinalIgnoreCase);
            var metrics = new AgentDiscoveryMetrics();
            IReadOnlyList<RegisteredAgentTarget> injectedTargets =
                ReferenceEquals(
                    environment,
                    AgentDiscoveryEnvironment.Default)
                    ? IntegrationTestRuntime.LoadInjectedTargets()
                    : Array.Empty<RegisteredAgentTarget>();

            if (ReferenceEquals(
                    environment,
                    AgentDiscoveryEnvironment.Default) &&
                IntegrationTestRuntime.IsDiscoveryInjectionEnabled)
            {
                IReadOnlyList<QuestAgentInfo> injected =
                    await ProbeTargetsAsync(
                        injectedTargets
                            .Select(target => (target.Host, target.Port))
                            .ToArray(),
                        registeredProbeTimeoutMs,
                        AutomaticMaxConcurrentRequests,
                        "TestManifest",
                        metrics,
                        cancellationToken,
                        environment: environment);
                AddDiscovered(found, injected, onDiscovered);
                metrics.Log("test-manifest");
                return Sort(found.Values);
            }

            IReadOnlyList<QuestAgentInfo> registered =
                await ProbeRegisteredTargetsAsync(
                    registeredTargets ?? Array.Empty<RegisteredAgentTarget>(),
                    registeredProbeTimeoutMs,
                    AutomaticMaxConcurrentRequests,
                    metrics,
                    cancellationToken,
                    environment);
            AddDiscovered(found, registered, onDiscovered);

            HashSet<string> knownHosts = found.Values
                .Select(NormalizeHost)
                .Where(host => !string.IsNullOrWhiteSpace(host))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<QuestAgentInfo> mdns =
                await DiscoverByMdnsAsync(
                    mdnsTimeoutMs,
                    knownHosts,
                    AutomaticMaxConcurrentRequests,
                    metrics,
                    cancellationToken,
                    environment);
            AddDiscovered(found, mdns, onDiscovered);

            HashSet<string> foundIds = found.Values
                .Where(agent =>
                    AgentIdentity.IsValidDeviceId(agent.DeviceId))
                .Select(agent => agent.DeviceId.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            RegisteredAgentTarget[] missingTargets =
                (registeredTargets ?? Array.Empty<RegisteredAgentTarget>())
                .Where(target =>
                    target != null && AgentIdentity.IsValidDeviceId(target.DeviceId) &&
                    !foundIds.Contains(target.DeviceId))
                .ToArray();

            if (missingTargets.Length > 0)
            {
                await Task.Delay(250, cancellationToken);
                IReadOnlyList<QuestAgentInfo> retried =
                    await ProbeRegisteredTargetsAsync(
                        missingTargets,
                        registeredProbeTimeoutMs,
                        AutomaticMaxConcurrentRequests,
                        metrics,
                        cancellationToken,
                        environment);
                AddDiscovered(found, retried, onDiscovered);
            }

            metrics.Log("automatic");
            return Sort(found.Values);
        }

        public static Task<List<QuestAgentInfo>> DiscoverAsync(
            int mdnsTimeoutMs = 3000,
            int directScanTimeoutMs = 2500,
            CancellationToken cancellationToken = default,
            IReadOnlyList<RegisteredAgentTarget>? registeredTargets = null)
            => DiscoverWithProgressAsync(
                mdnsTimeoutMs,
                directScanTimeoutMs,
                null,
                null,
                cancellationToken,
                registeredTargets,
                AgentDiscoveryEnvironment.Default);

        internal static async Task<List<QuestAgentInfo>> DiscoverWithProgressAsync(
            int mdnsTimeoutMs,
            int directScanTimeoutMs,
            Action<int>? reportProgress,
            Action? reportRegisteredProbeStarted,
            CancellationToken cancellationToken,
            IReadOnlyList<RegisteredAgentTarget>? registeredTargets = null,
            AgentDiscoveryEnvironment? environment = null)
        {
            environment ??= AgentDiscoveryEnvironment.Default;
            var found = new Dictionary<string, QuestAgentInfo>(
                StringComparer.OrdinalIgnoreCase);
            var metrics = new AgentDiscoveryMetrics();
            IReadOnlyList<RegisteredAgentTarget> injectedTargets =
                environment.InitialManualTargets ??
                (ReferenceEquals(
                    environment,
                    AgentDiscoveryEnvironment.Default)
                    ? IntegrationTestRuntime.LoadInjectedTargets()
                    : Array.Empty<RegisteredAgentTarget>());

            if (environment.InitialManualTargets != null ||
                ReferenceEquals(
                    environment,
                    AgentDiscoveryEnvironment.Default) &&
                IntegrationTestRuntime.IsDiscoveryInjectionEnabled)
            {
                IReadOnlyList<QuestAgentInfo> injected =
                    await ProbeTargetsAsync(
                        injectedTargets
                            .Select(target => (target.Host, target.Port))
                            .ToArray(),
                        Math.Max(1_000, directScanTimeoutMs),
                        ManualMaxConcurrentRequests,
                        "TestManifest",
                        metrics,
                        cancellationToken,
                        environment: environment,
                        connectTimeoutMs: ManualConnectTimeoutMs);
                AddDiscovered(found, injected, null);
                await AddMissingRegisteredAgentsAsync(
                    found,
                    registeredTargets,
                    reportRegisteredProbeStarted,
                    metrics,
                    cancellationToken,
                    allowLoopback: true,
                    environment);
                metrics.Log("test-manifest");
                return Sort(found.Values);
            }

            IReadOnlyList<QuestAgentInfo> mdns =
                await DiscoverByMdnsAsync(
                    mdnsTimeoutMs,
                    new HashSet<string>(
                        StringComparer.OrdinalIgnoreCase),
                    ManualMaxConcurrentRequests,
                    metrics,
                    cancellationToken,
                    environment);
            AddDiscovered(found, mdns, null);

            HashSet<string> foundHosts = found.Values
                .Select(NormalizeHost)
                .Where(host => !string.IsNullOrWhiteSpace(host))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<QuestAgentInfo> direct =
                await DiscoverByDirectScanAsync(
                    directScanTimeoutMs,
                    foundHosts,
                    metrics,
                    reportProgress,
                    cancellationToken,
                    environment);
            AddDiscovered(found, direct, null);
            await AddMissingRegisteredAgentsAsync(
                found,
                registeredTargets,
                reportRegisteredProbeStarted,
                metrics,
                cancellationToken,
                allowLoopback: false,
                environment);

            metrics.Log("manual");
            return Sort(found.Values);
        }

        private static async Task AddMissingRegisteredAgentsAsync(
            Dictionary<string, QuestAgentInfo> found,
            IReadOnlyList<RegisteredAgentTarget>? registeredTargets,
            Action? reportRegisteredProbeStarted,
            AgentDiscoveryMetrics metrics,
            CancellationToken cancellationToken,
            bool allowLoopback,
            AgentDiscoveryEnvironment environment)
        {
            HashSet<string> foundIds = found.Values
                .Where(agent =>
                    AgentIdentity.IsValidDeviceId(agent.DeviceId))
                .Select(agent => agent.DeviceId.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            RegisteredAgentTarget[] missingTargets =
                SelectMissingRegisteredTargets(
                    registeredTargets ?? Array.Empty<RegisteredAgentTarget>(),
                    foundIds,
                    environment.AdapterSnapshot(),
                    allowLoopback);
            if (missingTargets.Length == 0)
                return;

            reportRegisteredProbeStarted?.Invoke();
            IReadOnlyList<QuestAgentInfo> recovered =
                await ProbeMissingRegisteredTargetsAsync(
                    missingTargets,
                    metrics,
                    cancellationToken,
                    environment: environment);
            AddDiscovered(found, recovered, null);
        }

        internal static RegisteredAgentTarget[]
            SelectMissingRegisteredTargets(
                IReadOnlyList<RegisteredAgentTarget> registeredTargets,
                IReadOnlySet<string> discoveredDeviceIds,
                IReadOnlyList<AgentNetworkAdapterSnapshot> adapters,
                bool allowLoopback = false)
        {
            IReadOnlyList<string> currentNetwork =
                AgentNetworkCandidateBuilder.Build(adapters);
            return (registeredTargets ?? Array.Empty<RegisteredAgentTarget>())
                .Where(target =>
                    target != null &&
                    AgentIdentity.IsValidDeviceId(target.DeviceId) &&
                    !discoveredDeviceIds.Contains(target.DeviceId.Trim()) &&
                    !string.IsNullOrWhiteSpace(target.Host) &&
                    (currentNetwork.Contains(
                         target.Host.Trim(),
                         StringComparer.OrdinalIgnoreCase) ||
                     allowLoopback &&
                     IPAddress.TryParse(
                         target.Host.Trim(),
                         out IPAddress? address) &&
                     IPAddress.IsLoopback(address)))
                .GroupBy(
                    target => target.DeviceId.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToArray();
        }

        internal static async Task<IReadOnlyList<QuestAgentInfo>>
            ProbeMissingRegisteredTargetsAsync(
                IReadOnlyList<RegisteredAgentTarget> targets,
                AgentDiscoveryMetrics metrics,
                CancellationToken cancellationToken,
                Func<RegisteredAgentTarget, CancellationToken,
                    Task<QuestAgentInfo?>>? probe = null,
                AgentDiscoveryEnvironment? environment = null)
        {
            if (targets.Count == 0)
                return Array.Empty<QuestAgentInfo>();

            using var stageTimeout =
                new CancellationTokenSource(TimeSpan.FromMilliseconds(1_500));
            using var linked =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    stageTimeout.Token);
            long stageDeadline =
                Stopwatch.GetTimestamp() +
                Stopwatch.Frequency * 3 / 2;
            Func<(string Host, int Port), CancellationToken,
                Task<QuestAgentInfo?>>? endpointProbe = null;
            if (probe != null)
            {
                Dictionary<string, RegisteredAgentTarget> targetsByEndpoint =
                    targets
                        .GroupBy(
                            target =>
                                $"{target.Host.Trim()}:{target.Port}",
                            StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(
                            group => group.Key,
                            group => group.First(),
                            StringComparer.OrdinalIgnoreCase);
                endpointProbe = (endpoint, token) =>
                {
                    RegisteredAgentTarget target =
                        targetsByEndpoint[
                            $"{endpoint.Host.Trim()}:{endpoint.Port}"];
                    return probe(target, token);
                };
            }

            IReadOnlyList<QuestAgentInfo> responses =
                await ProbeTargetsAsync(
                    targets
                        .Select(target => (target.Host, target.Port))
                        .ToArray(),
                    1_200,
                    8,
                    "ManualRegistered",
                    metrics,
                    linked.Token,
                    connectTimeoutMs: 1_200,
                    environment: environment,
                    probe: endpointProbe,
                    preserveCompletedOnCancellation: true,
                    userCancellationToken: cancellationToken,
                    resultDeadlineTimestamp: stageDeadline);
            if (stageTimeout.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                Debug.WriteLine(
                    "[Discovery] Manual registered retry reached its deadline.");
            }

            Dictionary<string, HashSet<string>> expectedIdsByEndpoint =
                targets
                    .GroupBy(
                        target =>
                            $"{target.Host.Trim()}:{target.Port}",
                        StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .Select(target => target.DeviceId.Trim())
                            .ToHashSet(StringComparer.OrdinalIgnoreCase),
                        StringComparer.OrdinalIgnoreCase);
            return responses
                .Where(agent =>
                    expectedIdsByEndpoint.TryGetValue(
                        $"{agent.Host}:{agent.StatusPort}",
                        out HashSet<string>? expectedIds) &&
                    AgentIdentity.IsValidDeviceId(agent.DeviceId) &&
                    expectedIds.Contains(agent.DeviceId.Trim()))
                .ToArray();
        }

        private static async Task<IReadOnlyList<QuestAgentInfo>>
            DiscoverByMdnsAsync(
                int timeoutMs,
                IReadOnlySet<string> skippedHosts,
                int maxConcurrency,
                AgentDiscoveryMetrics metrics,
                CancellationToken cancellationToken,
                AgentDiscoveryEnvironment environment)
        {
            IReadOnlyList<AgentMdnsEndpoint> responses;
                var resolverTimer = Stopwatch.StartNew();

            try
            {
                responses = await environment.MdnsResolver(
                    TimeSpan.FromMilliseconds(timeoutMs),
                    cancellationToken);
                    ObserveMdns(
                        environment,
                        new AgentMdnsObservation(
                            false,
                            responses.Count,
                            resolverTimer.ElapsedMilliseconds,
                            null));
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                    ObserveMdns(
                        environment,
                        new AgentMdnsObservation(
                            true,
                            0,
                            resolverTimer.ElapsedMilliseconds,
                            nameof(OperationCanceledException)));
                throw;
            }
            catch (Exception ex)
            {
                    ObserveMdns(
                        environment,
                        new AgentMdnsObservation(
                            false,
                            0,
                            resolverTimer.ElapsedMilliseconds,
                            ex.GetType().Name));
                Debug.WriteLine(
                    $"[Discovery] mDNS resolve failed: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                return Array.Empty<QuestAgentInfo>();
            }

            cancellationToken.ThrowIfCancellationRequested();

            var targets = new List<(string Host, int Port)>();
            foreach (AgentMdnsEndpoint endpoint in responses)
            {
                if (string.IsNullOrWhiteSpace(endpoint.Host) ||
                    endpoint.Port is <= 0 or > 65535 ||
                    skippedHosts.Contains(endpoint.Host))
                {
                    continue;
                }

                targets.Add((endpoint.Host, endpoint.Port));
            }

            return await ProbeTargetsAsync(
                targets,
                1_500,
                maxConcurrency,
                "mDNS",
                metrics,
                cancellationToken,
                environment: environment);
        }

        private static void ObserveMdns(
            AgentDiscoveryEnvironment environment,
            AgentMdnsObservation observation)
        {
            try
            {
                environment.MdnsObserver?.Invoke(observation);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[Discovery] mDNS observer failed: " +
                    $"{ex.GetType().Name}");
            }
        }

        private static async Task<IReadOnlyList<QuestAgentInfo>>
            ProbeRegisteredTargetsAsync(
                IReadOnlyList<RegisteredAgentTarget> targets,
                int timeoutMs,
                int maxConcurrency,
                AgentDiscoveryMetrics metrics,
                CancellationToken cancellationToken,
                AgentDiscoveryEnvironment environment)
        {
            var endpoints = targets
                .Where(target =>
                    target != null &&
                    !string.IsNullOrWhiteSpace(target.Host) &&
                    target.Port is > 0 and <= 65535)
                .GroupBy(
                    target =>
                        $"{target.Host.Trim()}:{target.Port}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Select(target => (
                    target.Host.Trim(),
                    target.Port))
                .ToArray();

            return await ProbeTargetsAsync(
                endpoints,
                timeoutMs,
                maxConcurrency,
                "Registered",
                metrics,
                cancellationToken,
                environment: environment,
                managerConnectionEvidence: true);
        }

        private static async Task<IReadOnlyList<QuestAgentInfo>>
            DiscoverByDirectScanAsync(
                int timeoutMs,
                IReadOnlySet<string> skippedHosts,
                AgentDiscoveryMetrics metrics,
                Action<int>? reportProgress,
                CancellationToken cancellationToken,
                AgentDiscoveryEnvironment environment)
        {
            string[] targets = AgentNetworkCandidateBuilder.Build(
                        environment.AdapterSnapshot())
                .Where(host => !skippedHosts.Contains(host))
                .ToArray();

            if (targets.Length == 0)
                return Array.Empty<QuestAgentInfo>();

            return await ProbeTargetsAsync(
                targets
                    .Select(host => (host, FixedStatusPort))
                    .ToArray(),
                Math.Max(500, timeoutMs),
                ManualMaxConcurrentRequests,
                "DirectScan:18080",
                metrics,
                cancellationToken,
                environment: environment,
                connectTimeoutMs: ManualConnectTimeoutMs,
                reportProgress: reportProgress);
        }

        private static async Task<IReadOnlyList<QuestAgentInfo>>
            ProbeTargetsAsync(
                IReadOnlyList<(string Host, int Port)> targets,
                int timeoutMs,
                int maxConcurrency,
                string source,
                AgentDiscoveryMetrics metrics,
                CancellationToken cancellationToken,
                bool managerConnectionEvidence = false,
                int? connectTimeoutMs = null,
                Action<int>? reportProgress = null,
                AgentDiscoveryEnvironment? environment = null,
                Func<(string Host, int Port), CancellationToken,
                    Task<QuestAgentInfo?>>? probe = null,
                bool preserveCompletedOnCancellation = false,
                CancellationToken? userCancellationToken = null,
                long? resultDeadlineTimestamp = null)
        {
            environment ??= AgentDiscoveryEnvironment.Default;
            var distinctTargets = targets
                .Where(target =>
                    !string.IsNullOrWhiteSpace(target.Host) &&
                    target.Port is > 0 and <= 65535)
                .GroupBy(
                    target =>
                        $"{target.Host}:{target.Port}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToArray();

            metrics.BeginTargetSet(
                targets.Select(
                    target => $"{target.Host}:{target.Port}"));
            if (distinctTargets.Length == 0)
                return Array.Empty<QuestAgentInfo>();

            using HttpMessageHandler? handler = probe == null
                ? environment.HttpHandlerFactory(connectTimeoutMs)
                : null;
            using HttpClient? http = handler == null
                ? null
                : new HttpClient(handler, disposeHandler: false)
                {
                    Timeout = TimeSpan.FromMilliseconds(timeoutMs)
                };
            using var throttler = new SemaphoreSlim(
                Math.Max(1, maxConcurrency),
                Math.Max(1, maxConcurrency));
            var results = new ConcurrentBag<QuestAgentInfo>();
            int completed = 0;
            int lastPercent = -1;
            var progressLock = new object();

            Task[] tasks = distinctTargets
                .Select(async target =>
                {
                    await throttler.WaitAsync(
                        cancellationToken);
                    try
                    {
                        using IDisposable request =
                            metrics.RequestScope();
                        QuestAgentInfo? agent =
                            probe != null
                                ? await probe(
                                    target,
                                    cancellationToken)
                                : await ProbeAgentAsync(
                                    http!,
                                    target.Host,
                                    target.Port,
                                    source,
                                    cancellationToken,
                                    managerConnectionEvidence);
                        if (agent != null &&
                            !cancellationToken.IsCancellationRequested &&
                            (!resultDeadlineTimestamp.HasValue ||
                             Stopwatch.GetTimestamp() <
                                resultDeadlineTimestamp.Value))
                            results.Add(agent);
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(
                            ex is JsonException wireError
                                ? $"[Discovery] JSON rejected at {wireError.Path} byte={wireError.BytePositionInLine}"
                                : $"[Discovery] Probe failed host=" +
                            $"{target.Host}:{target.Port} " +
                            $"{ex.GetType().Name}");
                    }
                    finally
                    {
                        throttler.Release();
                        if (reportProgress != null && !cancellationToken.IsCancellationRequested)
                        {
                            int percent =
                                Interlocked.Increment(ref completed) *
                                100 / distinctTargets.Length;
                            lock (progressLock)
                            {
                                if (percent > lastPercent)
                                {
                                    lastPercent = percent;
                                    reportProgress(percent);
                                }
                            }
                        }
                    }
                })
                .ToArray();

            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
                when (preserveCompletedOnCancellation &&
                      cancellationToken.IsCancellationRequested &&
                      !(userCancellationToken?.IsCancellationRequested ?? false))
            {
                return results.ToArray();
            }

            if (cancellationToken.IsCancellationRequested)
            {
                if (preserveCompletedOnCancellation &&
                    !(userCancellationToken?.IsCancellationRequested ?? false))
                {
                    return results.ToArray();
                }

                cancellationToken.ThrowIfCancellationRequested();
            }

            return results.ToArray();
        }

        private static async Task<QuestAgentInfo?> ProbeAgentAsync(
            HttpClient http,
            string host,
            int port,
            string source,
            CancellationToken cancellationToken,
            bool managerConnectionEvidence = false)
        {
            string url = $"http://{host}:{port}/status";
            using var request =
                new HttpRequestMessage(
                    HttpMethod.Get,
                    url);
            if (managerConnectionEvidence &&
                AgentDiscoveryRequestPolicy
                    .ShouldMarkManagerConnection(source))
            {
                request.Headers.TryAddWithoutValidation(
                    "X-MultiQuest-Manager",
                    "MultiQuest-1");
            }
            using HttpResponseMessage response =
                await http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseContentRead,
                    cancellationToken);
            response.EnsureSuccessStatusCode();
            string json =
                await response.Content
                    .ReadAsStringAsync(cancellationToken);

            QuestAgentInfo? info =
                JsonSerializer.Deserialize<QuestAgentInfo>(
                    json,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
            if (info == null)
                return null;

            bool looksLikeAgent =
                !string.IsNullOrWhiteSpace(info.DeviceId) ||
                !string.IsNullOrWhiteSpace(info.RtspUrl) ||
                !string.IsNullOrWhiteSpace(info.AgentVersion);
            if (!looksLikeAgent)
                return null;

            info.Host = host;
            info.StatusPort = port;
            IntegrationTestRuntime.ApplyEndpointOverrides(
                info,
                host,
                port);
            info.IntegrationVideoEnabled =
                IntegrationTestRuntime.IsVideoTarget(
                    host,
                    port);
            if (IntegrationTestRuntime.UsesProductTile &&
                !string.Equals(
                    IntegrationTestRuntime.ProductTileStage,
                    IntegrationTestRuntime.ProductTileStageVideo,
                    StringComparison.OrdinalIgnoreCase))
            {
                info.StreamState = "STOPPED";
            }
            info.DiscoverySource = source;
            if (string.IsNullOrWhiteSpace(info.Ip) ||
                info.Ip == "0.0.0.0")
            {
                info.Ip = host;
            }

            return info;
        }

        private static void AddDiscovered(
            Dictionary<string, QuestAgentInfo> found,
            IEnumerable<QuestAgentInfo> agents,
            Action<QuestAgentInfo>? onDiscovered)
        {
            foreach (QuestAgentInfo agent in agents)
            {
                int previousCount = found.Count;
                AddUnique(found, agent);
                if (found.Count != previousCount ||
                    found.Values.Any(existing =>
                        ReferenceEquals(existing, agent)))
                {
                    onDiscovered?.Invoke(agent);
                }
            }
        }

        private static void AddUnique(
            Dictionary<string, QuestAgentInfo> found,
            QuestAgentInfo? agent)
        {
            if (agent == null)
                return;

            bool validId = AgentIdentity.IsValidDeviceId(
                agent.DeviceId);
            string baseKey = validId
                ? agent.DeviceId
                : $"{agent.Host}:{agent.StatusPort}";
            string key = baseKey;

            if (validId &&
                found.TryGetValue(
                    baseKey,
                    out QuestAgentInfo? existingIdentity) &&
                existingIdentity != null &&
                (existingIdentity.StatusPort != agent.StatusPort ||
                !string.Equals(
                    existingIdentity.Host,
                    agent.Host,
                    StringComparison.OrdinalIgnoreCase)))
            {
                key =
                    $"{baseKey}@{agent.Host}:{agent.StatusPort}";
            }

            if (found.TryGetValue(key, out QuestAgentInfo? existing))
            {
                if (existing.DiscoverySource?.StartsWith(
                        "DirectScan",
                        StringComparison.OrdinalIgnoreCase) == true &&
                    agent.DiscoverySource?.Equals(
                        "mDNS",
                        StringComparison.OrdinalIgnoreCase) == true)
                {
                    found[key] = agent;
                }

                return;
            }

            found[key] = agent;
        }

        private static string NormalizeHost(QuestAgentInfo agent) =>
            AgentIdentity.NormalizeHost(
                agent?.Host ?? agent?.Ip) ?? string.Empty;

        private static List<QuestAgentInfo> Sort(
            IEnumerable<QuestAgentInfo> agents) =>
            agents
                .OrderBy(agent => agent.DeviceId)
                .ThenBy(agent => agent.Host)
                .ToArray()
                .ToList();
    }

    // ====================== Device ======================
    public class Device : INotifyPropertyChanged
    {
        private string _name;
        private string _serial;
        private string _ip;
        private string _status;
        private int _batteryLevel = -1;
        private bool _systemUIActive;
        private RtspTileViewModel _rtsp;
        private string _agentHost;
        private int _agentStatusPort;
        private string _agentDeviceId;
        private string _rtspUrl;
        private bool _isCharging;
        private string _chargingStatus;
        private string? _streamState;
        private string? _identityConflictMessage;
        private string? _identityPendingMessage;
        private QuestAgentInfo? _lastAgentStatus;
        private QuestAgentInfo? _lastPowerPollStatus;
        private long _lastPowerPollTimestamp;
        private bool _lastPowerPollMissing;
        private string _lastPowerPollHost = string.Empty;
        private int _lastPowerPollPort;
        private bool _manualReconnectInProgress;
        private string _lastManualRecoveryState = "NONE";
        private string _lastManualRecoveryMessage = string.Empty;
        private RtspMirroringControlPhase
            _adaptiveMirroringPhase =
                RtspMirroringControlPhase.Normal;
        private readonly ConnectionDiagnosticState _connectionDiagnostic =
            new();
        internal long LastAgentStatusSequence;
        internal long PollEvent31U;
        internal string PollStage31U="none", PollOutcome31U="none";
        public DateTimeOffset RegisteredAtUtc { get; } =
            DateTimeOffset.UtcNow;

        public ConnectionDiagnosticState ConnectionDiagnostic =>
            _connectionDiagnostic;

        public QuestAgentInfo? LastAgentStatus
        {
            get => _lastAgentStatus;
            set
            {
                if (!ReferenceEquals(_lastAgentStatus, value))
                {
                    bool oldSleep = SleepInsteadOfProgress;
                    _lastAgentStatus = value;
                    ObserveAutoMirror(value);
                    if (oldSleep != SleepInsteadOfProgress || DiagnosticCode == "MQ-STREAM-003")
                    {
                        OnPropertyChanged(nameof(DiagnosticTitle));
                        OnPropertyChanged(nameof(DiagnosticGuidance));
                    }
                    RefreshWallLabel();
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ConnectionStatusText));
                    OnPropertyChanged(nameof(HasIdleHint));
                    OnPropertyChanged(nameof(PowerGuidance));
                    OnPropertyChanged(nameof(StatusIndicatorColor));
                    OnPropertyChanged(nameof(BatteryText));
                    OnPropertyChanged(nameof(HasBatteryWarning));
                }
            }
        }

        private int _managementNumber;
        public int ManagementNumber
        {
            get=>_managementNumber;
            set
            {
                if(_managementNumber==value)return;
                _managementNumber=value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayNumber));
                OnPropertyChanged(nameof(ClassroomAccessibleName));
                OnPropertyChanged(nameof(TileName436));
                OnPropertyChanged(nameof(DetailName436));
            }
        }

        public int DisplayNumber => ManagementNumber;
        public string ClassroomLabel =>
            string.IsNullOrWhiteSpace(WallLabel) ? "이름 미설정" : WallLabel;
        public string TileName436 => string.IsNullOrWhiteSpace(WallLabel)
            ? $"기기 {DisplayNumber:D2}" : ClassroomLabel;
        public string DetailName436 => TileName436;
        public string ClassroomAccessibleName => TileName436;

        // A name decision belongs to the stable ID. It must outlive the 30-second sensor sample.
        private bool? _resolvedNameCleared;
        internal void ApplyVerifiedClassroomName(string name, bool cleared)
        {
            _resolvedNameCleared = cleared;
            Name = cleared ? string.Empty : name;
            RefreshWallLabel();
        }
        private bool _inViewer;
        public bool InViewer
        {
            get=>_inViewer;
            internal set {if(_inViewer!=value){_inViewer=value;OnPropertyChanged();}}
        }

        public ClassroomPower Power { get; private set; } =
            ClassroomPower.Read(false,false,0,null,null,null,null,0);

        internal Thermal31Y Heat31Y {get;private set;}=new();
        public bool HeatVisible31Y {get;private set;}
        public string AdventureTime { get; private set; } = "";
        private void SetAdventureTime(string value)
        {
            if(AdventureTime==value)return;
            AdventureTime=value;
            OnPropertyChanged(nameof(AdventureTime));
        }
        private readonly BatteryDisplay31X _batteryDisplay31X = new();
        public ClassroomPower BatteryBadge { get; private set; } =
            ClassroomPower.Read(false,false,0,null,null,null,null,0);
        private void SetBatteryBadge31X(ClassroomPower value)
        {
            if(BatteryBadge==value)return;
            BatteryBadge=value;
            OnPropertyChanged(nameof(BatteryBadge));
        }
        private void ClearBadge31X()
        {
            _batteryDisplay31X.Clear();
            SetAdventureTime("");
            SetBatteryBadge31X(ClassroomPower.Read(false,false,0,null,null,null,null,0));
        }

        private bool _classSelected;
        public bool ClassSelected
        {
            get => _classSelected;
            internal set { if(value!=_classSelected){ _classSelected=value; OnPropertyChanged(); } }
        }
        private string _wallLabel = string.Empty;
        public string WallLabel => _wallLabel;

        private void RefreshWallLabel()
        {
            var next = string.IsNullOrWhiteSpace(Name) || ObservedNameCleared ||
                string.Equals(Name, Serial, StringComparison.OrdinalIgnoreCase) ||
                (LastAgentStatus is { } status && AgentIdentity.IsGeneratedName(Name, status.DeviceId, status.Host, status.Model))
                ? string.Empty : Name.Trim();
            if(string.Equals(next,_wallLabel,StringComparison.Ordinal))return;
            _wallLabel=next;
            OnPropertyChanged(nameof(WallLabel));
            OnPropertyChanged(nameof(ClassroomLabel));
            OnPropertyChanged(nameof(ClassroomAccessibleName));
            OnPropertyChanged(nameof(TileName436));
            OnPropertyChanged(nameof(DetailName436));
        }

        public sealed record WallHealth(bool Connected, bool Video, string Battery,
            string Label, string Guide, bool Attention, bool BatteryAlert, bool CanRetry);

        public bool PresentationSource436 { get; private set; }
        public WallHealth Wall { get; private set; } =
            new(false, false, "—", "확인 중", "", false, false, false);

        // A running encoder alone is not evidence of a picture on this PC.
        internal void ReadClassroomState()
        {
            // A status sample can expire without another Name event.
            RefreshWallLabel();
            bool connected=ClassroomTarget.Connected(this);
            bool video=Rtsp is { IsPlaying:true, IsFrozen:false, DisplayRecent436:true } player &&
                AgentRtspRecoveryPolicy.HasRecentVideo(player.HasVideoOutputEvidence,
                    player.VideoEvidenceAgeMilliseconds);
            var sample=CurrentScreenSample;
            bool sameSource=sample!=null &&
                _lastPowerPollPort==(AgentStatusPort>0?AgentStatusPort:18080) &&
                string.Equals(AgentHost,_lastPowerPollHost,StringComparison.OrdinalIgnoreCase);
            var power=ClassroomPower.Read(connected && sameSource,
                sample?.ReportedFields.Contains("battery")==true,sample?.Battery??-1,
                sample?.ExternalPower,sample?.ChargingStatus,sample?.BatterySampleValid,
                sample?.BatterySampleAgeMs,sample==null?0:Stopwatch.GetElapsedTime(_lastPowerPollTimestamp).TotalMilliseconds);
            bool trustedBadge=IsConnected && !HasIdentityNotice &&
                AgentIdentity.IsValidDeviceId(AgentDeviceId) && !string.IsNullOrWhiteSpace(AgentHost) &&
                _lastPowerPollPort==(AgentStatusPort>0?AgentStatusPort:18080) &&
                string.Equals(AgentHost,_lastPowerPollHost,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(AgentDeviceId,_lastPowerPollStatus?.DeviceId,StringComparison.OrdinalIgnoreCase);
            SetBatteryBadge31X(_batteryDisplay31X.Read(power,trustedBadge,_lastPowerPollTimestamp,
                sample?.BatterySampleAgeMs,Stopwatch.GetTimestamp()));
            int? minutes=AdventurePolicy.Minutes(trustedBadge && connected && sameSource && !HasIdentityConflict &&
                sample?.BatterySampleValid==true && power.Code=="Battery" &&
                !string.Equals(sample.ChargingStatus,"CHARGING",StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sample.ChargingStatus,"FULL",StringComparison.OrdinalIgnoreCase),
                sample?.Battery??-1,sample?.BatteryTrend);
            SetAdventureTime(minutes is int n?ButtonLabels31X.Format("Minutes",n):"");
            if(power!=Power)
            {
                Power=power;
                OnPropertyChanged(nameof(Power));
                OnPropertyChanged(nameof(BatteryText));
            }
            string battery=power.Percent+" · "+power.Caption;
            if(sameSource && sample!=null && ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0 &&
               ConnectionDiagnostic.Snapshot.LastStatusResponseUtc is DateTimeOffset stamp31Y &&
               (DateTimeOffset.UtcNow-stamp31Y).TotalMilliseconds is >=0 and <7000)
                Heat31Y.Observe(sample,stamp31Y,Environment.TickCount64);
            bool heat=Heat31Y.Holding && connected && sameSource && !HasIdentityNotice &&
                ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0 &&
                !(sample!=null && ConnectionDiagnosticPolicy.IsManualStop(sample));
            if(heat!=HeatVisible31Y || (heat && Wall.Label!=Heat31Y.Caption)){
                HeatVisible31Y=heat;
                OnPropertyChanged(nameof(HeatVisible31Y));
                OnPropertyChanged(nameof(DiagnosticTitle));
                OnPropertyChanged(nameof(DiagnosticGuidance));
            }
            string label, guide;
            bool attention=true;
            if(HasIdentityNotice)
            {
                label=HasIdentityConflict?"ID 충돌":"기기 ID 확인 중";
                guide=HasIdentityConflict?"같은 ID로 등록된 기기가 있습니다. 기기 ID를 확인하세요.":
                    "기기 정보를 확인하고 있어요. 계속되면 헤드셋에서 MultiQuest Agent가 켜져 있는지 확인하세요.";
            }
            else if(connected && sameSource && sample!=null && ConnectionDiagnosticPolicy.IsManualStop(sample))
            {
                label="화면 공유 중지";
                guide=StoppedGuide31I(sample);
            }
            else if(heat)
            {
                label=Heat31Y.Caption;
                guide=Heat31Y.Guide;
            }
            else if(connected && sameSource && sample is {Interactive:false,MirrorDisplayState:1,RtspClientCount:0}
                && !video && !HasDiagnostic && ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0)
            {
                label="화면 꺼짐 · 영상 수신 대기";
                guide="기기 번호를 확인하고 헤드셋을 착용해 주세요. 등록된 기기와 수업 대상이 같은지 확인해 주세요.";
            }
            else if(MirrorGuard.Waiting() && connected && sameSource)
            {
                label=sample?.MirrorDisplayState == 0 ? "화면 상태 확인 중" : "화면 꺼짐 · 복귀 대기";
                guide="기기를 착용하고 화면이 켜지면 다시 확인합니다. 새로고침할 필요가 없습니다.";
            }
            else if(MirrorGuard.Exhausted() && !video && connected && sameSource && !HasDiagnostic && !DiagnosticIsRecovering)
            {
                label="자동 복구 대기";
                guide="자동 복구 한도에 도달했습니다. 헤드셋 화면과 Wi-Fi를 확인하고 필요하면 ↻를 눌러 주세요.";
            }
            else if(DiagnosticCode=="MQ-AGENT-002" && video)
            {
                label="상태 응답 지연 · PC 영상 표시 중";
                guide="관리 응답을 다시 확인하고 있어요. 영상이 움직이면 그대로 두세요.";
            }
            else if(DiagnosticIsRecovering)
            {
                label="다시 연결 중";
                guide="자동으로 다시 연결하고 있어요. 잠시 기다려 주세요.";
            }
            else if(HasDiagnostic)
            {
                label=DiagnosticTitle;
                guide=string.IsNullOrWhiteSpace(DiagnosticGuidance)?ScreenGuide:DiagnosticGuidance;
            }
            else if(!connected)
            {
                label=Status=="Checking"?"연결 확인 중":Status=="Unstable"?"응답 지연":"연결 끊김";
                guide=Status=="Checking"?"연결 상태를 확인하는 동안 잠시 기다려 주세요.":
                    "헤드셋을 깨우고 PC와 같은 Wi-Fi에 연결하세요. MultiQuest Agent를 열고 ‘기기 찾기’를 누르세요.";
            }
            else if (Issue31K is string issue)
            {
                label=issue;
                guide=issue=="기기도 가상 배경" ? "헤드셋 홈에서 패스스루 설정과 실행 앱을 확인하세요. 방 설정 요청은 해당 기기에서 완료하세요. 복귀 후 ⋯에서 정상 확인을 누르세요."
                    : "헤드셋과 비교하세요. PC만 멈췄으면 ⋯에서 PC 영상만 다시 열고 실제 움직임을 확인한 뒤 정상 확인을 누르세요.";
            }
            else if (!HasIdleHint && sameSource && sample is { StreamState:"RUNNING", RtspClientCount:0 })
            {
                label="영상 구독 대기";
                guide="관리 연결은 유지 중이지만 영상 수신자가 없습니다. 화면을 켠 뒤 계속되면 ⋯에서 PC 영상만 다시 열어 주세요.";
            }
            else if (!HasIdleHint && video && !LiveEvidence31K && !ShowDarkWarning && !ShowSourceWarning)
            {
                label="송출 상태 재확인";
                guide="PC 재생 기록은 있으나 현재 기기의 새 영상 또는 전원 상태가 확인되지 않습니다.";
            }
            else if(!video && !HasIdleHint && !ShowDarkWarning && !ShowSourceWarning &&
                Rtsp is { IsPlaying:true, IsFrozen:false, Receiving436:true } receiver436 && !HasBatteryWarning)
            {
                attention=receiver436.DisplayMeter436;
                label=attention?"수신 중 · 화면 갱신 확인 필요":"수신 중 · 표시 미확인";
                guide="영상 데이터가 도착하고 있어요. 화면이 움직이면 그대로 사용하세요. 멈춰 있으면 한 번만 새로고침하세요.";
            }
            else if(!video && HasBatteryWarning && Rtsp is { Receiving436:true } &&
                !HasIdleHint && !ShowDarkWarning && !ShowSourceWarning && TryGetBatteryWarning(out string advice436))
            {
                label=advice436+" · 표시 미확인";
                guide=advice436;
            }
            else if(HasIdleHint || ShowDarkWarning || ShowSourceWarning || !video)
            {
                label=HasIdleHint?"절전 확인":ShowDarkWarning?"화면 어두움":
                    StreamState=="STARTING"?"영상 준비 중":Rtsp?.IsFrozen==true?"영상 멈춤":"영상 미확인";
                guide=HasIdleHint?"헤드셋을 착용해 깨워 주세요. 화면이 켜지면 연결을 다시 확인합니다.":ScreenGuide;
            }
            else if(TryGetBatteryWarning(out string warning))
            {
                label=warning;
                guide=warning+(warning.Contains("예상")?" · 최근 방전 속도에 따른 예상입니다.":" · 충전 상태를 확인해 주세요.");
            }
            else
            {
                attention=false;
                label="재생 중";
                guide="PC 플레이어의 표시 프레임 수가 증가했습니다. 실제 화면이 멈추면 한 번만 새로고침하세요.";
            }
            bool canRetry=!heat && CanRequestReconnect && !HasIdentityNotice && !DiagnosticIsRecovering &&
                HasDiagnostic && DiagnosticCode!="MQ-STREAM-003" &&
                (sample==null || !ConnectionDiagnosticPolicy.IsManualStop(sample));
            // Showing the existing surface is not proof of native displayed frames.
            bool permit = connected && sameSource && sample != null && !HasIdentityNotice &&
                !HasIdleHint && !HasDiagnostic && !ConnectionDiagnosticPolicy.IsManualStop(sample) &&
                (video || (sample.Interactive && !sample.DeviceIdle && sample.PowerSampleValid == true &&
                    sample.PowerSampleAgeMs is >= 0 and < 10000 && (sample.MirrorDisplayState is null or 2) &&
                    sample.LastScreenEvent != "SCREEN_OFF" && HasFreshSource &&
                    Rtsp is { IsPlaying:true, IsFrozen:false, DisplayMeter436:false, Receiving436:true, HasVideoOutputEvidence:true }));
            if (PresentationSource436 != permit)
            {
                PresentationSource436 = permit;
                OnPropertyChanged(nameof(PresentationSource436));
            }
            // Advisory only. A dark scene must never restart playback or hide its surface.
            bool verified = video && LiveEvidence31K && connected && sameSource && !HasIdentityNotice &&
                !MirrorGuard.Waiting() && !HasIdleHint && !ShowDarkWarning && !ShowSourceWarning &&
                sample != null && !ConnectionDiagnosticPolicy.IsManualStop(sample);
            var next=new WallHealth(connected,verified,battery,label,guide,attention,HasBatteryWarning,canRetry);
            if(next==Wall)return;
            Wall=next;
            OnPropertyChanged(nameof(Wall));
        }

        public bool HasDiagnostic =>
            _connectionDiagnostic.IsVisible;

        public string DiagnosticCode =>
            _connectionDiagnostic.Code;

        private bool SleepInsteadOfProgress =>
            !_manualReconnectInProgress && !HasIdentityNotice && MirrorGuard.Waiting() &&
            _connectionDiagnostic.IsRecovering && LastAgentStatus is { } sample &&
            !ConnectionDiagnosticPolicy.IsManualStop(sample);

        private static string StoppedGuide31I(QuestAgentInfo? sample)
        {
            // Older Managers sent disableUi=true on app stop. Never infer user intent from STOPPED.
            if (sample?.AutoCapturePause is JsonElement pause &&
                pause.ValueKind == JsonValueKind.Object &&
                pause.TryGetProperty("paused", out var paused) && paused.ValueKind == JsonValueKind.True &&
                pause.TryGetProperty("reason", out var reason) && reason.ValueKind == JsonValueKind.String &&
                (reason.GetString() is "STOP_ALL_UI_DISABLED" or "APP_STOP_UI_DISABLED"))
                return "앱 종료로 공유도 멈췄어요. 기기 Agent에서 ‘수동 시작’을 누르세요.";
            return "공유가 중지됐어요. 재개하려면 기기 Agent에서 ‘수동 시작’을 누르세요.";
        }

        public string DiagnosticTitle =>
            HeatVisible31Y ? Heat31Y.Caption :
            SleepInsteadOfProgress ? "화면 상태 확인 중" : _connectionDiagnostic.Title;

        public string DiagnosticGuidance =>
            HeatVisible31Y ? Heat31Y.Guide :
            DiagnosticCode == "MQ-STREAM-003" ? StoppedGuide31I(CurrentScreenSample) :
            SleepInsteadOfProgress ? "헤드셋을 착용해 주세요. 화면이 켜지면 자동으로 연결합니다." :
            _connectionDiagnostic.Guidance;

        public string DiagnosticIcon =>
            _connectionDiagnostic.Icon;

        public string DiagnosticColor =>
            _connectionDiagnostic.Severity switch
            {
                ConnectionDiagnosticSeverity.Information => "#5BD5FF",
                ConnectionDiagnosticSeverity.Warning => "#FFD166",
                ConnectionDiagnosticSeverity.Critical => "#FF6B6B",
                _ => "#3CE48C"
            };

        public RtspMirroringControlPhase
            AdaptiveMirroringPhase
        {
            get => _adaptiveMirroringPhase;
            set
            {
                if (_adaptiveMirroringPhase == value)
                {
                    return;
                }

                _adaptiveMirroringPhase = value;
                OnPropertyChanged();
                OnPropertyChanged(
                    nameof(ConnectionStatusText));
                OnPropertyChanged(
                    nameof(StatusIndicatorColor));
            }
        }

        public string DiagnosticShortText =>
            _connectionDiagnostic.IsVisible
                ? $"{_connectionDiagnostic.Icon} {_connectionDiagnostic.Title}"
                : string.Empty;

        public bool CanRequestReconnect =>
            DiagnosticCode != "MQ-STREAM-003" &&
            _connectionDiagnostic.CanRequestReconnect &&
            !_manualReconnectInProgress;

        public bool DiagnosticIsRecovering =>
            _connectionDiagnostic.IsRecovering ||
            _manualReconnectInProgress;
        public string LastManualRecoveryState
        {
            get => _lastManualRecoveryState;
            set
            {
                if (_lastManualRecoveryState != value)
                {
                    _lastManualRecoveryState = value;
                    OnPropertyChanged();
                }
            }
        }
        public string LastManualRecoveryMessage
        {
            get => _lastManualRecoveryMessage;
            set
            {
                if (_lastManualRecoveryMessage != value)
                {
                    _lastManualRecoveryMessage = value;
                    OnPropertyChanged();
                }
            }
        }
        public long LastManualRecoveryDurationMs { get; set; }
        public int LastManualRecoveryLevel { get; set; }

        public void SetManualReconnectInProgress(bool isInProgress)
        {
            if (_manualReconnectInProgress == isInProgress)
                return;

            _manualReconnectInProgress = isInProgress;
            OnPropertyChanged(nameof(ScreenGuide));
            OnPropertyChanged(nameof(CanRequestReconnect));
            OnPropertyChanged(nameof(DiagnosticIsRecovering));
        }

        public void ApplyConnectionDiagnostic(
            ConnectionDiagnosticSnapshot snapshot)
        {
            _connectionDiagnostic.Update(snapshot);
            OnPropertyChanged(nameof(ScreenGuide));
            OnPropertyChanged(nameof(HasDiagnostic));
            OnPropertyChanged(nameof(DiagnosticCode));
            OnPropertyChanged(nameof(DiagnosticTitle));
            OnPropertyChanged(nameof(DiagnosticGuidance));
            OnPropertyChanged(nameof(DiagnosticIcon));
            OnPropertyChanged(nameof(DiagnosticColor));
            OnPropertyChanged(nameof(DiagnosticShortText));
            OnPropertyChanged(nameof(ConnectionStatusText));
            OnPropertyChanged(nameof(HasIdleHint));
            OnPropertyChanged(nameof(PowerGuidance));
            OnPropertyChanged(nameof(StatusIndicatorColor));
            OnPropertyChanged(nameof(HasBatteryWarning));
            OnPropertyChanged(nameof(CanRequestReconnect));
            OnPropertyChanged(nameof(DiagnosticIsRecovering));
        }

        // Agent encodedFrameCount 정체 감지용
        internal long LastKnownEncodedFrameCount = -1;
        internal DateTime EncodedFrameCountSameAtUtc = DateTime.MinValue;

        // RUNNING이지만 frames=0인 상태 지속 시각 (근접 센서 미감지 / 인코더 미시작 감지용)
        internal DateTime RunningZeroFramesSinceUtc = DateTime.MinValue;

        // STOPPED/IDLE 상태 지속 시각 (Android 와치독 실패 시 WPF fallback 용)
        internal DateTime AgentStoppedSinceUtc = DateTime.MinValue;

        /// <summary>Agent가 보내는 고유 기기 ID (deviceId). IP가 중복되는 환경에서 실쭴 식별용.</summary>
        public string AgentDeviceId
        {
            get => _agentDeviceId;
            set
            {
                if (string.Equals(
                        _agentDeviceId,
                        value,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                _agentDeviceId = value;
                _resolvedNameCleared = null;
                Interlocked.Increment(ref _classroomRevision);
                ResetPowerPoll();
                OnPropertyChanged();
            }
        }

        internal long AppCommandEpoch;
        internal long ContentStopTick31U;
        internal string StartupResult31U = "none";
        private long _classroomRevision;
        internal long ClassroomRevision => Interlocked.Read(ref _classroomRevision);
        internal void InvalidateClassroomRegistration() => Interlocked.Increment(ref _classroomRevision);

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; OnPropertyChanged(); RefreshWallLabel(); } }
        }

        public string Serial
        {
            get => _serial;
            set { if (_serial != value) { _serial = value; OnPropertyChanged(); RefreshWallLabel(); } }
        }

        public string Ip
        {
            get => _ip;
            set { if (_ip != value) { _ip = value; OnPropertyChanged(); } }
        }

        public string Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    // Discovery is already command-ready. Its first successful poll is not a new endpoint.
                    // Changes to ID, host, port, notices and membership each have an independent fence.
                    bool firstPoll = IsAgentOnly &&
                        string.Equals(value, "Connected", StringComparison.OrdinalIgnoreCase) &&
                        !HasIdentityNotice && !string.IsNullOrWhiteSpace(AgentHost) &&
                        AgentIdentity.IsValidDeviceId(AgentDeviceId);
                    _status = value;
                    if (!IsConnected) ClearBadge31X();
                    if (!firstPoll) Interlocked.Increment(ref _classroomRevision);
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsConnected));
                    OnPropertyChanged(nameof(IsAgentOnly));
                    OnPropertyChanged(nameof(ConnectionStatusText));
                    OnPropertyChanged(nameof(HasIdleHint));
                    OnPropertyChanged(nameof(PowerGuidance));
                    OnPropertyChanged(nameof(StatusIndicatorColor));
                    OnPropertyChanged(nameof(HasBatteryWarning));
                }
            }
        }

        public int BatteryLevel
        {
            get => _batteryLevel;
            set { if (_batteryLevel != value) { _batteryLevel = value; OnPropertyChanged(); OnPropertyChanged(nameof(BatteryText)); } }
        }

        public bool IsCharging
        {
            get => _isCharging;
            set { if (_isCharging != value) { _isCharging = value; OnPropertyChanged(); OnPropertyChanged(nameof(BatteryText)); } }
        }

        public string ChargingStatus
        {
            get => _chargingStatus;
            set { if (_chargingStatus != value) { _chargingStatus = value; OnPropertyChanged(); } }
        }

        public void ApplyBatteryStatus(
            QuestAgentInfo status)
        {
            if (!AgentHealthObservationPolicy
                    .IsBatterySampleUsable(status))
            {
                return;
            }

            BatteryLevel = status.Battery;
            IsCharging = status.IsCharging;
            if (!string.IsNullOrWhiteSpace(
                    status.ChargingStatus))
            {
                ChargingStatus =
                    status.ChargingStatus;
            }
        }

        private string? _mirrorError;
        public string? MirrorError
        {
            get => _mirrorError;
            set { if (_mirrorError != value) { _mirrorError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasMirrorError)); } }
        }
        public bool HasMirrorError => !string.IsNullOrEmpty(_mirrorError);

        /// <summary>
        /// Quest에서 Boundary/설정/시스템 UI가 활성화되어 있는지 여부.
        /// true일 때는 scrcpy 검은 화면이 정상이므로 재시작하지 않는다.
        /// </summary>
        public bool SystemUIActive
        {
            get => _systemUIActive;
            set { if (_systemUIActive != value) { _systemUIActive = value; OnPropertyChanged(); OnPropertyChanged(nameof(SystemUIMessage)); } }
        }

        public string? SystemUIMessage => SystemUIActive
            ? "⚠️ 시스템 UI 표시 중\nQuest에서 Boundary/설정 화면을 확인해 주세요"
            : null;

        public RtspTileViewModel Rtsp
        {
            get => _rtsp;
            set
            {
                if (_rtsp != value)
                {
                    _rtsp = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasRtsp));
                    NotifyPowerEvidenceChanged();
                }
            }
        }

        public bool HasRtsp => Rtsp != null;

        public string AgentHost
        {
            get => _agentHost;
            set
            {
                if (_agentHost != value)
                {
                    _agentHost = value;
                    Interlocked.Increment(ref _classroomRevision);
                    ResetPowerPoll();
                    OnPropertyChanged();
                }
            }
        }

        public int AgentStatusPort
        {
            get => _agentStatusPort;
            set
            {
                if (_agentStatusPort != value)
                {
                    _agentStatusPort = value;
                    Interlocked.Increment(ref _classroomRevision);
                    ResetPowerPoll();
                    OnPropertyChanged();
                }
            }
        }

        public string RtspUrl
        {
            get => _rtspUrl;
            set
            {
                if (_rtspUrl != value)
                {
                    _rtspUrl = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? StreamState
        {
            get => _streamState;
            set
            {
                if (_streamState != value)
                {
                    _streamState = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StreamStateText));
                    OnPropertyChanged(nameof(StreamStateColor));
                }
            }
        }

        public string? IdentityConflictMessage
        {
            get => _identityConflictMessage;
            set
            {
                if (_identityConflictMessage != value)
                {
                    _identityConflictMessage = value;
                    Interlocked.Increment(ref _classroomRevision);
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasIdentityConflict));
                    OnPropertyChanged(nameof(HasIdentityNotice));
                    OnPropertyChanged(nameof(ConnectionStatusText));
                    OnPropertyChanged(nameof(HasIdleHint));
                    OnPropertyChanged(nameof(PowerGuidance));
                    OnPropertyChanged(nameof(StatusIndicatorColor));
                }
            }
        }

        public bool HasIdentityConflict =>
            !string.IsNullOrWhiteSpace(_identityConflictMessage);

        public string? IdentityPendingMessage
        {
            get => _identityPendingMessage;
            set
            {
                if (_identityPendingMessage != value)
                {
                    _identityPendingMessage = value;
                    Interlocked.Increment(ref _classroomRevision);
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsIdentityPending));
                    OnPropertyChanged(nameof(HasIdentityNotice));
                    OnPropertyChanged(nameof(ConnectionStatusText));
                    OnPropertyChanged(nameof(HasIdleHint));
                    OnPropertyChanged(nameof(PowerGuidance));
                    OnPropertyChanged(nameof(StatusIndicatorColor));
                }
            }
        }

        public bool IsIdentityPending =>
            !string.IsNullOrWhiteSpace(_identityPendingMessage);

        public bool HasIdentityNotice =>
            HasIdentityConflict || IsIdentityPending;

        public string StreamStateText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_streamState))
                    return "○ 정지됨";

                return _streamState?.ToUpperInvariant() switch
                {
                    "RUNNING" => "● 송출 중",
                    "STARTING" => "◐ 준비 중",
                    "STOPPED" => "○ 정지됨",
                    "IDLE" => "○ 대기 중",
                    _ => "○ 정지됨"
                };
            }
        }

        public string StreamStateColor
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_streamState))
                    return "#FF5963"; // Red

                return _streamState?.ToUpperInvariant() switch
                {
                    "RUNNING" => "#3CE48C",  // Green
                    "STARTING" => "#FFA500",  // Orange
                    "STOPPED" => "#FF5963",  // Red
                    "IDLE" => "#AAAAAA",  // Gray
                    _ => "#FF5963"   // Red
                };
            }
        }

        public bool IsAgentOnly =>
            string.Equals(Status, "AgentOnly", StringComparison.OrdinalIgnoreCase);

        public bool IsConnected =>
            string.Equals(Status, "Connected", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Status, "Unstable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Status, "Checking", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(Status, "AgentOnly", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(AgentHost));

        private long _lastSourceAdvance;
        private bool _hasSourceBaseline;
        internal bool HasFreshSource =>
            _hasSourceBaseline &&
            _lastSourceAdvance != 0 &&
            !_lastPowerPollMissing &&
            Stopwatch.GetElapsedTime(_lastSourceAdvance).TotalMilliseconds <= 8_000 &&
            _lastPowerPollStatus?.FrameAgeMs is >= 0 and <= 8_000 &&
            string.Equals(AgentDeviceId, _lastPowerPollStatus.DeviceId, StringComparison.OrdinalIgnoreCase);

        private QuestAgentInfo? CurrentScreenSample =>
            !HasIdentityNotice && !_lastPowerPollMissing && _lastPowerPollTimestamp != 0 &&
            Stopwatch.GetElapsedTime(_lastPowerPollTimestamp).TotalSeconds <= 30 &&
            AgentIdentity.IsValidDeviceId(AgentDeviceId) &&
            string.Equals(AgentDeviceId, _lastPowerPollStatus?.DeviceId, StringComparison.OrdinalIgnoreCase)
                ? _lastPowerPollStatus : null;

        internal string? ObservedSerial =>
            CurrentScreenSample is { } s && AgentIdentity.IsTrustedSerial(s.Serial)
                ? s.Serial.Trim() : null;

        internal bool ObservedNameCleared =>
            _resolvedNameCleared ?? (CurrentScreenSample?.DeviceNameExplicitlyCleared == true);

        internal string? ObservedAgentId =>
            !ObservedNameCleared && CurrentScreenSample is { DeviceNameExplicitlyCleared: false } s &&
            string.Equals(s.DeviceNameSource, "custom", StringComparison.OrdinalIgnoreCase) &&
            !AgentIdentity.IsGeneratedName(s.DeviceName, s.DeviceId, s.Host, s.Model)
                ? s.DeviceName?.Trim() : null;

        internal readonly AutoMirrorGate MirrorGuard = new();
        private bool _expectDisplayState;
        // The first status after wake/PLAY may still carry the pre-sleep frame age.
        // One short grace per transition. A repeated stale sample cannot renew it.
        private bool _waitingSubscription = true;
        private long _joinUntil;
        internal bool JoinGraceActive(long now) => now < _joinUntil;
        private void TrackJoin(long now, QuestAgentInfo s, bool valid, bool off)
        {
            if (off)
            {
                _waitingSubscription = true;
                _joinUntil = 0;
                return;
            }
            if (!valid || s.PowerSampleAgeMs is not (>= 0 and < 10000) ||
                s.RtspClientCount is < 0 or > 1 ||
                s.StreamState != "RUNNING") return;
            if (_waitingSubscription)
            {
                // A detached source cannot advance until a receiver issues PLAY.
                // Keep the full settling period only for an existing subscriber.
                _waitingSubscription = false;
                _joinUntil = now + (s.RtspClientCount == 0 ? 2000 : 8500);
            }
            if (s.RtspClientCount == 0 && ParkedConfirmed && AutoMirrorReady)
                _joinUntil = 0;
            if (s.RtspClientCount == 1 &&
                s.FrameAgeMs is >= 0 and < 1000 &&
                (s.EncoderCadence?.WakeGuard != 435 || s.EncoderCadence.LiveWriteAgeMs is >= 0 and < 1000))
                _joinUntil = 0;
        }
        private long _parkedSince = -1, _parkedSample = -1;
        private string? _parkedUrl, _parkedId;
        private long? _parkedGeneration;
        internal bool ParkedConfirmed { get; private set; }

        internal static bool CanJoinParkedStream(QuestAgentInfo? s) =>
            s != null && s.StreamState == "RUNNING" && s.RtspClientCount == 0 &&
            s.EncodedFrameCount is > 0 && s.StreamGeneration is >= 0 &&
            s.CaptureServiceAlive && !s.CaptureCleanupInProgress &&
            s.Interactive && !s.DeviceIdle && s.PowerSampleValid == true &&
            s.PowerSampleAgeMs is >= 0 and < 10000 &&
            (!s.MirrorDisplayState.HasValue || s.MirrorDisplayState == 2) &&
            s.ManagementNetworkAvailable != false && !string.IsNullOrWhiteSpace(s.RtspUrl) &&
            !ConnectionDiagnosticPolicy.IsManualStop(s);

        private void TrackParkedStream(long now, QuestAgentInfo? s)
        {
            ParkedConfirmed = false;
            if (s == null || !CanJoinParkedStream(s))
            {
                _parkedSince = -1;
                return;
            }
            if (_parkedSince < 0 ||
                _parkedGeneration != s.StreamGeneration || _parkedId != s.DeviceId ||
                _parkedUrl != s.RtspUrl)
            {
                _parkedSince = now;
                _parkedSample = s.PowerSampleAtElapsedMs ?? -1;
                _parkedGeneration = s.StreamGeneration;
                _parkedId = s.DeviceId;
                _parkedUrl = s.RtspUrl;
                return;
            }
            ParkedConfirmed = now - _parkedSince >=
                (s.EncoderCadence?.WakeGuard == 435 && _parkedSample >= 0 ? 900 : 2000) &&
                (_parkedSample < 0 || s.PowerSampleAtElapsedMs > _parkedSample);
        }
        private RtspTileViewModel? _observedPlayer;
        private long _observedTime, _observedPictures;
        private int _observedSession;
        internal bool AutoMirrorReady => MirrorGuard.Ready(Environment.TickCount64);
        internal bool CanAutoRetry => MirrorGuard.MayRetry(Environment.TickCount64);

        private void ObserveAutoMirror(QuestAgentInfo? status)
        {
            long now = Environment.TickCount64;
            if (status == null)
            {
                MirrorGuard.Observe(now,false,false,0,false);
                TrackParkedStream(now, null);
                _observedPlayer = null;
                return;
            }
            var tile = Rtsp;
            bool hasInteractive=status.ReportedFields.Contains("interactive");
            bool hasIdle=status.ReportedFields.Contains("deviceIdle");
            bool screenOff=string.Equals(status.LastScreenEvent,"SCREEN_OFF",StringComparison.OrdinalIgnoreCase);
            _expectDisplayState |= status.MirrorDisplayState.HasValue;
            bool off=MirrorGuard.ShouldHold(hasInteractive,status.Interactive,status.DeviceIdle,
                status.MirrorDisplayState.HasValue,status.MirrorDisplayState ?? 0,screenOff);
            bool valid=(!_expectDisplayState || status.MirrorDisplayState == 2) &&
                hasInteractive && hasIdle && status.Interactive && !status.DeviceIdle &&
                status.PowerSampleValid==true && status.PowerSampleAgeMs.HasValue &&
                !ConnectionDiagnosticPolicy.IsManualStop(status);
            bool progressing=tile!=null && ReferenceEquals(tile,_observedPlayer) &&
                _observedSession==tile.PlayerSessionGeneration && tile.IsPlaying && !tile.IsFrozen &&
                tile.HasVideoOutputEvidence && ((!tile.DisplayMeter436 && tile.TimeChangedCount>_observedTime) ||
                tile.DisplayedPictures>_observedPictures);
            _observedPlayer=tile;
            _observedTime=tile?.TimeChangedCount ?? 0;
            _observedPictures=tile?.DisplayedPictures ?? 0;
            _observedSession=tile?.PlayerSessionGeneration ?? 0;
            MirrorGuard.Observe(now,off,valid,status.PowerSampleAgeMs ?? -1,progressing,
                status.PowerSampleAtElapsedMs ?? -1);
            TrackParkedStream(now, status);
            TrackJoin(now, status, valid, off);
        }

        internal bool DeferIdleStall =>
            !AutoMirrorReady || Environment.TickCount64 < _joinUntil ||
            CurrentScreenSample is { } s &&
            ScreenObservation.DeferStall(HasRecentIdleEvidence(false), HasFreshSource,
                HasSourceWarningEvidence, ConnectionDiagnosticPolicy.IsManualStop(s));

        public string ScreenGuide
        {
            get
            {
                var s = CurrentScreenSample;
                if (ShowDarkWarning) return "어두운 장면일 수 있어요. 헤드셋 화면이 정상이고 PC만 검으면 ⋯에서 PC 영상만 다시 열어 주세요.";
                return ScreenObservation.Guide(HasIdentityNotice, s != null,
                    s != null && (ConnectionDiagnosticPolicy.IsManualStop(s) || DiagnosticCode == "MQ-STREAM-003"),
                    DiagnosticCode == "MQ-STREAM-004", DiagnosticCode == "MQ-STREAM-002",
                    HasRecentIdleEvidence(false), HasFreshSource, _hasSourceBaseline,
                    Rtsp is { IsPlaying: true, IsFrozen: false, HasVideoOutputEvidence: true },
                    DiagnosticIsRecovering, s?.StreamState);
            }
        }

        internal bool HasSourceWarningEvidence =>
            _hasSourceBaseline &&
            !_lastPowerPollMissing &&
            _lastPowerPollStatus?.StreamState == "RUNNING" &&
            _lastPowerPollStatus.EncodedFrameCount is > 0 &&
            string.Equals(
                AgentDeviceId,
                _lastPowerPollStatus.DeviceId,
                StringComparison.OrdinalIgnoreCase) &&
            !HasFreshSource;

        internal bool LiveEvidence31K =>
            Issue31K == null && !HasDiagnostic && !DiagnosticIsRecovering && !HasIdleHint &&
            !HasIdentityNotice && !MirrorGuard.Waiting() && HasFreshSource &&
            _lastPowerPollPort == (AgentStatusPort > 0 ? AgentStatusPort : 18080) &&
            string.Equals(AgentHost,_lastPowerPollHost,StringComparison.OrdinalIgnoreCase) &&
            CurrentScreenSample is { StreamState:"RUNNING", CaptureServiceAlive:true,
                CaptureCleanupInProgress:false, RtspClientCount: >0, Interactive:true, DeviceIdle:false,
                PowerSampleValid:true, PowerSampleAgeMs: >=0 and <10000, MirrorDisplayState:null or 2 } live &&
            !ConnectionDiagnosticPolicy.IsManualStop(live) &&
            Rtsp is { Receiving436:true, DarkOutput:false };

        private string? _issueId31K;
        private string? _issueText31K;
        internal string? Issue31K => string.Equals(_issueId31K, AgentDeviceId,
            StringComparison.OrdinalIgnoreCase) ? _issueText31K : null;
        internal void Mark31K(string? label)
        {
            _issueId31K = AgentDeviceId;
            _issueText31K = label;
            ReadClassroomState();
        }

        public bool ShowDarkWarning =>
            !HasIdentityNotice && !HasIdleHint && !HasDiagnostic && HasFreshSource &&
            CurrentScreenSample is { Interactive:true, DeviceIdle:false, StreamState:"RUNNING" } s &&
            !ConnectionDiagnosticPolicy.IsManualStop(s) &&
            Rtsp is { IsPlaying:true, IsFrozen:false, DarkOutput:true };

        public bool ShowSourceWarning =>
            HasRtsp && HasSourceWarningEvidence;

        public void ObservePowerPoll(
            QuestAgentInfo? status)
        {
            if (status == null) { ObserveAutoMirror(null); Rtsp?.ResetPicture(); }
            bool validRunningSample =
                status?.StreamState == "RUNNING" &&
                status.StreamGeneration is > 0 &&
                status.EncodedFrameCount is > 0 &&
                AgentIdentity.IsValidDeviceId(AgentDeviceId) &&
                string.Equals(
                    status.DeviceId,
                    AgentDeviceId,
                    StringComparison.OrdinalIgnoreCase);
            bool comparableSample =
                validRunningSample &&
                !_lastPowerPollMissing &&
                _lastPowerPollStatus?.StreamState == "RUNNING" &&
                _lastPowerPollStatus.StreamGeneration ==
                    status!.StreamGeneration &&
                string.Equals(
                    _lastPowerPollStatus.DeviceId,
                    status.DeviceId,
                    StringComparison.OrdinalIgnoreCase);

            if (!validRunningSample || !comparableSample)
            {
                _lastSourceAdvance = 0;
                _hasSourceBaseline = false;
            }
            else
            {
                _hasSourceBaseline = true;
                if (
                    status!.FrameAgeMs is null or < 0 or > 8_000 ||
                    status.EncodedFrameCount <
                        _lastPowerPollStatus!.EncodedFrameCount)
                {
                    _lastSourceAdvance = 0;
                }
                else if (
                    status.EncodedFrameCount >
                        _lastPowerPollStatus.EncodedFrameCount)
                {
                    _lastSourceAdvance =
                        Stopwatch.GetTimestamp();
                }
            }

            _lastPowerPollMissing =
                status == null;
            if (status != null)
            {
                _lastPowerPollStatus =
                    status;
                _lastPowerPollTimestamp =
                    Stopwatch.GetTimestamp();
                _lastPowerPollHost =
                    AgentHost;
                _lastPowerPollPort =
                    AgentStatusPort > 0
                        ? AgentStatusPort
                        : 18080;
            }

            NotifyPowerEvidenceChanged();
        }

        private void ResetPowerPoll()
        {
            _lastSourceAdvance = 0;
            _hasSourceBaseline =
                false;
            _lastPowerPollStatus =
                null;
            _lastPowerPollTimestamp =
                0;
            _lastPowerPollMissing =
                false;
            _lastPowerPollHost =
                string.Empty;
            _lastPowerPollPort =
                0;
            Heat31Y=new();
            ClearBadge31X();
            NotifyPowerEvidenceChanged();
        }

        private void NotifyPowerEvidenceChanged()
        {
            RefreshWallLabel();
            OnPropertyChanged(nameof(ScreenGuide));
            OnPropertyChanged(nameof(ShowSourceWarning));
            OnPropertyChanged(nameof(ShowDarkWarning));
            OnPropertyChanged(nameof(ConnectionStatusText));
            OnPropertyChanged(nameof(HasIdleHint));
            OnPropertyChanged(nameof(PowerGuidance));
            OnPropertyChanged(nameof(StatusIndicatorColor));
        }

        private bool HasRecentIdleEvidence(
            bool historical)
        {
            if (
                _lastPowerPollStatus ==
                    null ||
                _lastPowerPollMissing !=
                    historical ||
                _lastPowerPollTimestamp == 0 ||
                _lastPowerPollPort !=
                    (
                        AgentStatusPort > 0
                            ? AgentStatusPort
                            : 18080
                    ) ||
                !string.Equals(
                    _lastPowerPollHost,
                    AgentHost,
                    StringComparison
                        .OrdinalIgnoreCase) ||
                HasIdentityNotice)
            {
                return false;
            }

            return AgentHealthObservationPolicy
                .HasRecentIdleEvidence(
                    _lastPowerPollStatus,
                    AgentDeviceId,
                    Stopwatch.GetElapsedTime(
                        _lastPowerPollTimestamp),
                    historical);
        }

        public bool HasIdleHint =>
            string.Equals(
                Status,
                "Connected",
                StringComparison
                    .OrdinalIgnoreCase) &&
            !HasDiagnostic &&
            HasRecentIdleEvidence(
                historical: false) &&
            !ConnectionDiagnosticPolicy
                .IsManualStop(
                    _lastPowerPollStatus);

        public string PowerGuidance
        {
            get
            {
                if (HasIdentityNotice)
                {
                    return null;
                }

                if (
                    Status is
                        "Failed" or
                        "Checking" or
                        "Unstable")
                {
                    return
                        (
                            HasRecentIdleEvidence(
                                historical: true)
                                ? "마지막 응답은 절전 추정입니다. "
                                : ""
                        ) +
                        "전원 상태를 확인할 수 없습니다. 헤드셋을 착용한 뒤 전원과 Wi-Fi를 확인하세요.";
                }

                if (ShowDarkWarning) return ScreenGuide;
                return HasIdleHint
                    ? "관리 연결이 유지되고 있습니다. 헤드셋을 착용해 화면을 확인하세요."
                    : null;
            }
        }

        /// <summary>타일 상단 상태 표시 텍스트</summary>
        public string ConnectionStatusText
        {
            get
            {
                if (HasIdentityConflict)
                    return "ID 충돌 확인 필요";
                if (IsIdentityPending)
                    return "고유 ID 확인 대기";

                string connectionText =
                    Status switch
                    {
                        "Unstable" => "응답 지연",
                        "Checking" => "재확인 중",
                        "Failed" =>
                            HasRecentIdleEvidence(
                                historical: true)
                                ? "연결 끊김 · 직전 절전 추정"
                                : "연결 끊김 · 전원 확인",
                        _ => null
                    };
                if (!string.IsNullOrWhiteSpace(
                        connectionText))
                {
                    return connectionText;
                }

                if (HasDiagnostic)
                {
                    return DiagnosticCode ==
                            "MQ-POWER-001"
                        ? "연결됨 · 절전 추정"
                        : DiagnosticTitle;
                }

                if (ShowDarkWarning)
                    return "화면 어두움 · 착용 확인";

                if (ShowSourceWarning)
                    return MirrorGuard.Waiting() ? "절전 추정 · 착용 확인" : "신규 영상 미확인";

                if (TryGetBatteryWarning(out string warning))
                {
                    return warning;
                }

                return HasIdleHint
                    ? "연결됨 · 절전 추정"
                    : null;
            }
        }

        /// <summary>타일 상태 표시점 색상</summary>
        public string StatusIndicatorColor
        {
            get
            {
                if (HasIdentityConflict)
                    return "#FFB74D";
                if (IsIdentityPending)
                    return "#FFD700";
                if (
                    Status == "Failed" &&
                    HasRecentIdleEvidence(
                        historical: true))
                {
                    return "#FFD166";
                }
                if (HasIdleHint)
                {
                    return "#5BD5FF";
                }

                string connectionColor =
                    Status switch
                    {
                        "Unstable" => "#FFD700",
                        "Checking" => "#FF8C42",
                        "Failed" => "#FF5963",
                        _ => null
                    };
                if (!string.IsNullOrWhiteSpace(
                        connectionColor))
                {
                    return connectionColor;
                }

                if (HasDiagnostic)
                    return DiagnosticColor;

                if (ShowSourceWarning || ShowDarkWarning)
                    return "#FFD166";

                if (TryGetBatteryWarning(out _))
                    return "#FFD166";

                return Status switch
                {
                    "Connected" => "#3CE48C",
                    "AgentOnly" => "#3CE48C",
                    _ => "#FF5963"
                };
            }
        }

        public bool HasBatteryWarning =>
            TryGetBatteryWarning(out _);

        public string BatteryText => Power.Percent+" · "+Power.Caption;

        private bool TryGetBatteryWarning(
            out string warning)
        {
            warning = string.Empty;
            if (HasIdentityNotice ||
                HasDiagnostic ||
                !string.Equals(
                    Status,
                    "Connected",
                    StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(
                    Status,
                    "AgentOnly",
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            ConnectionDiagnosticSnapshot diagnostic =
                ConnectionDiagnostic.Snapshot;
            return AgentHealthObservationPolicy
                .TryGetBatteryWarning(
                    LastAgentStatus,
                    statusSuccessful:
                        string.Equals(
                            diagnostic.StatusSource,
                            "Agent",
                            StringComparison.OrdinalIgnoreCase),
                    diagnostic.LastStatusResponseUtc,
                    DateTimeOffset.UtcNow,
                    out warning);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? prop = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));

        public override bool Equals(object? obj) =>
            ReferenceEquals(this, obj);

        public override int GetHashCode() =>
            RuntimeHelpers.GetHashCode(this);
    }

    internal static class TaskExtensions
    {
        public static async Task<T> WithCancellation<T>(this Task<T> task, CancellationToken token)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetResult(true), tcs))
            {
                if (task == await Task.WhenAny(task, tcs.Task).ConfigureAwait(false))
                    return await task.ConfigureAwait(false);
                throw new OperationCanceledException(token);
            }
        }
    }

}