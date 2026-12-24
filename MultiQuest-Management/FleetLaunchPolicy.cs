using System;
using System.Text.Json;

namespace MultiQuest_Management
{
    public enum FleetLaunchState
    {
        Pending,
        Active,
        Dispatched,
        Unsent,
        Unconfirmed,
        Superseded,
        Rejected
    }

    public static class FleetLaunchPolicy
    {
        public static FleetLaunchState Read(
            AgentOperationInfo op,
            string id,
            string package,
            bool canReportActive)
        {
            if (op == null || !op.Exists)
            {
                return FleetLaunchState.Pending;
            }

            if (
                op.Failed &&
                op.OperationId == id &&
                string.IsNullOrWhiteSpace(
                    op.Type) &&
                string.IsNullOrWhiteSpace(
                    op.Target))
            {
                return op.Retryable
                    ? FleetLaunchState.Pending
                    : FleetLaunchState.Unconfirmed;
            }

            if (!Guid.TryParseExact(id, "D", out _) ||
                string.IsNullOrWhiteSpace(package) ||
                op.OperationId != id ||
                op.Type != "launch" ||
                op.Target != package)
            {
                return FleetLaunchState.Superseded;
            }

            if (!op.Accepted ||
                op.Cancelled ||
                op.State == "CANCELLED")
            {
                return FleetLaunchState.Superseded;
            }

            if (op.Failed || op.State == "FAILED")
            {
                return
                    AppDispatchPolicy.IsLaunchFailure(
                        op,
                        id,
                        package) &&
                    op.Retryable &&
                    op.Message == "launch_not_sent"
                        ? FleetLaunchState.Unsent
                        : FleetLaunchState.Unconfirmed;
            }

            if (!op.Completed &&
                op.State != "COMPLETED")
            {
                return FleetLaunchState.Pending;
            }

            if (!op.Completed ||
                op.State != "COMPLETED")
            {
                return FleetLaunchState.Unconfirmed;
            }

            if (op.Details.ValueKind ==
                    JsonValueKind.Object &&
                op.Details.TryGetProperty(
                    "verification",
                    out JsonElement mode) &&
                mode.ValueKind ==
                    JsonValueKind.String &&
                mode.GetString() ==
                    "DISPATCH_ONLY")
            {
                return FleetLaunchState.Dispatched;
            }

            return
                canReportActive &&
                string.Equals(
                    op.Message,
                    "APP_STATE_ACTIVE",
                    StringComparison.OrdinalIgnoreCase)
                    ? FleetLaunchState.Active
                    : FleetLaunchState.Dispatched;
        }

        public static FleetLaunchState ReadLesson(
            AgentOperationInfo op,
            string operationId,
            string package,
            string requestId,
            string command)
        {
            if (op == null || !op.Exists)
            {
                return FleetLaunchState.Pending;
            }

            if (
                op.Failed &&
                op.OperationId == operationId &&
                string.IsNullOrWhiteSpace(
                    op.Type) &&
                string.IsNullOrWhiteSpace(
                    op.Target))
            {
                return op.Retryable
                    ? FleetLaunchState.Pending
                    : FleetLaunchState.Unconfirmed;
            }

            if (
                !Guid.TryParseExact(
                    operationId,
                    "D",
                    out _) ||
                op.OperationId != operationId ||
                string.IsNullOrWhiteSpace(package) ||
                string.IsNullOrWhiteSpace(requestId) ||
                string.IsNullOrWhiteSpace(command) ||
                !op.Accepted ||
                op.Cancelled ||
                op.State == "CANCELLED" ||
                op.Type != "appCommand" ||
                !string.Equals(
                    op.Target,
                    package,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    op.Reason,
                    command,
                    StringComparison.Ordinal))
            {
                return FleetLaunchState.Superseded;
            }

            JsonElement details =
                op.Details;
            string Field(string name) =>
                details.ValueKind ==
                        JsonValueKind.Object &&
                    details.TryGetProperty(
                        name,
                        out JsonElement value) &&
                    value.ValueKind ==
                        JsonValueKind.String
                        ? value.GetString()
                        : null;

            bool detailsMatch =
                Field("requestId") ==
                    requestId &&
                Field("packageName") ==
                    package &&
                Field("command") ==
                    command &&
                Field("receiptVersion") ==
                    "1";
            if (!detailsMatch)
            {
                if (
                    !op.Completed &&
                    !op.Failed &&
                    (
                        op.State == "ACCEPTED" ||
                        op.State == "DISPATCHED"
                    ))
                {
                    return FleetLaunchState.Pending;
                }

                return FleetLaunchState.Unconfirmed;
            }

            string status =
                Field("ackStatus");
            if (
                op.Failed ||
                op.State == "FAILED")
            {
                if (
                    status == "rejected")
                {
                    bool manualRetry =
                        details.TryGetProperty(
                            "manualLessonRetry",
                            out JsonElement retry) &&
                        retry.ValueKind ==
                            JsonValueKind.True;
                    if (
                        op.Retryable &&
                        manualRetry)
                    {
                        return FleetLaunchState.Unsent;
                    }

                    return FleetLaunchState.Rejected;
                }

                return FleetLaunchState.Unconfirmed;
            }

            if (
                !op.Completed ||
                op.State != "COMPLETED")
            {
                return FleetLaunchState.Pending;
            }

            return status switch
            {
                "applied" or "completed" =>
                    FleetLaunchState.Active,
                "received" or "stored" or "ok" =>
                    FleetLaunchState.Dispatched,
                _ =>
                    FleetLaunchState.Unconfirmed
            };
        }

        public static bool CanRetry(
            FleetLaunchState state,
            bool current,
            bool used,
            TimeSpan age)
        {
            return state ==
                    FleetLaunchState.Unsent &&
                current &&
                !used &&
                age >= TimeSpan.Zero &&
                age < TimeSpan.FromMinutes(1);
        }

        public static bool IsCompatibleRetryReply(
            AgentCommandReply reply,
            string failedOperationId,
            string package)
        {
            return reply?.IsAcceptedSuccess ==
                    true &&
                reply.OperationId !=
                    failedOperationId &&
                Guid.TryParseExact(
                    reply.OperationId,
                    "D",
                    out _) &&
                (
                    string.IsNullOrEmpty(
                        reply.PackageName) ||
                    string.Equals(
                        reply.PackageName,
                        package,
                        StringComparison.Ordinal));
        }
    }
}
