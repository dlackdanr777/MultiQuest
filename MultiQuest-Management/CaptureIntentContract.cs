using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MultiQuest_Management
{
    public readonly struct CaptureIntentExpectation
    {
        public CaptureIntentExpectation(
            string sessionId,
            long revision)
        {
            SessionId = sessionId;
            Revision = revision;
        }

        public string SessionId { get; }
        public long Revision { get; }
    }

    public sealed class CaptureIntentCommandContext
    {
        private CaptureIntentCommandContext(
            CaptureIntentExpectation? expectation)
        {
            Expectation = expectation;
        }

        public CaptureIntentExpectation? Expectation { get; }

        public static CaptureIntentCommandContext Create(
            JsonElement? autoCapturePause,
            bool statusEvidenceCurrent)
        {
            return new CaptureIntentCommandContext(
                statusEvidenceCurrent &&
                CaptureIntentContract.TryRead(
                    autoCapturePause,
                    out CaptureIntentExpectation expectation)
                    ? expectation
                    : null);
        }
    }

    public static class CaptureIntentContract
    {
        public static bool RequiresExpectedIntent(
            string path,
            string serializedBody)
        {
            if (!IsCaptureCommand(path))
            {
                return false;
            }

            try
            {
                return JsonNode.Parse(serializedBody)
                    is JsonObject body &&
                    body.TryGetPropertyValue(
                        "allowManualStopResume",
                        out JsonNode? value) &&
                    value?.GetValue<bool>() == true;
            }
            catch (JsonException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public static bool TryRead(
            JsonElement? autoCapturePause,
            out CaptureIntentExpectation expectation)
        {
            expectation = default;
            if (autoCapturePause is not JsonElement value ||
                value.ValueKind != JsonValueKind.Object ||
                !value.TryGetProperty(
                    "captureIntentSessionId",
                    out JsonElement sessionElement) ||
                sessionElement.ValueKind != JsonValueKind.String ||
                !value.TryGetProperty(
                    "captureIntentRevision",
                    out JsonElement revisionElement) ||
                revisionElement.ValueKind !=
                    JsonValueKind.Number ||
                !revisionElement.TryGetInt64(
                    out long revision))
            {
                return false;
            }

            string sessionId =
                (sessionElement.GetString() ?? string.Empty)
                    .Trim();
            if (string.IsNullOrWhiteSpace(sessionId) ||
                revision < 0)
            {
                return false;
            }

            expectation =
                new CaptureIntentExpectation(
                    sessionId,
                    revision);
            return true;
        }

        public static string AttachExpectedIntent(
            string path,
            string serializedBody,
            CaptureIntentCommandContext? commandContext)
        {
            if (commandContext == null)
            {
                return serializedBody;
            }

            return AttachExpectedIntent(
                path,
                serializedBody,
                commandContext.Expectation);
        }

        public static string AttachExpectedIntent(
            string path,
            string serializedBody,
            JsonElement? autoCapturePause)
        {
            if (!IsCaptureCommand(path) ||
                !TryRead(
                    autoCapturePause,
                    out CaptureIntentExpectation expectation))
            {
                return serializedBody;
            }

            return AttachExpectedIntent(
                path,
                serializedBody,
                expectation);
        }

        public static string AttachExpectedIntent(
            string path,
            string serializedBody,
            CaptureIntentExpectation? expectation)
        {
            if (!IsCaptureCommand(path) ||
                !expectation.HasValue)
            {
                return serializedBody;
            }

            JsonObject body;
            try
            {
                if (JsonNode.Parse(serializedBody)
                    is not JsonObject parsedBody)
                {
                    return serializedBody;
                }

                body = parsedBody;
            }
            catch (JsonException)
            {
                return serializedBody;
            }

            if (body.ContainsKey(
                    "expectedCaptureIntentSessionId") ||
                body.ContainsKey(
                    "expectedCaptureIntentRevision"))
            {
                return serializedBody;
            }

            CaptureIntentExpectation expected =
                expectation.Value;
            body[
                "expectedCaptureIntentSessionId"] =
                expected.SessionId;
            body[
                "expectedCaptureIntentRevision"] =
                expected.Revision;
            return body.ToJsonString();
        }

        private static bool IsCaptureCommand(string path)
        {
            return path.EndsWith(
                    "/restartCapture",
                    StringComparison.Ordinal) ||
                path.EndsWith(
                    "/startCaptureUi",
                    StringComparison.Ordinal);
        }
    }
}
