using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SecurityLayer;
using System.Collections.Concurrent;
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
        private static readonly ConcurrentDictionary<string, ResetCodeEntry> _resetCodes =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Client IP used in the SecurityLogs audit trail.</summary>
        private string ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        // ============================================================
        // LOGIN
        // Rate limit: 5 requests per minute per IP ("LoginPolicy").
        // ============================================================
        [HttpPost("login")]
        [EnableRateLimiting("LoginPolicy")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status423Locked)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult Login([FromBody] LoginRequestDTO request)
        {
            string ip = ClientIp;
            string attemptedUsername = request?.Username?.Trim() ?? string.Empty;
            string attemptedPassword = request?.Password ?? string.Empty;

            try
            {
                // 1. Find the user by Username
                var user = clsUser.Login(attemptedUsername);
                if (user == null)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventLoginFail, null, attemptedUsername, ip, "Unknown username");
                    return Unauthorized("Invalid credentials");
                }

                // 2. Account lockout check (Gap 2) - runs BEFORE the password check.
                //    The lockout state lives in the database, so it survives restarts.
                var lockout = clsUser.GetAccountLockout(user.UserID);
                DateTime utcNow = DateTime.UtcNow;

                if (lockout.LockedUntil.HasValue && lockout.LockedUntil.Value > utcNow)
                {
                    TimeSpan remaining = lockout.LockedUntil.Value - utcNow;
                    int minutesLeft = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
                    int retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));

                    // Retry-After tells clients how many seconds to wait.
                    Response.Headers["Retry-After"] = retryAfterSeconds.ToString();

                    clsSecurityLog.Log(clsSecurityLog.EventLoginFail, user.UserID, user.UserName, ip,
                        "Login attempt while account is locked");

                    return StatusCode(StatusCodes.Status423Locked,
                        $"Account locked. Try again in {minutesLeft} minute{(minutesLeft == 1 ? "" : "s")}.");
                }

                // 3. Verify the password
                bool isValidPassword = clsPasswordHasher.VerifyPassword(attemptedPassword, user.Password);
                if (!isValidPassword)
                {
                    // Count the wrong password in the database. On the 5th failure
                    // the stored procedure sets LockedUntil = now + 15 minutes.
                    var afterFailure = clsUser.IncrementFailedLogin(user.UserID);
                    bool isNowLocked = afterFailure.LockedUntil.HasValue
                                       && afterFailure.LockedUntil.Value > DateTime.UtcNow;

                    clsSecurityLog.Log(clsSecurityLog.EventLoginFail, user.UserID, user.UserName, ip,
                        isNowLocked ? "Wrong password - account locked" : "Wrong password");

                    if (isNowLocked)
                    {
                        clsSecurityLog.Log(clsSecurityLog.EventAccountLocked, user.UserID, user.UserName, ip,
                            $"Account locked for {clsUser.LockoutMinutes} minutes after {clsUser.MaxFailedAttempts} failed login attempts");
                    }

                    return Unauthorized("Invalid credentials");
                }

                // 4. Reject deactivated accounts (checked after the password so the
                //    endpoint cannot be used to discover which accounts exist).
                if (!user.Active)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventAccountDeactivated, user.UserID, user.UserName, ip,
                        "Login attempt on inactive account");
                    return StatusCode(StatusCodes.Status403Forbidden,
                        "This account is deactivated. Please contact your administrator.");
                }

                // 5. Correct password: clear the failed-login counter and any expired lock.
                bool accountWasLocked = lockout.LockedUntil.HasValue;
                clsUser.ResetFailedLogin(user.UserID);
                if (accountWasLocked)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventAccountUnlocked, user.UserID, user.UserName, ip,
                        "Account unlocked after a successful login");
                }

                // 6. Generate JWT via helper (reads Jwt settings from configuration)
                string jwt = clsJWT.Gen(user);

                // 7. Generate Refresh Token
                var refresh = clsRefreshToken.Create(user.UserID);
                if (refresh == null)
                    return StatusCode(500, "Could not create refresh token.");

                clsSecurityLog.Log(clsSecurityLog.EventLoginSuccess, user.UserID, user.UserName, ip,
                    $"Role: {user.RoleName}");

                // 8. Return both
                return Ok(new
                {
                    token = jwt,
                    refreshToken = refresh.Token,
                    expiresIn = clsJWT.ExpiryMinutesValue * 60
                });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred during login process.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }

        // ============================================================
        // FORGOT PASSWORD (Step 1 of reset flow)
        // Rate limit: 3 requests per minute per IP ("ForgotPasswordPolicy").
        // ============================================================
        [HttpPost("forgot-password")]
        [EnableRateLimiting("ForgotPasswordPolicy")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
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
                    code, // DEMO ONLY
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

        // ============================================================
        // RESET PASSWORD (Step 2 of reset flow)
        // Rate limit: 5 requests per minute per IP ("ResetPasswordPolicy").
        // ============================================================
        [HttpPost("reset-password")]
        [EnableRateLimiting("ResetPasswordPolicy")]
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
                return BadRequest("Incorrect verification code.");
            }

            try
            {
                if (!clsUser.UpdatePassword(entry.UserID, request.NewPassword))
                {
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        "Could not update the password. Please try again.");
                }

                clsSecurityLog.Log(clsSecurityLog.EventPasswordReset, entry.UserID, email, ClientIp,
                    "Password reset with verification code");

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

        // ============================================================
        // CHANGE PASSWORD (for signed-in user)
        // ============================================================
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

                clsSecurityLog.Log(clsSecurityLog.EventPasswordChange, userID, user.UserName, ClientIp,
                    "Password changed by signed-in user");

                return Ok(new { message = "Password updated successfully." });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while changing a password.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }

        // ============================================================
        // REFRESH TOKEN
        // Rate limit: 10 requests per minute per IP ("RefreshPolicy").
        // ============================================================
        [HttpPost("refresh")]
        [EnableRateLimiting("RefreshPolicy")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        public IActionResult Refresh([FromBody] RefreshRequestDTO request)
        {
            string ip = ClientIp;

            try
            {
                if (request == null || string.IsNullOrWhiteSpace(request.RefreshToken))
                {
                    clsSecurityLog.Log(clsSecurityLog.EventRefreshFail, null, null, ip, "Refresh token is missing");
                    return Unauthorized("Refresh token is required.");
                }

                var stored = clsRefreshToken.Find(request.RefreshToken);
                if (stored == null)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventRefreshFail, null, null, ip, "Refresh token not found");
                    return Unauthorized("Invalid or expired refresh token.");
                }

                if (!stored.IsValid())
                {
                    clsSecurityLog.Log(clsSecurityLog.EventRefreshFail, stored.UserID, null, ip,
                        "Refresh token expired or revoked");
                    return Unauthorized("Invalid or expired refresh token.");
                }

                var user = clsUser.Find(stored.UserID);
                if (user == null)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventRefreshFail, stored.UserID, null, ip, "User not found");
                    return Unauthorized("User not found or inactive.");
                }

                if (!user.Active)
                {
                    clsSecurityLog.Log(clsSecurityLog.EventRefreshFail, user.UserID, user.UserName, ip, "User is inactive");
                    return Unauthorized("User not found or inactive.");
                }

                // Revoke the old refresh token (rotation)
                stored.Revoke();

                // Issue a new JWT + Refresh Token
                string newJwt = clsJWT.Gen(user);
                var newRefresh = clsRefreshToken.Create(user.UserID);
                if (newRefresh == null)
                    return StatusCode(500, "Could not create refresh token.");

                clsSecurityLog.Log(clsSecurityLog.EventRefreshSuccess, user.UserID, user.UserName, ip,
                    "Access token refreshed");

                return Ok(new
                {
                    token = newJwt,
                    refreshToken = newRefresh.Token,
                    expiresIn = clsJWT.ExpiryMinutesValue * 60
                });
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while refreshing a token.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "An error occurred while processing the request.");
            }
        }
    }
}
