using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;

namespace BackendClinicProject.Services
{
    /// <summary>
    /// Resolves the effective SMTP settings for the clinic. Values saved from
    /// the Settings page (database) win over the "Smtp" section in
    /// appsettings.json, so the administrator can change them without a
    /// restart.
    /// </summary>
    public sealed class EmailSettingsService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailSettingsService> _logger;

        public EmailSettingsService(IConfiguration configuration, ILogger<EmailSettingsService> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        private string EncryptionKey =>
            _configuration["Security:EncryptionKey"] ?? "clinic-default-key";

        private SmtpSettings ConfigFallback =>
            _configuration.GetSection("Smtp").Get<SmtpSettings>() ?? new SmtpSettings();

        /// <summary>Stored settings (database), or null when nothing was saved yet.</summary>
        private clsEmailSettings? LoadStored()
        {
            try
            {
                return clsEmailSettings.Load(EncryptionKey);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load the stored email settings; falling back to appsettings.json.");
                return null;
            }
        }

        public SmtpSettings GetSmtpSettings()
        {
            clsEmailSettings? stored = LoadStored();

            if (stored != null && stored.IsConfigured)
            {
                return new SmtpSettings
                {
                    Host = stored.Host,
                    Port = stored.Port,
                    EnableSsl = stored.EnableSsl,
                    UserName = stored.UserName,
                    Password = stored.Password,
                    FromEmail = stored.FromEmail,
                    FromName = stored.FromName
                };
            }

            SmtpSettings fallback = ConfigFallback;

            // If the administrator explicitly saved an (incomplete) row, prefer
            // it over stale appsettings values so the UI reflects reality.
            if (stored != null)
            {
                return new SmtpSettings
                {
                    Host = stored.Host,
                    Port = stored.Port,
                    EnableSsl = stored.EnableSsl,
                    UserName = stored.UserName,
                    Password = stored.Password,
                    FromEmail = stored.FromEmail,
                    FromName = stored.FromName
                };
            }

            return fallback;
        }

        public EmailSettingsDTO GetForClient()
        {
            SmtpSettings settings = GetSmtpSettings();

            return new EmailSettingsDTO
            {
                Host = settings.Host,
                Port = settings.Port,
                EnableSsl = settings.EnableSsl,
                UserName = settings.UserName,
                FromEmail = settings.FromEmail,
                FromName = settings.FromName,
                HasPassword = !string.IsNullOrEmpty(settings.Password),
                Configured = !string.IsNullOrWhiteSpace(settings.Host) &&
                             settings.Port > 0 &&
                             !string.IsNullOrWhiteSpace(settings.FromEmail)
            };
        }

        public bool Save(EmailSettingsDTO dto)
        {
            clsEmailSettings? existing = LoadStored();

            string password;
            if (dto.ClearPassword)
                password = string.Empty;
            else if (!string.IsNullOrEmpty(dto.Password))
                password = dto.Password;
            else
                password = existing?.Password ?? string.Empty;

            var entity = new clsEmailSettings
            {
                Host = (dto.Host ?? string.Empty).Trim(),
                Port = dto.Port,
                EnableSsl = dto.EnableSsl,
                UserName = (dto.UserName ?? string.Empty).Trim(),
                Password = password,
                FromEmail = (dto.FromEmail ?? string.Empty).Trim(),
                FromName = string.IsNullOrWhiteSpace(dto.FromName) ? "Clinic System" : dto.FromName.Trim()
            };

            return entity.Save(EncryptionKey);
        }
    }
}
