namespace ClinicDTO
{
    /// <summary>
    /// Request body for POST /api/Auth/forgot-password.
    /// </summary>
    public class ForgotPasswordRequestDTO
    {
        public string Email { get; set; } = string.Empty;
    }

    /// <summary>
    /// Request body for POST /api/Auth/reset-password.
    /// </summary>
    public class ResetPasswordRequestDTO
    {
        public string Email { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
    }
}
