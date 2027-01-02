using System;
using System.Net;

namespace MultiQuest_Management;

public enum AgentStatusFailureKind
{
    None,
    RequestCancelled,
    ConnectionTimeout,
    ResponseBodyTimeout,
    ConnectionRefused,
    NetworkUnavailable,
    ConnectionInterrupted,
    HttpStatusError,
    InvalidJson,
    UnsupportedResponseFormat,
    DeviceIdentityMismatch,
    DeviceIdentityUnavailable,
    InvalidEndpoint,
    Other
}

public enum AgentStatusRequestStage
{
    NotStarted,
    Connecting,
    HeadersReceived,
    ReadingBody,
    Parsing,
    Completed
}

public sealed class AgentStatusResult
{
    public QuestAgentInfo? Status { get; init; }
    public AgentStatusFailureKind FailureKind { get; init; }
    public AgentStatusRequestStage Stage { get; init; }
    public HttpStatusCode? StatusCode { get; init; }
    public double ElapsedMilliseconds { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; }
    public string? RawResponse { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ExpectedDeviceId { get; init; }
    public string? ObservedDeviceId { get; init; }
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Status))]
    public bool IsSuccess => FailureKind == AgentStatusFailureKind.None &&
        Status != null;
}
