using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using UI = System.Windows.Controls;
using Window = System.Windows.Window;

namespace MultiQuest_Management
{
    public partial class MainWindow
    {
        private Window _fleetReport;
        private readonly SemaphoreSlim _launchReads =
            new(4, 4);

        private sealed record LaunchReceipt(
            Device Device,
            string Id,
            string Host,
            int Port,
            long Epoch,
            string Package,
            string OperationId,
            string RequestId = null,
            string Command = null);

        private FleetLaunchState ReadReceipt(
            AgentOperationInfo operation,
            LaunchReceipt receipt)
        {
            return receipt.RequestId != null
                ? FleetLaunchPolicy.ReadLesson(
                    operation,
                    receipt.OperationId,
                    receipt.Package,
                    receipt.RequestId,
                    receipt.Command)
                : FleetLaunchPolicy.Read(
                    operation,
                    receipt.OperationId,
                    receipt.Package,
                    SupportsAppStateVerification(
                        receipt.Package));
        }

        private bool IsCurrentReceipt(
            LaunchReceipt receipt)
        {
            Device device =
                receipt.Device;
            return !_isShuttingDown &&
                !device.HasIdentityNotice &&
                Interlocked.Read(
                    ref device.AppCommandEpoch) ==
                    receipt.Epoch &&
                AgentIdentity.IsValidDeviceId(
                    receipt.Id) &&
                string.Equals(
                    device.AgentDeviceId,
                    receipt.Id,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    device.AgentHost,
                    receipt.Host,
                    StringComparison.OrdinalIgnoreCase) &&
                (
                    device.AgentStatusPort > 0
                        ? device.AgentStatusPort
                        : 18080
                ) == receipt.Port &&
                Devices.Any(item =>
                    ReferenceEquals(
                        item,
                        device)) &&
                Devices.Count(item =>
                    string.Equals(
                        item.AgentDeviceId,
                        receipt.Id,
                        StringComparison
                            .OrdinalIgnoreCase)) == 1;
        }

        private sealed class LaunchRow
        {
            public LaunchReceipt Receipt
            {
                get;
                set;
            }

            public FleetLaunchState State
            {
                get;
                set;
            }

            public bool Used
            {
                get;
                set;
            }

            public bool Lesson
            {
                get;
                init;
            }

            public Stopwatch Age
            {
                get;
            } = Stopwatch.StartNew();

            public UI.TextBlock Label
            {
                get;
            } = new()
            {
                VerticalAlignment =
                    VerticalAlignment.Center,
                TextWrapping =
                    TextWrapping.Wrap
            };

            public UI.Button Retry
            {
                get;
            } = new()
            {
                Content = "다시 시도",
                Width = 92,
                MinHeight = 32,
                Visibility =
                    Visibility.Collapsed
            };
        }

        private void ShowFleetLaunchReport(
            DeviceAppLaunchResult[] results,
            string title,
            bool lessons = false)
        {
            _fleetReport?.Close();

            var lifetime =
                new CancellationTokenSource();
            CancellationToken token =
                lifetime.Token;
            var list =
                new UI.StackPanel();
            var root =
                new UI.DockPanel
                {
                    Margin =
                        new Thickness(18)
                };
            var heading =
                new UI.TextBlock
                {
                    Text =
                        (
                            lessons
                                ? "단원 요청 결과   ·   "
                                : "앱 실행 요청 결과   ·   "
                        ) +
                        results.Length +
                        "대",
                    FontWeight =
                        FontWeights.SemiBold,
                    FontSize = 18,
                    Margin =
                        new Thickness(
                            0,
                            0,
                            0,
                            8)
                };
            UI.DockPanel.SetDock(
                heading,
                UI.Dock.Top);
            root.Children.Add(heading);

            var hint =
                new UI.TextBlock
                {
                    Text =
                        lessons
                            ? "앱의 단원 적용 응답입니다. 실제 화면은 헤드셋에서 확인하세요. 거절된 요청만 한 번 다시 보낼 수 있습니다."
                            : "전달된 앱의 실제 화면은 헤드셋에서 확인하세요.\n다시 시도는 요청이 전송되지 않은 기기에서 한 번만 가능합니다.",
                    TextWrapping =
                        TextWrapping.Wrap,
                    Margin =
                        new Thickness(
                            0,
                            0,
                            0,
                            12)
                };
            UI.DockPanel.SetDock(
                hint,
                UI.Dock.Top);
            root.Children.Add(hint);

            var close =
                new UI.Button
                {
                    Content = "닫기",
                    Width = 84,
                    Height = 32,
                    Margin =
                        new Thickness(
                            0,
                            12,
                            0,
                            0),
                    HorizontalAlignment =
                        System.Windows
                            .HorizontalAlignment
                            .Right
                };
            UI.DockPanel.SetDock(
                close,
                UI.Dock.Bottom);
            root.Children.Add(close);
            root.Children.Add(
                new UI.ScrollViewer
                {
                    Content = list,
                    VerticalScrollBarVisibility =
                        UI.ScrollBarVisibility.Auto
                });

            var window =
                new Window
                {
                    Owner = this,
                    Title = title,
                    Content = root,
                    ShowInTaskbar = false,
                    Width = 510,
                    MinWidth = 430,
                    MinHeight = 255,
                    Height =
                        Math.Min(
                            620,
                            220 +
                                48 *
                                    results.Length),
                    WindowStartupLocation =
                        WindowStartupLocation
                            .CenterOwner
                };
            _fleetReport = window;

            var rows =
                new List<LaunchRow>();
            var expiry =
                new DispatcherTimer
                {
                    Interval =
                        TimeSpan.FromSeconds(1)
                };
            var reportAge =
                Stopwatch.StartNew();
            expiry.Tick +=
                (_, _) =>
                {
                    foreach (
                        LaunchRow row
                            in rows)
                    {
                        if (
                            row.Receipt
                                is not
                                { } receipt)
                        {
                            continue;
                        }

                        if (!IsCurrentReceipt(
                                receipt))
                        {
                            RenderLaunchRow(
                                row,
                                FleetLaunchState
                                    .Superseded);
                            row.Receipt = null;
                        }
                        else if (
                            row.State ==
                                FleetLaunchState
                                    .Unsent &&
                            row.Age.Elapsed >=
                                TimeSpan
                                    .FromMinutes(1))
                        {
                            RenderLaunchRow(
                                row,
                                FleetLaunchState
                                    .Unconfirmed);
                        }
                    }

                    int waiting =
                        rows.Count(
                            row =>
                                row.State ==
                                    FleetLaunchState
                                        .Pending);
                    int sent =
                        rows.Count(
                            row =>
                                row.State ==
                                    FleetLaunchState
                                        .Active ||
                                row.State ==
                                    FleetLaunchState
                                        .Dispatched);
                    int check =
                        rows.Count -
                        waiting -
                        sent;
                    string summary =
                        lessons
                            ? $"적용 응답 {rows.Count(row => row.State == FleetLaunchState.Active)}대  ·  수신만 {rows.Count(row => row.State == FleetLaunchState.Dispatched)}대  ·  확인 중 {waiting}대  ·  확인 필요 {check}대"
                            : $"전달 {sent}대  ·  확인 중 {waiting}대  ·  확인 필요 {check}대";
                    if (heading.Text != summary)
                    {
                        heading.Text = summary;
                    }

                    if (
                        reportAge.Elapsed >=
                            TimeSpan
                                .FromSeconds(110))
                    {
                        expiry.Stop();
                    }
                };

            close.Click +=
                (_, _) =>
                    window.Close();
            window.Closed +=
                (_, _) =>
                {
                    expiry.Stop();
                    lifetime.Cancel();
                    lifetime.Dispose();
                    if (
                        ReferenceEquals(
                            _fleetReport,
                            window))
                    {
                        _fleetReport = null;
                    }
                };

            foreach (
                DeviceAppLaunchResult result
                    in results)
            {
                var row =
                    new LaunchRow
                    {
                        Receipt =
                            result.Receipt,
                        Lesson =
                            lessons
                    };
                if (lessons)
                {
                    row.Retry.Content =
                        "단원 재전송";
                }
                rows.Add(row);
                var panel =
                    new UI.DockPanel
                    {
                        MinHeight = 46
                    };
                string deviceName =
                    result.Device?.Name ??
                    "";
                bool ambiguous =
                    string.IsNullOrWhiteSpace(
                        deviceName) ||
                    results.Count(
                        item =>
                            item.Device?.Name ==
                                deviceName) >
                        1;
                string identifier =
                    result.Receipt?.Id ??
                    "";
                if (ambiguous)
                {
                    string suffix =
                        identifier.Length >= 6
                            ? identifier[^6..]
                            : rows.Count
                                .ToString();
                    deviceName =
                        (
                            string.IsNullOrWhiteSpace(
                                deviceName)
                                ? "기기"
                                : deviceName
                        ) +
                        $" ({suffix})";
                }

                var name =
                    new UI.TextBlock
                    {
                        Text = deviceName,
                        Width = 144,
                        TextWrapping =
                            TextWrapping.Wrap,
                        VerticalAlignment =
                            VerticalAlignment
                                .Center
                    };
                UI.DockPanel.SetDock(
                    name,
                    UI.Dock.Left);
                UI.DockPanel.SetDock(
                    row.Retry,
                    UI.Dock.Right);
                panel.Children.Add(name);
                panel.Children.Add(
                    row.Retry);
                panel.Children.Add(
                    row.Label);
                list.Children.Add(panel);

                row.Retry.Click +=
                    async (_, _) =>
                        await RetryLaunchRowAsync(
                            row,
                            token);
                RenderLaunchRow(
                    row,
                    row.Receipt != null
                        ? FleetLaunchState.Pending
                        : result.Success ||
                            AppDispatchPolicy
                                .IsUnconfirmed(
                                    result.State)
                            ? FleetLaunchState
                                .Unconfirmed
                            : FleetLaunchState
                                .Rejected);
            }

            window.Show();
            if (token.IsCancellationRequested)
            {
                return;
            }

            expiry.Start();
            foreach (LaunchRow row in rows)
            {
                if (row.Receipt != null)
                {
                    _ =
                        ObserveLaunchRowAsync(
                            row,
                            token);
                }
            }
        }

        private static void RenderLaunchRow(
            LaunchRow row,
            FleetLaunchState state)
        {
            row.State = state;
            row.Retry.Visibility =
                FleetLaunchPolicy.CanRetry(
                    state,
                    true,
                    row.Used,
                    row.Age.Elapsed)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            if (row.Lesson)
            {
                row.Label.Text =
                    state switch
                    {
                        FleetLaunchState.Pending =>
                            "단원 응답 확인 중",
                        FleetLaunchState.Active =>
                            "앱에서 단원 적용 응답",
                        FleetLaunchState.Dispatched =>
                            "수신됨 · 적용 미확인",
                        FleetLaunchState.Unsent =>
                            "앱에서 요청 거절",
                        FleetLaunchState.Superseded =>
                            "기기 또는 요청 변경",
                        FleetLaunchState.Rejected =>
                            "요청 거절 · 기기 확인 필요",
                        _ =>
                            "단원 미확인 · 기기 확인 필요"
                    };
                return;
            }

            row.Label.Text =
                state switch
                {
                    FleetLaunchState.Pending =>
                        "요청 접수 · 확인 중",
                    FleetLaunchState.Active =>
                        "앱 활성 응답 확인",
                    FleetLaunchState.Dispatched =>
                        "전달됨 · 화면 확인 필요",
                    FleetLaunchState.Unsent =>
                        "실행 요청 미전송",
                    FleetLaunchState.Superseded =>
                        "기기 또는 요청 변경",
                    FleetLaunchState.Rejected =>
                        "요청 거절 · 앱 설치와 연결 확인",
                    _ =>
                        "응답 미확인 · 기기 확인 필요"
                };
        }

        private async Task ObserveLaunchRowAsync(
            LaunchRow row,
            CancellationToken token)
        {
            if (
                row.Receipt
                    is not { } receipt)
            {
                return;
            }

            try
            {
                bool supportsAck =
                    row.Lesson ||
                    SupportsAppStateVerification(
                        receipt.Package);
                using var limit =
                    CancellationTokenSource
                        .CreateLinkedTokenSource(
                            token);
                limit.CancelAfter(
                    TimeSpan.FromSeconds(
                        supportsAck
                            ? 43
                            : 16));
                int attempts =
                    supportsAck
                        ? 11
                        : 6;
                for (
                    int attempt = 0;
                    attempt < attempts;
                    attempt++)
                {
                    await Task.Delay(
                        attempt == 0
                            ? 500
                            : supportsAck
                                ? 3750
                                : 2100,
                        limit.Token);
                    await _launchReads
                        .WaitAsync(
                            limit.Token);
                    AgentOperationInfo op;
                    try
                    {
                        if (
                            row.Receipt !=
                                receipt ||
                            !IsCurrentReceipt(
                                receipt))
                        {
                            return;
                        }

                        op =
                            await AgentApi
                                .GetOperationAsync(
                                    receipt.Host,
                                    receipt.Port,
                                    receipt.OperationId,
                                    TimeSpan.FromSeconds(
                                        2),
                                    limit.Token);
                    }
                    finally
                    {
                        _launchReads
                            .Release();
                    }

                    limit.Token
                        .ThrowIfCancellationRequested();
                    if (
                        row.Receipt !=
                            receipt ||
                        !IsCurrentReceipt(
                            receipt))
                    {
                        return;
                    }

                    FleetLaunchState state =
                        ReadReceipt(
                            op,
                            receipt);
                    if (
                        state ==
                            FleetLaunchState.Pending)
                    {
                        continue;
                    }

                    RenderLaunchRow(
                        row,
                        state);
                    if (
                        row.Lesson &&
                        state ==
                            FleetLaunchState
                                .Dispatched)
                    {
                        continue;
                    }
                    return;
                }
            }
            catch (
                OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[FleetLaunch] {ex}");
            }

            if (
                !token.IsCancellationRequested &&
                row.Receipt == receipt &&
                row.State !=
                    FleetLaunchState.Dispatched)
            {
                RenderLaunchRow(
                    row,
                    FleetLaunchState
                        .Unconfirmed);
            }
        }

        private async Task RetryLaunchRowAsync(
            LaunchRow row,
            CancellationToken token)
        {
            if (
                token.IsCancellationRequested ||
                row.Used ||
                row.Receipt
                    is not { } receipt)
            {
                return;
            }

            if (
                _isFleetLaunchRunning ||
                !FleetLaunchPolicy.CanRetry(
                    row.State,
                    IsCurrentReceipt(
                        receipt),
                    row.Used,
                    row.Age.Elapsed))
            {
                RenderLaunchRow(
                    row,
                    FleetLaunchState
                        .Superseded);
                return;
            }

            row.Used = true;
            row.Retry.Visibility =
                Visibility.Collapsed;
            row.Label.Text =
                "다시 확인 중";

            try
            {
                using var limit =
                    CancellationTokenSource
                        .CreateLinkedTokenSource(
                            token);
                limit.CancelAfter(
                    TimeSpan.FromSeconds(8));
                AgentOperationInfo previous =
                    await AgentApi
                        .GetOperationAsync(
                            receipt.Host,
                            receipt.Port,
                            receipt.OperationId,
                            TimeSpan.FromSeconds(2),
                            limit.Token);
                limit.Token
                    .ThrowIfCancellationRequested();
                if (
                    _isFleetLaunchRunning ||
                    row.Receipt !=
                        receipt ||
                    !IsCurrentReceipt(
                        receipt) ||
                    row.Age.Elapsed >=
                        TimeSpan
                            .FromMinutes(1) ||
                    ReadReceipt(
                        previous,
                        receipt) !=
                        FleetLaunchState
                            .Unsent ||
                    Interlocked.CompareExchange(
                        ref receipt.Device
                            .AppCommandEpoch,
                        receipt.Epoch + 1,
                        receipt.Epoch) !=
                        receipt.Epoch)
                {
                    RenderLaunchRow(
                        row,
                        FleetLaunchState
                            .Superseded);
                    return;
                }

                var sending =
                    receipt with
                    {
                        Epoch =
                            receipt.Epoch + 1
                    };
                row.Receipt = sending;
                row.Label.Text =
                    row.Lesson
                        ? "단원 전송 중"
                        : "실행 요청 중";

                AgentCommandReply reply =
                    sending.RequestId != null
                        ? await AgentApi
                            .RetryRejectedLessonAsync(
                                sending.Host,
                                sending.Port,
                                sending.Id,
                                sending.Package,
                                sending.OperationId,
                                sending.RequestId,
                                sending.Command,
                                limit.Token)
                        : await AgentApi
                            .RetryFailedLaunchAsync(
                                sending.Host,
                                sending.Port,
                                sending.Id,
                                sending.Package,
                                sending.OperationId,
                                limit.Token);
                limit.Token
                    .ThrowIfCancellationRequested();
                if (
                    row.Receipt !=
                        sending ||
                    !IsCurrentReceipt(
                        sending))
                {
                    return;
                }

                if (
                    !FleetLaunchPolicy
                        .IsCompatibleRetryReply(
                            reply,
                            sending.OperationId,
                            sending.Package))
                {
                    RenderLaunchRow(
                        row,
                        reply.Error is
                                "stale_launch_retry" or
                                "stale_lesson_retry"
                            ? FleetLaunchState
                                .Superseded
                            : FleetLaunchState
                                .Unconfirmed);
                    return;
                }

                row.Receipt =
                    sending with
                    {
                        OperationId =
                            reply.OperationId ?? string.Empty
                    };
                RenderLaunchRow(
                    row,
                    FleetLaunchState.Pending);
                await ObserveLaunchRowAsync(
                    row,
                    token);
                return;
            }
            catch (
                OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[FleetLaunchRetry] {ex}");
            }

            if (
                !token.IsCancellationRequested &&
                row.Receipt != null)
            {
                RenderLaunchRow(
                    row,
                    FleetLaunchState
                        .Unconfirmed);
            }
        }
    }
}
