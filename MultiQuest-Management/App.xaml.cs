using System;
using System.Diagnostics;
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
        private static Mutex? _singleInstanceMutex;
        private static bool _ownsSingleInstanceMutex;
        private const string MutexName = "MultiQuest_Management_SingleInstance_Mutex_v1";

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_RESTORE = 9;

        protected override void OnStartup(StartupEventArgs e)
        {
            // 전역 예외 핸들러 등록 — 0xe0434352 오류 원인 파악용
            this.DispatcherUnhandledException += (s, ex) =>
            {
                System.Windows.MessageBox.Show(
                    $"[UI 스레드 예외]\n{ex.Exception?.GetType().FullName}\n\n{ex.Exception?.Message}\n\n{ex.Exception?.StackTrace}",
                    "오류", MessageBoxButton.OK, MessageBoxImage.Error);
                ex.Handled = true; // 앱이 강제 종료되지 않도록 처리
            };

            AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
            {
                var msg = ex.ExceptionObject is Exception e2
                    ? $"[백그라운드 스레드 예외]\n{e2.GetType().FullName}\n\n{e2.Message}\n\n{e2.StackTrace}"
                    : ex.ExceptionObject?.ToString() ?? "알 수 없는 예외";
                System.Windows.MessageBox.Show(msg, "치명적 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ex) =>
            {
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
                _ownsSingleInstanceMutex = TryAcquireSingleInstanceMutex(0);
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
                // 이전 창이 종료 중이면 같은 Mutex에서 잠금 해제를 짧게 기다립니다.
                const int waitMs = 5000;
                const int pollIntervalMs = 200;
                var sw = Stopwatch.StartNew();
                bool restored = false;

                while (!_ownsSingleInstanceMutex && sw.ElapsedMilliseconds < waitMs)
                {
                    if (TryActivateExistingWindow())
                    {
                        restored = true;
                        break;
                    }

                    _ownsSingleInstanceMutex = TryAcquireSingleInstanceMutex(pollIntervalMs);
                }

                if (!_ownsSingleInstanceMutex)
                {
                    // 모호성 제거: WPF MessageBox를 명시적으로 사용
                    if (restored)
                        System.Windows.MessageBox.Show("이미 실행 중인 창을 활성화했습니다.", "중복 실행", MessageBoxButton.OK, MessageBoxImage.Information);
                    else
                        System.Windows.MessageBox.Show("프로그램이 이미 실행 중이거나 이전 인스턴스가 종료 중입니다. 잠시 후 다시 시도하세요.", "중복 실행", MessageBoxButton.OK, MessageBoxImage.Information);

                    Shutdown();
                    return;
                }
            }

            base.OnStartup(e);

            // UpdateWindow 를 첫 화면으로 표시 (업데이트 체크 후 MainWindow 열림)
            var updateWindow = new UpdateWindow();
            MainWindow = updateWindow;
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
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

                        ShowWindow(handle, SW_RESTORE);
                        if (SetForegroundWindow(handle)) return true;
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
