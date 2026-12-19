using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using SecurityLayer;
using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace BackendClinicProject.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private const int ResetCodeLifetimeMinutes = 10;
        private const int MaxResetAttempts = 5;

        private sealed class ResetCodeEntry
        {
            public int UserID { get; init; }
            public string Code { get; init; } = string.Empty;
            public DateTime ExpiresAtUtc { get; init; }
            public int Attempts { get; set; }
        }

        // DEMO storage: codes live in memory and are lost on restart.
        // A production implementation should store a hashed code with an expiry
        // in the database (or a cache) and support only one active code per user.
        private static readonly ConcurrentDictionary<string, ResetCodeEntry> _resetCodes =
            new(StringComparer.OrdinalIgnoreCase);

        [HttpPost("login")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult Login([FromBody] LoginRequestDTO request)
        {
            try
            {
                // Step 1: Find the user by Username
                var user = clsUser.Login(request.Username);

                // If no user is found, return 401 Unauthorized
                if (user == null)
                    return Unauthorized("Invalid credentials");

                // Step 2: Verify the password using your custom clsPasswordHasher
                bool isValidPassword = clsPasswordHasher.VerifyPassword(request.Password, user.Password);

                if (!isValidPassword)
                    return Unauthorized("Invalid credentials");

                // Step 3: Fetch the user's role
                //var role = clsRole.Find(user.RoleID ?? 0);
                //string roleName = role != null ? role.RoleName : "User";


                // Step 4: Create claims
                //var claims = new[]
                //{
                //    new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
                //    new Claim(ClaimTypes.Name, user.UserName),
                //    new Claim(ClaimTypes.Role, user.RoleName)
                //};
                var claims = new[]
{
    new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
    new Claim(ClaimTypes.Name, user.UserName),
    new Claim(ClaimTypes.Role, user.RoleName),
    new Claim("PersonID", user.PersonINFO.PersonID.ToString())
                };
                // Step 5: Create key
                var key = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("THIS_IS_A_VERY_SECRET_KEY_123456789_MUST_BE_LONG"));

                // Step 6: Define signing credentials
                var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

                // Step 7: Create JWT token
                var token = new JwtSecurityToken(
                    issuer: "ClinicApi",
                    audience: "ClinicApiUsers",
                    claims: claims,
                    expires: DateTime.Now.AddMinutes(30),
                    signingCredentials: creds
                );

                // Step 8: Return the serialized JWT token
                return Ok(new
                {
                    token = new JwtSecurityTokenHandler().WriteToken(token)
                });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred during login process.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        /// <summary>
        /// Step 1 of the reset flow: verifies that an active account exists for the
        /// email and issues a 6-digit, 10-minute verification code.
        /// </summary>
        /// <remarks>
        /// DEMO MODE: the code is returned in the response so the frontend can show
        /// it on screen. In production, remove it from the response and deliver it
        /// by email/SMS, and return the same generic message for unknown emails so
        /// the endpoint cannot be used to enumerate accounts.
        /// </remarks>
        [HttpPost("forgot-password")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult ForgotPassword([FromBody] ForgotPasswordRequestDTO request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Email))
                return BadRequest("Email is required.");

            string email = request.Email.Trim();

            try
            {
                var user = clsUser.GetAllUsers_FullDAata()
                    .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u.Email) &&
                                         string.Equals(u.Email.Trim(), email, StringComparison.OrdinalIgnoreCase));

                if (user == null)
                    return NotFound("No account is registered with this email.");

                if (!user.Active)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        "This account is deactivated. Please contact your administrator.");

                string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

                _resetCodes[email] = new ResetCodeEntry
                {
                    UserID = user.ID,
                    Code = code,
                    ExpiresAtUtc = DateTime.UtcNow.AddMinutes(ResetCodeLifetimeMinutes)
                };

                return Ok(new
                {
                    email,
                    code, // DEMO ONLY — see remarks above.
                    expiresInMinutes = ResetCodeLifetimeMinutes,
                    demo = true
                });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while issuing a password-reset code.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }

        /// <summary>
        /// Step 2 of the reset flow: validates the code and replaces the password.
        /// </summary>
        [HttpPost("reset-password")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult ResetPassword([FromBody] ResetPasswordRequestDTO request)
        {
            if (request == null ||
                string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Code) ||
                string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return BadRequest("Email, code and new password are required.");
            }

            if (request.Code.Length != 6 || !request.Code.All(char.IsDigit))
                return BadRequest("The verification code must be exactly 6 digits.");

            if (request.NewPassword.Length < 8)
                return BadRequest("The new password must be at least 8 characters long.");

            string email = request.Email.Trim();

            if (!_resetCodes.TryGetValue(email, out ResetCodeEntry? entry))
                return BadRequest("Request a new verification code first.");

            if (DateTime.UtcNow > entry.ExpiresAtUtc)
            {
                _resetCodes.TryRemove(email, out _);
                return BadRequest("The verification code has expired. Please request a new one.");
            }

            entry.Attempts++;
            if (entry.Attempts > MaxResetAttempts)
            {
                _resetCodes.TryRemove(email, out _);
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    "Too many attempts. Please request a new code.");
            }

            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(entry.Code),
                    Encoding.UTF8.GetBytes(request.Code)))
            {
                // 400 (not 401) so the frontend doesn't treat this as a lost session.
                return BadRequest("Incorrect verification code.");
            }

            try
            {
                if (!clsUser.UpdatePassword(entry.UserID, request.NewPassword))
                {
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        "Could not update the password. Please try again.");
                }

                _resetCodes.TryRemove(email, out _);
                return Ok(new { message = "Password updated successfully." });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while resetting a password.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }

        /// <summary>
        /// Changes the password of the signed-in user. Requires a valid JWT and the
        /// current password, so it is safe to expose to every authenticated role.
        /// </summary>
        [Authorize]
        [HttpPost("change-password")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult ChangePassword([FromBody] ChangePasswordRequestDTO request)
        {
            if (request == null ||
                string.IsNullOrWhiteSpace(request.CurrentPassword) ||
                string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return BadRequest("Current and new password are required.");
            }

            if (request.NewPassword.Length < 8)
                return BadRequest("The new password must be at least 8 characters long.");

            if (request.NewPassword == request.CurrentPassword)
                return BadRequest("The new password must be different from the current one.");

            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int userID))
                return Unauthorized("Invalid session.");

            try
            {
                var user = clsUser.Find(userID);

                if (user == null)
                    return Unauthorized("Invalid session.");

                if (!user.Active)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        "This account is deactivated. Please contact your administrator.");

                if (!clsPasswordHasher.VerifyPassword(request.CurrentPassword, user.Password))
                    return BadRequest("Your current password is incorrect.");

                if (!clsUser.UpdatePassword(userID, request.NewPassword))
                {
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        "Could not update the password. Please try again.");
                }

                return Ok(new { message = "Password updated successfully." });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while changing a password.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }
    }
}
