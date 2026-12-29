using BackendClinicProject.GlobalClasses;
using BackendClinicProject.Services;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net.Mail;
using System.Security.Claims;

namespace BackendClinicProject.Controllers
{
    /// <summary>
    /// Sends in-app notifications (currently email) to system users.
    /// Only administrators may use these endpoints, and the recipient list is
    /// restricted to email addresses that belong to existing users so the
    /// endpoint cannot be used as an open relay.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class NotificationsController : ControllerBase
    {
        private const int MaxRecipients = 100;
        private const int MaxSubjectLength = 150;
        private const int MaxMessageLength = 2000;

        private readonly EmailService _emailService;

        public NotificationsController(EmailService emailService)
        {
            _emailService = emailService;
        }

        /// <summary>
        /// Tells the frontend whether SMTP is configured, so the UI can warn the
        /// administrator instead of failing only when they press "Send".
        /// </summary>
        [HttpGet("EmailStatus")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public IActionResult EmailStatus()
        {
            return Ok(new
            {
                configured = _emailService.IsConfigured,
                host = _emailService.Settings.Host,
                fromEmail = _emailService.Settings.FromEmail
            });
        }

        /// <summary>
        /// Sends a plain-text email to the supplied user email addresses.
        /// </summary>
        [HttpPost("SendEmail")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status502BadGateway)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SendEmail(
            [FromBody] SendEmailRequestDTO request,
            CancellationToken cancellationToken)
        {
            if (request == null)
                return BadRequest("Request body is required.");

            string subject = (request.Subject ?? string.Empty).Trim();
            string message = (request.Message ?? string.Empty).Trim();

            if (subject.Length == 0)
                return BadRequest("Subject is required.");

            if (subject.Length > MaxSubjectLength)
                return BadRequest($"Subject must be {MaxSubjectLength} characters or less.");

            if (subject.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                return BadRequest("Subject cannot contain line breaks.");

            if (message.Length == 0)
                return BadRequest("Message is required.");

            if (message.Length > MaxMessageLength)
                return BadRequest($"Message must be {MaxMessageLength} characters or less.");

            // Normalise and validate every address.
            var recipients = new List<string>();
            var invalid = new List<string>();

            foreach (string raw in request.Emails ?? new List<string>())
            {
                string value = (raw ?? string.Empty).Trim();
                if (value.Length == 0) continue;

                if (!MailAddress.TryCreate(value, out MailAddress? parsed))
                {
                    invalid.Add(value);
                    continue;
                }

                recipients.Add(parsed.Address);
            }

            recipients = recipients
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (invalid.Count > 0)
                return BadRequest($"Invalid email address(es): {string.Join(", ", invalid)}");

            if (recipients.Count == 0)
                return BadRequest("At least one recipient is required.");

            if (recipients.Count > MaxRecipients)
                return BadRequest($"Too many recipients (maximum {MaxRecipients}).");

            try
            {
                // Only addresses that belong to an existing user are allowed.
                HashSet<string> knownEmails = clsUser.GetAllUsers_FullDAata()
                    .Where(u => !string.IsNullOrWhiteSpace(u.Email))
                    .Select(u => u.Email.Trim())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                List<string> unknown = recipients
                    .Where(r => !knownEmails.Contains(r))
                    .ToList();

                if (unknown.Count > 0)
                    return BadRequest($"These addresses do not belong to a system user: {string.Join(", ", unknown)}");

                if (!_emailService.IsConfigured)
                {
                    return StatusCode(StatusCodes.Status503ServiceUnavailable,
                        "The email service is not configured on the server. Add the \"Smtp\" section to appsettings.json.");
                }

                await _emailService.SendAsync(recipients, subject, message, cancellationToken);

                // W7: audit the admin action - recipient count + subject only,
                // never the message body or the recipients' email addresses.
                LogAdminAction(
                    "NotificationSent",
                    $"Notification sent to {recipients.Count} recipient{(recipients.Count == 1 ? "" : "s")} with subject \"{subject}\"");

                return Ok(new
                {
                    sent = recipients.Count,
                    recipients
                });
            }
            catch (SmtpException ex)
            {
                clsLogger.LogException(ex, "SMTP failure while sending an email to users.");
                return StatusCode(StatusCodes.Status502BadGateway,
                    $"The mail server rejected the message: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                clsLogger.LogException(ex, "Email service is not configured.");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, ex.Message);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Unexpected error while sending an email to users.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An unexpected error occurred while sending the email.");
            }
        }

        /// <summary>
        /// W7: writes one SecurityLogs row for an admin action. The acting user
        /// comes from the JWT claims, never from the request body.
        /// </summary>
        private void LogAdminAction(string eventType, string details)
        {
            int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int id) ? id : null;
            string? userName = User.FindFirstValue(ClaimTypes.Name);
            string ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            clsSecurityLog.Log(
                eventType: eventType,
                userId: userId,
                username: userName,
                ipAddress: ipAddress,
                details: details);
        }
    }
}
