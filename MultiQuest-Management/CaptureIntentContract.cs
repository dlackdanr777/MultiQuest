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

    public static class CaptureIntentContract
    {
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
                !revisionElement.TryGetInt64(
                    out long revision))
            {
                return false;
            }

            string sessionId =
                sessionElement.GetString() ?? string.Empty;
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
            JsonElement? autoCapturePause)
        {
            if (!IsCaptureCommand(path) ||
                !TryRead(
                    autoCapturePause,
                    out CaptureIntentExpectation expectation))
            {
                return serializedBody;
            }

            if (JsonNode.Parse(serializedBody)
                is not JsonObject body)
            {
                return serializedBody;
            }

            body[
                "expectedCaptureIntentSessionId"] =
                expectation.SessionId;
            body[
                "expectedCaptureIntentRevision"] =
                expectation.Revision;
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
