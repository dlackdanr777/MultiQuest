using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Zeroconf;

namespace MultiQuest_Management;

internal readonly record struct AgentMdnsEndpoint(
    string Host,
    int Port);

internal readonly record struct AgentMdnsObservation(
    bool Cancelled,
    int EndpointCount,
    long ElapsedMilliseconds,
    string? Failure);

internal sealed class AgentDiscoveryEnvironment
{
    private const string Service = "_multiquest-agent._tcp.local.";
    private int _httpHandlerCreations;
    private int _mdnsResolverCalls;
    private int _adapterSnapshotCalls;

    internal static AgentDiscoveryEnvironment Default { get; } =
        new(
            CreateHttpHandler,
            ResolveMdnsAsync,
            AgentNetworkCandidateBuilder.SnapshotActiveAdapters);

    internal AgentDiscoveryEnvironment(
        Func<int?, HttpMessageHandler> httpHandlerFactory,
        Func<TimeSpan, CancellationToken,
            Task<IReadOnlyList<AgentMdnsEndpoint>>> mdnsResolver,
        Func<IReadOnlyList<AgentNetworkAdapterSnapshot>> adapterSnapshot,
        IReadOnlyList<RegisteredAgentTarget>? initialManualTargets = null,
        Action<AgentMdnsObservation>? mdnsObserver = null)
    {
        ArgumentNullException.ThrowIfNull(httpHandlerFactory);
        ArgumentNullException.ThrowIfNull(mdnsResolver);
        ArgumentNullException.ThrowIfNull(adapterSnapshot);
        HttpHandlerFactory = timeout =>
        {
            Interlocked.Increment(ref _httpHandlerCreations);
            return httpHandlerFactory(timeout);
        };
        MdnsResolver = (duration, token) =>
        {
            Interlocked.Increment(ref _mdnsResolverCalls);
            return mdnsResolver(duration, token);
        };
        AdapterSnapshot = () =>
        {
            Interlocked.Increment(ref _adapterSnapshotCalls);
            return adapterSnapshot();
        };
        InitialManualTargets = initialManualTargets;
        MdnsObserver = mdnsObserver;
    }

    internal Func<int?, HttpMessageHandler> HttpHandlerFactory { get; }
    internal Func<TimeSpan, CancellationToken,
        Task<IReadOnlyList<AgentMdnsEndpoint>>> MdnsResolver { get; }
    internal Func<IReadOnlyList<AgentNetworkAdapterSnapshot>>
        AdapterSnapshot { get; }
    internal IReadOnlyList<RegisteredAgentTarget>?
        InitialManualTargets { get; }
    internal Action<AgentMdnsObservation>? MdnsObserver { get; }
    internal int HttpHandlerCreations =>
        Volatile.Read(ref _httpHandlerCreations);
    internal int MdnsResolverCalls =>
        Volatile.Read(ref _mdnsResolverCalls);
    internal int AdapterSnapshotCalls =>
        Volatile.Read(ref _adapterSnapshotCalls);

    private static HttpMessageHandler CreateHttpHandler(
        int? connectTimeoutMs)
    {
        var handler = new SocketsHttpHandler();
        if (connectTimeoutMs.HasValue)
        {
            handler.ConnectTimeout =
                TimeSpan.FromMilliseconds(connectTimeoutMs.Value);
        }

        return handler;
    }

    private static async Task<IReadOnlyList<AgentMdnsEndpoint>>
        ResolveMdnsAsync(
            TimeSpan scanTime,
            CancellationToken cancellationToken)
    {
        IReadOnlyList<IZeroconfHost> responses =
            await ZeroconfResolver.ResolveAsync(
                Service,
                scanTime,
                cancellationToken: cancellationToken);
        return responses
            .SelectMany(response =>
            {
                var service = response.Services.Values
                    .FirstOrDefault(record => record.Port > 0);
                string? host = response.IPAddresses?
                    .FirstOrDefault(ip =>
                        System.Net.IPAddress.TryParse(
                            ip,
                            out System.Net.IPAddress? address) &&
                        address != null &&
                        address.AddressFamily ==
                            System.Net.Sockets.AddressFamily.InterNetwork);
                return service == null || string.IsNullOrWhiteSpace(host)
                    ? Array.Empty<AgentMdnsEndpoint>()
                    : new[] { new AgentMdnsEndpoint(host, service.Port) };
            })
            .ToArray();
    }
}
