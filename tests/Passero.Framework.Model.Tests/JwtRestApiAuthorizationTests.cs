using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Passero.Framework.HttpHelper;
using Passero.Framework.Jwt;
using Passero.Framework.JwtAuthHandler;
using Xunit;

namespace Passero.Framework.Model.Tests
{
    public sealed class JwtRestApiAuthorizationTests
    {
        private const string Secret = "phase21-test-standalone-jwt-secret-at-least-32-bytes";
        private static readonly JwtAuthenticationOptions Options = new JwtAuthenticationOptions
        {
            SecretKey = Secret, Issuer = "phase21-tests", Audience = "rest-clients"
        };

        private static string Token(string user)
        {
            return new JwtManager(Secret, Options.Issuer, Options.Audience)
                .CreateToken(new[] { new Claim(ClaimTypes.Name, user) }, expireMinutes: 5);
        }

        private static PreWisejRequestData Request(string path, string token = null)
        {
            var request = new PreWisejRequestData { Path = path, Method = "GET" };
            if (!string.IsNullOrWhiteSpace(token))
                request.Headers["Authorization"] = "Bearer " + token;
            return request;
        }

        [Fact]
        public void ArbitraryNestedRouteAuthenticatesWithoutWisejSessionOrCookie()
        {
            var handler = new RecordingApiHandler("services/orders");
            var router = new PreWisejCommandRouter(
                new Dictionary<string, IPreWisejCommandHandler>
                {
                    ["services"] = new JwtProtectedPreWisejCommandHandler(
                        new RecordingApiHandler("services"), Options),
                    ["services/orders"] = new JwtProtectedPreWisejCommandHandler(handler, Options)
                });

            Assert.True(router.TryGetDefinition("/services/orders/42", out var definition));
            Assert.Equal("services/orders", definition.Name);
            Assert.True(router.TryHandle(Request("/services/orders/42", Token("alice")), out var response));
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("alice", response.Body);
            Assert.Equal(1, handler.Calls);

            // Segment boundaries must not accidentally route ordersX to orders.
            Assert.True(router.TryGetDefinition("/services/ordersX", out var other));
            Assert.Equal("services", other.Name);
            Assert.False(router.TryGetDefinition("/resource.wx/api", out _));
        }

        [Fact]
        public void InteractiveCookieNeverAuthenticatesAnApiRequest()
        {
            var handler = new RecordingApiHandler("services/orders");
            var router = CreateRouter(handler);
            var request = Request("/services/orders/7");
            request.Headers["Cookie"] = ".AspNetCore.Cookies=some-interactive-ticket";
            Assert.True(router.TryHandle(request, out var response));
            Assert.Equal(401, response.StatusCode);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public void InvalidBearerAndTamperedPayloadAreRejectedBeforeBusinessHandler()
        {
            var handler = new RecordingApiHandler("services/orders");
            var router = CreateRouter(handler);

            Assert.True(router.TryHandle(Request("/services/orders/7", "invalid.token"), out var badToken));
            Assert.Equal(401, badToken.StatusCode);

            var request = Request("/services/orders/7", Token("alice"));
            request.Headers["X-Payload-Token"] = "tampered.payload.jwt";
            Assert.True(router.TryHandle(request, out var invalidPayload));
            Assert.Equal(401, invalidPayload.StatusCode);
            Assert.Equal(0, handler.Calls);

            var wrongAudienceToken = new JwtManager(Secret, Options.Issuer, "another-audience")
                .CreateToken(new[] { new Claim(ClaimTypes.Name, "alice") }, 5);
            Assert.True(router.TryHandle(Request("/services/orders/7", wrongAudienceToken), out var wrongAudience));
            Assert.Equal(401, wrongAudience.StatusCode);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task ConcurrentRequestsDoNotSharePrincipalOrSession()
        {
            var handler = new RecordingApiHandler("operations/executions");
            var router = CreateRouter(handler, "operations/executions");
            var tasks = Enumerable.Range(0, 20).Select(index => Task.Run(() =>
            {
                var user = "user" + index;
                Assert.True(router.TryHandle(
                    Request("/operations/executions/" + index, Token(user)), out var result));
                Assert.Equal(200, result.StatusCode);
                Assert.Equal(user, result.Body);
            }));
            await Task.WhenAll(tasks);
            Assert.Equal(20, handler.Calls);
        }

        private static PreWisejCommandRouter CreateRouter(RecordingApiHandler handler,
            string route = "services/orders")
        {
            return new PreWisejCommandRouter(new Dictionary<string, IPreWisejCommandHandler>
            {
                [route] = new JwtProtectedPreWisejCommandHandler(handler, Options)
            });
        }

        private sealed class RecordingApiHandler : IJwtAuthenticatedApiHandler
        {
            private int _calls;

            public RecordingApiHandler(string name)
            {
                Definition = new PreWisejCommandDefinition { Name = name, RequiresHeaders = true };
            }

            public int Calls => System.Threading.Volatile.Read(ref _calls);
            public PreWisejCommandDefinition Definition { get; }

            public PreWisejCommandResult HandleAuthenticated(
                PreWisejRequestData request, JwtAuthenticationResult identity)
            {
                System.Threading.Interlocked.Increment(ref _calls);
                return new PreWisejCommandResult
                {
                    StatusCode = 200,
                    Body = identity.Principal.Identity.Name
                };
            }
        }
    }
}
