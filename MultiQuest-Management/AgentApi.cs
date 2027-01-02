using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management
{
    public sealed class AgentCommandReply
    {
        public bool Ok { get; set; }
        public bool Accepted { get; set; }
        public bool Completed { get; set; }
        public bool Retryable { get; set; }
        public bool Ignored { get; set; }
        public bool ActivityShown { get; set; }
        public bool AlreadyRunning { get; set; }
        public bool AlreadyInProgress { get; set; }
        public bool KeepAliveEnabled { get; set; }

        public int RetryAfterMs { get; set; }
        public int StreamGeneration { get; set; }

        public string? OperationId { get; set; }
        public string? State { get; set; }
        public string? Error { get; set; }
        public string? Message { get; set; }
        public string? Reason { get; set; }
        public string? PackageName { get; set; }

        public HttpStatusCode? StatusCode { get; set; }
        public bool TimedOut { get; set; }
        public string? RawResponse { get; set; }

        public bool IsAcceptedSuccess =>
            Ok &&
            !Ignored &&
            (Accepted || Completed);

        /// <summary>
        /// ø‰√ª¿Ã Agentø° µµ¬¯«ﬂ¿ª ∞°¥…º∫¿∫ ¿÷¡ˆ∏∏ ¿¿¥‰ »Æ¿Œ¿Ã ∫“∞°¥…«— ªÛ≈¬¿‘¥œ¥Ÿ.
        /// timeout∞˙ ¿œπ›¿˚¿Œ network_error¥¬ »Æ¡§ Ω«∆–∑Œ ¥‹¡§«œ¡ˆ æ Ω¿¥œ¥Ÿ.
        /// </summary>
        public bool IsDeliveryUncertain =>
            !IsAcceptedSuccess &&
            (
                TimedOut ||
                string.Equals(
                    Error,
                    "timeout",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    Error,
                    "network_error",
                    StringComparison.OrdinalIgnoreCase)
            );

        /// <summary>
        /// Agent¿« ∏ÌΩ√¿˚ ∞≈∫Œ, ¿ﬂ∏¯µ» ø‰√ª, ¿Ø»ø«œ¡ˆ æ ¿∫ ¿¿¥‰ µÓ
        /// ¡¢ºˆ Ω«∆–∑Œ »Æ¡§«“ ºˆ ¿÷¥¬ ªÛ≈¬¿‘¥œ¥Ÿ.
        /// </summary>
        public bool IsExplicitFailure =>
            !IsAcceptedSuccess &&
            !IsDeliveryUncertain;
    }

    public sealed class AgentOperationEnvelope
    {
        public bool Ok { get; set; }
        public AgentOperationInfo? Operation { get; set; }
    }

    public sealed class AgentOperationInfo
    {
        public bool Exists { get; set; }
        public bool Accepted { get; set; }
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public bool Cancelled { get; set; }
        public bool Retryable { get; set; }

        public string? OperationId { get; set; }
        public string? Type { get; set; }
        public string? Target { get; set; }
        public string? Reason { get; set; }
        public string? State { get; set; }
        public string? Message { get; set; }

        public long AcceptedAtMs { get; set; }
        public long UpdatedAtMs { get; set; }
        public long CompletedAtMs { get; set; }

        public JsonElement Details { get; set; }

        public bool IsTerminal =>
            Completed ||
            Failed ||
            Cancelled ||
            string.Equals(State, "COMPLETED", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(State, "FAILED", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(State, "CANCELLED", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Quest Agent HTTP API ≈¨∂Û¿Ãæ∆Æ¿‘¥œ¥Ÿ.
    ///
    /// «ŸΩ… ø¯ƒ¢:
    /// - «œ≥™¿« HttpClient/ø¨∞· «Æ¿ª ¿ÁªÁøÎ«’¥œ¥Ÿ.
    /// - ø‰√ª∫∞ ≈∏¿”æ∆øÙ∞˙ CancellationToken¿ª ªÁøÎ«’¥œ¥Ÿ.
    /// - HTTP 2xx∏∏¿∏∑Œ º∫∞¯ √≥∏Æ«œ¡ˆ æ ∞Ì JSON¿« ok/accepted/completed∏¶ »Æ¿Œ«’¥œ¥Ÿ.
    /// - Activity/MediaProjection ∏Ì∑…¿∫ operationId∑Œ Ω«¡¶ øœ∑·∏¶ »Æ¿Œ«“ ºˆ ¿÷Ω¿¥œ¥Ÿ.
    /// </summary>
    public static class AgentApi
    {
        private const int DefaultPort = 18080;

        private static readonly TimeSpan StatusTimeout =
            TimeSpan.FromSeconds(5);
        private static readonly TimeSpan FastStatusTimeout =
            TimeSpan.FromSeconds(2);
        private static readonly TimeSpan CommandTimeout =
            TimeSpan.FromSeconds(7);

        // ¿¸√º Ω««‡ 5√  ∏µÂø°º≠ ∞¢ »ƒ∫∏ ∆–≈∞¡ˆ ø‰√ªø° ªÁøÎ«œ¥¬ ¡¶«— Ω√∞£¿‘¥œ¥Ÿ.
        // »ƒ∫∏∞° 2∞≥ø©µµ æ‡ 3.4√  æ»ø° ¡¢ºˆ ø©∫Œ∏¶ ∆«¡§«“ ºˆ ¿÷Ω¿¥œ¥Ÿ.
        private static readonly TimeSpan FastLaunchCommandTimeout =
            TimeSpan.FromMilliseconds(2_300);
        private static readonly TimeSpan StopAllTimeout =
            TimeSpan.FromSeconds(8);
        private static readonly TimeSpan FastStopAllTimeout =
            TimeSpan.FromMilliseconds(2_500);

        /*
         * 6~16¥Î µøΩ√ ¿¸º€ »Ø∞Êø°º≠¥¬ 1.5√ ∞° ≥ π´ ∞¯∞›¿˚¿ÃæÓº≠
         * Agent∞° ¡§ªÛ¿ÃæÓµµ WPF∞° ∏’¿˙ √Îº“«œ¥¬ ∞ÊøÏ∞° ¿÷æ˙Ω¿¥œ¥Ÿ.
         *
         * µø¿œ requestId ¿Á¿¸º€¿∫ Agentø°º≠ ¡ﬂ∫π operation¿∏∑Œ «’√ƒ¡ˆπ«∑Œ
         * HTTP »Æ¿Œ ø‰√ª¿ª «— π¯ ¥ı Ω√µµ«ÿµµ ƒ‹≈Ÿ√˜ ∏Ì∑…¿Ã ¡ﬂ∫π ¿˚øÎµ«¡ˆ æ Ω¿¥œ¥Ÿ.
         */
        private static readonly TimeSpan AppCommandHttpTimeout =
            TimeSpan.FromMilliseconds(2_300);

        private const int AppCommandHttpAttemptCount = 2;
        private const int AppCommandHttpRetryDelayMs = 180;

#if NET5_0_OR_GREATER
        private static readonly HttpMessageHandler Handler =
            new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromMilliseconds(1_500),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                MaxConnectionsPerServer = 32,
                AutomaticDecompression =
                    DecompressionMethods.GZip |
                    DecompressionMethods.Deflate
            };
#else
        private static readonly HttpMessageHandler Handler =
            new HttpClientHandler
            {
                AutomaticDecompression =
                    DecompressionMethods.GZip |
                    DecompressionMethods.Deflate
            };
#endif

        private static readonly HttpClient Http =
            new HttpClient(Handler)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };

        private static readonly JsonSerializerOptions JsonOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

#if !NET5_0_OR_GREATER
        static AgentApi()
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(
                ServicePointManager.DefaultConnectionLimit,
                64);
        }
#endif

        public static async Task<QuestAgentInfo?> GetStatusAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            bool managerConnectionEvidence = false)
        {
            AgentStatusResult result = await GetStatusDetailedAsync(
                host,
                port,
                StatusTimeout,
                writeLog: true,
                expectedDeviceId: null,
                cancellationToken,
                managerConnectionEvidence);
            if (result.FailureKind ==
                    AgentStatusFailureKind.RequestCancelled &&
                cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return result.Status;
        }

        public static async Task<QuestAgentInfo?> GetStatusFastAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            bool managerConnectionEvidence = false)
        {
            AgentStatusResult result = await GetStatusDetailedAsync(
                host,
                port,
                FastStatusTimeout,
                writeLog: false,
                expectedDeviceId: null,
                cancellationToken,
                managerConnectionEvidence);
            if (result.FailureKind ==
                    AgentStatusFailureKind.RequestCancelled &&
                cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return result.Status;
        }

        public static Task<AgentStatusResult> GetStatusDetailedAsync(
            string host,
            int port = DefaultPort,
            TimeSpan? timeout = null,
            string? expectedDeviceId = null,
            CancellationToken cancellationToken = default,
            bool managerConnectionEvidence = false) =>
            GetStatusDetailedAsync(
                host,
                port,
                timeout ?? StatusTimeout,
                writeLog: true,
                expectedDeviceId,
                cancellationToken,
                managerConnectionEvidence);

        private static async Task<AgentStatusResult> GetStatusDetailedAsync(
            string host,
            int port,
            TimeSpan timeout,
            bool writeLog,
            string? expectedDeviceId,
            CancellationToken cancellationToken,
            bool managerConnectionEvidence = false)
        {
            var startedAt = DateTimeOffset.UtcNow;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            AgentStatusRequestStage stage =
                AgentStatusRequestStage.Connecting;

            if (!TryBuildUri(host, port, "/status", out Uri? uri))
            {
                return BuildStatusFailure(
                    AgentStatusFailureKind.InvalidEndpoint,
                    stage,
                    startedAt,
                    stopwatch,
                    expectedDeviceId,
                    "Ìò∏Ïä§Ìä∏ ÎòêÎäî Ìè¨Ìä∏Í∞Ä Ïú†Ìö®ÌïòÏßÄ ÏïäÏäµÎãàÎã§.");
            }

            using var timeoutCts =
                CreateTimeoutToken(cancellationToken, timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (managerConnectionEvidence)
            {
                request.Headers.TryAddWithoutValidation(
                    "X-MultiQuest-Manager",
                    "MultiQuest-1");
            }
            HttpResponseMessage? response = null;
            string? responseText = null;

            try
            {
                response = await Http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token).ConfigureAwait(false);
                stage = AgentStatusRequestStage.HeadersReceived;

                if (!response.IsSuccessStatusCode)
                {
                    stage = AgentStatusRequestStage.ReadingBody;
                    responseText = await response.Content
                        .ReadAsStringAsync(timeoutCts.Token)
                        .ConfigureAwait(false);
                    return BuildStatusFailure(
                        AgentStatusFailureKind.HttpStatusError,
                        stage,
                        startedAt,
                        stopwatch,
                        expectedDeviceId,
                        $"HTTP {(int)response.StatusCode}",
                        response.StatusCode,
                        responseText);
                }

                stage = AgentStatusRequestStage.ReadingBody;
                responseText = await response.Content
                    .ReadAsStringAsync(timeoutCts.Token)
                    .ConfigureAwait(false);

                stage = AgentStatusRequestStage.Parsing;
                using JsonDocument document =
                    JsonDocument.Parse(responseText);
                if (AgentIdentity.IsValidDeviceId(
                        expectedDeviceId) &&
                    (
                        document.RootElement.ValueKind !=
                            JsonValueKind.Object ||
                        !document.RootElement.TryGetProperty(
                            "deviceId",
                            out JsonElement identityElement) ||
                        identityElement.ValueKind !=
                            JsonValueKind.String ||
                        !AgentIdentity.IsValidDeviceId(
                            identityElement.GetString())
                    ))
                {
                    return new AgentStatusResult
                    {
                        FailureKind =
                            AgentStatusFailureKind
                                .DeviceIdentityUnavailable,
                        Stage = stage,
                        StatusCode = response.StatusCode,
                        ElapsedMilliseconds =
                            stopwatch.Elapsed.TotalMilliseconds,
                        StartedAtUtc = startedAt,
                        CompletedAtUtc = DateTimeOffset.UtcNow,
                        RawResponse = responseText,
                        ErrorMessage =
                            $"expected={expectedDeviceId} " +
                            "but observed deviceId is unavailable",
                        ExpectedDeviceId = expectedDeviceId
                    };
                }
                if (document.RootElement.ValueKind !=
                    JsonValueKind.Object ||
                    !HasRecognizableStatusShape(
                        document.RootElement))
                {
                    return BuildStatusFailure(
                        AgentStatusFailureKind.UnsupportedResponseFormat,
                        stage,
                        startedAt,
                        stopwatch,
                        expectedDeviceId,
                        "ÏßÄÏõêÌïòÎäî Agent ÏÉÅÌÉú ÌïÑÎìúÍ∞Ä ÏóÜÏäµÎãàÎã§.",
                        response.StatusCode,
                        responseText);
                }

                QuestAgentInfo? info = JsonSerializer.Deserialize<QuestAgentInfo>(
                    responseText,
                    JsonOptions);

                if (info == null)
                {
                    return BuildStatusFailure(
                        AgentStatusFailureKind.UnsupportedResponseFormat,
                        stage,
                        startedAt,
                        stopwatch,
                        expectedDeviceId,
                        "Agent ÏÉÅÌÉú Í∞ùÏ≤¥Î•º ÏùΩÏßÄ Î™ªÌñàÏäµÎãàÎã§.",
                        response.StatusCode,
                        responseText);
                }

                info.ReceivedAtUtc = DateTimeOffset.UtcNow;
                info.ReportedFields.UnionWith(
                    document.RootElement
                        .EnumerateObject()
                        .Select(property => property.Name));
                IntegrationTestRuntime.ApplyEndpointOverrides(
                    info,
                    host,
                    port);
                info.DeviceName =
                    string.IsNullOrWhiteSpace(info.DeviceName)
                        ? null
                        : info.DeviceName.Trim();

                if (AgentIdentity.IsValidDeviceId(expectedDeviceId) &&
                    !AgentIdentity.IsValidDeviceId(info.DeviceId))
                {
                    return new AgentStatusResult
                    {
                        Status = info,
                        FailureKind =
                            AgentStatusFailureKind
                                .DeviceIdentityUnavailable,
                        Stage = stage,
                        StatusCode = response.StatusCode,
                        ElapsedMilliseconds =
                            stopwatch.Elapsed.TotalMilliseconds,
                        StartedAtUtc = startedAt,
                        CompletedAtUtc = DateTimeOffset.UtcNow,
                        RawResponse = responseText,
                        ErrorMessage =
                            $"expected={expectedDeviceId} " +
                            "but observed deviceId is unavailable",
                        ExpectedDeviceId = expectedDeviceId,
                        ObservedDeviceId = info.DeviceId
                    };
                }

                if (AgentIdentity.IsValidDeviceId(expectedDeviceId) &&
                    !string.Equals(
                        expectedDeviceId,
                        info.DeviceId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return new AgentStatusResult
                    {
                        Status = info,
                        FailureKind =
                            AgentStatusFailureKind.DeviceIdentityMismatch,
                        Stage = stage,
                        StatusCode = response.StatusCode,
                        ElapsedMilliseconds =
                            stopwatch.Elapsed.TotalMilliseconds,
                        StartedAtUtc = startedAt,
                        CompletedAtUtc = DateTimeOffset.UtcNow,
                        RawResponse = responseText,
                        ErrorMessage =
                            $"expected={expectedDeviceId} " +
                            $"observed={info.DeviceId}",
                        ExpectedDeviceId = expectedDeviceId,
                        ObservedDeviceId = info.DeviceId
                    };
                }

                if (writeLog)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AgentApi] Status {host}:{NormalizePort(port)} " +
                        $"name='{info.DeviceName}' model='{info.Model}'");
                }

                stopwatch.Stop();
                return new AgentStatusResult
                {
                    Status = info,
                    FailureKind = AgentStatusFailureKind.None,
                    Stage = AgentStatusRequestStage.Completed,
                    StatusCode = response.StatusCode,
                    ElapsedMilliseconds =
                        stopwatch.Elapsed.TotalMilliseconds,
                    StartedAtUtc = startedAt,
                    CompletedAtUtc = DateTimeOffset.UtcNow,
                    RawResponse = responseText,
                    ExpectedDeviceId = expectedDeviceId,
                    ObservedDeviceId = info.DeviceId
                };
            }
            catch (JsonException ex)
            {
                return BuildStatusFailure(
                    AgentStatusFailureKind.InvalidJson,
                    stage,
                    startedAt,
                    stopwatch,
                    expectedDeviceId,
                    ex.Message,
                    response?.StatusCode,
                    responseText);
            }
            catch (OperationCanceledException ex)
            {
                AgentStatusFailureKind failure =
                    cancellationToken.IsCancellationRequested
                        ? AgentStatusFailureKind.RequestCancelled
                        : stage >= AgentStatusRequestStage.ReadingBody
                            ? AgentStatusFailureKind.ResponseBodyTimeout
                            : AgentStatusFailureKind.ConnectionTimeout;
                if (writeLog &&
                    failure != AgentStatusFailureKind.RequestCancelled)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AgentApi] Status {failure} " +
                        $"{host}:{NormalizePort(port)}");
                }
                return BuildStatusFailure(
                    failure,
                    stage,
                    startedAt,
                    stopwatch,
                    expectedDeviceId,
                    ex.Message,
                    response?.StatusCode,
                    responseText);
            }
            catch (HttpRequestException ex)
            {
                AgentStatusFailureKind failure =
                    ClassifyHttpRequestFailure(
                        ex,
                        stage);
                if (writeLog)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AgentApi] GetStatus failed: {failure}: {ex.Message}");
                }
                return BuildStatusFailure(
                    failure,
                    stage,
                    startedAt,
                    stopwatch,
                    expectedDeviceId,
                    ex.Message,
                    response?.StatusCode,
                    responseText);
            }
            catch (Exception ex)
            {
                if (writeLog)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[AgentApi] GetStatus failed: {ex.GetType().Name}: {ex.Message}");
                }
                return BuildStatusFailure(
                    stage >= AgentStatusRequestStage.HeadersReceived
                        ? AgentStatusFailureKind.ConnectionInterrupted
                        : AgentStatusFailureKind.Other,
                    stage,
                    startedAt,
                    stopwatch,
                    expectedDeviceId,
                    ex.Message,
                    response?.StatusCode,
                    responseText);
            }
            finally
            {
                response?.Dispose();
            }
        }

        private static AgentStatusResult BuildStatusFailure(
            AgentStatusFailureKind failure,
            AgentStatusRequestStage stage,
            DateTimeOffset startedAt,
            System.Diagnostics.Stopwatch stopwatch,
            string? expectedDeviceId,
            string error,
            HttpStatusCode? statusCode = null,
            string? rawResponse = null) =>
            new()
            {
                FailureKind = failure,
                Stage = stage,
                StatusCode = statusCode,
                ElapsedMilliseconds =
                    stopwatch.Elapsed.TotalMilliseconds,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                RawResponse = rawResponse,
                ExpectedDeviceId = expectedDeviceId,
                ErrorMessage = error
            };

        private static bool HasRecognizableStatusShape(
            JsonElement root) =>
            root.TryGetProperty("deviceId", out _) &&
            root.TryGetProperty("streamState", out _);

        public static AgentStatusFailureKind
            ClassifyHttpRequestFailure(
                HttpRequestException exception,
                AgentStatusRequestStage stage)
        {
            SocketException? socket =
                FindSocketException(exception);
            if (socket != null)
            {
                return socket.SocketErrorCode switch
                {
                    SocketError.ConnectionRefused =>
                        AgentStatusFailureKind.ConnectionRefused,
                    SocketError.TimedOut =>
                        stage >= AgentStatusRequestStage.HeadersReceived
                            ? AgentStatusFailureKind.ResponseBodyTimeout
                            : AgentStatusFailureKind.ConnectionTimeout,
                    SocketError.HostUnreachable or
                    SocketError.NetworkUnreachable or
                    SocketError.NetworkDown or
                    SocketError.NetworkReset =>
                        AgentStatusFailureKind.NetworkUnavailable,
                    SocketError.ConnectionReset or
                    SocketError.ConnectionAborted or
                    SocketError.Shutdown =>
                        AgentStatusFailureKind.ConnectionInterrupted,
                    _ when stage >= AgentStatusRequestStage.HeadersReceived =>
                        AgentStatusFailureKind.ConnectionInterrupted,
                    _ => AgentStatusFailureKind.Other
                };
            }

            return stage >= AgentStatusRequestStage.HeadersReceived
                ? AgentStatusFailureKind.ConnectionInterrupted
                : AgentStatusFailureKind.NetworkUnavailable;
        }

        private static SocketException? FindSocketException(
            Exception exception)
        {
            Exception? current = exception;
            while (current != null)
            {
                if (current is SocketException socketException)
                    return socketException;
                current = current.InnerException;
            }

            return null;
        }

        public static Task<AgentCommandReply> SetDeviceNameDetailedAsync(
            string host,
            int port,
            string deviceName,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            if (string.IsNullOrWhiteSpace(deviceName))
                return Task.FromResult(
                    InvalidRequest("deviceName is required"));

            return SendCommandAsync(
                host,
                port,
                "/command/setDeviceName",
                new
                {
                    deviceName = deviceName.Trim(),
                    explicitClear = false
                },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId);
        }

        public static async Task<bool> SetDeviceNameAsync(
            string host,
            int port,
            string deviceName,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await SetDeviceNameDetailedAsync(
                    host,
                    port,
                    deviceName,
                    cancellationToken,
                    expectedDeviceId)
                .ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static Task<AgentCommandReply> ClearDeviceNameDetailedAsync(
            string host,
            int port,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            return SendCommandAsync(
                host,
                port,
                "/command/setDeviceName",
                new
                {
                    deviceName = string.Empty,
                    explicitClear = true
                },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId);
        }

        public static async Task<bool> ClearDeviceNameAsync(
            string host,
            int port,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await ClearDeviceNameDetailedAsync(
                        host,
                        port,
                        cancellationToken,
                        expectedDeviceId)
                    .ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentCommandReply> LaunchAppDetailedAsync(
            string host,
            int port,
            string packageName,
            string activityName = "com.unity3d.player.UnityPlayerActivity",
            object? extras = null,
            bool forceRestart = false,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                return InvalidRequest("packageName is required");

            return await SendCommandAsync(
                host,
                port,
                "/command/launch",
                new
                {
                    packageName,
                    activityName,
                    forceRestart,
                    stopOthers = true,
                    stopRetryCount = 1,
                    stopRetryIntervalMs = 100,

                    // Quest Ω√Ω∫≈€ UI/Agent task ¡§∏Æ ∞Ê¿Ô¿ª ∏∑¥¬ ¬™¿∫ ¿¸∏È ∆˜ƒøΩ∫ æ»¡§»≠¿‘¥œ¥Ÿ.
                    focusGuard = true,

                    extras = extras ?? new { }
                },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);
        }

        /// <summary>
        /// 16¥Î ¿¸√º Ω««‡ ¿¸øÎ ∫¸∏• launch ø‰√ª¿‘¥œ¥Ÿ.
        ///
        /// Android Agentø°¥¬ fastDispatch=true∏¶ ¿¸¥ﬁ«œø© HTTP ¿¿¥‰¿ª
        /// Ω«¡¶ APP_STATE_ACTIVE øœ∑· ¿¸ø° ¡ÔΩ√ 202 Accepted∑Œ π›»Ø«œ∞‘ «’¥œ¥Ÿ.
        /// ¿Ã¿¸ StoryWing æ€ ¡æ∑· π›∫π∞˙ forceRestart∏¶ ª˝∑´«œø© ¡ˆø¨¿ª ¡Ÿ¿‘¥œ¥Ÿ.
        /// </summary>
        public static async Task<AgentCommandReply>
            LaunchAppFastDetailedAsync(
                string host,
                int port,
                string packageName,
                string activityName =
                    "com.unity3d.player.UnityPlayerActivity",
                object? extras = null,
                CancellationToken cancellationToken = default,
                string? expectedDeviceId = null)
        {
            if (string.IsNullOrWhiteSpace(packageName))
            {
                return InvalidRequest(
                    "packageName is required");
            }

            return await SendCommandAsync(
                host,
                port,
                "/command/launch",
                new
                {
                    packageName,
                    activityName,

                    // 5√  ¿¸√º Ω««‡ ∏µÂ:
                    // æ€ «¡∑ŒººΩ∫∏¶ ∞≠¡¶∑Œ ¿ÁΩ√¿€«œ¡ˆ æ ∞Ì ±‚¡∏ Activity∏¶ ¿ÁªÁøÎ«’¥œ¥Ÿ.
                    forceRestart = false,

                    // ¥Ÿ∏• StoryWing æ€ ¡æ∑· π›∫π¿ª «œ¡ˆ æ ∞Ì ¥ÎªÛ Activity∏¶ ¡ÔΩ√ ¿¸∏È Ω««‡«’¥œ¥Ÿ.
                    stopOthers = false,
                    stopRetryCount = 0,
                    stopRetryIntervalMs = 0,

                    // Agent∞° ∏ﬁ¿Œ Ω∫∑πµÂ launch∏¶ ≈•ø° ≥÷¿∫ µ⁄ ¡ÔΩ√ 202∏¶ π›»Ø«’¥œ¥Ÿ.
                    fastDispatch = true,

                    // æ€ Ω««‡ ¡˜»ƒ Agent task ¡§∏Æ ∂ßπÆø° Quest Universal Menu∞°
                    // ∞£«Ê¿˚¿∏∑Œ ¿¸∏Èø° ≥≤¥¬ ∞Ê¿Ô ªÛ≈¬∏¶ Android ≥ª∫Œø°º≠ ∫∏¡§«’¥œ¥Ÿ.
                    focusGuard = true,

                    extras = extras ?? new { }
                },
                FastLaunchCommandTimeout,
                cancellationToken,
                expectedDeviceId)
                .ConfigureAwait(false);
        }

        public static async Task<bool> LaunchAppFastAsync(
            string host,
            int port,
            string packageName,
            string activityName =
                "com.unity3d.player.UnityPlayerActivity",
            object? extras = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await LaunchAppFastDetailedAsync(
                    host,
                    port,
                    packageName,
                    activityName,
                    extras,
                    cancellationToken,
                    expectedDeviceId)
                .ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<bool> LaunchAppAsync(
            string host,
            int port,
            string packageName,
            string activityName = "com.unity3d.player.UnityPlayerActivity",
            object? extras = null,
            bool forceRestart = false,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await LaunchAppDetailedAsync(
                host,
                port,
                packageName,
                activityName,
                extras,
                forceRestart,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentOperationInfo> LaunchAppAndWaitAsync(
            string host,
            int port,
            string packageName,
            string activityName = "com.unity3d.player.UnityPlayerActivity",
            object? extras = null,
            bool forceRestart = false,
            TimeSpan? completionTimeout = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await LaunchAppDetailedAsync(
                host,
                port,
                packageName,
                activityName,
                extras,
                forceRestart,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return await WaitForAcceptedCommandAsync(
                host,
                port,
                reply,
                completionTimeout ?? TimeSpan.FromSeconds(45),
                cancellationToken).ConfigureAwait(false);
        }

        public static async Task<AgentCommandReply> StopAppDetailedAsync(
            string host,
            int port,
            string packageName,
            bool goHome = false,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                return InvalidRequest("packageName is required");

            return await SendCommandAsync(
                host,
                port,
                "/command/stop",
                new
                {
                    packageName,
                    goHome = false,
                    disableUi = false,
                    retryCount = 3,
                    retryIntervalMs = 1_000,
                    goHomeDelayMs = 0
                },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);
        }

        public static async Task<bool> StopAppAsync(
            string host,
            int port,
            string packageName,
            bool goHome = false,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await StopAppDetailedAsync(
                host,
                port,
                packageName,
                goHome,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        internal static Task<AgentCommandReply> OfferQuality441Async(
            string host, int port, long generation, string expectedDeviceId, long observed,
            int limit, bool viewer, CancellationToken token, int width412 = 0)
            => SendCommandAsync(host, port, "/command/quality441",
                width412 == 0 ? (object)new { generation, expectedDeviceId, observed, limit, viewer }
                    : new { generation, expectedDeviceId, observed, limit, viewer, width412 },
                TimeSpan.FromSeconds(2), token, expectedDeviceId);

        internal static Task<AgentCommandReply> RequestLiveSyncAsync(
            string host, int port, long generation, string expectedDeviceId, CancellationToken token)
            => SendCommandAsync(host, port, "/command/liveSync",
                new { generation, expectedDeviceId }, TimeSpan.FromSeconds(2), token, expectedDeviceId);

        public static Task<AgentCommandReply> RestartCaptureDetailedAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            bool allowManualStopResume = false,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            object body = allowManualStopResume
                ? new
                {
                    requestSource = "MANUAL_MANAGER",
                    allowManualStopResume = true
                }
                : new { };

            return SendCommandAsync(
                host,
                port,
                "/command/restartCapture",
                body,
                CommandTimeout,
                cancellationToken,
                expectedDeviceId,
                captureIntentContext);
        }

        public static async Task<bool> RestartCaptureAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            bool allowManualStopResume = false,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            AgentCommandReply reply = await RestartCaptureDetailedAsync(
                host,
                port,
                cancellationToken,
                expectedDeviceId,
                allowManualStopResume,
                captureIntentContext).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentOperationInfo> RestartCaptureAndWaitAsync(
            string host,
            int port = DefaultPort,
            TimeSpan? completionTimeout = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            bool allowManualStopResume = false,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            AgentCommandReply reply = await RestartCaptureDetailedAsync(
                host,
                port,
                cancellationToken,
                expectedDeviceId,
                allowManualStopResume,
                captureIntentContext).ConfigureAwait(false);

            return await WaitForAcceptedCommandAsync(
                host,
                port,
                reply,
                completionTimeout ?? TimeSpan.FromSeconds(45),
                cancellationToken).ConfigureAwait(false);
        }

        public static Task<AgentCommandReply> StartCaptureUiDetailedAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            return SendCommandAsync(
                host,
                port,
                "/command/startCaptureUi",
                new
                {
                    requestSource = "MANUAL_MANAGER",
                    allowManualStopResume = true
                },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId,
                captureIntentContext);
        }

        public static async Task<bool> StartCaptureUiAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            AgentCommandReply reply = await StartCaptureUiDetailedAsync(
                host,
                port,
                cancellationToken,
                expectedDeviceId,
                captureIntentContext).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentOperationInfo> StartCaptureUiAndWaitAsync(
            string host,
            int port = DefaultPort,
            TimeSpan? completionTimeout = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null,
            CaptureIntentCommandContext? captureIntentContext = null)
        {
            AgentCommandReply reply = await StartCaptureUiDetailedAsync(
                host,
                port,
                cancellationToken,
                expectedDeviceId,
                captureIntentContext).ConfigureAwait(false);

            return await WaitForAcceptedCommandAsync(
                host,
                port,
                reply,
                completionTimeout ?? TimeSpan.FromSeconds(35),
                cancellationToken).ConfigureAwait(false);
        }

        public static async Task<bool> GoHomeAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await SendCommandAsync(
                host,
                port,
                "/command/home",
                new { },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentCommandReply>
            SendReliableAppCommandDetailedAsync(
                string host,
                int port,
                string packageName,
                string command,
                Dictionary<string, object>? args = null,
                string? requestId = null,
                int retryCount = 4,
                int retryIntervalMs = 700,
                CancellationToken cancellationToken = default,
                string? expectedDeviceId = null)
        {
            if (string.IsNullOrWhiteSpace(packageName) ||
                string.IsNullOrWhiteSpace(command))
            {
                return InvalidRequest(
                    "packageName and command are required");
            }

            string normalizedRequestId =
                string.IsNullOrWhiteSpace(requestId)
                    ? Guid.NewGuid().ToString("N")
                    : requestId.Trim();

            var requestBody = new
            {
                packageName,
                command,
                payload = args ??
                    new Dictionary<string, object>(),
                requestId = normalizedRequestId,
                retryCount = Math.Max(
                    1,
                    Math.Min(
                        9,
                        retryCount)),
                retryIntervalMs = Math.Max(
                    50,
                    Math.Min(
                        2_000,
                        retryIntervalMs))
            };

            AgentCommandReply? lastReply = null;

            for (int attempt = 1;
                 attempt <= AppCommandHttpAttemptCount;
                 attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lastReply =
                    await SendCommandAsync(
                        host,
                        port,
                        "/command/appCommand",
                        requestBody,
                        AppCommandHttpTimeout,
                        cancellationToken,
                        expectedDeviceId)
                    .ConfigureAwait(false);

                System.Diagnostics.Debug.WriteLine(
                    $"[AgentApi/AppCommand] " +
                    $"host={host}:{NormalizePort(port)} " +
                    $"package={packageName} " +
                    $"attempt={attempt}/{AppCommandHttpAttemptCount} " +
                    $"accepted={lastReply?.IsAcceptedSuccess} " +
                    $"uncertain={lastReply?.IsDeliveryUncertain} " +
                    $"retryable={lastReply?.Retryable} " +
                    $"error={lastReply?.Error} " +
                    $"requestId={normalizedRequestId}");

                if (lastReply?.IsAcceptedSuccess == true)
                {
                    return lastReply;
                }

                /*
                 * package_not_installed, bad_request µÓ ∏ÌΩ√¿˚ ∫Ò¿ÁΩ√µµ ø¿∑˘¥¬
                 * ∞∞¿∫ ∆–≈∞¡ˆ∑Œ ¥ŸΩ√ ∫∏≥ªµµ ∞·∞˙∞° πŸ≤Ó¡ˆ æ Ω¿¥œ¥Ÿ.
                 */
                if (lastReply?.IsExplicitFailure == true &&
                    lastReply.Retryable != true)
                {
                    return lastReply;
                }

                if (attempt <
                    AppCommandHttpAttemptCount)
                {
                    await Task.Delay(
                            AppCommandHttpRetryDelayMs,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return lastReply ??
                new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = true,
                    Error = "no_response",
                    Message =
                        "Agent appCommand response was not received."
                };
        }

        public static async Task<AgentOperationInfo>
            SendReliableAppCommandAndWaitAsync(
                string host,
                int port,
                string packageName,
                string command,
                Dictionary<string, object>? args = null,
                string? requestId = null,
                int retryCount = 4,
                int retryIntervalMs = 700,
                TimeSpan? completionTimeout = null,
                CancellationToken cancellationToken = default,
                string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await SendReliableAppCommandDetailedAsync(
                    host,
                    port,
                    packageName,
                    command,
                    args,
                    requestId,
                    retryCount,
                    retryIntervalMs,
                    cancellationToken,
                    expectedDeviceId)
                .ConfigureAwait(false);

            return await WaitForAcceptedCommandAsync(
                host,
                port,
                reply,
                completionTimeout ?? TimeSpan.FromSeconds(7),
                cancellationToken)
                .ConfigureAwait(false);
        }

        public static async Task<bool> SendCommandAsync(
            string host,
            int port,
            string packageName,
            string command,
            Dictionary<string, object>? args = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await SendReliableAppCommandDetailedAsync(
                    host,
                    port,
                    packageName,
                    command,
                    args,
                    retryCount: 1,
                    retryIntervalMs: 700,
                    cancellationToken: cancellationToken,
                    expectedDeviceId: expectedDeviceId)
                .ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static Task<AgentCommandReply> WakeScreenDetailedAsync(
            string host,
            int port = DefaultPort,
            bool keepAwake = true,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            return SendCommandAsync(
                host,
                port,
                "/command/wake",
                new { keepAwake },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId);
        }

        public static async Task<bool> WakeScreenAsync(
            string host,
            int port = DefaultPort,
            bool keepAwake = true,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await WakeScreenDetailedAsync(
                host,
                port,
                keepAwake,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<AgentOperationInfo> WakeScreenAndWaitAsync(
            string host,
            int port = DefaultPort,
            bool keepAwake = true,
            TimeSpan? completionTimeout = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await WakeScreenDetailedAsync(
                host,
                port,
                keepAwake,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return await WaitForAcceptedCommandAsync(
                host,
                port,
                reply,
                completionTimeout ?? TimeSpan.FromSeconds(5),
                cancellationToken).ConfigureAwait(false);
        }

        public static async Task<bool> KeepAwakeAsync(
            string host,
            int port = DefaultPort,
            bool enabled = true,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await SendCommandAsync(
                host,
                port,
                "/command/keepAwake",
                new { enabled },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<bool> ShowKeepAwakeAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await SendCommandAsync(
                host,
                port,
                "/command/showKeepAwake",
                new { },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<bool> HideKeepAwakeAsync(
            string host,
            int port = DefaultPort,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await SendCommandAsync(
                host,
                port,
                "/command/hideKeepAwake",
                new { },
                CommandTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        public static async Task<bool> StopAllStoryWingAsync(
            string host,
            int port = DefaultPort,
            bool goHome = true,
            IEnumerable<string>? fallbackPackages = null,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply = await SendCommandAsync(
                host,
                port,
                "/command/stopAllStoryWing",
                new
                {
                    goHome = false,
                    disableUi = false,
                    retryCount = 3,
                    retryIntervalMs = 1_000,
                    goHomeDelayMs = 0,
                    fallbackAllPackages = true,
                    priorityPackages = new[]
                    {
                        "com.StoryWing.XR_Coding",
                        "com.StoryWing.Storywing_Class",
                        "com.StoryWing.StorywingClass"
                    }
                },
                StopAllTimeout,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            if (reply.IsAcceptedSuccess)
                return true;

            bool unsupported =
                reply.StatusCode == HttpStatusCode.NotFound ||
                reply.StatusCode == HttpStatusCode.MethodNotAllowed ||
                reply.StatusCode == HttpStatusCode.NotImplemented;

            if (!unsupported)
                return false;

            List<string> packages = fallbackPackages?
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList() ?? new List<string>();

            if (packages.Count == 0)
                return false;

            bool stopsOk = await StopFallbackPackagesAsync(
                host,
                port,
                packages,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            bool homeOk = !goHome || await GoHomeAsync(
                host,
                port,
                cancellationToken,
                expectedDeviceId).ConfigureAwait(false);

            return stopsOk && homeOk;
        }

        /// <summary>
        /// ∞≥∫∞/¿¸√º ¡æ∑·ø°º≠ ∞¯≈Î¿∏∑Œ ªÁøÎ«œ¥¬ ªÛºº ¿¿¥‰ ∞Ê∑Œ¿‘¥œ¥Ÿ.
        /// Agent¥¬ HTTP ø‰√ª¿ª «— π¯ πﬁ∞Ì ≥ª∫Œø°º≠ 0√ /1√ /2√ ø° STOP¿ª
        /// ¿Á¿¸º€«’¥œ¥Ÿ. bool∑Œ ∆Ú≈∫»≠«œ±‚ ¿¸ø° timeout∞˙ ∏ÌΩ√¿˚ ∞≈∫Œ∏¶
        /// ±∏∫–«“ ºˆ ¿÷Ω¿¥œ¥Ÿ.
        /// </summary>
        public static async Task<AgentCommandReply>
            StopAllStoryWingFastDetailedAsync(
                string host,
                int port = DefaultPort,
                bool goHome = true,
                int retryCount = 3,
                int retryIntervalMs = 1_000,
                int goHomeDelayMs = 0,
                CancellationToken cancellationToken = default,
                string? expectedDeviceId = null)
        {
            var requestBody = new
            {
                goHome = false,
                disableUi = false,
                retryCount,
                retryIntervalMs,
                goHomeDelayMs = 0,
                fallbackAllPackages = true,
                priorityPackages = new[]
                {
                    "com.StoryWing.XR_Coding",
                    "com.StoryWing.Storywing_Class",
                    "com.StoryWing.StorywingClass"
                },
                stopRequestId = Guid.NewGuid().ToString("N"),
                fast = true
            };

            AgentCommandReply reply =
                await SendCommandAsync(
                    host,
                    port,
                    "/command/stopAllStoryWing",
                    requestBody,
                    FastStopAllTimeout,
                    cancellationToken,
                    expectedDeviceId)
                .ConfigureAwait(false);

            // Old retry rationale below is obsolete. Never POST a delayed STOP:
            // the teacher may already have started another lesson.
                /*
                 * √π ø‰√ª¿∫ Questø° µµ¬¯«ﬂ¡ˆ∏∏ ¿¿¥‰∏∏ ¿ØΩ«µ∆¿ª ºˆ ¿÷Ω¿¥œ¥Ÿ.
                 * DeviceWindow/UI∏¶ ¥ı ø¿∑° ∏∑¡ˆ æ ∞Ì µø¿œ STOP ø‰√ª¿ª
                 * πÈ±◊∂ÛøÓµÂø°º≠ «— π¯ ¥ı »Æ¿Œ«’¥œ¥Ÿ.
                 *
                 * STOP¿∫ ∏ËµÓ¿˚¿Ã∏Á Agent¿« ªı Ω√ƒˆΩ∫∞° ±‚¡∏ Ω√ƒˆΩ∫∏¶ ¥Î√º«œπ«∑Œ
                 * ∑π∞≈Ω√ æ€ ¡æ∑· æ»¡§º∫¿ª ≥Ù¿Ã∏Èº≠ ªÁøÎ¿⁄ UI ¡ˆø¨¿ª ∏∏µÈ¡ˆ æ Ω¿¥œ¥Ÿ.
                 */
            return reply;
        }

        /// <summary>
        /// ±‚¡∏ bool »£√‚∫Œ »£»ØøÎ¿‘¥œ¥Ÿ.
        /// </summary>
        public static async Task<bool> StopAllStoryWingFastAsync(
            string host,
            int port = DefaultPort,
            bool goHome = true,
            int retryCount = 3,
            int retryIntervalMs = 1_000,
            int goHomeDelayMs = 0,
            CancellationToken cancellationToken = default,
            string? expectedDeviceId = null)
        {
            AgentCommandReply reply =
                await StopAllStoryWingFastDetailedAsync(
                    host,
                    port,
                    goHome,
                    retryCount,
                    retryIntervalMs,
                    goHomeDelayMs,
                    cancellationToken,
                    expectedDeviceId)
                .ConfigureAwait(false);

            return reply.IsAcceptedSuccess;
        }

        /// <summary>
        /// operation ªÛ≈¬∏¶ «— π¯∏∏ ¡∂»∏«’¥œ¥Ÿ.
        /// ∫¸∏• ¿¸√º Ω««‡ »ƒ πÈ±◊∂ÛøÓµÂ ¿˙∫Ûµµ ∞À¡ıø° ªÁøÎ«’¥œ¥Ÿ.
        /// </summary>
        public static async Task<AgentOperationInfo> GetOperationAsync(
            string host,
            int port,
            string operationId,
            TimeSpan? requestTimeout = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(operationId))
            {
                return FailureOperation(
                    null,
                    "INVALID_OPERATION_ID",
                    "operationId is required",
                    retryable: false);
            }

            if (!TryBuildUri(
                    host,
                    port,
                    $"/operations/{Uri.EscapeDataString(operationId)}",
                    out Uri? uri))
            {
                return FailureOperation(
                    operationId,
                    "INVALID_ENDPOINT",
                    "Invalid host or port",
                    retryable: false);
            }

            using var timeoutCts =
                CreateTimeoutToken(
                    cancellationToken,
                    requestTimeout ??
                        TimeSpan.FromSeconds(2));

            using var request =
                new HttpRequestMessage(
                    HttpMethod.Get,
                    uri);

            try
            {
                using HttpResponseMessage response =
                    await Http.SendAsync(
                        request,
                        HttpCompletionOption
                            .ResponseHeadersRead,
                        timeoutCts.Token)
                    .ConfigureAwait(false);

                string json =
                    await response.Content
                        .ReadAsStringAsync(timeoutCts.Token)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    AgentOperationEnvelope? envelope =
                        JsonSerializer
                            .Deserialize<AgentOperationEnvelope>(
                                json,
                                JsonOptions);

                    return envelope?.Operation ??
                        FailureOperation(
                            operationId,
                            "PROTOCOL_ERROR",
                            "Agent returned no operation object",
                            retryable: false);
                }

                if (response.StatusCode ==
                    HttpStatusCode.NotFound)
                {
                    return FailureOperation(
                        operationId,
                        "NOT_FOUND",
                        "Operation was not found; " +
                        "the Agent process may have restarted",
                        retryable: true);
                }

                return FailureOperation(
                    operationId,
                    $"HTTP_{(int)response.StatusCode}",
                    json,
                    retryable:
                        (int)response.StatusCode >= 500);
            }
            catch (OperationCanceledException)
                when (
                    cancellationToken
                        .IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return FailureOperation(
                    operationId,
                    "TIMEOUT",
                    "Operation status request timed out",
                    retryable: true);
            }
            catch (HttpRequestException ex)
            {
                return FailureOperation(
                    operationId,
                    "NETWORK_ERROR",
                    ex.Message,
                    retryable: true);
            }
            catch (JsonException ex)
            {
                return FailureOperation(
                    operationId,
                    "PROTOCOL_ERROR",
                    ex.Message,
                    retryable: false);
            }
            catch (Exception ex)
            {
                return FailureOperation(
                    operationId,
                    "CLIENT_EXCEPTION",
                    ex.Message,
                    retryable: false);
            }
        }

        public static async Task<AgentOperationInfo> WaitForOperationAsync(
            string host,
            int port,
            string operationId,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(operationId))
            {
                return FailureOperation(
                    null,
                    "INVALID_OPERATION_ID",
                    "operationId is required",
                    retryable: false);
            }

            if (!TryBuildUri(
                host,
                port,
                $"/operations/{Uri.EscapeDataString(operationId)}",
                out Uri? uri))
            {
                return FailureOperation(
                    operationId,
                    "INVALID_ENDPOINT",
                    "Invalid host or port",
                    retryable: false);
            }

            using var timeoutCts =
                CreateTimeoutToken(cancellationToken, timeout);

            while (!timeoutCts.IsCancellationRequested)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);

                try
                {
                    using HttpResponseMessage response = await Http.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        timeoutCts.Token).ConfigureAwait(false);

                    string json = await response.Content
                        .ReadAsStringAsync(timeoutCts.Token)
                        .ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        AgentOperationEnvelope? envelope =
                            JsonSerializer.Deserialize<AgentOperationEnvelope>(
                                json,
                                JsonOptions);

                        AgentOperationInfo? operation = envelope?.Operation;
                        if (operation?.IsTerminal == true)
                            return operation;
                    }
                    else if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        return FailureOperation(
                            operationId,
                            "NOT_FOUND",
                            "Operation was not found; the Agent process may have restarted",
                            retryable: true);
                    }
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (HttpRequestException)
                {
                    // ¿œΩ√¿˚¿Œ Wi-Fi º’Ω«¿∫ ¡¶«— Ω√∞£ æ»ø°º≠ ¥ŸΩ√ ¡∂»∏«’¥œ¥Ÿ.
                }
                catch (JsonException ex)
                {
                    return FailureOperation(
                        operationId,
                        "PROTOCOL_ERROR",
                        ex.Message,
                        retryable: false);
                }

                try
                {
                    await Task.Delay(300, timeoutCts.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            return FailureOperation(
                operationId,
                "TIMEOUT",
                $"Operation did not complete within {timeout.TotalSeconds:0.#} seconds",
                retryable: true);
        }

        private static async Task<AgentOperationInfo> WaitForAcceptedCommandAsync(
            string host,
            int port,
            AgentCommandReply reply,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            if (reply == null)
            {
                return FailureOperation(
                    operationId: null,
                    state: "CLIENT_ERROR",
                    message: "Agent command returned no response",
                    retryable: true);
            }

            if (!reply.IsAcceptedSuccess)
            {
                return FailureOperation(
                    operationId: reply.OperationId,
                    state: reply.TimedOut ? "TIMEOUT" : "REJECTED",
                    message: reply.Message ?? reply.Error ?? "Agent command rejected",
                    retryable: reply.Retryable);
            }

            if (reply.Completed)
            {
                return new AgentOperationInfo
                {
                    Exists = true,
                    Accepted = true,
                    Completed = true,
                    State = "COMPLETED",
                    OperationId = reply.OperationId,
                    Message = reply.Message
                };
            }

            if (string.IsNullOrWhiteSpace(reply.OperationId))
            {
                return FailureOperation(
                    null,
                    "PROTOCOL_ERROR",
                    "Agent accepted the command without an operationId",
                    retryable: false);
            }

            return await WaitForOperationAsync(
                host,
                port,
                reply.OperationId,
                timeout,
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task<bool> StopFallbackPackagesAsync(
            string host,
            int port,
            IReadOnlyCollection<string> packages,
            CancellationToken cancellationToken,
            string? expectedDeviceId)
        {
            using var gate = new SemaphoreSlim(4, 4);

            Task<bool>[] tasks = packages.Select(async packageName =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return await StopAppAsync(
                        host,
                        port,
                        packageName,
                        goHome: false,
                        cancellationToken: cancellationToken,
                        expectedDeviceId: expectedDeviceId)
                        .ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            }).ToArray();

            bool[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return results.All(x => x);
        }

        internal static Task<AgentCommandReply>
            RetryRejectedLessonAsync(
                string host,
                int port,
                string expectedDeviceId,
                string packageName,
                string failedOperationId,
                string requestId,
                string command,
                CancellationToken cancellationToken)
        {
            if (
                !AgentIdentity.IsValidDeviceId(
                    expectedDeviceId) ||
                string.IsNullOrWhiteSpace(
                    packageName) ||
                packageName != packageName.Trim() ||
                string.IsNullOrWhiteSpace(
                    requestId) ||
                requestId != requestId.Trim() ||
                string.IsNullOrWhiteSpace(
                    command) ||
                command != command.Trim() ||
                !Guid.TryParseExact(
                    failedOperationId,
                    "D",
                    out _))
            {
                return Task.FromResult(
                    InvalidRequest(
                        "retry rejected lesson request is invalid"));
            }

            return SendCommandAsync(
                host,
                port,
                "/command/retryRejectedLesson",
                new
                {
                    expectedDeviceId,
                    packageName,
                    failedOperationId,
                    requestId,
                    command
                },
                FastLaunchCommandTimeout,
                cancellationToken,
                expectedDeviceId);
        }

        internal static Task<AgentCommandReply>
            RetryFailedLaunchAsync(
                string host,
                int port,
                string expectedDeviceId,
                string packageName,
                string failedOperationId,
                CancellationToken cancellationToken)
        {
            if (
                !AgentIdentity.IsValidDeviceId(
                    expectedDeviceId) ||
                string.IsNullOrWhiteSpace(
                    packageName) ||
                packageName != packageName.Trim() ||
                !Guid.TryParseExact(
                    failedOperationId,
                    "D",
                    out _))
            {
                return Task.FromResult(
                    InvalidRequest(
                        "retry failed launch request is invalid"));
            }

            return SendCommandAsync(
                host,
                port,
                "/command/retryFailedLaunch",
                new
                {
                    expectedDeviceId,
                    packageName,
                    failedOperationId
                },
                FastLaunchCommandTimeout,
                cancellationToken,
                expectedDeviceId);
        }

        private static async Task<AgentCommandReply> SendCommandAsync(
            string host,
            int port,
            string path,
            object body,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            string? expectedDeviceId = null,
            CaptureIntentCommandContext? captureIntentContext = null,
            [System.Runtime.CompilerServices.CallerMemberName] string source = "")
        {
            if (expectedDeviceId == null || !AgentIdentity.IsValidDeviceId(expectedDeviceId))
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error = "expected_device_id_required",
                    Message =
                        "Îì±Î°ùÎêú Í∏∞Í∏∞Ïùò Í≥†Ïú† ID ÏóÜÏù¥ ÏÉÅÌÉú Î≥ÄÍ≤Ω Î™ÖÎ†πÏùÑ " +
                        "Î≥¥ÎÇº Ïàò ÏóÜÏäµÎãàÎã§."
                };
            }

            if (!path.StartsWith(
                    "/command/",
                    StringComparison.Ordinal))
            {
                return InvalidRequest(
                    "Invalid state-changing command path");
            }

            string? trace = null;
            if (IntegrationTestRuntime.ReceiveIsolation)
            {
                trace = $"source={source} command={path} request={Guid.NewGuid():N} expected={expectedDeviceId} port={port}";
                if (!IntegrationTestRuntime.MatchesTarget(host, port, expectedDeviceId) ||
                    IntegrationTestRuntime.IsScenarioInterference(path))
                {
                    IntegrationTestRuntime.TraceIsolation($"blocked {trace}");
                    return InvalidRequest("Command outside the isolated receive scenario.");
                }
            }
            path =
                $"/command/target/" +
                $"{Uri.EscapeDataString(expectedDeviceId)}" +
                path["/command".Length..];

            if (!TryBuildUri(host, port, path, out Uri? uri))
                return InvalidRequest("Invalid host or port");

            AgentStatusResult identity =
                await GetStatusDetailedAsync(
                    host,
                    port,
                    TimeSpan.FromSeconds(1),
                    expectedDeviceId,
                    cancellationToken,
                    managerConnectionEvidence: true)
                .ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!identity.IsSuccess ||
                !string.Equals(
                    identity.ObservedDeviceId,
                    expectedDeviceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                bool isIdentityMismatch =
                    identity.FailureKind ==
                        AgentStatusFailureKind
                            .DeviceIdentityMismatch;
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable =
                        !isIdentityMismatch &&
                        identity.FailureKind !=
                            AgentStatusFailureKind
                                .UnsupportedResponseFormat &&
                        identity.FailureKind !=
                            AgentStatusFailureKind
                                .RequestCancelled,
                    Error =
                        isIdentityMismatch
                            ? "device_identity_mismatch"
                            : identity.FailureKind ==
                                AgentStatusFailureKind
                                    .DeviceIdentityUnavailable
                                ? "device_identity_unavailable"
                                : "identity_check_failed",
                    Message =
                        identity.ErrorMessage ??
                        "ÎåÄÏÉÅ Í∏∞Í∏∞ ÏãùÎ≥ÑÏùÑ ÌôïÏù∏ÌïòÏßÄ Î™ªÌñàÏäµÎãàÎã§.",
                    RawResponse = identity.RawResponse
                };
            }
            if (!identity.Status
                    .ReportedFields
                    .Contains(
                        "commandTargetValidationSupported",
                        StringComparer.OrdinalIgnoreCase) ||
                !identity.Status
                    .CommandTargetValidationSupported)
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error =
                        "command_target_guard_unsupported",
                    Message =
                        "ÎåÄÏÉÅ Í∏∞Í∏∞ Î≥¥Ìò∏ Í∏∞Îä•Ïù¥ ÏóÜÎäî AgentÏóêÎäî " +
                        "ÏÉÅÌÉú Î≥ÄÍ≤Ω Î™ÖÎ†πÏùÑ Î≥¥ÎÇ¥ÏßÄ ÏïäÏäµÎãàÎã§."
                };
            }

            using var timeoutCts =
                CreateTimeoutToken(cancellationToken, timeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            request.Headers.TryAddWithoutValidation(
                "X-MultiQuest-Expected-DeviceId",
                expectedDeviceId);

            string json = JsonSerializer.Serialize(body ?? new { }, JsonOptions);
            if (CaptureIntentContract
                    .RequiresExpectedIntent(
                        path,
                        json) &&
                !CaptureIntentContract.TryRead(
                    identity.Status.AutoCapturePause,
                    out _))
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error =
                        "capture_intent_guard_unsupported",
                    Message =
                        "ÌòÑÏû¨ Agent ÏÉÅÌÉúÏóêÏÑú ÏàòÎèô STOP Ïû¨Í∞ú Í≥ÑÏïΩÏùÑ " +
                        "Í≤ÄÏ¶ùÌï† Ïàò ÏóÜÏñ¥ Î™ÖÎ†πÏùÑ Î≥¥ÎÇ¥ÏßÄ ÏïäÏäµÎãàÎã§."
                };
            }

            json =
                captureIntentContext == null
                    ? CaptureIntentContract
                        .AttachExpectedIntent(
                            path,
                            json,
                            identity.Status.AutoCapturePause)
                    : CaptureIntentContract
                        .AttachExpectedIntent(
                            path,
                            json,
                            captureIntentContext);
            request.Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json");

            if (trace != null)
                IntegrationTestRuntime.TraceIsolation($"send {trace} observed={identity.ObservedDeviceId}");
            try
            {
                using HttpResponseMessage response = await Http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token).ConfigureAwait(false);

                string responseText = await response.Content
                    .ReadAsStringAsync(timeoutCts.Token)
                    .ConfigureAwait(false);

                AgentCommandReply reply = ParseCommandReply(
                    responseText,
                    response.StatusCode);
                if (trace != null)
                    IntegrationTestRuntime.TraceIsolation($"reply {trace} status={(int)response.StatusCode} operation={reply.OperationId}");

                System.Diagnostics.Debug.WriteLine(
                    $"[AgentApi] POST {host}:{NormalizePort(port)}{path} " +
                    $"-> {(int)response.StatusCode} {responseText}");

                return reply;
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = true,
                    TimedOut = true,
                    Error = "timeout",
                    Message = $"Request timed out after {timeout.TotalMilliseconds:0} ms"
                };
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = true,
                    Error = "network_error",
                    Message = ex.Message
                };
            }
            catch (Exception ex)
            {
                return new AgentCommandReply
                {
                    Ok = false,
                    Accepted = false,
                    Completed = false,
                    Retryable = false,
                    Error = "client_exception",
                    Message = ex.Message
                };
            }
        }

        private static AgentCommandReply ParseCommandReply(
            string responseText,
            HttpStatusCode statusCode)
        {
            AgentCommandReply? reply;

            if (statusCode == HttpStatusCode.NoContent)
            {
                reply = new AgentCommandReply
                {
                    Ok = true,
                    Accepted = true,
                    Completed = true
                };
            }
            else
            {
                try
                {
                    reply = JsonSerializer.Deserialize<AgentCommandReply>(
                        responseText,
                        JsonOptions);
                }
                catch (JsonException)
                {
                    reply = null;
                }

                if (reply == null)
                {
                    reply = new AgentCommandReply
                    {
                        Ok = false,
                        Accepted = false,
                        Completed = false,
                        Retryable = false,
                        Error = "invalid_response",
                        Message = "Agent response was not valid JSON"
                    };
                }
            }

            reply.StatusCode = statusCode;
            reply.RawResponse = responseText;

            if (!IsSuccessStatusCode(statusCode))
            {
                reply.Ok = false;
            }

            return reply;
        }

        private static bool TryBuildUri(
            string host,
            int port,
            string path,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(host))
                return false;

            int normalizedPort = NormalizePort(port);
            if (normalizedPort < 1 || normalizedPort > 65535)
                return false;

            try
            {
                string trimmedHost = host.Trim();
                if (trimmedHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    trimmedHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var existing = new Uri(trimmedHost);
                    trimmedHost = existing.Host;
                }

                var builder = new UriBuilder(
                    Uri.UriSchemeHttp,
                    trimmedHost,
                    normalizedPort,
                    path.StartsWith("/", StringComparison.Ordinal)
                        ? path
                        : "/" + path);

                uri = builder.Uri;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static int NormalizePort(int port) =>
            port > 0 ? port : DefaultPort;

        private static CancellationTokenSource CreateTimeoutToken(
            CancellationToken cancellationToken,
            TimeSpan timeout)
        {
            CancellationTokenSource cts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
            cts.CancelAfter(timeout);
            return cts;
        }

        private static AgentOperationInfo FailureOperation(
            string? operationId,
            string state,
            string message,
            bool retryable)
        {
            return new AgentOperationInfo
            {
                Exists = !string.IsNullOrWhiteSpace(operationId),
                Accepted = false,
                Completed = false,
                Failed = true,
                Retryable = retryable,
                OperationId = operationId,
                State = state,
                Message = message
            };
        }

        private static AgentCommandReply InvalidRequest(string message)
        {
            return new AgentCommandReply
            {
                Ok = false,
                Accepted = false,
                Completed = false,
                Retryable = false,
                Error = "invalid_request",
                Message = message
            };
        }

        private static bool IsSuccessStatusCode(HttpStatusCode statusCode)
        {
            int code = (int)statusCode;
            return code >= 200 && code <= 299;
        }
    }
}