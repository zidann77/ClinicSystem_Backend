using System.Net;
using System.Net.Mail;
using System.Text;

namespace BackendClinicProject.Services
{
    /// <summary>
    /// SMTP settings read from the "Smtp" section of appsettings.json
    /// (or from Smtp__* environment variables).
    /// </summary>
    public class SmtpSettings
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string FromEmail { get; set; } = string.Empty;
        public string FromName { get; set; } = "Clinic System";
    }

    /// <summary>
    /// Small wrapper around <see cref="SmtpClient"/> used by the
    /// Notifications API. Recipients are placed in BCC so a single email
    /// is delivered without exposing the address list to every recipient.
    /// </summary>
    public sealed class EmailService
    {
        private const int SmtpTimeoutMilliseconds = 25000;

        private readonly SmtpSettings _settings;
        private readonly ILogger<EmailService> _logger;

        public EmailService(EmailSettingsService settingsService, ILogger<EmailService> logger)
        {
            _settings = settingsService.GetSmtpSettings();
            _logger = logger;
        }

        public SmtpSettings Settings => _settings;

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(_settings.Host) &&
            _settings.Port > 0 &&
            !string.IsNullOrWhiteSpace(_settings.FromEmail) &&
            MailAddress.TryCreate(_settings.FromEmail, out _);

        public async Task SendAsync(
            IReadOnlyCollection<string> recipients,
            string subject,
            string body,
            CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
                throw new InvalidOperationException("Email service is not configured.");

            using var message = new MailMessage
            {
                From = new MailAddress(
                    _settings.FromEmail,
                    string.IsNullOrWhiteSpace(_settings.FromName) ? "Clinic System" : _settings.FromName),
                Subject = subject,
                Body = body,
                IsBodyHtml = false,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8
            };

            foreach (string recipient in recipients)
                message.Bcc.Add(new MailAddress(recipient));

            using var client = new SmtpClient(_settings.Host, _settings.Port)
            {
                EnableSsl = _settings.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Timeout = SmtpTimeoutMilliseconds
            };

            if (!string.IsNullOrWhiteSpace(_settings.UserName))
                client.Credentials = new NetworkCredential(_settings.UserName, _settings.Password);

            // SmtpClient.Timeout only applies to the synchronous Send path and is
            // ignored by SendMailAsync, so enforce the timeout through a linked
            // cancellation token as well. Without this a hanging SMTP server keeps
            // the HTTP request open indefinitely.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(SmtpTimeoutMilliseconds));

            try
            {
                await client.SendMailAsync(message, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new SmtpException(
                    SmtpStatusCode.GeneralFailure,
                    $"The mail server did not respond within {SmtpTimeoutMilliseconds / 1000} seconds.");
            }

            _logger.LogInformation(
                "Outgoing email \"{Subject}\" sent to {Count} recipient(s).",
                subject,
                recipients.Count);
        }
    }
}
