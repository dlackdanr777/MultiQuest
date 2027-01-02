using System;
using System.Net;

namespace MultiQuest_Management
{
    public static class AppDispatchPolicy
    {
        public static bool IsUnconfirmed(string? state)
        {
            return state?.ToUpperInvariant() is
                "DELIVERY_UNCERTAIN" or "TIMEOUT" or "TOTAL_TIMEOUT" or
                "NETWORK_ERROR" or "CLIENT_EXCEPTION" or "INVALID_RESPONSE" or
                "NO_RESPONSE" or "NO_RESULT" or "SUPERSEDED";
        }

        public static bool IsMissingPackage(string? error)
        {
            return string.Equals(error, "package_not_installed", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(error, "package_not_found", StringComparison.OrdinalIgnoreCase);
        }

        // An empty 204 or a command receipt is not an acknowledgement from the lesson.
        public static bool HasCompletedReceipt(AgentCommandReply reply)
        {
            return reply?.IsAcceptedSuccess == true &&
                   reply.StatusCode != HttpStatusCode.NoContent &&
                   reply.Completed &&
                   !string.IsNullOrWhiteSpace(reply.OperationId);
        }

        public static bool IsLaunchFailure(
            AgentOperationInfo? operation,
            string operationId,
            string packageName)
        {
            return operation?.Exists == true &&
                   !operation.Completed &&
                   operation.Failed &&
                   !operation.Cancelled &&
                   !string.IsNullOrWhiteSpace(operationId) &&
                   !string.IsNullOrWhiteSpace(packageName) &&
                   string.Equals(operation.State, "FAILED", StringComparison.Ordinal) &&
                   string.Equals(operation.Type, "launch", StringComparison.Ordinal) &&
                   string.Equals(operation.OperationId, operationId, StringComparison.Ordinal) &&
                   string.Equals(operation.Target, packageName, StringComparison.Ordinal);
        }
    }
}
