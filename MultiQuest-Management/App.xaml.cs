using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Application = System.Windows.Application;

namespace MultiQuest_Management
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// Single-instance guard using a named Mutex.
    /// If another instance exists, try to activate its main window and exit.
    /// 개선: 이전 인스턴스가 종료 중인 경우 짧게 대기하여 '이미 실행중' 메시지의 잔존을 줄임.
    /// </summary>
    public partial class App : Application
    {
        private int _uiExceptionHandling;
        private static Mutex? _singleInstanceMutex;
        private static bool _ownsSingleInstanceMutex;
        private readonly System.Collections.Generic.List<Mutex> _testLeases = new();
        private string MutexName =>
            IntegrationTestRuntime.SingleInstanceMutexName;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        private const int SW_RESTORE = 9;

        protected override void OnStartup(StartupEventArgs e)
        {
            IntegrationTestRuntime.Configure(e.Args);
            IntegrationTestRuntime.ApplyUiCulture();
            TestExitDiagnostics.Write(
                "process-start",
                $"exitAfterMs={IntegrationTestRuntime.ExitAfterMilliseconds}");
            StartupTimeline.Record("app-onstartup-enter");

            // 전역 예외 핸들러 등록 — 0xe0434352 오류 원인 파악용
            this.DispatcherUnhandledException += (s, ex) =>
            {
                TestExitDiagnostics.Write(
                    "dispatcher-unhandled",
                    ex.Exception?.ToString());
                ex.Handled = true;
                if (Interlocked.Exchange(
                        ref _uiExceptionHandling,
                        1) != 0)
                {
                    Trace.WriteLine(
                        $"[UI 스레드 예외 재진입] " +
                        $"{ex.Exception}");
                    return;
                }

                string detail =
                    $"[UI 스레드 예외]\n" +
                    $"{ex.Exception?.GetType().FullName}\n\n" +
                    $"{ex.Exception?.Message}\n\n" +
                    $"{ex.Exception?.StackTrace}";
                Trace.WriteLine(detail);
                if (IntegrationTestRuntime.IsEnabled)
                {
                    try
                    {
                        File.WriteAllText(
                            Path.Combine(
                                IntegrationTestRuntime.DataRoot,
                                "unhandled-ui.log"),
                            detail);
                    }
                    catch (IOException loggingError)
                    {
                        Trace.WriteLine(
                            $"[UI 예외 기록 실패] {loggingError}");
                    }
                    return;
                }

                System.Windows.MessageBox.Show(
                    detail,
                    "오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            };

            AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
            {
                TestExitDiagnostics.Write(
                    "unhandled-exception",
                    ex.ExceptionObject?.ToString());
                var msg = ex.ExceptionObject is Exception e2
                    ? $"[백그라운드 스레드 예외]\n{e2.GetType().FullName}\n\n{e2.Message}\n\n{e2.StackTrace}"
                    : ex.ExceptionObject?.ToString() ?? "알 수 없는 예외";
                System.Windows.MessageBox.Show(msg, "치명적 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ex) =>
            {
                TestExitDiagnostics.Write(
                    "unobserved-task-exception",
                    ex.Exception?.ToString());
                ex.SetObserved();
                // I/O 취소(스캔/평상적 연결 시도)는 로그 없이 무시
                var inner = ex.Exception?.InnerException ?? ex.Exception;
                if (inner is OperationCanceledException ||
                    inner is System.IO.IOException ||
                    (inner?.Message?.Contains("취소") == true) ||
                    (inner?.Message?.Contains("cancel") == true))
                    return;
                System.Diagnostics.Trace.WriteLine(
                    $"[UnobservedTaskException] {ex.Exception?.GetType().FullName}: {ex.Exception?.Message}");
            };

            try
            {
                // Mutex 객체의 존재 여부가 아니라 실제 소유권으로 중복 실행을 판정합니다.
                _singleInstanceMutex = new Mutex(false, MutexName);
                StartupTimeline.Record("mutex-acquire-start");
                _ownsSingleInstanceMutex = TryAcquireSingleInstanceMutex(0);
                StartupTimeline.Record(
                    "mutex-acquire-complete",
                    _ownsSingleInstanceMutex ? "acquired" : "busy");
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"단일 실행 잠금을 확인하지 못했습니다.\n{ex.Message}",
                    "시작 오류", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            if (!_ownsSingleInstanceMutex)
            {
                if (IntegrationTestRuntime.IsEnabled)
                {
                    Console.Error.WriteLine("Test data root already in use.");
                    Shutdown(2);
                    return;
                }
                const int waitMs = 5000;

                StartupTimeline.Record("existing-instance-check-start");
                if (TryActivateExistingWindow())
                {
                    StartupTimeline.Record(
                        "existing-instance-check-complete",
                        "running-window-activated");
                    Shutdown();
                    return;
                }

                StartupTimeline.Record("mutex-wait-start", $"{waitMs}ms");
                _ownsSingleInstanceMutex =
                    TryAcquireSingleInstanceMutex(waitMs);
                StartupTimeline.Record(
                    "mutex-wait-complete",
                    _ownsSingleInstanceMutex
                        ? "previous-instance-exited"
                        : "still-owned");

                if (!_ownsSingleInstanceMutex)
                {
                    bool activated = TryActivateExistingWindow();
                    StartupTimeline.Record(
                        "existing-instance-check-complete",
                        activated
                            ? "running-window-activated-after-wait"
                            : "terminating-or-unavailable");

                    System.Windows.MessageBox.Show(
                        activated
                            ? "이미 실행 중인 창을 활성화했습니다."
                            : "이전 관리자 프로그램이 아직 종료 중입니다. 잠시 후 다시 시도하세요.",
                        "중복 실행",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    Shutdown();
                    return;
                }
            }

            if (IntegrationTestRuntime.UsesProductTile)
            {
                foreach (var target in IntegrationTestRuntime.LoadInjectedTargets())
                {
                    if (!string.Equals(target.Source, "android-emulator", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!AgentIdentity.IsValidDeviceId(target.DeviceId))
                    {
                        Console.Error.WriteLine("Emulator target has no valid DeviceId.");
                        Shutdown(2);
                        return;
                    }
                    foreach (string key in new[] { target.DeviceId.Trim().ToUpperInvariant(),
                        $"port-{target.Port}", $"port-{target.RtspPort}" })
                    {
                        if (string.IsNullOrWhiteSpace(key) || key == "port-0") continue;
                        var mutex = new Mutex(false, $"MultiQuest_TestTarget_{key}", out bool created);
                        _testLeases.Add(mutex);
                        if (!created)
                        {
                            Console.Error.WriteLine($"Emulator target already leased: {key}");
                            Shutdown(2);
                            return;
                        }
                    }
                }
            }
            base.OnStartup(e);
            StartupTimeline.Record("app-initialization-complete");

            if (IntegrationTestRuntime.IsEnabled)
            {
                StartupTimeline.Record("test-mode-main-window-constructor-start");
                var testWindow = new MainWindow();
                MainWindow = testWindow;
                ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
                testWindow.Closing += (_, args) =>
                    TestExitDiagnostics.Write(
                        "app-observed-window-closing",
                        $"cancel={args.Cancel}",
                        Environment.StackTrace);
                testWindow.Closed += (_, _) =>
                    TestExitDiagnostics.Write(
                        "app-observed-window-closed");
                SessionEnding += (_, args) =>
                    TestExitDiagnostics.Write(
                        "session-ending",
                        args.ReasonSessionEnding.ToString(),
                        Environment.StackTrace);
                Exit += (_, args) =>
                    TestExitDiagnostics.Write(
                        "application-exit",
                        $"applicationExitCode={args.ApplicationExitCode}",
                        Environment.StackTrace,
                        args.ApplicationExitCode);
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                    TestExitDiagnostics.Write(
                        "process-exit",
                        "ProcessExit event",
                        Environment.StackTrace);
                testWindow.Show();
                if (IntegrationTestRuntime.ExitAfterMilliseconds > 0)
                {
                    TestExitDiagnostics.WriteShutdownPlan();
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(
                            IntegrationTestRuntime.ExitAfterMilliseconds);
                        TestExitDiagnostics.Write(
                            "auto-exit-timer-fired",
                            $"exitAfterMs={IntegrationTestRuntime.ExitAfterMilliseconds}",
                            Environment.StackTrace);
                        await testWindow.Dispatcher.InvokeAsync(() =>
                        {
                            IntegrationTestRuntime.MarkExpectedTestClose();
                            TestExitDiagnostics.Write(
                                "auto-exit-before-close",
                                "testWindow.Close");
                            testWindow.Close();
                        });
                    });
                }
                return;
            }

            // UpdateWindow 를 첫 화면으로 표시 (업데이트 체크 후 MainWindow 열림)
            StartupTimeline.Record("update-window-constructor-start");
            var updateWindow = new UpdateWindow();
            StartupTimeline.Record("update-window-constructor-complete");
            MainWindow = updateWindow;
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
            StartupTimeline.Record("update-window-show-call");
            updateWindow.Show();
        }

        private static bool TryAcquireSingleInstanceMutex(int timeoutMs)
        {
            try
            {
                return _singleInstanceMutex?.WaitOne(timeoutMs) == true;
            }
            catch (AbandonedMutexException)
            {
                // WaitOne은 이전 소유 스레드가 종료된 경우에도 소유권을 넘겨줍니다.
                return true;
            }
        }

        private static bool TryActivateExistingWindow()
        {
            using var current = Process.GetCurrentProcess();
            Process[] processes = Process.GetProcessesByName(current.ProcessName);
            try
            {
                foreach (Process process in processes)
                {
                    try
                    {
                        if (process.Id == current.Id || process.HasExited) continue;
                        IntPtr handle = process.MainWindowHandle;
                        if (handle == IntPtr.Zero) continue;
                        if (!IsWindowEnabled(handle))
                            continue;

                        ShowWindow(handle, SW_RESTORE);
                        SetForegroundWindow(handle);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[SingleInstance] Window activation skipped: {ex.Message}");
                    }
                }

                return false;
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            // StartupUri 대신 OnStartup 에서 처리하므로 이 핸들러는 사용되지 않습니다.
        }

        protected override void OnExit(ExitEventArgs e)
        {
            foreach (var lease in _testLeases)
                lease.Dispose();
            try
            {
                if (_singleInstanceMutex != null)
                {
                    try
                    {
                        if (_ownsSingleInstanceMutex)
                            _singleInstanceMutex.ReleaseMutex();
                    }
                    catch { /* 무시 */ }

                    _ownsSingleInstanceMutex = false;
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                }
            }
            catch { /* 무시 */ }

            base.OnExit(e);
        }
    }
}
