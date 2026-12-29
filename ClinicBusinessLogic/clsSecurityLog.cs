using ClinicDataAccess;
using ClinicDTO;

namespace ClinicBusinessLogic
{
    /// <summary>
    /// Business layer for the SecurityLogs audit trail.
    /// Callers use clsSecurityLog.Log(...) — it never throws, so a logging
    /// failure can never break login / refresh / password-reset flows.
    /// </summary>
    public static class clsSecurityLog
    {
        // ---------- Event type names (keep exactly as written) ----------
        public const string EventLoginSuccess = "LoginSuccess";
        public const string EventLoginFail = "LoginFail";
        public const string EventRefreshSuccess = "RefreshSuccess";
        public const string EventRefreshFail = "RefreshFail";
        public const string EventPasswordChange = "PasswordChange";
        public const string EventPasswordReset = "PasswordReset";
        public const string EventAccountDeactivated = "AccountDeactivated";
        public const string EventRateLimitExceeded = "RateLimitExceeded";

        // Gap 2: account lockout (5 wrong passwords -> 15 minute lock)
        public const string EventAccountLocked = "AccountLocked";
        public const string EventAccountUnlocked = "AccountUnlocked";

        /// <summary>
        /// Writes one audit row. Any error is swallowed on purpose
        /// (auditing must never stop the main request from finishing).
        /// </summary>
        public static void Log(string eventType, int? userId, string? username, string? ipAddress, string? details = null)
        {
            try
            {
                var dto = new SecurityLogDTO
                {
                    EventType = string.IsNullOrWhiteSpace(eventType) ? "Unknown" : eventType.Trim(),
                    UserID = userId,
                    Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
                    IPAddress = string.IsNullOrWhiteSpace(ipAddress) ? "unknown" : ipAddress.Trim(),
                    Details = details
                };

                clsSecurityLogDataAccess.InsertLog(dto);
            }
            catch
            {
                // Intentionally ignored — see the class comment.
            }
        }

        /// <summary>
        /// Gap 3: audit helper for successful create / update / delete actions.
        /// EventType is built from the mapping entity + action, for example:
        ///   "Patient" + "Created" = "PatientCreated"
        ///   "Invoice" + "Deleted" = "InvoiceDeleted"
        /// Used entities: Person, Patient, Doctor, Appointment, MedicalRecord,
        /// Invoice, User, Role. Actions: Created, Updated, Deleted.
        /// Details is short and human readable: "Patient #42 created".
        /// </summary>
        public static void LogEntityAction(string entity, string action, int entityId,
            int? userId, string? username, string? ipAddress)
        {
            string eventType = $"{entity}{action}";
            string details = $"{entity} #{entityId} {action.ToLowerInvariant()}";
            Log(eventType, userId, username, ipAddress, details);
        }

        /// <summary>
        /// Newest audit rows (for a future admin-only endpoint / report).
        /// Returns an empty list when the table is missing or the query fails.
        /// </summary>
        public static List<SecurityLogDTO> GetRecentLogs(int count = 100)
        {
            try
            {
                return clsSecurityLogDataAccess.GetRecentLogs(count);
            }
            catch
            {
                return new List<SecurityLogDTO>();
            }
        }

        /// <summary>
        /// Cleanup helper: removes rows older than <paramref name="olderThanDays"/> days.
        /// Returns the number of deleted rows (0 on failure).
        /// </summary>
        public static int DeleteOldLogs(int olderThanDays = 90)
        {
            try
            {
                return clsSecurityLogDataAccess.DeleteOldLogs(olderThanDays);
            }
            catch
            {
                return 0;
            }
        }
    }
}
