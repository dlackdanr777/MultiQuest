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
        private const int InitialCheckGraceMilliseconds = 750;
        private readonly CancellationTokenSource _cts = new();
        private string _installerPath = Path.Combine(Path.GetTempPath(), "MultiQuestSetup.exe");
        private bool _updateReady;
        private bool _launched;
        private bool _isClosing;
        private bool _mainWindowOpened;
        private bool _flowStarted;

        private bool IsStopping =>
            _isClosing || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished;

        public UpdateWindow()
        {
            StartupTimeline.Record("update-window-initializecomponent-start");
            InitializeComponent();
            StartupTimeline.Record("update-window-initializecomponent-complete");
            SkipBtn.Content    = "\uac74\ub108\ub6f0\uae30";
            ActionBtn.Content  = "\uc5c5\ub370\uc774\ud2b8";
            SkipBtn.Visibility = Visibility.Collapsed;
            StatusText.Text   = "\uc5c5\ub370\uc774\ud2b8 \ud655\uc778 \uc911...";
            Loaded += (_, _) => StartupTimeline.Record("update-window-loaded");
            ContentRendered += OnContentRendered;
        }

        private async void OnContentRendered(object? sender, EventArgs e)
        {
            ContentRendered -= OnContentRendered;
            StartupTimeline.Record("update-window-content-rendered");
            _ = StartupTimeline.FlushAsync();

            if (_flowStarted)
                return;

            _flowStarted = true;
            try
            {
                await RunUpdateFlowAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[UpdateWindow] Unhandled update flow error: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                if (!IsStopping)
                    LaunchMainWindow(closeUpdateWindow: true);
            }
        }

        private async Task RunUpdateFlowAsync()
        {
            if (IsStopping || _launched) return;
            CancellationToken token = _cts.Token;

            try
            {
                SetStatus("\uc5c5\ub370\uc774\ud2b8 \uc11c\ubc84\uc5d0 \uc5f0\uacb0 \uc911...");
                Task<(bool hasUpdate, string remoteVersion, string edition)>
                    checkTask = UpdateService.CheckForUpdateAsync(token);
                Task delayTask = Task.Delay(
                    InitialCheckGraceMilliseconds,
                    token);
                Task completed = await Task.WhenAny(checkTask, delayTask);

                if (completed == delayTask)
                {
                    StartupTimeline.Record(
                        "update-initial-check-grace-elapsed",
                        $"{InitialCheckGraceMilliseconds}ms");
                    LaunchMainWindow(closeUpdateWindow: false);
                }

                (bool hasUpdate, string remoteVer, string edition) =
                    await checkTask;
                StartupTimeline.Record("update-http-result-applied");
                _ = StartupTimeline.FlushAsync();
                if (IsStopping)
                    return;

                string localVer = UpdateService.GetLocalVersion();
                string editionLabel = edition == UpdateService.EditionFull ? "Full" : "Basic";
                if (UpdateService.IsActivityEnabled())
                    editionLabel += " + Activity";
                VersionText.Text = $"[{editionLabel}]  \ud604\uc7ac: {localVer}   |   \ucd5c\uc2e0: {remoteVer}";

                if (!hasUpdate)
                {
                    SetStatus("\ucd5c\uc2e0 \ubc84\uc804\uc785\ub2c8\ub2e4.");
                    SkipBtn.Visibility = Visibility.Collapsed;
                    if (!_mainWindowOpened)
                        LaunchMainWindow(closeUpdateWindow: true);
                    else
                        Close();
                    return;
                }

                if (_mainWindowOpened)
                {
                    Visibility = Visibility.Visible;
                    ShowInTaskbar = true;
                    Activate();
                    _ = StartupTimeline.FlushAsync();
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
                if (IsStopping) return;
                StartupTimeline.Record(
                    "update-check-failed",
                    ex.GetType().Name);
                _ = StartupTimeline.FlushAsync();
                SetStatus("ÏóÖÎç∞Ïù¥Ìä∏ ÌôïÏù∏ÏùÑ Í±¥ÎÑàÎõ∞Í≥† Î©îÏù∏ ÌôîÎ©¥ÏúºÎ°ú ÏßÑÌñâÌï©ÎãàÎã§.");
                VersionText.Text =
                    "ÎÑ§Ìä∏ÏõåÌÅ¨ Ïò§Î•òÍ∞Ä ÏûàÏñ¥ Î°úÏª¨ Agent Í∏∞Îä•ÏúºÎ°ú Í≥ÑÏÜç ÏßÑÌñâÌï©ÎãàÎã§.";
                if (_mainWindowOpened)
                    Close();
                else
                    LaunchMainWindow(closeUpdateWindow: true);
            }
        }

        private async void ActionBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsStopping) return;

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
            if (IsStopping) return;
            StartupTimeline.Record("update-skip-click");
            SkipBtn.IsEnabled = false;
            ActionBtn.IsEnabled = false;
            SetStatus("Î©îÏù∏ ÌôîÎ©¥ÏùÑ ÏãúÏûëÌï©ÎãàÎã§...");

            try
            {
                _cts.Cancel();
            }
            catch { }

            if (_mainWindowOpened)
                Close();
            else
                LaunchMainWindow(closeUpdateWindow: true);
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

        private void LaunchMainWindow(bool closeUpdateWindow)
        {
            if (IsStopping || _launched) return;
            _launched = true;
            StartupTimeline.Record("main-window-init-requested");

            /*
             * MainWindow ª˝º∫ ¡ﬂ øπø‹∞° πﬂª˝«œ∏È(LibVLC √ ±‚»≠ Ω«∆– µÓ)
             * App¿« DispatcherUnhandledException¿Ã Handled=true∑Œ ªÔƒ—º≠
             * √¢¿Ã «œ≥™µµ æ¯¥¬ ªÛ≈¬∑Œ ≥≤∞≈≥™, '∞«≥ ∂Ÿ±‚'∏¶ ¥ŸΩ√ ¥≠∑Øµµ
             * _launched ∞°µÂ ∂ßπÆø° æ∆π´ π›¿¿¿Ã æ¯∞‘ µÀ¥œ¥Ÿ.
             *
             * ø©±‚º≠ ¡˜¡¢ øπø‹∏¶ √≥∏Æ«ÿ ¿ÁΩ√µµ∞° ∞°¥…«œµµ∑œ ∫π±∏«’¥œ¥Ÿ.
             */

            // MainWindow∞° ø≠∏Æ±‚ ¿¸ø° UpdateWindow∞° ¥›«Ùº≠
            // OnLastWindowClose∑Œ æ€¿Ã ¡æ∑·µ«¥¬ ∞Ê¿Ô ªÛ≈¬∏¶ ∏∑Ω¿¥œ¥Ÿ.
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

                SetStatus($"Î©îÏù∏ ÌôîÎ©¥ ÏãúÏûë Ïã§Ìå®: {ex.Message}");
                SkipBtn.Visibility = Visibility.Visible;
                SkipBtn.IsEnabled = true;
                SkipBtn.Content = "¥ŸΩ√ Ω√µµ";

                System.Windows.MessageBox.Show(
                    $"∏ﬁ¿Œ »≠∏È¿ª ø©¥¬ ¡ﬂ ø¿∑˘∞° πﬂª˝«ﬂΩ¿¥œ¥Ÿ.\n\n" +
                    $"{ex.GetType().FullName}\n{ex.Message}\n\n{ex.StackTrace}",
                    "Ω««‡ ø¿∑˘",
                    MessageBoxButton.OK, MessageBoxImage.Error);

                return;
            }

            app.ShutdownMode = previousMode == ShutdownMode.OnExplicitShutdown
                ? ShutdownMode.OnMainWindowClose
                : previousMode;

            if (closeUpdateWindow)
            {
                Close();
            }
            else
            {
                Visibility = Visibility.Hidden;
                ShowInTaskbar = false;
            }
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
