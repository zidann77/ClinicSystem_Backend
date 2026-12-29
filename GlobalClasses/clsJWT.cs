using ClinicBusinessLogic;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace BackendClinicProject.GlobalClasses
{
    /// <summary>
    /// Creates the JWT access tokens.
    /// The secret key, issuer, audience and expiry are read from configuration
    /// (section "JWT"): appsettings.{Environment}.json or environment variables
    /// such as JWT__SECRET_KEY (which maps to JWT:SECRET_KEY).
    /// Call clsJWT.Configure(configuration) once at startup.
    /// </summary>
    public static class clsJWT
    {
        // HmacSha256 needs a key of at least 256 bits (32 bytes).
        private const int MinimumSecretKeyBytes = 32;

        private static string _secretKey = string.Empty;
        private static string _issuer = "ClinicApi";
        private static string _audience = "ClinicApiUsers";
        private static int _expiryMinutes = 30;
        private static bool _isConfigured = false;

        /// <summary>
        /// Number of minutes until a token expires.
        /// </summary>
        public static int ExpiryMinutesValue => _expiryMinutes;

        /// <summary>
        /// Reads the "JWT" section from configuration (called once from Program.cs).
        /// Throws a clear exception when the secret is missing or shorter than 32 bytes,
        /// so the app fails at startup instead of running with a null/weak key.
        /// </summary>
        public static void Configure(IConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            string? secretKey = configuration["JWT:SECRET_KEY"];
            if (string.IsNullOrWhiteSpace(secretKey))
            {
                throw new InvalidOperationException(
                    "JWT configuration error: 'JWT:SECRET_KEY' is missing. " +
                    "Set it in appsettings.Development.json (dev) or in the JWT__SECRET_KEY environment variable (production).");
            }

            if (Encoding.UTF8.GetByteCount(secretKey) < MinimumSecretKeyBytes)
            {
                throw new InvalidOperationException(
                    $"JWT configuration error: 'JWT:SECRET_KEY' must be at least {MinimumSecretKeyBytes} bytes (256 bits) " +
                    "long for HmacSha256. Set a longer value in JWT:SECRET_KEY / JWT__SECRET_KEY.");
            }

            string? issuer = configuration["JWT:ISSUER"];
            string? audience = configuration["JWT:AUDIENCE"];
            int? expiryMinutes = configuration.GetValue<int?>("JWT:EXPIRY_MINUTES");

            _secretKey = secretKey;
            _issuer = string.IsNullOrWhiteSpace(issuer) ? "ClinicApi" : issuer;
            _audience = string.IsNullOrWhiteSpace(audience) ? "ClinicApiUsers" : audience;
            _expiryMinutes = (expiryMinutes.HasValue && expiryMinutes.Value > 0) ? expiryMinutes.Value : 30;
            _isConfigured = true;
        }

        /// <summary>
        /// Generates a JWT for the given user (same claims as before).
        /// </summary>
        public static string Gen(clsUser user)
        {
            if (user == null)
                throw new ArgumentNullException(nameof(user));

            if (!_isConfigured)
            {
                throw new InvalidOperationException(
                    "clsJWT.Configure(configuration) must be called at startup before clsJWT.Gen().");
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.Role, user.RoleName),
                new Claim("PersonID", user.PersonINFO.PersonID.ToString())
            };

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secretKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var token = new JwtSecurityToken(
                issuer: _issuer,
                audience: _audience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(_expiryMinutes),
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
