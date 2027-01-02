using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using Button = System.Windows.Controls.Button;
using MessageBox = MultiQuest_Management.NoticeService31Z;
using Window = System.Windows.Window;

namespace MultiQuest_Management
{
    public partial class DeviceWindow : Window, INotifyPropertyChanged
    {
        private FrameworkElement DevicePaintBattleLevelPanelElement =>
            FindName("DevicePaintBattleLevelPanel") as FrameworkElement;

        private readonly MainWindow _mainWindow;
        private readonly CancellationTokenSource _lifetimeCts=new();
        private int _closeState;
        private int _commandInProgress;
        private long _detailGeneration;
        private readonly string _openedId;
        private readonly string _openedHost;
        private readonly int _openedPort;
        internal System.Windows.Controls.Border MirrorDestination => DetailSeat;
        private bool _identityInvalidated;
        internal bool IdentityUnchanged => !_identityInvalidated &&
            string.Equals(_openedId,CurrentDevice.AgentDeviceId,StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_openedHost,CurrentDevice.AgentHost,StringComparison.OrdinalIgnoreCase) &&
            _openedPort==(CurrentDevice.AgentStatusPort>0?CurrentDevice.AgentStatusPort:18080);
        public string WindowStatus { get; private set; }="기기 전체보기";
        private bool _isRefreshing;
        private bool IsClosingOrClosed=>Volatile.Read(ref _closeState)!=0;

        // 코딩 Stage는 내부적으로 0~27을 사용합니다.
        private int _selectedCodingLevel = -1;

        private Device _currentDevice;
        public Device CurrentDevice
        {
            get => _currentDevice;
            private set
            {
                if (_currentDevice == value) return;
                _detailGeneration++;
                _currentDevice = value;
                WindowStatus = "기기 상세 · MultiQuest";
                OnPropertyChanged(nameof(WindowStatus));
                OnPropertyChanged(nameof(CurrentDevice));
            }
        }

        public DeviceWindow(MainWindow mainWindow,Device device)
        {
            _mainWindow=mainWindow??throw new ArgumentNullException(nameof(mainWindow));
            CurrentDevice=device??throw new ArgumentNullException(nameof(device));
            _openedId=CurrentDevice.AgentDeviceId;
            _openedHost=CurrentDevice.AgentHost;
            _openedPort=CurrentDevice.AgentStatusPort>0?CurrentDevice.AgentStatusPort:18080;
            InitializeComponent();
            DataContext=this;
            BuildContentSelectorButtons();
            ApplyDeviceContentEditionVisibility();
            Loaded+=AttachOutput;
            SourceInitialized += (_, _) =>
            {
                if (System.Windows.PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source &&
                    source.CompositionTarget is { } target)
                    target.BackgroundColor = System.Windows.Media.Color.FromRgb(11, 13, 27);
            };
            StateChanged += RestoreDetail31Z;
        }

        private WindowState _lastState31Z = WindowState.Normal;

        private void RestoreDetail31Z(object? sender, EventArgs args)
        {
            var previous = _lastState31Z;
            _lastState31Z = WindowState;
            if (previous != WindowState.Maximized || WindowState != WindowState.Normal ||
                _adjustingPresentation || IsPresenting || IsClosingOrClosed) return;

            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsVisible || IsClosingOrClosed || WindowState != WindowState.Normal ||
                    _adjustingPresentation || IsPresenting) return;
                var area = MonitorBounds(false);
                if (area.Width <= 0 || area.Height <= 0 ||
                    ActualWidth < area.Width - 2 || ActualHeight < area.Height - 2) return;
                var x = MainWindow.RestoreAxis31Z(area.Width, MinWidth, null, null);
                var y = MainWindow.RestoreAxis31Z(area.Height, MinHeight, null, null);
                ApplyPresentationBounds(new System.Windows.Rect(area.Left + x.Position,
                    area.Top + y.Position, x.Size, y.Size), area);
            }));
        }

        private void AttachOutput(object sender,RoutedEventArgs e)
        {
            Loaded-=AttachOutput;
            if(IsClosingOrClosed)return;
            CurrentDevice.PropertyChanged+=IdentityChanged;
            if(!_mainWindow.ShowMirror(this,CurrentDevice,DetailSeat))
            {
                SetWindowStatus("영상을 옮기지 못했습니다. 목록에서 다시 열어 주세요.");
                PresentationFallback.Visibility=Visibility.Visible;
                _identityInvalidated=true;
                return;
            }
            SetWindowStatus("이 기기 한 대만 조작합니다.");
        }

        private void IdentityChanged(object? sender,PropertyChangedEventArgs e)
        {
            if(e.PropertyName is not (nameof(Device.AgentDeviceId) or nameof(Device.AgentHost) or
                nameof(Device.AgentStatusPort) or nameof(Device.HasIdentityNotice)))return;
            void Check()
            {
                if(IsClosingOrClosed || IdentityUnchanged)return;
                _identityInvalidated=true;
                // Do not put a replacement device on the projector.
                DetailSeat.Visibility=Visibility.Hidden;
                if(IsPresenting)PresentationFallback.Visibility=Visibility.Visible;
                SetWindowStatus("기기 정보가 바뀌었습니다. 창을 닫고 다시 열어 주세요.");
            }
            if(Dispatcher.CheckAccess())Check();else SafeDispatcherBeginInvoke(Check);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if(e.Cancel || Interlocked.Exchange(ref _closeState,1)!=0)return;
            Loaded-=AttachOutput;
            CurrentDevice.PropertyChanged-=IdentityChanged;
            try { _lifetimeCts.Cancel(); }
            finally { _mainWindow.ReturnMirror(this,CurrentDevice); }
        }

        protected override void OnClosed(EventArgs e)
        {
            // Application shutdown may bypass the normal close route.
            Loaded-=AttachOutput;
            CurrentDevice.PropertyChanged-=IdentityChanged;
            if(Interlocked.Exchange(ref _closeState,2)==0)
            {
                try { _lifetimeCts.Cancel(); }
                finally { _mainWindow.ReturnMirror(this,CurrentDevice); }
            }
            base.OnClosed(e);
        }

        private void SetWindowStatus(
            string text)
        {
            if (IsClosingOrClosed)
                return;

            if (!Dispatcher.CheckAccess())
            {
                SafeDispatcherBeginInvoke(
                    () => SetWindowStatus(text));
                return;
            }

            try
            {
                WindowStatus = text;
                OnPropertyChanged(nameof(WindowStatus));

                Debug.WriteLine(
                    $"[DeviceWindow] Status: {text}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] status UI ignored: {ex.Message}");
            }
        }

        private void SafeDispatcherBeginInvoke(
            Action action)
        {
            if (action == null ||
                IsClosingOrClosed ||
                Dispatcher.HasShutdownStarted ||
                Dispatcher.HasShutdownFinished)
            {
                return;
            }

            try
            {
                Dispatcher.BeginInvoke(
                    action,
                    DispatcherPriority.Background);
            }
            catch (InvalidOperationException)
            {
            }
            catch (TaskCanceledException)
            {
            }
        }

        private bool CanUseDetail() => !IsClosingOrClosed && !IsPresenting && !CurrentDevice.HasIdentityNotice &&
            IdentityUnchanged && _mainWindow.AllowsDetail(CurrentDevice);

        private async void RefreshTile_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!CanUseDetail()) return;
            if (_isRefreshing ||
                IsClosingOrClosed)
            {
                return;
            }

            _isRefreshing=true;
            try
            {
                // The teacher explicitly requested a refresh. Use only the
                // existing device-specific recovery path, including MANUAL_STOP.
                await _mainWindow.RequestManualReconnectAsync(CurrentDevice);
            }
            catch(OperationCanceledException) { }
            catch(Exception ex)
            {
                if(!IsClosingOrClosed)SafeShowError("새로고침 실패: "+ex.Message);
            }
            finally { _isRefreshing=false; }
        }

        private void OpenIdHistory_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!CanUseDetail()) return;
            var window =
                new DeviceIdHistoryWindow(
                    _mainWindow,
                    CurrentDevice)
                {
                    Owner = this
                };
            window.ShowDialog();
        }

        private async void ReconnectDiagnostic_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!CanUseDetail()) return;
            if (IsClosingOrClosed ||
                !CurrentDevice.CanRequestReconnect)
            {
                return;
            }

            if (CurrentDevice.DiagnosticCode == "MQ-STREAM-003" ||
                (CurrentDevice.LastAgentStatus is { } last && ConnectionDiagnosticPolicy.IsManualStop(last)))
            {
                SetWindowStatus("직접 중지한 화면 공유는 헤드셋에서 다시 켜 주세요.");
                return;
            }

            try
            {
                await _mainWindow.RequestManualReconnectAsync(
                    CurrentDevice);
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed)
            {
            }
        }

        private void OpenDiagnostic_Click(
            object sender,
            RoutedEventArgs e)
        {
            new ConnectionDiagnosticWindow(CurrentDevice)
            {
                Owner = this
            }.ShowDialog();
        }

        private async void StopAppBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (!TryBeginCommand())
                return;

            try
            {
                long generation = _detailGeneration;
                var target = ClassroomTarget.Capture(CurrentDevice, _mainWindow.Devices);
                if (target == null || _mainWindow.ClassroomCommandsBlocked)
                {
                    SafeShowError("기기 연결과 ID를 확인한 후 다시 시도하세요. 검색 중에는 종료할 수 없습니다.");
                    return;
                }

                string label = ClassroomScopeText.RowLabel(target.Row);
                if (!IntegrationTestRuntime.IsEnabled &&
                    MessageBox.Show(this,
                        $"{label} 한 대에서 수업 앱을 종료할까요?\n헤드셋 전원은 켜져 있습니다.",
                        "개별 앱 종료", MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    return;
                }

                // Showing a modal dialog pumps the dispatcher. Never follow a replaced row.
                bool StillSelected() =>
                    !IsClosingOrClosed && generation == _detailGeneration &&
                    ReferenceEquals(CurrentDevice, target.Row) && target.IsCurrent(_mainWindow.Devices) &&
                    string.Equals(target.Name, target.Row.Name, StringComparison.Ordinal) &&
                    string.Equals(label, ClassroomScopeText.RowLabel(target.Row), StringComparison.Ordinal);

                if (!StillSelected() || _mainWindow.ClassroomCommandsBlocked)
                {
                    SafeShowError("기기 정보가 바뀌어 종료를 취소했습니다. 기기를 다시 확인하세요.");
                    return;
                }

                SetCommandUiEnabled(false);
                AgentCommandReply reply =
                    await _mainWindow.StopDeviceAppAsync(
                        target.Row,
                        _lifetimeCts.Token,
                        showErrorUi: false,
                        pinned: target);

                if (!StillSelected())
                    return;

                bool deliveryUncertain =
                    reply?.TimedOut == true ||
                    string.Equals(
                        reply?.Error,
                        "timeout",
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(
                        reply?.Error,
                        "network_error",
                        StringComparison.OrdinalIgnoreCase);

                if (reply?.IsAcceptedSuccess == true)
                {
                    SetWindowStatus("앱 종료 요청 접수");
                }
                else if (reply == null || deliveryUncertain || AppDispatchPolicy.IsUnconfirmed(reply.Error))
                {
                    SetWindowStatus("응답 없음 · 기기에서 종료 여부를 확인하세요.");
                }
                else
                {
                    SetWindowStatus("앱 종료 요청 실패");

                    SafeShowError(
                        $"앱 종료 요청이 거부되었습니다.\n" +
                        $"상태: {reply?.Error ?? "unknown_error"}\n" +
                        $"내용: {reply?.Message ?? "응답 없음"}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                // 창 닫기 중 정상 취소: 예외 UI를 표시하지 않습니다.
                Debug.WriteLine(
                    "[DeviceWindow] stop command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] stop command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"앱 종료 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private async void StartAppBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag as string,
                    out int index))
            {
                return;
            }

            if (!TryBeginCommand())
                return;

            // SmartFarm(가든) 앱은 stage(딸기/당근) 선택이 필요하므로
            // 교대로 시작할 수 없습니다.
            if (index == 7)
            {
                EndCommand();

                SetWindowStatus(
                    "스마트팜(가든) 선택 화면에서 딸기/당근을 선택하세요.");

                if (DeviceCodingUnitOverlay != null)
                {
                    DeviceCodingUnitOverlay.Visibility =
                        Visibility.Collapsed;
                }

                ShowDeviceContentPanel(
                    DeviceGardenPanel);

                return;
            }

            // BrainPop(두뇌 트레이닝) 앱도 시작 stage 선택이 필요하므로
            // 이 창의 두뇌 선택 탭을 엽니다.
            if (index == 6)
            {
                EndCommand();

                SetWindowStatus(
                    "두뇌 트레이닝 시작 단계를 선택하세요.");

                if (DeviceCodingUnitOverlay != null)
                {
                    DeviceCodingUnitOverlay.Visibility =
                        Visibility.Collapsed;
                }

                ShowDeviceContentPanel(
                    DeviceBrainPanel);

                return;
            }

            SetCommandUiEnabled(false);

            try
            {
                bool accepted =
                    await _mainWindow.StartAppAsync(
                        CurrentDevice,
                        index,
                        _lifetimeCts.Token,
                        showErrorUi: false);

                if (IsClosingOrClosed)
                    return;

                SetWindowStatus(
                    accepted
                        ? "앱 실행 요청 접수"
                        : "실행 요청 미확인 · 기기 화면을 확인하세요.");
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                // 창 닫기 중 정상 취소: 예외 UI를 표시하지 않습니다.
                Debug.WriteLine(
                    "[DeviceWindow] start command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] start command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"앱 실행 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private void BuildContentSelectorButtons()
        {
            BuildCodingStageButtons();
            BuildEnglishStageButtons();
        }

        private void BuildCodingStageButtons()
        {
            if (DeviceCodingStageGrid == null)
                return;

            DeviceCodingStageGrid.Children.Clear();

            for (int level = 0; level < 28; level++)
            {
                string imagePath =
                    level < 10
                        ? $"Images/Coding{level + 1}.png"
                        : "Images/Coding.png";

                Button button = CreateContentImageButton(
                    tag: level,
                    imagePath: imagePath,
                    fallbackText: $"{level + 1}",
                    tooltip: $"코딩 Stage {level + 1}");

                button.Click += DeviceCodingStage_Click;

                DeviceCodingStageGrid.Children.Add(button);
            }
        }

        private void BuildEnglishStageButtons()
        {
            if (DeviceEnglishStageGrid == null)
                return;

            DeviceEnglishStageGrid.Children.Clear();

            for (int stage = 0; stage < 10; stage++)
            {
                string imagePath =
                    $"Images/Storywing_Icon{stage + 1}.png";

                Button button = CreateContentImageButton(
                    tag: stage,
                    imagePath: imagePath,
                    fallbackText: $"{stage + 1}",
                    tooltip: $"영어 Stage {stage + 1}");

                button.Click += DeviceEnglishStage_Click;

                // 일반 앱처럼 Grid.Row와 Grid.Column 설정 (2열 배치)
                int row = stage / 2;
                int col = stage % 2;
                Grid.SetRow(button, row);
                Grid.SetColumn(button, col);

                button.Margin = new Thickness(1);
                button.Background = new SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(0x00, 0x00, 0x00, 0x00));
                button.BorderBrush = new SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(0x00, 0x70, 0x70, 0x70));

                DeviceEnglishStageGrid.Children.Add(button);
            }
        }

        private static Button CreateContentImageButton(
            int tag,
            string imagePath,
            string fallbackText,
            string tooltip)
        {
            var button = new Button
            {
                Tag = tag.ToString(),
                ToolTip = tooltip,
                Padding = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = new SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x14, 0x1A, 0x24)),
                BorderBrush = new SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x22, 0x30, 0x47)),
                BorderThickness = new Thickness(1)
            };

            try
            {
                var image = new System.Windows.Controls.Image
                {
                    Source = new BitmapImage(
                        new Uri(
                            $"pack://application:,,,/{imagePath}",
                            UriKind.Absolute)),
                    Stretch = Stretch.UniformToFill
                };

                button.Content = image;
            }
            catch
            {
                var textBlock = new TextBlock
                {
                    Text = fallbackText,
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = System.Windows.VerticalAlignment.Center
                };

                button.Content = textBlock;
            }

            return button;
        }

        private void ApplyDeviceContentEditionVisibility()
        {
            string edition = UpdateService.GetLocalEdition();
            bool isFull = edition == UpdateService.EditionFull;

            if (DeviceCodingTabButton != null)
            {
                DeviceCodingTabButton.Visibility =
                    isFull ? Visibility.Visible : Visibility.Collapsed;
            }

            if (DeviceEnglishTabButton != null)
            {
                DeviceEnglishTabButton.Visibility =
                    isFull ? Visibility.Visible : Visibility.Collapsed;
            }

            if (DeviceGardenTabButton != null)
            {
                DeviceGardenTabButton.Visibility =
                    isFull ? Visibility.Visible : Visibility.Collapsed;
            }

            if (DeviceBrainTabButton != null)
            {
                DeviceBrainTabButton.Visibility =
                    isFull ? Visibility.Visible : Visibility.Collapsed;
            }

            DeviceMindStepTabButton.Visibility = UpdateService.IsActivityEnabled()
                ? Visibility.Visible
                : Visibility.Collapsed;

            ShowDeviceContentPanel(DeviceExperiencePanel);
        }

        private void DeviceAppsTab_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            ShowDeviceContentPanel(
                DeviceExperiencePanel);
        }

        private void DeviceCodingTab_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }

            ShowDeviceContentPanel(
                DeviceCodingPanel);
        }

        private void DeviceEnglishTab_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }

            ShowDeviceContentPanel(
                DeviceEnglishPanel);
        }

        private void DeviceGardenTab_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }

            ShowDeviceContentPanel(
                DeviceGardenPanel);
        }

        private void DeviceBrainTab_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }

            ShowDeviceContentPanel(
                DeviceBrainPanel);
        }

        private void ShowDeviceContentPanel(
            FrameworkElement target)
        {
            DeviceMindStepPanel.Visibility =
                ReferenceEquals(target, DeviceMindStepPanel) &&
                UpdateService.IsActivityEnabled()
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            if (DeviceExperiencePanel != null)
            {
                DeviceExperiencePanel.Visibility =
                    ReferenceEquals(
                        target,
                        DeviceExperiencePanel)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            if (DeviceCodingPanel != null)
            {
                DeviceCodingPanel.Visibility =
                    ReferenceEquals(
                        target,
                        DeviceCodingPanel)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            if (DeviceEnglishPanel != null)
            {
                DeviceEnglishPanel.Visibility =
                    ReferenceEquals(
                        target,
                        DeviceEnglishPanel)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            if (DeviceGardenPanel != null)
            {
                DeviceGardenPanel.Visibility =
                    ReferenceEquals(
                        target,
                        DeviceGardenPanel)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            if (DeviceBrainPanel != null)
            {
                DeviceBrainPanel.Visibility =
                    ReferenceEquals(
                        target,
                        DeviceBrainPanel)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
        }

        private void DeviceCodingStage_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int level) ||
                level < 0 ||
                level > 27)
            {
                return;
            }

            _selectedCodingLevel = level;

            if (DeviceCodingSelectionTitle != null)
            {
                DeviceCodingSelectionTitle.Text =
                    $"코딩 Stage {level + 1}";
            }

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Visible;
            }
        }

        private void DeviceCodingUnitBack_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }
        }

        private async void DeviceCodingLesson_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (_selectedCodingLevel < 0 ||
                _selectedCodingLevel > 27)
            {
                SafeShowError(
                    "코딩 Stage를 먼저 선택하십시오.");

                return;
            }

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int lesson) ||
                lesson < 1 ||
                lesson > 4)
            {
                return;
            }

            if (!TryBeginCommand())
                return;

            SetCommandUiEnabled(false);

            if (DeviceCodingUnitOverlay != null)
            {
                DeviceCodingUnitOverlay.Visibility =
                    Visibility.Collapsed;
            }

            try
            {
                SetWindowStatus(
                    $"코딩 Stage {_selectedCodingLevel + 1} / " +
                    $"Lesson {lesson} 실행 요청 중");

                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartCodingAppForDeviceAsync(
                        device: CurrentDevice,
                        level: _selectedCodingLevel,
                        lesson: lesson,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed)
                    return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(
                        result.Verified
                            ? $"코딩 Stage {_selectedCodingLevel + 1} / Lesson {lesson} 처리 응답 확인"
                            : $"코딩 Stage {_selectedCodingLevel + 1} / Lesson {lesson} 수업 요청 접수");
                }
                else
                {
                    SetWindowStatus(
                        "코딩 앱 실행 요청 실패");

                    SafeShowError(
                        $"코딩 앱 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n" +
                        $"내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine(
                    "[DeviceWindow] coding command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] coding command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"코딩 앱 실행 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private async void DeviceEnglishStage_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int stage) ||
                stage < 0 ||
                stage > 9)
            {
                return;
            }

            if (!TryBeginCommand())
                return;

            SetCommandUiEnabled(false);

            try
            {
                SetWindowStatus(
                    $"영어 Stage {stage + 1} 실행 요청 중");

                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartEnglishAppForDeviceAsync(
                        device: CurrentDevice,
                        stage: stage,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed)
                    return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(
                        result.Verified
                            ? $"영어 Stage {stage + 1} 처리 응답 확인"
                            : $"영어 Stage {stage + 1} 수업 요청 접수");
                }
                else
                {
                    SetWindowStatus(
                        "영어 앱 실행 요청 실패");

                    SafeShowError(
                        $"영어 앱 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n" +
                        $"내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine(
                    "[DeviceWindow] english command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] english command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"영어 앱 실행 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private async void DeviceGardenBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int stage) ||
                stage < 0 ||
                stage > 2)
            {
                return;
            }

            if (!TryBeginCommand())
                return;

            SetCommandUiEnabled(false);

            string plant = stage switch
            {
                0 => "딸기",
                1 => "당근",
                _ => "블루베리"
            };

            try
            {
                SetWindowStatus(
                    $"가든 앱: {plant} 실행 요청 중");

                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartGardenAppForDeviceAsync(
                        device: CurrentDevice,
                        stage: stage,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed)
                    return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(
                        result.Verified
                            ? $"가든 앱: {plant} 처리 응답 확인"
                            : $"가든 앱: {plant} 수업 요청 접수");
                }
                else
                {
                    SetWindowStatus(
                        "가든 앱 실행 요청 실패");

                    SafeShowError(
                        $"가든 앱 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n" +
                        $"내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine(
                    "[DeviceWindow] garden command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] garden command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"가든 앱 실행 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private async void DeviceBrainBtn_Click(
            object sender,
            RoutedEventArgs e)
        {
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int stage) ||
                stage < 0 ||
                stage > 3)
            {
                return;
            }

            if (!TryBeginCommand())
                return;

            SetCommandUiEnabled(false);

            string label =
                MainWindow.GetBrainStageLabel(stage);

            try
            {
                SetWindowStatus(
                    $"두뇌 트레이닝: {label} 실행 요청 중");

                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartBrainAppForDeviceAsync(
                        device: CurrentDevice,
                        stage: stage,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed)
                    return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(
                        result.Verified
                            ? $"두뇌 트레이닝: {label} 처리 응답 확인"
                            : $"두뇌 트레이닝: {label} 수업 요청 접수");
                }
                else
                {
                    SetWindowStatus(
                        "두뇌 트레이닝 실행 요청 실패");

                    SafeShowError(
                        $"두뇌 트레이닝 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n" +
                        $"내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed ||
                      _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine(
                    "[DeviceWindow] brain command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] brain command error: {ex}");

                if (!IsClosingOrClosed)
                {
                    SafeShowError(
                        $"두뇌 트레이닝 실행 중 오류가 발생했습니다.\n" +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            finally
            {
                EndCommand();
            }
        }

        private void DeviceMindStepTab_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (DeviceCodingUnitOverlay != null)
                DeviceCodingUnitOverlay.Visibility = Visibility.Collapsed;
            if (DevicePaintBattleLevelPanelElement != null)
                DevicePaintBattleLevelPanelElement.Visibility = Visibility.Collapsed;
            ShowDeviceContentPanel(DeviceMindStepPanel);
        }

        private async void DeviceMindStepScene_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (sender is not Button button ||
                !int.TryParse(button.Tag?.ToString(), out int scene) ||
                scene < 0 || scene > 5)
            {
                return;
            }

            if (DevicePaintBattleLevelPanelElement != null)
                DevicePaintBattleLevelPanelElement.Visibility = Visibility.Collapsed;

            if (!TryBeginCommand()) return;
            SetCommandUiEnabled(false);
            string label = MainWindow.GetMindStepSceneLabel(scene);

            try
            {
                SetWindowStatus($"액티비티: {label} 실행 요청 중");
                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartMindStepAppForDeviceAsync(
                        device: CurrentDevice,
                        scene: scene,
                        level: null,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed) return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(result.Verified
                        ? $"액티비티: {label} 처리 응답 확인"
                        : $"액티비티: {label} 수업 요청 접수");
                }
                else
                {
                    SetWindowStatus("액티비티 실행 요청 실패");
                    SafeShowError($"액티비티 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed || _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine("[DeviceWindow] activity command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeviceWindow] activity command error: {ex}");
                if (!IsClosingOrClosed)
                    SafeShowError($"액티비티 실행 중 오류가 발생했습니다.\n{ex.Message}");
            }
            finally
            {
                EndCommand();
            }
        }

        private void DevicePaintBattle_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();
            if (DevicePaintBattleLevelPanelElement != null)
                DevicePaintBattleLevelPanelElement.Visibility = Visibility.Visible;
        }

        private async void DevicePaintBattleLevel_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsActivityEnabled()) return;
            PlayClickSound();

            if (sender is not Button button ||
                !int.TryParse(button.Tag?.ToString(), out int level) ||
                level < 0 || level > 2)
            {
                return;
            }

            if (DevicePaintBattleLevelPanelElement != null)
                DevicePaintBattleLevelPanelElement.Visibility = Visibility.Collapsed;

            if (!TryBeginCommand()) return;
            SetCommandUiEnabled(false);

            try
            {
                SetWindowStatus($"액티비티: 페인트 대결(level {level}) 실행 요청 중");
                MainWindow.DeviceContentLaunchResult result =
                    await _mainWindow.StartMindStepAppForDeviceAsync(
                        device: CurrentDevice,
                        scene: 5,
                        level: level,
                        cancellationToken: _lifetimeCts.Token);

                if (IsClosingOrClosed) return;

                if (!result.Success && AppDispatchPolicy.IsUnconfirmed(result.State))
                {
                    SetWindowStatus("응답 미확인 · 기기에서 선택한 수업을 확인하세요.");
                    return;
                }

                if (result.Success)
                {
                    SetWindowStatus(result.Verified
                        ? "액티비티: 페인트 대결 처리 응답 확인"
                        : "액티비티: 페인트 대결 수업 요청 접수");

                    _mainWindow.NavigateToMultiScreenPanel();
                }
                else
                {
                    SetWindowStatus("액티비티 실행 요청 실패");
                    SafeShowError($"액티비티 실행 요청이 실패했습니다.\n" +
                        $"상태: {result.State}\n내용: {result.Message}");
                }
            }
            catch (OperationCanceledException)
                when (IsClosingOrClosed || _lifetimeCts.IsCancellationRequested)
            {
                Debug.WriteLine("[DeviceWindow] paint battle command cancelled by window close.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeviceWindow] paint battle command error: {ex}");
                if (!IsClosingOrClosed)
                    SafeShowError($"액티비티 실행 중 오류가 발생했습니다.\n{ex.Message}");
            }
            finally
            {
                EndCommand();
            }
        }

        internal int PlacementSlot31V {get;set;} = -1;
        internal bool HasActiveCommand => System.Threading.Volatile.Read(ref _commandInProgress)!=0;

        private bool TryBeginCommand()
        {
            if (_mainWindow.ClassroomCommandsBlocked)
            {
                SafeShowError("기기 검색 또는 일괄 명령이 끝난 후 다시 시도하세요.");
                return false;
            }
            if (IsClosingOrClosed)
                return false;

            if (!CanUseDetail() ||
                !ClassroomTarget.Eligible(CurrentDevice,_mainWindow.Devices))
            {
                SafeShowError("연결 또는 기기 ID를 확인하고 해당 기기 창을 다시 열어 주세요.");
                return false;
            }
            if (CurrentDevice?.HasIdentityConflict == true)
            {
                SafeShowError(
                    "DeviceId 충돌 상태에서는 원격 명령을 실행하지 않습니다.");
                return false;
            }

            return Interlocked.CompareExchange(
                       ref _commandInProgress,
                       1,
                       0) == 0;
        }

        private void EndCommand()
        {
            Interlocked.Exchange(
                ref _commandInProgress,
                0);

            if (IsClosingOrClosed)
                return;

            SetCommandUiEnabled(true);
        }

        private void SetCommandUiEnabled(
            bool enabled)
        {
            if (IsClosingOrClosed ||
                Dispatcher.HasShutdownStarted ||
                Dispatcher.HasShutdownFinished)
            {
                return;
            }

            if (!Dispatcher.CheckAccess())
            {
                SafeDispatcherBeginInvoke(
                    () => SetCommandUiEnabled(enabled));
                return;
            }

            try
            {
                IsEnabled = enabled;
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void SafeShowError(
            string message)
        {
            if (IsClosingOrClosed)
                return;

            if (!Dispatcher.CheckAccess())
            {
                SafeDispatcherBeginInvoke(
                    () => SafeShowError(message));
                return;
            }

            try
            {
                if (!IsClosingOrClosed &&
                    IsLoaded &&
                    IsVisible)
                {
                    MessageBox.Show(
                        this,
                        message,
                        "오류",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[DeviceWindow] error UI ignored: {ex.Message}");
            }
        }

        private static void PlayClickSound()
        {
            try
            {
                System.Media.SystemSounds.Beep.Play();
            }
            catch
            {
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(
            string name)
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(name));
        }
    }
}