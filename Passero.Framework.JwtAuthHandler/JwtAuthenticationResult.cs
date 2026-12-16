namespace Passero.Framework.JwtAuthHandler
{
    public sealed class JwtAuthenticationResult
    {
        public string AuthToken { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        /// <summary>Signed, validated identity scoped to one HTTP request.</summary>
        public System.Security.Claims.ClaimsPrincipal Principal { get; set; }

        public System.DateTimeOffset ExpiresUtc { get; set; }

        public string PayloadJson { get; set; } = string.Empty;
    }
}