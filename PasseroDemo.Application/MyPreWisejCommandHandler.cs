using System;
using Passero.Framework.HttpHelper;
using Passero.Framework.JwtAuthHandler;

namespace PasseroDemo.Application
{
    /// <summary>Pure REST handler: no Wisej session and no login callback.</summary>
    public sealed class MyPreWisejCommandHandler : IJwtAuthenticatedApiHandler
    {
        public MyPreWisejCommandHandler(string route = "MYCMD")
        {
            if (string.IsNullOrWhiteSpace(route))
                throw new ArgumentException("An API route is required.", nameof(route));
            Definition = new PreWisejCommandDefinition
            {
                Name = route,
                RequiresHeaders = true,
                RequiresQueryString = false,
                RequiresBody = false
            };
        }

        public PreWisejCommandDefinition Definition { get; }

        public PreWisejCommandResult HandleAuthenticated(
            PreWisejRequestData request, JwtAuthenticationResult authentication)
        {
            if (authentication?.Principal?.Identity?.IsAuthenticated != true)
                return new PreWisejCommandResult { StatusCode = 401, Body = "Unauthorized" };

            return new PreWisejCommandResult
            {
                StatusCode = 200,
                ContentType = "text/plain; charset=utf-8",
                Body = "OK"
            };
        }
    }
}
