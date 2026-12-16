using System;
using System.Collections.Generic;
using Passero.Framework;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

// SecurityAuthorization has a process-global compatibility switch. Keep tests
// that change it isolated from tests in other collections.
[CollectionDefinition("SecurityAuthorizationPolicy", DisableParallelization = true)]
public sealed class SecurityAuthorizationPolicyCollection { }

[Collection("SecurityAuthorizationPolicy")]
public sealed class SecurityAuthorizationSafetyTests
{
    [Fact]
    public void MissingServiceDeniesRepositoryOperationWhenFailClosedEnabled()
    {
        WithFailClosed(true, () =>
        {
            var error = Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    null!, typeof(ModelStub), null!, AccessPermission.Write));
            Assert.Contains("no security service configured", error.Message);
        });
    }

    [Fact]
    public void MissingServiceDeniesDirectPermissionCheckWhenFailClosedEnabled()
    {
        WithFailClosed(true, () =>
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.Demand(
                    null!, SecurityScope.Model, "TestModel", AccessPermission.Read)));
    }

    [Fact]
    public void MissingServicePreservesLegacyOptionalSecurityWhenFailClosedDisabled()
    {
        WithFailClosed(false, () =>
        {
            SecurityAuthorization.DemandRepositoryOperation(
                null!, typeof(ModelStub), null!, AccessPermission.Read);
            SecurityAuthorization.Demand(
                null!, SecurityScope.Model, "TestModel", AccessPermission.Read);
        });
    }

    [Fact]
    public void ExplicitlyDisabledServiceRemainsAnExplicitCompatibilityChoice()
    {
        WithFailClosed(true, () =>
            SecurityAuthorization.DemandRepositoryOperation(
                DisabledSecurityService.Instance, typeof(ModelStub), null!,
                AccessPermission.Read));
    }

    [Fact]
    public void EnabledServiceChecksModelRepositoryAndViewModelPermissions()
    {
        var service = new RecordingSecurityService(allow: true);
        SecurityAuthorization.DemandRepositoryOperation(
            service, typeof(ModelStub), typeof(ViewModel<ModelStub>),
            AccessPermission.Insert);

        Assert.Equal(new[] {
            SecurityScope.Model, SecurityScope.Repository, SecurityScope.ViewModel
        }, service.CheckedScopes);
    }

    [Fact]
    public void EnabledServiceDenialOnRepositoryIsNotBypassed()
    {
        var service = new RecordingSecurityService(
            allow: true, deniedScope: SecurityScope.Repository);

        Assert.Throws<UnauthorizedAccessException>(() =>
            SecurityAuthorization.DemandRepositoryOperation(
                service, typeof(ModelStub), typeof(ViewModel<ModelStub>),
                AccessPermission.Delete));

        Assert.Equal(new[] { SecurityScope.Model, SecurityScope.Repository },
            service.CheckedScopes);
    }

    [Fact]
    public void AccessControlDenyOverridesBroadAllow()
    {
        var acl = new AccessControlList();
        acl.Add(new AccessControlEntry(
            WellKnownPrincipalIds.Everyone, SecurityScope.Model, "TestResource",
            AccessPermission.FullControl, AccessControlEffect.Allow));
        acl.Add(new AccessControlEntry(
            "user01", SecurityScope.Model, "TestResource",
            AccessPermission.Write, AccessControlEffect.Deny));

        Assert.True(acl.IsAllowed(new[] { "user01" },
            SecurityScope.Model, "TestResource", AccessPermission.Read));
        Assert.False(acl.IsAllowed(new[] { "user01" },
            SecurityScope.Model, "TestResource", AccessPermission.Write));
    }

    [Fact]
    public void AccessControlMissingPermissionFailsClosed()
    {
        var acl = new AccessControlList();
        acl.Add(new AccessControlEntry(
            "user01", SecurityScope.Model, "TestResource",
            AccessPermission.Read, AccessControlEffect.Allow));

        Assert.False(acl.IsAllowed(new[] { "user01" },
            SecurityScope.Model, "TestResource", AccessPermission.Insert));
        Assert.False(acl.IsAllowed(new[] { "unknown" },
            SecurityScope.Model, "TestResource", AccessPermission.Read));
    }

    [Fact]
    public void ValidPasswordHashVerifiesAndRejectsIncorrectPassword()
    {
        LocalPasswordHasher.CreateHash("valid password", out var salt, out var hash);

        Assert.True(LocalPasswordHasher.Verify(
            "valid password", salt, hash, LocalPasswordHasher.DefaultIterations));
        Assert.False(LocalPasswordHasher.Verify(
            "wrong password", salt, hash, LocalPasswordHasher.DefaultIterations));
    }

    [Fact]
    public void InvalidOrTruncatedPersistedPasswordHashReturnsFalseInsteadOfThrowing()
    {
        LocalPasswordHasher.CreateHash("valid password", out var salt, out var hash);

        Assert.False(LocalPasswordHasher.Verify("valid password", "AA==", hash,
            LocalPasswordHasher.DefaultIterations));
        Assert.False(LocalPasswordHasher.Verify("valid password", salt, "AA==",
            LocalPasswordHasher.DefaultIterations));
        Assert.False(LocalPasswordHasher.Verify("valid password", "!not base64!", hash,
            LocalPasswordHasher.DefaultIterations));
    }

    [Fact]
    public void UnconfiguredDapperRepositoryHonorsGlobalFailClosedPolicy()
    {
        WithFailClosed(true, () =>
        {
            using var repository = new Repository<ModelStub>();
            Assert.True(repository.SecurityService.IsEnabled);
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    repository.SecurityService, typeof(ModelStub), null!,
                    AccessPermission.Read));
        });
    }

    [Fact]
    public void UnconfiguredEfRepositoryHonorsGlobalFailClosedPolicy()
    {
        WithFailClosed(true, () =>
        {
            const string connectionString =
                "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1";
            using var dbContext = ORMContextFactory.Create(
                ORMType.EntityFrameworkCore, connectionString, new[] { typeof(ModelStub) });
            using var repository = new EfRepository<ModelStub>(dbContext);
            Assert.True(repository.SecurityService.IsEnabled);
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    repository.SecurityService, typeof(ModelStub), null!,
                    AccessPermission.Write));
        });
    }

    [Fact]
    public void ConstructingViewModelPreservesPreconfiguredRepositoryAuthorization()
    {
        using var repository = new Repository<ModelStub>();
        var security = new RecordingSecurityService(allow: false);
        repository.SecurityService = security;

        var viewModel = new ViewModel<ModelStub>(repository);

        Assert.Same(security, repository.SecurityService);
        Assert.Same(security, viewModel.SecurityService);
    }

    [Fact]
    public void UnconfiguredViewModelCannotDisableGlobalStrictRepositoryPolicy()
    {
        WithFailClosed(true, () =>
        {
            using var repository = new Repository<ModelStub>();
            var viewModel = new ViewModel<ModelStub>(repository);
            Assert.True(viewModel.SecurityService.IsEnabled);
            Assert.True(repository.SecurityService.IsEnabled);
            viewModel.SecurityService = null!;
            Assert.True(repository.SecurityService.IsEnabled);
        });
    }

    [Fact]
    public void ExplicitlyDisabledRepositoryServiceRemainsAnOptOut()
    {
        WithFailClosed(true, () =>
        {
            using var repository = new Repository<ModelStub>();
            repository.SecurityService = DisabledSecurityService.Instance;
            var viewModel = new ViewModel<ModelStub>(repository);
            Assert.Same(DisabledSecurityService.Instance, repository.SecurityService);
            Assert.Same(DisabledSecurityService.Instance, viewModel.SecurityService);
        });
    }


    [Fact]
    public void RepositoryFailClosedPolicyIsNotWeakenedByLaterGlobalChanges()
    {
        WithFailClosed(true, () =>
        {
            using var repository = new Repository<ModelStub>();
            Assert.True(repository.RequireSecurityService);
            SecurityAuthorization.FailClosedWhenServiceMissing = false;
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    repository.SecurityService, typeof(ModelStub), null!, AccessPermission.Read));

            repository.SecurityService = new RecordingSecurityService(allow: true);
            repository.SecurityService = null!;
            Assert.True(repository.SecurityService.IsEnabled);
        });
    }

    [Fact]
    public void EfRepositoryFailClosedPolicyIsNotWeakenedByLaterGlobalChanges()
    {
        WithFailClosed(true, () =>
        {
            const string connectionString =
                "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1";
            using var dbContext = ORMContextFactory.Create(
                ORMType.EntityFrameworkCore, connectionString, new[] { typeof(ModelStub) });
            using var repository = new EfRepository<ModelStub>(dbContext);
            Assert.True(repository.RequireSecurityService);
            SecurityAuthorization.FailClosedWhenServiceMissing = false;
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    repository.SecurityService, typeof(ModelStub), null!, AccessPermission.Read));

            repository.SecurityService = new RecordingSecurityService(allow: true);
            repository.SecurityService = null!;
            Assert.True(repository.SecurityService.IsEnabled);
        });
    }

    [Fact]
    public void RepositoryCanRequireSecurityWithoutChangingGlobalDefault()
    {
        WithFailClosed(false, () =>
        {
            using var repository = new Repository<ModelStub> { RequireSecurityService = true };
            Assert.Throws<UnauthorizedAccessException>(() =>
                SecurityAuthorization.DemandRepositoryOperation(
                    repository.SecurityService, typeof(ModelStub), null!, AccessPermission.Write));
            repository.SecurityService = DisabledSecurityService.Instance;
            Assert.False(repository.SecurityService.IsEnabled);
        });
    }

    [Fact]
    public void ScopedFailClosedAppliesWithoutMutatingTheProcessDefault()
    {
        WithFailClosed(false, () =>
        {
            Assert.False(SecurityAuthorization.IsFailClosedRequired);
            using (SecurityAuthorization.EnforceFailClosedForCurrentExecution())
            {
                Assert.True(SecurityAuthorization.IsFailClosedRequired);
                using var repository = new Repository<ModelStub>();
                Assert.True(repository.RequireSecurityService);
                Assert.Throws<UnauthorizedAccessException>(() =>
                    SecurityAuthorization.Demand(
                        null!, SecurityScope.Model, "Example", AccessPermission.Read));
            }
            Assert.False(SecurityAuthorization.IsFailClosedRequired);
        });
    }

    [Fact]
    public void NestedSecurityScopesRestoreTheirPreviousState()
    {
        WithFailClosed(false, () =>
        {
            using (SecurityAuthorization.EnforceFailClosedForCurrentExecution())
            {
                using (SecurityAuthorization.EnforceFailClosedForCurrentExecution())
                    Assert.True(SecurityAuthorization.IsFailClosedRequired);
                Assert.True(SecurityAuthorization.IsFailClosedRequired);
            }
            Assert.False(SecurityAuthorization.IsFailClosedRequired);
        });
    }

    private static void WithFailClosed(bool enabled, Action test)
    {
        var original = SecurityAuthorization.FailClosedWhenServiceMissing;
        try
        {
            SecurityAuthorization.FailClosedWhenServiceMissing = enabled;
            test();
        }
        finally
        {
            SecurityAuthorization.FailClosedWhenServiceMissing = original;
        }
    }

    private sealed class RecordingSecurityService : ISecurityService
    {
        private readonly bool _allow;
        private readonly SecurityScope? _deniedScope;
        public RecordingSecurityService(bool allow, SecurityScope? deniedScope = null)
        {
            _allow = allow;
            _deniedScope = deniedScope;
        }

        public bool IsEnabled => true;
        public List<SecurityScope> CheckedScopes { get; } = new List<SecurityScope>();

        public bool IsAllowed(SecurityScope scope, string resourceId,
            AccessPermission requestedPermissions)
        {
            CheckedScopes.Add(scope);
            return _allow && _deniedScope != scope;
        }
    }
}
