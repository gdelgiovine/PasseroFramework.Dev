#if NET
using System;
using System.Collections.Specialized;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace Passero.Framework.JwtAuthHandler
{
    /// <summary>
    /// Authenticate a JWT presented to ANY Wisej application URL.
    /// Preserve the URL and bind a short-lived protected cookie to the
    /// calling browser, without writing to Wisej.Application.Session.
    /// </summary>
    public static class JwtUrlAuthenticationMiddleware
    {
        public static async Task HandleAsync(
            HttpContext context, RequestDelegate next, JwtAuthenticationOptions options)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (next == null) throw new ArgumentNullException(nameof(next));

            var path = context.Request.Path.Value ?? string.Empty;
            var legacyAlias = string.Equals(path, "/JWTAUTH", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(path, "/MYCMD", StringComparison.OrdinalIgnoreCase);
            var authorization = context.Request.Headers["Authorization"].ToString();
            if (string.IsNullOrWhiteSpace(authorization))
            {
                if (legacyAlias)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsync("Unauthorized");
                    return;
                }
                await next(context);
                return;
            }

            if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Unsupported authorization");
                return;
            }

            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("HTTPS required");
                return;
            }

            if (options == null ||
                (options.Certificate == null &&
                 (string.IsNullOrWhiteSpace(options.SecretKey) ||
                  Encoding.UTF8.GetByteCount(options.SecretKey) < 32)) ||
                string.IsNullOrWhiteSpace(options.Issuer) ||
                string.IsNullOrWhiteSpace(options.Audience))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsync("JWT authentication not configured");
                return;
            }

            var headers = new NameValueCollection
            {
                ["Authorization"] = authorization,
                ["X-Payload-Token"] = context.Request.Headers["X-Payload-Token"].ToString()
            };
            if (!JwtAuthHandler.TryValidateRequest(path, headers, options,
                    out var validated, isPreWisejCommand: true))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Unauthorized");
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var expires = validated.ExpiresUtc < now.AddMinutes(30)
                ? validated.ExpiresUtc : now.AddMinutes(30);
            if (expires <= now)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("JWT expired");
                return;
            }

            var identity = new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, validated.UserName),
                    new Claim(ClaimTypes.Name, validated.UserName),
                    new Claim("passero:auth-source", "jwt"),
                    // Wisej authorization must not outlive the shorter cookie
                    // ticket even if the original JWT is valid for longer.
                    new Claim("passero:jwt-exp", expires.ToUnixTimeSeconds()
                        .ToString(System.Globalization.CultureInfo.InvariantCulture)),
                },
                CookieAuthenticationDefaults.AuthenticationScheme);

            var principal = new ClaimsPrincipal(identity);
            // Data Protection encrypts/signs the cookie ticket. Never embed
            // the original JWT or the application payload in claims.
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                principal, new AuthenticationProperties
                {
                    IssuedUtc = now,
                    ExpiresUtc = expires,
                    IsPersistent = false,
                    AllowRefresh = false,
                });
            context.User = principal;
            context.Response.Headers["Cache-Control"] = "no-store";

            if (legacyAlias)
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("OK");
                return;
            }

            // Route is unchanged: Wisej resolves Default.html or configured
            // allowedRoutes. No special /JWTAUTH path is required.
            await next(context);
        }
    }
}
#endif
