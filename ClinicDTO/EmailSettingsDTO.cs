namespace ClinicDTO
{
    /// <summary>
    /// SMTP configuration entered by the clinic administrator on the
    /// Settings page. The password is never returned to the client; only
    /// <see cref="HasPassword"/> is exposed.
    /// </summary>
    public class EmailSettingsDTO
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string UserName { get; set; } = string.Empty;
        public string FromEmail { get; set; } = string.Empty;
        public string FromName { get; set; } = "Clinic System";

        /// <summary>Plain password supplied by the client (write-only).</summary>
        public string? Password { get; set; }

        /// <summary>Set to true to remove the saved password.</summary>
        public bool ClearPassword { get; set; }

        /// <summary>Encrypted password stored in the database.</summary>
        public string PasswordEncrypted { get; set; } = string.Empty;

        public bool HasPassword { get; set; }
        public bool Configured { get; set; }
    }

    public class TestEmailRequestDTO
    {
        public string? Email { get; set; }
    }
}
