using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management
{
    internal static class StartupProfileProbe
    {
        internal sealed record Result(
            RtspOperationProfile Profile,
            double? CpuPercent,
            string Hint)
        {
            internal double? SpareMbps { get; init; }
            internal bool MultipleLinks { get; init; }
        }

        internal static Result Fallback => new(
            Environment.ProcessorCount <= 4
                ? RtspOperationProfile.Stability
                : RtspOperationProfile.Balanced,
            null,
            "초기 측정 미완료 · 보수적 기본값 적용");

        // Called on a worker thread: counter/adapter initialization must not block WPF.
        internal static async Task<Result> MeasureAsync(CancellationToken cancellationToken)
        {
            PerformanceCounter? cpuCounter = null;
            NetworkInterface? adapter = null;
            long receivedBefore = 0;
            long sentBefore = 0;
            long linkSpeed = 0;
            int adapterCount = 0;
            bool networkAvailable = false;
            var stopwatch = new Stopwatch();

            try
            {
                try
                {
                    cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                    cpuCounter.NextValue();
                }
                catch
                {
                    cpuCounter?.Dispose();
                    cpuCounter = null;
                }

                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    HashSet<string> eligibleAddresses =
                        AgentNetworkCandidateBuilder
                            .SnapshotActiveAdapters()
                            .Where(adapter =>
                                !string.IsNullOrWhiteSpace(
                                    adapter.IPv4Address))
                            .Select(adapter => adapter.IPv4Address!)
                            .ToHashSet(
                                StringComparer.OrdinalIgnoreCase);
                    var adapters = NetworkInterface.GetAllNetworkInterfaces()
                        .Where(nic => nic.OperationalStatus == OperationalStatus.Up &&
                            (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                             nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) &&
                            nic.GetIPProperties().UnicastAddresses.Any(
                                address =>
                                    address.Address.AddressFamily ==
                                        AddressFamily.InterNetwork &&
                                    eligibleAddresses.Contains(
                                        address.Address.ToString())))
                        .OrderBy(nic => nic.Speed)
                        .ToArray();

                    adapterCount = adapters.Length;
                    // Before discovery the Quest route is unknown; do not assume the fastest adapter.
                    adapter = adapters.FirstOrDefault();
                    if (adapter != null && adapter.Speed > 0)
                    {
                        linkSpeed = adapter.Speed;
                        var statistics = adapter.GetIPv4Statistics();
                        receivedBefore = statistics.BytesReceived;
                        sentBefore = statistics.BytesSent;
                        stopwatch.Start();
                        networkAvailable = true;
                    }
                }
                catch
                {
                    networkAvailable = false;
                }

                await Task.Delay(1_200, cancellationToken).ConfigureAwait(false);
                double? cpuPercent = null;
                try
                {
                    float value = cpuCounter?.NextValue() ?? float.NaN;
                    if (float.IsFinite(value))
                        cpuPercent = Math.Clamp(value, 0f, 100f);
                }
                catch { }

                double receivedMbps = 0;
                double utilizationPercent = 0;
                try
                {
                    if (networkAvailable && adapter != null)
                    {
                        var statistics = adapter.GetIPv4Statistics();
                        stopwatch.Stop();
                        long received = statistics.BytesReceived - receivedBefore;
                        long sent = statistics.BytesSent - sentBefore;
                        if (received < 0 || sent < 0 ||
                            adapter.OperationalStatus != OperationalStatus.Up || adapter.Speed != linkSpeed)
                        {
                            networkAvailable = false;
                        }
                        else
                        {
                            double seconds = Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
                            receivedMbps = received * 8d / seconds / 1_000_000d;
                            utilizationPercent = Math.Max(received, sent) * 8d / seconds / linkSpeed * 100d;
                        }
                    }
                }
                catch
                {
                    networkAvailable = false;
                }

                cancellationToken.ThrowIfCancellationRequested();
                int processors = Environment.ProcessorCount;
                double linkMbps = linkSpeed / 1_000_000d;
                var profile = RtspOperationProfile.Balanced;

                if (processors <= 4 || cpuPercent >= 65 || !networkAvailable ||
                    linkMbps < 100 || utilizationPercent >= 70)
                {
                    profile = RtspOperationProfile.Stability;
                }
                else if (processors >= 8 && cpuPercent.HasValue && cpuPercent.Value <= 35 &&
                    adapterCount == 1 && adapter?.NetworkInterfaceType == NetworkInterfaceType.Ethernet &&
                    linkMbps >= 1_000 && utilizationPercent < 25)
                {
                    profile = RtspOperationProfile.Quality;
                }

                string cpuHint = cpuPercent.HasValue ? $"CPU {cpuPercent.Value:F0}%" : "CPU 측정 불가";
                string networkHint = networkAvailable
                    ? $"링크 {linkMbps:F0}Mbps · 수신 {receivedMbps:F1}Mbps"
                    : "네트워크 측정 불가";
                return new Result(profile, cpuPercent,
                    $"초기 추정 · 논리 CPU {processors}개 · {cpuHint}\n{networkHint}")
                {
                    MultipleLinks = adapterCount > 1,
                    SpareMbps = networkAvailable && adapter != null && linkMbps > 0
                        ? Math.Max(0, linkMbps * ((adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                            ? 0.65 : 0.30) - utilizationPercent / 100)) : null
                };
            }
            finally
            {
                cpuCounter?.Dispose();
            }
        }
    }
}
