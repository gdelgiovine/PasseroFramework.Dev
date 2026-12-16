using System;
using System.Linq;
using System.Threading.Tasks;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>Phase 14: concurrency guarantees of ACL and scoped policies.</summary>
[Collection("SecurityAuthorizationPolicy")]
public sealed class SecurityConcurrencySafetyTests
{
    private static AccessControlEntry Entry(
        string principal, AccessPermission permission, AccessControlEffect effect) =>
        new(principal, SecurityScope.Model, "Customers", permission, effect);

    [Fact]
    public void EntriesExposeImmutableSnapshotAcrossPolicyUpdates()
    {
        var acl = new AccessControlList();
        var allowRead = Entry("alice", AccessPermission.Read, AccessControlEffect.Allow);
        acl.Add(allowRead);

        var original = acl.Entries;
        acl.Add(Entry("bob", AccessPermission.Write, AccessControlEffect.Deny));

        Assert.Single(original);
        Assert.Same(allowRead, original[0]);
        Assert.Equal(2, acl.Count);
        Assert.Equal(2, acl.Entries.Count);
        Assert.True(acl.Remove(allowRead));
        Assert.Single(original);
        Assert.Single(acl.Entries);
    }

    [Fact]
    public async Task ConcurrentAclWritesAndPermissionChecksUseCoherentSnapshots()
    {
        var acl = new AccessControlList();
        acl.Add(Entry("alice", AccessPermission.Read, AccessControlEffect.Allow));
        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 1500; ++i)
            {
                var temporary = Entry("unrelated-" + i, AccessPermission.Write, AccessControlEffect.Deny);
                acl.Add(temporary);
                acl.Remove(temporary);
            }
        });
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 1500; ++i)
            {
                Assert.True(acl.IsAllowed(new[] { "alice" },
                    SecurityScope.Model, "Customers", AccessPermission.Read));
                var snapshot = acl.Entries;
                Assert.All(snapshot, item => Assert.NotNull(item));
            }
        }));
        await Task.WhenAll(readers.Append(writer));
        Assert.Single(acl.Entries);
    }

    [Fact]
    public async Task FailClosedAsyncExecutionFlowDoesNotLeakIntoConcurrentCaller()
    {
        bool originalGlobal = SecurityAuthorization.FailClosedWhenServiceMissing;
        SecurityAuthorization.FailClosedWhenServiceMissing = false;
        var entered = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var guarded = Task.Run(async () =>
            {
                using (SecurityAuthorization.EnforceFailClosedForCurrentExecution())
                {
                    Assert.True(SecurityAuthorization.IsFailClosedRequired);
                    entered.TrySetResult(true);
                    await release.Task.ConfigureAwait(false);
                    Assert.True(SecurityAuthorization.IsFailClosedRequired);
                    Assert.Throws<UnauthorizedAccessException>(() =>
                        SecurityAuthorization.Demand(null!, SecurityScope.Model,
                            "Customers", AccessPermission.Read));
                }
                Assert.False(SecurityAuthorization.IsFailClosedRequired);
            });

            await entered.Task;
            Assert.False(SecurityAuthorization.IsFailClosedRequired);
            await Task.Run(() =>
            {
                Assert.False(SecurityAuthorization.IsFailClosedRequired);
                SecurityAuthorization.Demand(null!, SecurityScope.Model,
                    "Customers", AccessPermission.Read);
            });
            release.TrySetResult(true);
            await guarded;
        }
        finally
        {
            release.TrySetResult(true);
            SecurityAuthorization.FailClosedWhenServiceMissing = originalGlobal;
        }
    }
}
