using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace MultiQuest_Management
{
    public partial class UpdateWindow : Window
    {
        private const int InitialCheckGraceMilliseconds = 750;
        private enum Screen { Checking, Opening, OpenFailed, Offer, Downloading, DownloadFailed, Ready, Installing }

        private readonly CancellationTokenSource _cts = new();
        private readonly string _installerPath = Path.Combine(
            Path.GetTempPath(), $"MultiQuestSetup-{Guid.NewGuid():N}.exe");
        private Screen _screen = Screen.Checking;
        private bool _mainWindowOpened;
        private bool _isClosing;
        private bool _installerStarted;
        private int _attempt;

        private bool IsStopping =>
            _isClosing || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished;

        private bool CanContinue => _screen is Screen.Offer or Screen.Ready or
            Screen.Downloading or Screen.DownloadFailed or Screen.OpenFailed;

        public UpdateWindow()
        {
            StartupTimeline.Record("update-window-initializecomponent-start");
            InitializeComponent();
            StartupTimeline.Record("update-window-initializecomponent-complete");
            MaxHeight = Math.Max(200d, SystemParameters.WorkArea.Height - 20);
            MaxWidth = Math.Max(300d, SystemParameters.WorkArea.Width - 20);
            Loaded += (_, _) => StartupTimeline.Record("update-window-loaded");
            ContentRendered += OnContentRendered;
        }

        private async void OnContentRendered(object? sender, EventArgs e)
        {
            ContentRendered -= OnContentRendered;
            StartupTimeline.Record("update-window-content-rendered");
            _ = StartupTimeline.FlushAsync();
            if (IsStopping) return;

            CancellationToken token = _cts.Token;
            try
            {
                var check = UpdateService.CheckForUpdateAsync(token);
                var delay = Task.Delay(InitialCheckGraceMilliseconds, token);
                if (await Task.WhenAny(check, delay) == delay && !IsStopping && !token.IsCancellationRequested)
                {
                    StartupTimeline.Record("update-initial-check-grace-elapsed", $"{InitialCheckGraceMilliseconds}ms");
                    await LaunchMainWindowAsync(closeUpdateWindow: false);
                }

                // Observe the task even if the window was closed or main-window creation failed.
                var (hasUpdate, remoteVersion, edition) = await check;
                if (IsStopping || token.IsCancellationRequested) return;
                StartupTimeline.Record("update-http-result-applied");
                _ = StartupTimeline.FlushAsync();

                if (!hasUpdate)
                {
                    await ContinueAsync();
                    return;
                }

                string editionLabel = edition == UpdateService.EditionFull ? "Full" : "Basic";
                if (UpdateService.IsActivityEnabled()) editionLabel += " + Activity";
                EditionText.Text = $"MultiQuest Management · {editionLabel}";
                VersionText.Text = UpdateService.GetLocalVersion();
                RemoteText.Text = remoteVersion;
                VersionPanel.Visibility = Visibility.Visible;
                SetMessage("새 버전이 있어요", _mainWindowOpened
                    ? "수업 화면이 열려 있습니다. 수업을 마친 뒤 업데이트할 수 있어요."
                    : "지금 수업을 시작하려면 현재 버전을 사용하세요. 업데이트는 다음에 할 수 있어요.");

                // A late check can present an offer while MainWindow is already running.
                // Opening the classroom does not finish or cancel a subsequent download.
                if (_mainWindowOpened)
                {
                    ShowActivated = false;
                    ShowInTaskbar = true;
                    Show();
                }
                ShowActions(Screen.Offer, "업데이트");
            }
            catch (Exception ex)
            {
                if (IsStopping || token.IsCancellationRequested) return;
                RecordFailure("update-check-failed", ex);
                await ContinueAsync("업데이트를 확인할 수 없어 현재 버전으로 시작합니다.");
            }
        }

        private void SetMessage(string title, string detail)
        {
            StatusText.Text = title;
            MessageText.Text = detail;
        }

        private void SetProgress(bool visible)
        {
            ProgressPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            ProgressBar.IsIndeterminate = visible;
            ProgressBar.Value = 0;
            ProgressText.Visibility = Visibility.Collapsed;
        }

        private void ShowActions(Screen screen, string? action)
        {
            _screen = screen;
            SetProgress(screen == Screen.Downloading);
            SkipBtn.Content = screen switch
            {
                Screen.OpenFailed => "다시 시도",
                Screen.Downloading => _mainWindowOpened ? "다운로드 취소 후 돌아가기" : "취소하고 현재 버전으로 시작",
                Screen.Ready => "다음에 설치",
                _ => _mainWindowOpened ? "수업 화면으로 돌아가기" : "현재 버전으로 시작"
            };
            SkipBtn.Visibility = Visibility.Visible;
            ActionBtn.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
            ActionColumn.Width = action == null ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            ActionBtn.Content = action ?? string.Empty;
            ActionPanel.Visibility = Visibility.Visible;
            string dismiss = screen == Screen.OpenFailed ? "프로그램 종료" : (string)SkipBtn.Content;
            DismissBtn.ToolTip = dismiss;
            AutomationProperties.SetName(DismissBtn, dismiss);
            if (IsActive) SkipBtn.Focus();
        }

        private void HideActions()
        {
            SkipBtn.Visibility = ActionBtn.Visibility = ActionPanel.Visibility = Visibility.Collapsed;
            DismissBtn.ToolTip = "창 닫기";
            AutomationProperties.SetName(DismissBtn, "창 닫기");
        }

        private async void ActionBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsStopping || _cts.IsCancellationRequested) return;
            if (_screen == Screen.Ready)
            {
                InstallAndExit();
                return;
            }
            if (_screen is not (Screen.Offer or Screen.DownloadFailed)) return;

            int attempt = ++_attempt;
            CancellationToken token = _cts.Token;
            bool CurrentDownload() => !IsStopping && !token.IsCancellationRequested &&
                _screen == Screen.Downloading && _attempt == attempt;

            ShowActions(Screen.Downloading, null);
            SetMessage("업데이트를 준비하고 있어요", "파일을 받은 뒤 설치할지 선택하세요.");
            try
            {
                var progress = new Progress<double>(value =>
                {
                    if (!CurrentDownload() || !double.IsFinite(value)) return;
                    int pct = (int)Math.Clamp(value * 100, 0, 99);
                    ProgressBar.IsIndeterminate = false;
                    ProgressBar.Value = pct;
                    ProgressText.Text = $"{pct}%";
                    ProgressText.Visibility = Visibility.Visible;
                });
                await UpdateService.DownloadInstallerAsync(_installerPath, progress, token);
                if (!CurrentDownload()) return;
                if (new FileInfo(_installerPath).Length == 0)
                    throw new IOException("설치 파일이 비어 있습니다.");

                SetMessage("설치할 준비가 됐어요", "설치하면 MultiQuest가 닫힙니다. 수업을 마친 뒤 진행하세요.");
                ShowActions(Screen.Ready, "설치");
            }
            catch (Exception ex)
            {
                if (!CurrentDownload()) return;
                RecordFailure("update-download-failed", ex);
                SetMessage("업데이트를 받지 못했어요", "인터넷 연결을 확인하거나 현재 버전으로 계속하세요.");
                ShowActions(Screen.DownloadFailed, "다시 받기");
            }
            finally
            {
                if (_attempt == attempt && !_installerStarted &&
                    (IsStopping || token.IsCancellationRequested || _screen == Screen.DownloadFailed))
                    RemoveOwnDownload();
            }
        }

        private void InstallAndExit()
        {
            if (IsStopping || _screen != Screen.Ready || _installerStarted) return;
            if (!File.Exists(_installerPath))
            {
                SetMessage("설치 파일을 찾지 못했어요", "다시 받거나 현재 버전으로 계속하세요.");
                ShowActions(Screen.DownloadFailed, "다시 받기");
                return;
            }

            _screen = Screen.Installing;
            // Deliberately require a separate decision, even after a very fast download.
            var choice = System.Windows.MessageBox.Show(this,
                "MultiQuest를 닫고 업데이트를 설치할까요? 수업 중이라면 ‘아니요’를 누르세요.",
                "업데이트 설치", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (IsStopping) return;
            if (choice != MessageBoxResult.Yes)
            {
                ShowActions(Screen.Ready, "설치");
                return;
            }

            try
            {
                using Process? installer = Process.Start(new ProcessStartInfo
                {
                    FileName = _installerPath,
                    UseShellExecute = true
                });
                if (installer == null) throw new InvalidOperationException("설치 실행을 확인하지 못했습니다.");
                _installerStarted = true;
            }
            catch (Exception ex)
            {
                RecordFailure("update-install-start-failed", ex);
                SetMessage("설치를 시작하지 못했어요", "다시 시도하거나 현재 버전으로 계속하세요.");
                ShowActions(Screen.Ready, "설치 다시 시도");
                return;
            }

            System.Windows.Application.Current.Shutdown();
        }

        private async void SkipBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!CanContinue || IsStopping) return;
            StartupTimeline.Record("update-skip-click", _screen.ToString());
            _ = StartupTimeline.FlushAsync();
            CancelPending();
            await ContinueAsync("업데이트를 건너뛰고 현재 버전으로 시작합니다.");
        }

        private void DismissBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsStopping || _screen == Screen.Installing) return;
            if (CanContinue && _screen != Screen.OpenFailed)
                SkipBtn_Click(sender, e);
            else
                Close();
        }

        private void UpdateWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.IsRepeat && (e.Key == Key.Enter || e.Key == Key.Space))
                e.Handled = true;
            if (e.Key != Key.Escape || !CanContinue || _screen == Screen.OpenFailed) return;
            e.Handled = true;
            SkipBtn_Click(sender, e);
        }

        private async Task ContinueAsync(string detail = "현재 버전으로 시작합니다.")
        {
            if (IsStopping) return;
            if (_mainWindowOpened)
            {
                Close();
                return;
            }
            await LaunchMainWindowAsync(closeUpdateWindow: true, detail: detail);
        }

        private async Task LaunchMainWindowAsync(bool closeUpdateWindow, string detail = "현재 버전으로 시작합니다.")
        {
            if (IsStopping || _mainWindowOpened || _screen == Screen.Opening) return;
            _screen = Screen.Opening;
            StartupTimeline.Record("main-window-init-requested");
            HideActions();
            VersionPanel.Visibility = Visibility.Collapsed;
            SetMessage("수업 화면을 여는 중입니다", detail);
            SetProgress(true);
            _ = StartupTimeline.FlushAsync();

            // Allow the startup message to render before the UI-thread-only constructor.
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            if (IsStopping) return;

            var app = System.Windows.Application.Current;
            ShutdownMode previousMode = app.ShutdownMode;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainWindow? main = null;
            try
            {
                main = new MainWindow();
                if (IsStopping)
                {
                    main.Close();
                    app.Shutdown();
                    return;
                }
                app.MainWindow = main;
                StartupTimeline.Record("main-window-show-call");
                main.Show();
                if (IsStopping)
                {
                    main.Close();
                    app.Shutdown();
                    return;
                }
                _mainWindowOpened = true;
                StartupTimeline.Record("main-window-created-and-shown");
                _ = StartupTimeline.FlushAsync();
            }
            catch (Exception ex)
            {
                if (IsStopping)
                {
                    app.Shutdown();
                    return;
                }
                app.MainWindow = this;
                try { main?.Close(); }
                catch (Exception closeEx) { Debug.WriteLine(closeEx); }
                app.ShutdownMode = previousMode;
                CancelPending();
                RecordFailure("main-window-open-failed", ex);
                SetMessage("수업 화면을 열지 못했어요", "다시 시도해 주세요. 문제가 계속되면 담당자에게 알려 주세요.");
                ShowActions(Screen.OpenFailed, null);
                return;
            }

            app.ShutdownMode = previousMode == ShutdownMode.OnExplicitShutdown
                ? ShutdownMode.OnMainWindowClose
                : previousMode;
            if (closeUpdateWindow)
                Close();
            else
            {
                ShowInTaskbar = false;
                Hide();
            }
        }

        private static void RecordFailure(string milestone, Exception ex)
        {
            StartupTimeline.Record(milestone, ex.GetType().Name);
            _ = StartupTimeline.FlushAsync();
            Debug.WriteLine($"[UpdateWindow] {milestone} {ex}");
        }

        private void RemoveOwnDownload()
        {
            if (_installerStarted) return;
            try { File.Delete(_installerPath); }
            catch (Exception ex) { Debug.WriteLine($"[UpdateWindow] Cleanup failed {ex.GetType().Name}"); }
        }

        private void CancelPending()
        {
            try { _cts.Cancel(); }
            catch (Exception ex) { Debug.WriteLine($"[UpdateWindow] Cancel failed {ex.GetType().Name}"); }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || _isClosing) return;
            _isClosing = true;
            CancelPending();
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _cts.Dispose();
            if (_attempt > 0) RemoveOwnDownload();
            if (!_mainWindowOpened)
                System.Windows.Application.Current?.Shutdown();
        }
    }
}
