using System;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Passero.Framework.Jwt;
using Passero.Framework.JwtAuthHandler;
using JwtHandler = Passero.Framework.JwtAuthHandler.JwtAuthHandler;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// HTTPS/Kestrel validation of bearer-to-cookie authentication on arbitrary
/// application paths. A real Wisej 4.1 browser session remains a separate gate.
/// </summary>
public sealed class JwtArbitraryUrlAuthenticationTests
{
    private const string Secret = "passero-jwt-phase20-local-only-secret-32-bytes-plus";
    private static readonly JwtAuthenticationOptions Options = new()
    {
        SecretKey = Secret, Issuer = "passero-security-tests", Audience = "passero-browser-client"
    };

    private static string Token(string user, int minutes = 5)
        => new JwtManager(Secret, Options.Issuer, Options.Audience)
            .CreateToken(new[] { new Claim(ClaimTypes.Name, user) }, expireMinutes: minutes);

    [Fact]
    public void EmptySubjectAndInvalidSigningKeyAreRejectedForAnyPath()
    {
        var noSubject = new JwtManager(Secret, Options.Issuer, Options.Audience)
            .CreateToken(expireMinutes: 5);
        var headers = new NameValueCollection { ["Authorization"] = "Bearer " + noSubject };
        Assert.False(JwtHandler.TryValidateRequest(
            "/customers/42", headers, Options, out _, isPreWisejCommand: true));

        headers["Authorization"] = "Bearer " + Token("alice");
        Assert.False(JwtHandler.TryValidateRequest(
            "/reports/annual", headers,
            new JwtAuthenticationOptions
            {
                SecretKey = "too-short",
                Issuer = Options.Issuer,
                Audience = Options.Audience
            }, out _, isPreWisejCommand: true));

        Assert.True(JwtHandler.TryValidateRequest(
            "/any/path/defined/by/wisej", headers, Options,
            out var valid, isPreWisejCommand: true));
        Assert.Equal("alice", valid.UserName);
        Assert.InRange(valid.ExpiresUtc, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(6));
    }

    [Fact]
    public async Task BearerOverPlainHttpIsDeniedWithoutSettingCookies()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Path = "/customers/42";
        context.Request.Headers["Authorization"] = "Bearer " + Token("alice");
        context.Response.Body = new System.IO.MemoryStream();
        await JwtUrlAuthenticationMiddleware.HandleAsync(
            context, _ => Task.CompletedTask, Options);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task TwoBrowserCookieJarsStayIndependentOnArbitraryHttpsSchemeUrls()
    {
        // ASP.NET Core TestServer exercises real authentication middleware,
        // cookie encryption/validation and independent client request headers.
        // HTTPS is the declared request scheme; there is no TLS socket here.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.SlidingExpiration = false;
            });

        await using var app = builder.Build();
        app.UseAuthentication();
        app.Use((ctx, next) =>
            JwtUrlAuthenticationMiddleware.HandleAsync(ctx, next, Options));
        app.Run(async ctx =>
        {
            var who = ctx.User.Identity?.IsAuthenticated == true
                ? ctx.User.Identity.Name ?? "missing"
                : "anonymous";
            await ctx.Response.WriteAsync(ctx.Request.Path + "|" + who);
        });

        await app.StartAsync();
        try
        {
            HttpClient Client()
            {
                var client = app.GetTestClient();
                client.BaseAddress = new Uri("https://localhost");
                return client;
            }

            using var alice = Client();
            using var bob = Client();
            Assert.Equal("/customers/42|anonymous",
                await alice.GetStringAsync("/customers/42"));
            Assert.Equal("/reports/2026|anonymous",
                await bob.GetStringAsync("/reports/2026"));

            using var aliceRequest = new HttpRequestMessage(
                HttpMethod.Get, "/customers/42");
            aliceRequest.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", Token("alice", 2));
            using var aliceResponse = await alice.SendAsync(aliceRequest);
            Assert.Equal(HttpStatusCode.OK, aliceResponse.StatusCode);
            Assert.Equal("/customers/42|alice",
                await aliceResponse.Content.ReadAsStringAsync());
            var aliceSetCookie = Assert.Single(
                aliceResponse.Headers.GetValues("Set-Cookie"));
            Assert.Contains("httponly", aliceSetCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", aliceSetCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Secret, aliceSetCookie);
            Assert.True(alice.DefaultRequestHeaders.TryAddWithoutValidation(
                "Cookie", aliceSetCookie.Split(';')[0]));
            Assert.Equal("/other/arbitrary/path|alice",
                await alice.GetStringAsync("/other/arbitrary/path"));
            Assert.Equal("/other/arbitrary/path|anonymous",
                await bob.GetStringAsync("/other/arbitrary/path"));

            using var bobRequest = new HttpRequestMessage(HttpMethod.Get, "/reports/2026");
            bobRequest.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", Token("bob"));
            using var bobResponse = await bob.SendAsync(bobRequest);
            Assert.Equal(HttpStatusCode.OK, bobResponse.StatusCode);
            Assert.Equal("/reports/2026|bob",
                await bobResponse.Content.ReadAsStringAsync());
            var bobSetCookie = Assert.Single(
                bobResponse.Headers.GetValues("Set-Cookie"));
            Assert.True(bob.DefaultRequestHeaders.TryAddWithoutValidation(
                "Cookie", bobSetCookie.Split(';')[0]));
            Assert.Equal("/customers/42|bob",
                await bob.GetStringAsync("/customers/42"));
            Assert.Equal("/reports/2026|alice",
                await alice.GetStringAsync("/reports/2026"));

            using var invalid = new HttpRequestMessage(HttpMethod.Get, "/reports/2026");
            invalid.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", "invalid.token");
            using var rejected = await bob.SendAsync(invalid);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
            Assert.False(rejected.Headers.Contains("Set-Cookie"));

            using var legacy = new HttpRequestMessage(HttpMethod.Get, "/MYCMD");
            legacy.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", Token("alice"));
            using var legacyResponse = await alice.SendAsync(legacy);
            Assert.Equal(HttpStatusCode.OK, legacyResponse.StatusCode);
            Assert.Equal("OK", await legacyResponse.Content.ReadAsStringAsync());
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
