using System;
using Passero.Framework.HttpHelper;

namespace Passero.Framework.JwtAuthHandler
{
    /// <summary>An authenticated REST handler, with request-local principal.</summary>
    public interface IJwtAuthenticatedApiHandler
    {
        PreWisejCommandDefinition Definition { get; }
        PreWisejCommandResult HandleAuthenticated(
            PreWisejRequestData request, JwtAuthenticationResult authentication);
    }

    /// <summary>
    /// Uses the existing PreWisejCommandRouter for authenticated API calls.
    /// Does not accept interactive cookies, create a session or mutate
    /// any global login state.
    /// </summary>
    public sealed class JwtProtectedPreWisejCommandHandler : IPreWisejCommandHandler
    {
        private readonly IJwtAuthenticatedApiHandler _handler;
        private readonly JwtAuthenticationOptions _options;

        public JwtProtectedPreWisejCommandHandler(
            IJwtAuthenticatedApiHandler handler, JwtAuthenticationOptions options)
        {
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public PreWisejCommandDefinition Definition => _handler.Definition;

        public bool TryHandle(PreWisejRequestData request, out PreWisejCommandResult result)
        {
            if (request == null ||
                !JwtAuthHandler.TryValidateRequest(request.Path, request.Headers,
                    _options, out var identity, isPreWisejCommand: true) ||
                identity?.Principal?.Identity?.IsAuthenticated != true)
            {
                result = new PreWisejCommandResult
                {
                    StatusCode = 401, Body = "Unauthorized"
                };
                return true;
            }

            result = _handler.HandleAuthenticated(request, identity) ??
                new PreWisejCommandResult
                {
                    StatusCode = 500, Body = "API handler returned no response."
                };
            return true;
        }
    }
}
