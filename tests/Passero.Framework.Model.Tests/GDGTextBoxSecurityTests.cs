using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Passero.Framework.Base;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests
{
    public sealed class GDGTextBoxSecurityTests
    {
        public sealed class Record
        {
            public string Name { get; set; }
            public string ReadOnlyValue => "value";
            public string this[int i] => Name;
            public static string StaticValue => "static";
        }

        private sealed class ViewModel { }

        private static string ModelId => SecurityAuthorization.GetResourceId(typeof(Record));
        private static string ViewModelId => SecurityAuthorization.GetResourceId(typeof(ViewModel));
        private static string PropertyId => ModelId + ".Name";

        private static GDGTextBoxSecurityBinding Bind(Func<ISecurityService> resolve)
            => new GDGTextBoxSecurityBinding(
                new ModelAuthorizationPolicy(typeof(Record), typeof(ViewModel), resolve), nameof(Record.Name));

        private sealed class ScopeService : ISecurityService
        {
            internal readonly List<(SecurityScope Scope, string Resource, AccessPermission Permission)> Calls
                = new List<(SecurityScope, string, AccessPermission)>();
            internal Func<SecurityScope, string, AccessPermission, bool> Allow = (_, _, _) => true;
            public bool IsEnabled => true;

            public bool IsAllowed(SecurityScope scope, string resourceId, AccessPermission permission)
            {
                Calls.Add((scope, resourceId, permission));
                return Allow(scope, resourceId, permission);
            }
        }

        [Theory]
        [InlineData(SecurityScope.Model)]
        [InlineData(SecurityScope.Repository)]
        [InlineData(SecurityScope.ViewModel)]
        [InlineData(SecurityScope.Property)]
        public void ReadDenialAlwaysDisablesReadAndEdit(SecurityScope denied)
        {
            var service = new ScopeService
            {
                Allow = (scope, resource, permission) => scope != denied || permission != AccessPermission.Read
            };
            Assert.Equal((false, false), Bind(() => service).Evaluate());
        }

        [Theory]
        [InlineData(true, false, true, true)]
        [InlineData(false, true, true, true)]
        [InlineData(false, false, true, false)]
        [InlineData(true, true, false, false)]
        [InlineData(true, true, true, true)]
        public void EditingRequiresModelInsertOrWriteAndPropertyWrite(
            bool insert, bool update, bool propertyWrite, bool expected)
        {
            var service = new ScopeService
            {
                Allow = (scope, resource, permission) =>
                    permission == AccessPermission.Read ||
                    (scope == SecurityScope.Property ? permission == AccessPermission.Write && propertyWrite :
                        permission == AccessPermission.Insert ? insert : permission == AccessPermission.Write && update)
            };
            Assert.Equal((true, expected), Bind(() => service).Evaluate());
        }

        [Fact]
        public void UsesExistingScopeAndResourceNames()
        {
            var service = new ScopeService();
            Assert.Equal((true, true), Bind(() => service).Evaluate());
            Assert.Contains((SecurityScope.Model, ModelId, AccessPermission.Read), service.Calls);
            Assert.Contains((SecurityScope.Repository, ModelId, AccessPermission.Read), service.Calls);
            Assert.Contains((SecurityScope.ViewModel, ViewModelId, AccessPermission.Read), service.Calls);
            Assert.Contains((SecurityScope.Property, PropertyId, AccessPermission.Read), service.Calls);
            Assert.Contains((SecurityScope.Property, PropertyId, AccessPermission.Write), service.Calls);
        }

        [Fact]
        public void MissingServiceAndProviderFailureFailClosed()
        {
            Assert.Equal((false, false), Bind(() => null).Evaluate());
            Assert.Equal((false, false), Bind(() => throw new InvalidOperationException()).Evaluate());
            var service = new ScopeService { Allow = (_, _, _) => throw new InvalidOperationException() };
            Assert.Equal((false, false), Bind(() => service).Evaluate());
        }

        [Fact]
        public void ExplicitDisabledServiceRetainsFrameworkOptOut()
        {
            Assert.Equal((true, true), Bind(() => DisabledSecurityService.Instance).Evaluate());
        }

        [Fact]
        public void ServiceIsResolvedOncePerEvaluationAndNeverCached()
        {
            ISecurityService service = new ScopeService();
            int resolves = 0;
            var binding = Bind(() => { resolves++; return service; });
            Assert.Equal((true, true), binding.Evaluate());
            Assert.Equal(1, resolves);
            service = null;
            Assert.Equal((false, false), binding.Evaluate());
            Assert.Equal(2, resolves);
            service = new ScopeService();
            Assert.Equal((true, true), binding.Evaluate());
            Assert.Equal(3, resolves);
        }

        [Theory]
        [InlineData("")]
        [InlineData("Missing")]
        [InlineData("StaticValue")]
        [InlineData("Item")]
        [InlineData("name")]
        public void InvalidPropertyCannotBind(string name)
        {
            var policy = new ModelAuthorizationPolicy(typeof(Record), null, () => new ScopeService());
            Assert.Throws<ArgumentException>(() => new GDGTextBoxSecurityBinding(policy, name));
        }

        [Fact]
        public void MissingPolicyCannotBind()
        {
            Assert.Throws<ArgumentNullException>(() => new GDGTextBoxSecurityBinding(null, nameof(Record.Name)));
        }

        [Fact]
        public void TwoIndependentPrincipalContextsAndExplicitDeny()
        {
            var acl = new AccessControlList();
            foreach (var scope in new[] { SecurityScope.Model, SecurityScope.Repository, SecurityScope.ViewModel })
            {
                var id = scope == SecurityScope.ViewModel ? ViewModelId : ModelId;
                acl.Add(new AccessControlEntry("user:alice", scope, id, AccessPermission.FullControl, AccessControlEffect.Allow));
                acl.Add(new AccessControlEntry("user:bob", scope, id, AccessPermission.Read, AccessControlEffect.Allow));
            }
            acl.Add(new AccessControlEntry("user:alice", SecurityScope.Property, PropertyId,
                AccessPermission.Read | AccessPermission.Write, AccessControlEffect.Allow));
            acl.Add(new AccessControlEntry("user:bob", SecurityScope.Property, PropertyId,
                AccessPermission.Read, AccessControlEffect.Allow));

            ClaimsPrincipal first = Principal("alice");
            ClaimsPrincipal second = Principal("bob");
            var a = Bind(() => new AccessControlSecurityService(new ClaimsSecurityPrincipalProvider(() => first), new FixedAcl(acl)));
            var b = Bind(() => new AccessControlSecurityService(new ClaimsSecurityPrincipalProvider(() => second), new FixedAcl(acl)));

            Assert.Equal((true, true), a.Evaluate());
            Assert.Equal((true, false), b.Evaluate());
            acl.Add(new AccessControlEntry("user:alice", SecurityScope.Property, PropertyId, AccessPermission.Write, AccessControlEffect.Deny));
            Assert.Equal((true, false), a.Evaluate());
            first = new ClaimsPrincipal(new ClaimsIdentity());
            Assert.Equal((false, false), a.Evaluate());
            Assert.Equal((true, false), b.Evaluate());
        }

        [Fact]
        public void GetterOnlyPropertyIsNotEditable()
        {
            var policy = new ModelAuthorizationPolicy(typeof(Record), null, () => new ScopeService());
            var binding = new GDGTextBoxSecurityBinding(policy, nameof(Record.ReadOnlyValue));
            Assert.Equal((true, false), binding.Evaluate());
        }

        [Fact]
        public void UnboundControlPreservesLegacyBehavior()
        {
            using var control = new GDGTextBox { Visible = false, ReadOnly = true };
            control.VisibilityAllowedUsers = new List<string> { "alice" };
            control.EditabilityAllowedUsers = new List<string> { "bob" };
            control.EnableVisibilityCheck = true;
            control.EnableEditabilityCheck = true;
            control.ApplySecurityRules();
            Assert.False(control.Visible);
            Assert.True(control.ReadOnly);

            control.Visible = true;
            control.ReadOnly = false;
            control.ApplySecurityRules();
            Assert.True(control.Visible);
            Assert.False(control.ReadOnly);
        }

        [Fact]
        public void BoundControlMapsCurrentPolicyAndLegacyFlagsCannotBypassDenial()
        {
            ISecurityService service = new ScopeService();
            var policy = new ModelAuthorizationPolicy(typeof(Record), typeof(ViewModel), () => service);
            using var control = new GDGTextBox();
            control.BindSecurityPolicy(policy, nameof(Record.Name));
            Assert.True(control.Visible);
            Assert.False(control.ReadOnly);

            service = new ScopeService { Allow = (scope, resource, permission) => permission == AccessPermission.Read };
            control.ApplySecurityRules();
            Assert.True(control.Visible);
            Assert.True(control.ReadOnly);

            service = null;
            control.EnableVisibilityCheck = true;
            control.EnableEditabilityCheck = true;
            control.VisibilityAllowedUsers = new List<string> { "*" };
            control.EditabilityAllowedUsers = new List<string> { "*" };
            control.EnableVisibilityCheck = false;
            control.EnableEditabilityCheck = false;
            Assert.False(control.Visible);
            Assert.True(control.ReadOnly);

            // Failed rebinding must not replace the previous policy.
            Assert.Throws<ArgumentException>(() => control.BindSecurityPolicy(policy, "Missing"));
            service = new ScopeService();
            control.ApplySecurityRules();
            Assert.True(control.Visible);
            Assert.False(control.ReadOnly);
        }

        private static ClaimsPrincipal Principal(string name)
            => new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, name) }, "test"));

        private sealed class FixedAcl : IAccessControlListProvider
        {
            private readonly AccessControlList acl;
            internal FixedAcl(AccessControlList acl) => this.acl = acl;
            public AccessControlList GetAccessControlList(SecurityScope scope, string resourceId) => acl;
        }
    }
}
