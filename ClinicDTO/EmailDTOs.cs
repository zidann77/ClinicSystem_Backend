using System.Collections.Generic;

namespace ClinicDTO
{
    /// <summary>
    /// Payload used by the "Email Users" screen to send a plain-text message
    /// to a list of user email addresses.
    /// </summary>
    public class SendEmailRequestDTO
    {
        public List<string>? Emails { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }
}
