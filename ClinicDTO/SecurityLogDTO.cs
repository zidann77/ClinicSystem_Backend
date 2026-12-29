using System;

namespace ClinicDTO
{
    /// <summary>
    /// One row of the SecurityLogs audit table (login attempts, token refreshes,
    /// password changes, rate-limit rejections ...).
    /// </summary>
    public class SecurityLogDTO
    {
        public int ID { get; set; }
        public string EventType { get; set; } = string.Empty;
        public int? UserID { get; set; }
        public string? Username { get; set; }
        public string IPAddress { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
        public string? Details { get; set; }
    }
}
