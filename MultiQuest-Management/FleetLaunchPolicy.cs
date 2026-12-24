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
