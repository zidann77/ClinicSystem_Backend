namespace ClinicDTO
{
    /// <summary>
    /// Request body for POST /api/Auth/change-password.
    /// Used by the signed-in user from the Settings dialog.
    /// </summary>
    public class ChangePasswordRequestDTO
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
    }
}
