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
    /// Clinic-wide settings. Currently exposes the SMTP configuration used by
    /// the "Email Users" feature. Only administrators can read or change it.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class SettingsController : ControllerBase
    {
        private readonly EmailSettingsService _settingsService;
        private readonly EmailService _emailService;

        public SettingsController(EmailSettingsService settingsService, EmailService emailService)
        {
            _settingsService = settingsService;
            _emailService = emailService;
        }

        [HttpGet("Email")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public IActionResult GetEmailSettings()
        {
            return Ok(ToClient(_settingsService.GetForClient()));
        }

        [HttpPut("Email")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult UpdateEmailSettings([FromBody] EmailSettingsDTO request)
        {
            if (request == null)
                return BadRequest("Request body is required.");

            string host = (request.Host ?? string.Empty).Trim();
            string userName = (request.UserName ?? string.Empty).Trim();
            string fromEmail = (request.FromEmail ?? string.Empty).Trim();
            string fromName = (request.FromName ?? string.Empty).Trim();

            if (host.Length == 0)
                return BadRequest("SMTP host is required.");

            if (host.Length > 255)
                return BadRequest("SMTP host must be 255 characters or less.");

            if (request.Port < 1 || request.Port > 65535)
                return BadRequest("Port must be between 1 and 65535.");

            if (fromEmail.Length == 0)
                return BadRequest("From email is required.");

            if (!MailAddress.TryCreate(fromEmail, out _))
                return BadRequest("From email is not a valid email address.");

            if (userName.Length > 255)
                return BadRequest("SMTP username must be 255 characters or less.");

            if (fromName.Length > 150)
                return BadRequest("From name must be 150 characters or less.");

            if (request.EnableSsl && request.Port == 465)
            {
                return BadRequest(
                    "Port 465 requires implicit SSL, which this server does not support. " +
                    "Use port 587 with SSL enabled (STARTTLS) instead.");
            }

            try
            {
                _settingsService.Save(new EmailSettingsDTO
                {
                    Host = host,
                    Port = request.Port,
                    EnableSsl = request.EnableSsl,
                    UserName = userName,
                    Password = request.Password,
                    ClearPassword = request.ClearPassword,
                    FromEmail = fromEmail,
                    FromName = fromName
                });

                // W7: audit the admin change. Never include the SMTP password.
                LogAdminAction(
                    "EmailSettingsUpdated",
                    $"SMTP settings updated for {fromEmail}");

                return Ok(ToClient(_settingsService.GetForClient()));
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while saving the email settings.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while saving the email settings.");
            }
        }

        /// <summary>
        /// Shapes the response so the encrypted password never leaves the server.
        /// </summary>
        private static object ToClient(EmailSettingsDTO settings) => new
        {
            host = settings.Host,
            port = settings.Port,
            enableSsl = settings.EnableSsl,
            userName = settings.UserName,
            fromEmail = settings.FromEmail,
            fromName = settings.FromName,
            hasPassword = settings.HasPassword,
            configured = settings.Configured
        };

        [HttpPost("Email/Test")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status502BadGateway)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SendTestEmail(
            [FromBody] TestEmailRequestDTO? request,
            CancellationToken cancellationToken)
        {
            if (!_emailService.IsConfigured)
            {
                LogAdminAction("EmailSettingsTested", "Test email failed (email service not configured)");
                return BadRequest("Save a host and a From email before sending a test message.");
            }

            string? requested = request?.Email?.Trim();
            string fromEmail = _emailService.Settings.FromEmail.Trim();

            string recipient = string.IsNullOrWhiteSpace(requested) ? fromEmail : requested;

            if (!MailAddress.TryCreate(recipient, out MailAddress? parsed))
            {
                LogAdminAction("EmailSettingsTested", "Test email failed (invalid recipient address)");
                return BadRequest("The test email address is not valid.");
            }

            recipient = parsed.Address;

            // Allow a test to the sender address or to any registered user.
            bool allowed = string.Equals(recipient, fromEmail, StringComparison.OrdinalIgnoreCase);
            if (!allowed)
            {
                try
                {
                    allowed = clsUser.GetAllUsers_FullDAata()
                        .Where(u => !string.IsNullOrWhiteSpace(u.Email))
                        .Any(u => string.Equals(u.Email.Trim(), recipient, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex)
                {
                    clsLogger.LogException(ex, "Could not verify the test email recipient.");
                }
            }

            if (!allowed)
            {
                LogAdminAction(
                    "EmailSettingsTested",
                    $"Test email to {recipient} failed (recipient not allowed)");
                return BadRequest("For safety, test emails can only be sent to the sender address or a registered user.");
            }

            try
            {
                string body =
                    "This is a test message from the Clinic system.\r\n\r\n" +
                    $"SMTP host: {_emailService.Settings.Host}:{_emailService.Settings.Port}\r\n" +
                    $"From: {fromEmail}\r\n" +
                    $"Sent at: {DateTime.Now:yyyy-MM-dd HH:mm}\r\n\r\n" +
                    "If you received this message, your email settings are working.";

                await _emailService.SendAsync(new[] { recipient }, "Clinic email settings test", body, cancellationToken);

                // W7: record the test attempt result (target address only).
                LogAdminAction(
                    "EmailSettingsTested",
                    $"Test email to {recipient} succeeded");

                return Ok(new
                {
                    sent = true,
                    to = recipient,
                    message = "Test email sent successfully."
                });
            }
            catch (SmtpException ex)
            {
                clsLogger.LogException(ex, "SMTP failure while sending a test email.");
                LogAdminAction(
                    "EmailSettingsTested",
                    $"Test email to {recipient} failed (SMTP rejection)");
                return StatusCode(StatusCodes.Status502BadGateway,
                    $"The mail server rejected the message: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                LogAdminAction(
                    "EmailSettingsTested",
                    $"Test email to {recipient} failed (email service unavailable)");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, ex.Message);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Unexpected error while sending a test email.");
                LogAdminAction(
                    "EmailSettingsTested",
                    $"Test email to {recipient} failed (unexpected error)");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An unexpected error occurred while sending the test email.");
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
