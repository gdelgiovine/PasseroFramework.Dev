using System;
using System.Collections.Specialized;
using System.Globalization;
using System.Security.Claims;
using Passero.Framework.Base;
using Passero.Framework.JwtAuthHandler;
using Wisej.Web;

namespace PasseroDemo.Application
{
    internal static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// Utilizza l'identità JWT autenticata indipendentemente dalla URL Wisej.
        /// </summary>
        static void Main(NameValueCollection args)
        {
       
       
            // The JWT cookie is bound to the HTTP client before UseWisej()
            // processes the originally requested application URL. Only a
            // JWT-marked, non-expired identity can bypass the login page.
            var principal = Wisej.Web.Application.User as ClaimsPrincipal;
            if (principal?.Identity?.IsAuthenticated == true &&
                string.Equals(principal.FindFirst("passero:auth-source")?.Value,
                    "jwt", StringComparison.Ordinal) &&
                long.TryParse(principal.FindFirst("passero:jwt-exp")?.Value,
                    NumberStyles.None, CultureInfo.InvariantCulture, out var expirationUnix))
            {
                DateTimeOffset expiryUtc;
                try { expiryUtc = DateTimeOffset.FromUnixTimeSeconds(expirationUnix); }
                catch (ArgumentOutOfRangeException) { expiryUtc = DateTimeOffset.MinValue; }

                if (expiryUtc > DateTimeOffset.UtcNow &&
                    !string.IsNullOrWhiteSpace(principal.Identity.Name))
                {
                    var name = principal.Identity.Name;
                    AuthenticatedSecuritySession.SignIn(
                        new AuthenticatedSecurityIdentity(name, "JWT"), expiryUtc);
                    var configuration = new Passero.Framework.ConfigurationManager();
                    configuration.AddSessionConfigurationKeyValue("General", "CurrentUser", name);
                    Wisej.Web.Application.Session["ConfigurationManager"] = configuration;
                    var main = new MainPage { ConfigurationManager = configuration };
                    main.SetDesktop();
                    main.Show();
                    return;
                }
            }

            var loginPage = new LoginPage();
            loginPage.ID = DateTime.Now.ToString();
            loginPage.Show();
        }
    }
}
