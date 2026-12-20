using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace MultiQuest_Management;

public static class AgentIdentity
{
    public const string LegacyUnknownDeviceId = "B2097CDCF576C50C";

    public static bool IsValidDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return false;

        string normalized = deviceId.Trim();
        if (normalized.Length != 16 ||
            !normalized.All(Uri.IsHexDigit))
        {
            return false;
        }

        return !string.Equals(
                normalized,
                LegacyUnknownDeviceId,
                StringComparison.OrdinalIgnoreCase) &&
            !normalized.All(ch => ch == '0');
    }

    public static bool IsTrustedSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
            return false;

        string normalized = serial.Trim();
        string[] invalid =
        {
            "UNKNOWN",
            "N/A",
            "NA",
            "NULL",
            "NONE",
            "TEMP",
            "TEMPORARY",
            "UnknownSerial"
        };

        if (invalid.Contains(
                normalized,
                StringComparer.OrdinalIgnoreCase) ||
            IPAddress.TryParse(normalized, out _))
        {
            return false;
        }

        return normalized.Length >= 4 &&
            normalized.Any(char.IsLetterOrDigit);
    }

    public static bool IsGeneratedName(
        string? name,
        string? deviceId = null,
        string? host = null,
        string? model = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;

        string normalized = name.Trim();
        if (normalized.StartsWith(
                "Quest3_",
                StringComparison.OrdinalIgnoreCase) &&
            normalized.Length <= 24)
        {
            return true;
        }

        return invalidGeneratedNames.Contains(
                normalized,
                StringComparer.OrdinalIgnoreCase) ||
            string.Equals(
                normalized,
                model,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                normalized,
                host,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                normalized,
                deviceId,
                StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] invalidGeneratedNames =
    {
        "Quest",
        "Quest 3",
        "Meta Quest",
        "DEFAULT",
        "UNKNOWN"
    };

    public static AgentIdentityMatch FindMatch(
        IEnumerable<AgentIdentitySnapshot> snapshots,
        AgentIdentitySnapshot incoming)
    {
        AgentIdentitySnapshot[] candidates =
            snapshots?.Where(x => x != null).ToArray() ??
            Array.Empty<AgentIdentitySnapshot>();

        if (incoming == null)
            return AgentIdentityMatch.None();

        if (IsValidDeviceId(incoming.DeviceId))
        {
            AgentIdentitySnapshot[] sameId =
                candidates
                    .Where(x =>
                        IsValidDeviceId(x.DeviceId) &&
                        string.Equals(
                            x.DeviceId,
                            incoming.DeviceId,
                            StringComparison.OrdinalIgnoreCase))
                    .ToArray();

            if (sameId.Length > 1)
                return AgentIdentityMatch.Collision(
                    incoming.DeviceId,
                    "동일 DeviceId를 가진 등록이 여러 개입니다.");

            if (sameId.Length == 1)
                return AgentIdentityMatch.Matched(
                    sameId[0],
                    AgentIdentityMatchKind.DeviceId);

            if (IsTrustedSerial(incoming.Serial))
            {
                AgentIdentitySnapshot[] serialMatches =
                    candidates
                        .Where(x =>
                            IsTrustedSerial(x.Serial) &&
                            string.Equals(
                                x.Serial,
                                incoming.Serial,
                                StringComparison.OrdinalIgnoreCase) &&
                            !IsValidDeviceId(x.DeviceId))
                        .ToArray();

                if (serialMatches.Length == 1)
                    return AgentIdentityMatch.Matched(
                        serialMatches[0],
                        AgentIdentityMatchKind.Serial);
            }

            string fallbackHost = NormalizeHost(incoming.Host);
            if (!string.IsNullOrWhiteSpace(fallbackHost))
            {
                AgentIdentitySnapshot[] hostMatches =
                    candidates
                        .Where(x =>
                            x.AllowTemporaryHostPromotion &&
                            !IsValidDeviceId(x.DeviceId) &&
                            string.Equals(
                                NormalizeHost(x.Host),
                                fallbackHost,
                                StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                if (hostMatches.Length == 1)
                {
                    return AgentIdentityMatch.Matched(
                        hostMatches[0],
                        AgentIdentityMatchKind.TemporaryHost);
                }
            }

            return AgentIdentityMatch.None();
        }

        if (IsTrustedSerial(incoming.Serial))
        {
            AgentIdentitySnapshot[] serialMatches =
                candidates
                    .Where(x =>
                        IsTrustedSerial(x.Serial) &&
                        string.Equals(
                            x.Serial,
                            incoming.Serial,
                            StringComparison.OrdinalIgnoreCase))
                    .ToArray();

            if (serialMatches.Length > 1)
                return AgentIdentityMatch.Collision(
                    incoming.DeviceId,
                    "동일 Serial을 가진 등록이 여러 개입니다.");

            if (serialMatches.Length == 1)
                return AgentIdentityMatch.Matched(
                    serialMatches[0],
                    AgentIdentityMatchKind.Serial);
        }

        string normalizedHost = NormalizeHost(incoming.Host);
        if (!string.IsNullOrWhiteSpace(normalizedHost))
        {
            AgentIdentitySnapshot[] hostMatches =
                candidates
                    .Where(x =>
                        x.AllowTemporaryHostPromotion &&
                        !IsValidDeviceId(x.DeviceId) &&
                        string.Equals(
                            NormalizeHost(x.Host),
                            normalizedHost,
                            StringComparison.OrdinalIgnoreCase))
                    .ToArray();

            if (hostMatches.Length == 1)
                return AgentIdentityMatch.Matched(
                    hostMatches[0],
                    AgentIdentityMatchKind.TemporaryHost);
        }

        return AgentIdentityMatch.None();
    }

    public static string? NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;

        string value = host.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host;
        }

        int colon = value.LastIndexOf(':');
        if (colon > 0 &&
            IPAddress.TryParse(value[..colon], out _))
        {
            return value[..colon];
        }

        return value;
    }
}

public sealed class AgentIdentitySnapshot
{
    public string? Key { get; init; }
    public string? DeviceId { get; init; }
    public string? Serial { get; init; }
    public string? Host { get; init; }
    public bool AllowTemporaryHostPromotion { get; init; }
}

public enum AgentIdentityMatchKind
{
    None,
    DeviceId,
    Serial,
    TemporaryHost,
    Collision
}

public sealed class AgentIdentityMatch
{
    public AgentIdentityMatchKind Kind { get; init; }
    public AgentIdentitySnapshot? Snapshot { get; init; }
    public string? DeviceId { get; init; }
    public string? Message { get; init; }

    public static AgentIdentityMatch Matched(
        AgentIdentitySnapshot snapshot,
        AgentIdentityMatchKind kind)
    {
        return new AgentIdentityMatch
        {
            Kind = kind,
            Snapshot = snapshot
        };
    }

    public static AgentIdentityMatch Collision(
        string? deviceId,
        string message)
    {
        return new AgentIdentityMatch
        {
            Kind = AgentIdentityMatchKind.Collision,
            DeviceId = deviceId,
            Message = message
        };
    }

    public static AgentIdentityMatch None()
    {
        return new AgentIdentityMatch
        {
            Kind = AgentIdentityMatchKind.None
        };
    }
}
