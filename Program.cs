using BackendClinicProject.GlobalClasses;
using BackendClinicProject.Services;
using ClinicBusinessLogic;
using ClinicDataAccess;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;
using System.Threading.RateLimiting;

namespace BackendClinicProject
{
    public class Program
    {
        // Name of the CORS policy used by the API (unchanged).
        private const string CorsPolicyName = "ClinicApiCorsPolicy";

        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            bool isDevelopment = builder.Environment.IsDevelopment();

            // ==============================
            // JWT settings — read from configuration (section "JWT"), NEVER hardcoded.
            // Sources: appsettings.{Environment}.json, environment variables
            // (JWT__SECRET_KEY, JWT__ISSUER, JWT__AUDIENCE, JWT__EXPIRY_MINUTES),
            // or launchSettings.json in local development.
            // ==============================

            string jwtSecretKey = builder.Configuration["JWT:SECRET_KEY"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(jwtSecretKey))
            {
                throw new InvalidOperationException(
                    "JWT configuration error: 'JWT:SECRET_KEY' is missing. " +
                    "Set it in appsettings.Development.json (dev) or in the JWT__SECRET_KEY environment variable (production).");
            }

            byte[] jwtSecretBytes = Encoding.UTF8.GetBytes(jwtSecretKey);
            if (jwtSecretBytes.Length < 32)
            {
                throw new InvalidOperationException(
                    "JWT configuration error: 'JWT:SECRET_KEY' must be at least 32 bytes (256 bits) long for HmacSha256.");
            }

            string jwtIssuer = string.IsNullOrWhiteSpace(builder.Configuration["JWT:ISSUER"])
                ? "ClinicApi"
                : builder.Configuration["JWT:ISSUER"]!;

            string jwtAudience = string.IsNullOrWhiteSpace(builder.Configuration["JWT:AUDIENCE"])
                ? "ClinicApiUsers"
                : builder.Configuration["JWT:AUDIENCE"]!;

            int jwtExpiryMinutes = builder.Configuration.GetValue<int?>("JWT:EXPIRY_MINUTES") ?? 30;
            if (jwtExpiryMinutes <= 0) jwtExpiryMinutes = 30;

            // ==============================
            // Database connection string — read from configuration, NEVER hardcoded.
            // Development: appsettings.Development.json.
            // Production: ConnectionStrings__DefaultConnection environment variable.
            // Fail fast if it is missing or empty.
            // ==============================

            string connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:DefaultConnection is not configured. " +
                    "Set it in appsettings.Development.json (dev) or in the ConnectionStrings__DefaultConnection environment variable (production).");
            }

            // Hand the connection string to the data-access layer (the static property
            // every clsXxxDataAccess.cs already reads).
            clsDataAccessSettings.ConnectionString = connectionString;

            // Tell the static clsJWT helper (used by AuthController to create tokens)
            // to use the exact same configuration.
            clsJWT.Configure(builder.Configuration);

            // ==============================
            // Services
            // ==============================

            builder.Services.AddControllers();
            builder.Services.AddEndpointsApiExplorer();

            // Email (SMTP) configuration
            builder.Services.AddScoped<EmailSettingsService>();
            builder.Services.AddScoped<EmailService>();

            // Swagger with Bearer auth (the UI itself is only enabled in Development, see below)
            builder.Services.AddSwaggerGen(options =>
            {
                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,
                    Scheme = "Bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Enter: Bearer {your JWT token}"
                });

                options.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                        new OpenApiSecurityScheme
                        {
                            Reference = new OpenApiReference
                            {
                                Type = ReferenceType.SecurityScheme,
                                Id = "Bearer"
                            }
                        },
                        new string[] {}
                    }
                });
            });

            // ==============================
            // JWT Authentication (same issuer/audience/key as clsJWT)
            // ==============================

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,

                        ValidIssuer = jwtIssuer,
                        ValidAudience = jwtAudience,

                        IssuerSigningKey = new SymmetricSecurityKey(jwtSecretBytes)
                    };
                });

            // ==============================
            // Authorization
            // ==============================

            builder.Services.AddAuthorization();

            // ==============================
            // CORS
            // Development: any origin is allowed so the static frontend (file://,
            //   Live Server, any local port) can call the API.
            // Production / Staging: only origins listed in "Cors:AllowedOrigins"
            //   (appsettings.Production.json or the CORS__ALLOWEDORIGINS__0, __1 ...
            //   environment variables) are allowed.
            // ==============================

            string[] allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                                      ?? Array.Empty<string>();

            if (!isDevelopment && allowedOrigins.Length == 0)
            {
                throw new InvalidOperationException(
                    "CORS configuration error: 'Cors:AllowedOrigins' is empty. " +
                    "Add the frontend URL(s) to appsettings.Production.json (for example \"https://clinic.example.com\").");
            }

            builder.Services.AddCors(options =>
            {
                options.AddPolicy(CorsPolicyName, policy =>
                {
                    if (isDevelopment)
                    {
                        policy
                            .AllowAnyOrigin()
                            .AllowAnyHeader()
                            .AllowAnyMethod();
                    }
                    else
                    {
                        policy
                            .WithOrigins(allowedOrigins)
                            .AllowAnyHeader()
                            .AllowAnyMethod();
                    }
                });
            });

            // ==============================
            // Rate limiting — brute-force protection per client IP
            // (fixed window, 1 minute). Policies are applied to AuthController
            // actions with [EnableRateLimiting("...")].
            //   LoginPolicy          ->  5 requests / minute / IP
            //   RefreshPolicy        -> 10 requests / minute / IP
            //   ForgotPasswordPolicy ->  3 requests / minute / IP
            //   ResetPasswordPolicy  ->  5 requests / minute / IP
            // ==============================

            builder.Services.AddRateLimiter(options =>
            {
                // Status code for rejected requests: 429 Too Many Requests.
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                // Builds a fixed-window limiter for one client IP under one policy.
                static RateLimitPartition<string> PerIp(
                    HttpContext context,
                    string policyName,
                    int permitLimit,
                    TimeSpan window)
                {
                    string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"{policyName}:{ip}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = permitLimit,
                            Window = window,
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                }

                options.AddPolicy("LoginPolicy", context =>
                    PerIp(context, "login", 5, TimeSpan.FromMinutes(1)));

                options.AddPolicy("RefreshPolicy", context =>
                    PerIp(context, "refresh", 10, TimeSpan.FromMinutes(1)));

                options.AddPolicy("ForgotPasswordPolicy", context =>
                    PerIp(context, "forgot-password", 3, TimeSpan.FromMinutes(1)));

                options.AddPolicy("ResetPasswordPolicy", context =>
                    PerIp(context, "reset-password", 5, TimeSpan.FromMinutes(1)));

                // Runs whenever a request is rejected with 429:
                // writes a SecurityLogs row and returns a friendly JSON error.
                options.OnRejected = async (context, cancellationToken) =>
                {
                    string ip = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    string endpoint = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";

                    clsSecurityLog.Log(
                        clsSecurityLog.EventRateLimitExceeded,
                        null,
                        null,
                        ip,
                        $"Endpoint: {endpoint}");

                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    context.HttpContext.Response.Headers.RetryAfter = "60";

                    await context.HttpContext.Response.WriteAsJsonAsync(
                        new { message = "Too many attempts, wait 1 minute before trying again." },
                        cancellationToken);
                };
            });

            var app = builder.Build();

            // ==============================
            // HTTP request pipeline
            // ==============================

            if (app.Environment.IsDevelopment())
            {
                // Swagger is ONLY enabled in Development.
                app.UseSwagger();
                app.UseSwaggerUI();
            }
            else
            {
                // Production / Staging hardening:

                // 1) Catch every unhandled exception, log the full details
                //    (Windows Event Log via clsLogger) and return only a generic message.
                app.UseExceptionHandler(errorApp =>
                {
                    errorApp.Run(async context =>
                    {
                        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
                        Exception? exception = exceptionFeature?.Error;

                        if (exception != null)
                        {
                            clsLogger.LogException(
                                exception,
                                $"Unhandled exception on {context.Request.Method} {context.Request.Path}");
                        }

                        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        await context.Response.WriteAsJsonAsync(new { message = "An error occurred." });
                    });
                });

                // 2) HSTS: tells browsers to always use HTTPS for this site.
                app.UseHsts();
            }

            app.UseHttpsRedirection();

            app.UseCors(CorsPolicyName);

            // UseRouting picks the endpoint (and reads its [EnableRateLimiting] attribute),
            // then UseRateLimiter applies the matching policy before the controller runs.
            app.UseRouting();
            app.UseRateLimiter();

            // ==============================
            // Authentication & Authorization
            // ==============================

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapControllers();

            app.Run();
        }
    }
}
