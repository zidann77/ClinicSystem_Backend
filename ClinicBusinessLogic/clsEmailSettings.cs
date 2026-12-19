using ClinicDataAccess;
using ClinicDTO;
using SecurityLayer;

namespace ClinicBusinessLogic
{
    /// <summary>
    /// Business entity for the clinic's SMTP settings. The password is
    /// encrypted with the application security key before it is stored.
    /// </summary>
    public class clsEmailSettings
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string FromEmail { get; set; } = string.Empty;
        public string FromName { get; set; } = "Clinic System";

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(Host) &&
            Port > 0 &&
            !string.IsNullOrWhiteSpace(FromEmail);

        public static clsEmailSettings? Load(string encryptionKey)
        {
            EmailSettingsDTO? dto = clsEmailSettingsDataAccess.Get();
            if (dto == null) return null;

            string password = string.Empty;
            if (!string.IsNullOrWhiteSpace(dto.PasswordEncrypted))
            {
                try
                {
                    password = clsAesEncryptionService.Decrypt(dto.PasswordEncrypted, encryptionKey);
                }
                catch
                {
                    // A changed encryption key (or corrupt value) must not break
                    // the whole settings page; the administrator can re-enter it.
                    password = string.Empty;
                }
            }

            return new clsEmailSettings
            {
                Host = dto.Host,
                Port = dto.Port,
                EnableSsl = dto.EnableSsl,
                UserName = dto.UserName,
                Password = password,
                FromEmail = dto.FromEmail,
                FromName = dto.FromName
            };
        }

        public bool Save(string encryptionKey)
        {
            var dto = new EmailSettingsDTO
            {
                Host = Host,
                Port = Port,
                EnableSsl = EnableSsl,
                UserName = UserName,
                FromEmail = FromEmail,
                FromName = FromName,
                PasswordEncrypted = string.IsNullOrEmpty(Password)
                    ? string.Empty
                    : clsAesEncryptionService.Encrypt(Password, encryptionKey)
            };

            return clsEmailSettingsDataAccess.Save(dto);
        }
    }
}
