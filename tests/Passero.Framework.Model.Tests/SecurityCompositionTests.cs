using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests
{
    public sealed class SecurityCompositionTests
    {
        [Fact]
        public void MissingSecurityServiceAlwaysDeniesThroughGeneralPolicy()
        {
            var policy = new ModelAuthorizationPolicy(
                typeof(SecurityCompositionTests), typeof(SecurityCompositionTests), () => null);
            Assert.False(policy.Can(AccessPermission.Read));
            Assert.Throws<UnauthorizedAccessException>(() => policy.Demand(AccessPermission.Delete));
        }

        [Fact]
        public void ModelAndViewModelAuthorizationUseTheExistingAclScopes()
        {
            var service = new ScopeSecurityService();
            var policy = new ModelAuthorizationPolicy(
                typeof(SecurityCompositionTests), typeof(JwtRestApiAuthorizationTests), () => service);
            service.Denied = SecurityScope.ViewModel;
            Assert.False(policy.Can(AccessPermission.Read));
            service.Denied = null;
            Assert.True(policy.Can(AccessPermission.Read));
            Assert.Equal(AccessPermission.Read, service.LastPermission);
            Assert.Contains(SecurityScope.Model, service.Visited);
            Assert.Contains(SecurityScope.Repository, service.Visited);
            Assert.Contains(SecurityScope.ViewModel, service.Visited);
        }

        [Fact]
        public void ClaimsProviderUsesTrustedRequestPrincipalNotWisejSession()
        {
            ClaimsPrincipal current = null;
            var provider = new ClaimsSecurityPrincipalProvider(() => current);
            Assert.Contains(AuthenticationBuiltinIds.AnonymousRole, provider.GetEffectivePrincipalIds());
            Assert.DoesNotContain(AuthenticationBuiltinIds.AuthenticatedRole, provider.GetEffectivePrincipalIds());

            current = NewPrincipal("alice", "auditor");
            var alice = provider.GetEffectivePrincipalIds().ToArray();
            Assert.Contains("user:alice", alice);
            Assert.Contains("role:auditor", alice);
            Assert.Contains(AuthenticationBuiltinIds.AuthenticatedRole, alice);
            Assert.DoesNotContain(AuthenticationBuiltinIds.AnonymousRole, alice);

            current = NewPrincipal("bob", "reader");
            var bob = provider.GetEffectivePrincipalIds().ToArray();
            Assert.Contains("user:bob", bob);
            Assert.Contains("role:reader", bob);
            Assert.DoesNotContain("user:alice", bob);
            Assert.DoesNotContain("role:auditor", bob);
        }

        [Fact]
        public void ExplicitDisabledSecurityServicePreservesOptOutContract()
        {
            var policy = new ModelAuthorizationPolicy(
                typeof(SecurityCompositionTests), null,
                () => DisabledSecurityService.Instance);
            Assert.True(policy.Can(AccessPermission.Delete));
        }

        private static ClaimsPrincipal NewPrincipal(string user, string role)
        {
            return new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, user),
                new Claim(ClaimTypes.Role, role)
            }, "Bearer"));
        }

        private sealed class ScopeSecurityService : ISecurityService
        {
            public bool IsEnabled => true;
            public SecurityScope? Denied { get; set; }
            public AccessPermission LastPermission { get; private set; }
            public HashSet<SecurityScope> Visited { get; } = new HashSet<SecurityScope>();

            public bool IsAllowed(SecurityScope scope, string resourceId, AccessPermission requestedPermissions)
            {
                Visited.Add(scope);
                LastPermission = requestedPermissions;
                return scope != Denied;
            }
        }
    }
}
