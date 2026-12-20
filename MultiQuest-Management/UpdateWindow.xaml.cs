using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace MultiQuest_Management
{
    public partial class UpdateWindow : Window
    {
        private readonly CancellationTokenSource _cts = new();
        private string _installerPath = Path.Combine(Path.GetTempPath(), "MultiQuestSetup.exe");
        private bool _updateReady;
        private bool _launched;
        private bool _isClosing;
        private bool _mainWindowOpened;

        private bool IsStopping =>
            _isClosing || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished;

        public UpdateWindow()
        {
            InitializeComponent();
            SkipBtn.Content    = "\uac74\ub108\ub6f0\uae30";
            ActionBtn.Content  = "\uc5c5\ub370\uc774\ud2b8";
            SkipBtn.Visibility = Visibility.Collapsed;
            StatusText.Text   = "\uc5c5\ub370\uc774\ud2b8 \ud655\uc778 \uc911...";
            Loaded += async (_, _) => await RunUpdateFlowAsync();
        }

        private async Task RunUpdateFlowAsync()
        {
            if (IsStopping || _launched) return;
            CancellationToken token = _cts.Token;

            try
            {
                SetStatus("\uc5c5\ub370\uc774\ud2b8 \uc11c\ubc84\uc5d0 \uc5f0\uacb0 \uc911...");
                var (hasUpdate, remoteVer, edition) = await UpdateService.CheckForUpdateAsync(token);
                if (IsStopping || _launched) return;

                string localVer = UpdateService.GetLocalVersion();
                string editionLabel = edition == UpdateService.EditionFull ? "Full" : "Basic";
                if (UpdateService.IsActivityEnabled())
                    editionLabel += " + Activity";
                VersionText.Text = $"[{editionLabel}]  \ud604\uc7ac: {localVer}   |   \ucd5c\uc2e0: {remoteVer}";

                if (!hasUpdate)
                {
                    SetStatus("\ucd5c\uc2e0 \ubc84\uc804\uc785\ub2c8\ub2e4. \uba54\uc778 \ud654\uba74\uc744 \uc2dc\uc791\ud569\ub2c8\ub2e4...");
                    SkipBtn.Visibility = Visibility.Collapsed;
                    await Task.Delay(1000, token);
                    LaunchMainWindow();
                    return;
                }

                SetStatus($"\uc0c8 \ubc84\uc804({remoteVer})\uc774 \uc788\uc2b5\ub2c8\ub2e4. \uc5c5\ub370\uc774\ud2b8\ud558\uc2dc\uaca0\uc2b5\ub2c8\uae4c?");
                ActionBtn.Content    = "\uc5c5\ub370\uc774\ud2b8";
                ActionBtn.Visibility = Visibility.Visible;
                SkipBtn.Visibility   = Visibility.Visible;
            }
            catch (OperationCanceledException)
                when (token.IsCancellationRequested || IsStopping || _launched)
            {
                // Skip explicitly opens MainWindow; closing must never open another window.
            }
            catch (Exception ex)
            {
                if (IsStopping || _launched) return;
                SetStatus($"\uc5c5\ub370\uc774\ud2b8 \ud655\uc778 \uc2e4\ud328: {ex.Message}");
                VersionText.Text = "\ub124\ud2b8\uc6cc\ud06c \uc624\ub958 \u2014 \uba54\uc778 \ud654\uba74\uc744 \uc2dc\uc791\ud569\ub2c8\ub2e4.";
                SkipBtn.Visibility = Visibility.Visible;
                try
                {
                    await Task.Delay(2000, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                LaunchMainWindow();
            }
        }

        private async void ActionBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsStopping || _launched) return;

            if (_updateReady)
            {
                InstallAndExit();
                return;
            }

            ActionBtn.IsEnabled = false;
            SkipBtn.IsEnabled   = false;
            ActionBtn.Content   = "\ub2e4\uc6b4\ub85c\ub4dc \uc911...";
            ShowProgress(true);
            SetStatus("\uc5c5\ub370\uc774\ud2b8 \ud30c\uc77c\uc744 \ub2e4\uc6b4\ub85c\ub4dc\ud558\ub294 \uc911...");

            try
            {
                var progress = new Progress<double>(v =>
                {
                    if (IsStopping || _launched) return;
                    int pct = (int)(v * 100);
                    ProgressBar.Value = pct;
                    ProgressText.Text = $"{pct}%";
                });

                await UpdateService.DownloadInstallerAsync(_installerPath, progress, _cts.Token);
                if (IsStopping || _launched) return;

                ProgressBar.Value   = 100;
                ProgressText.Text   = "100%";
                SetStatus("\ub2e4\uc6b4\ub85c\ub4dc \uc644\ub8cc! '\uc124\uce58' \ubc84\ud2bc\uc744 \ub20c\ub7ec \uc124\uce58\ub97c \uc2dc\uc791\ud558\uc138\uc694.");
                ActionBtn.Content   = "\uc124\uce58";
                ActionBtn.IsEnabled = true;
                _updateReady        = true;
            }
            catch (OperationCanceledException)
            {
                if (IsStopping || _launched) return;
                SetStatus("\ub2e4\uc6b4\ub85c\ub4dc\uac00 \ucde8\uc18c\ub418\uc5c8\uc2b5\ub2c8\ub2e4.");
                ShowProgress(false);
                ActionBtn.Content   = "\uc5c5\ub370\uc774\ud2b8";
                ActionBtn.IsEnabled = true;
                SkipBtn.IsEnabled   = true;
                _updateReady        = false;
            }
            catch (Exception ex)
            {
                if (IsStopping || _launched) return;
                SetStatus($"\ub2e4\uc6b4\ub85c\ub4dc \uc2e4\ud328: {ex.Message}");
                ShowProgress(false);
                ActionBtn.Content   = "\uc7ac\uc2dc\ub3c4";
                ActionBtn.IsEnabled = true;
                SkipBtn.IsEnabled   = true;
            }
        }

        private void SkipBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsStopping || _launched) return;
            SkipBtn.IsEnabled = false;
            ActionBtn.IsEnabled = false;
            SetStatus("메인 화면을 시작합니다...");

            try
            {
                _cts.Cancel();
            }
            catch { }

            LaunchMainWindow();
        }

        private void SetStatus(string msg) => StatusText.Text = msg;

        private void ShowProgress(bool visible)
        {
            var v = visible ? Visibility.Visible : Visibility.Collapsed;
            ProgressBar.Visibility  = v;
            ProgressText.Visibility = v;
        }

        private void InstallAndExit()
        {
            if (IsStopping || _launched) return;
            if (!File.Exists(_installerPath))
            {
                SetStatus("\uc778\uc2a4\ud1a8\ub7ec \ud30c\uc77c\uc744 \ucc3e\uc744 \uc218 \uc5c6\uc2b5\ub2c8\ub2e4.");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName        = _installerPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"\uc124\uce58 \uc2dc\uc791 \uc2e4\ud328: {ex.Message}",
                    "\uc624\ub958",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            System.Windows.Application.Current.Shutdown();
        }

        private void LaunchMainWindow()
        {
            if (IsStopping || _launched) return;
            _launched = true;

            /*
             * MainWindow 생성 중 예외가 발생하면(LibVLC 초기화 실패 등)
             * App의 DispatcherUnhandledException이 Handled=true로 삼켜서
             * 창이 하나도 없는 상태로 남거나, '건너뛰기'를 다시 눌러도
             * _launched 가드 때문에 아무 반응이 없게 됩니다.
             *
             * 여기서 직접 예외를 처리해 재시도가 가능하도록 복구합니다.
             */

            // MainWindow가 열리기 전에 UpdateWindow가 닫혀서
            // OnLastWindowClose로 앱이 종료되는 경쟁 상태를 막습니다.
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
                main.Show();
                if (IsStopping)
                {
                    main.Close();
                    app.Shutdown();
                    return;
                }
                _mainWindowOpened = true;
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

                _launched = false;

                SetStatus($"메인 화면 실행 실패: {ex.Message}");
                SkipBtn.Visibility = Visibility.Visible;
                SkipBtn.IsEnabled = true;
                SkipBtn.Content = "다시 시도";

                System.Windows.MessageBox.Show(
                    $"메인 화면을 여는 중 오류가 발생했습니다.\n\n" +
                    $"{ex.GetType().FullName}\n{ex.Message}\n\n{ex.StackTrace}",
                    "실행 오류",
                    MessageBoxButton.OK, MessageBoxImage.Error);

                return;
            }

            // MainWindow가 정상적으로 표시된 뒤에 UpdateWindow를 닫습니다.
            app.ShutdownMode = previousMode == ShutdownMode.OnExplicitShutdown
                ? ShutdownMode.OnMainWindowClose
                : previousMode;

            Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || _isClosing) return;

            _isClosing = true;
            try { _cts.Cancel(); }
            catch (Exception ex) { Debug.WriteLine($"[UpdateWindow] Cancel failed: {ex}"); }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _cts.Dispose();

            // A successful handoff keeps the app alive; every other close exits it.
            if (!_mainWindowOpened)
                System.Windows.Application.Current?.Shutdown();
        }
    }
}
