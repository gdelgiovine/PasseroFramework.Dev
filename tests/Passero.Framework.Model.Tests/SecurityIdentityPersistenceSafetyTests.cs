using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Phase 8 follow-up: identity mutations are copy-on-write and local password
/// attempts are scoped to the backing file and canonical account identity.
/// </summary>
public sealed class SecurityIdentityPersistenceSafetyTests
{
    [Fact]
    public void InvalidGroupChangeDoesNotAlterMemoryOrPersistedIdentity()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveGroup(new SecurityGroupDefinition
            {
                Id = "group:example", Name = "Original",
                Roles = new List<string>()
            });

            Assert.Throws<InvalidDataException>(() => store.SaveGroup(new SecurityGroupDefinition
            {
                Id = "group:example", Name = "Modified",
                Roles = new List<string> { "role:does-not-exist" }
            }));
            Assert.Equal("Original", store.GetGroups().Single(g => g.Id == "group:example").Name);
            Assert.Equal("Original", Open(path).GetGroups().Single(g => g.Id == "group:example").Name);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void InvalidUserChangeDoesNotPublishPartialIdentity()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveUser(new AuthenticationUserInfo { UserName = "alice", Enabled = true });

            Assert.Throws<InvalidDataException>(() => store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "alice", Enabled = false,
                Roles = new[] { "role:does-not-exist" }
            }));

            Assert.True(store.GetUser("alice")!.Enabled);
            Assert.True(Open(path).GetUser("alice")!.Enabled);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void InvalidRoleAssignmentLeavesBothSnapshotsUnchanged()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveUser(new AuthenticationUserInfo { UserName = "alice", Enabled = true });
            var originalRoles = store.GetUser("alice")!.Roles.ToArray();

            Assert.Throws<InvalidDataException>(() =>
                store.SetUserRoles("alice", new[] { "role:does-not-exist" }));

            Assert.Equal(originalRoles, store.GetUser("alice")!.Roles);
            Assert.Equal(originalRoles, Open(path).GetUser("alice")!.Roles);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void FailedLoginsInDifferentIdentityFilesDoNotShareLockout()
    {
        var path1 = NewIdentityFile();
        var path2 = NewIdentityFile();
        try
        {
            var store1 = Open(path1);
            var store2 = Open(path2);
            ConfigurePassword(store1, "alice");
            ConfigurePassword(store2, "alice");
            store1.MaxFailedAttempts = 1;
            store2.MaxFailedAttempts = 1;

            Assert.Null(store1.Authenticate("alice", "incorrect-password"));
            Assert.NotNull(store2.Authenticate("alice", "correct-password"));
            Assert.Null(store1.Authenticate("alice", "correct-password"));
        }
        finally { DeleteFile(path1); DeleteFile(path2); }
    }

    [Fact]
    public void TwoInstancesOfTheSameIdentityFileShareLockout()
    {
        var path = NewIdentityFile();
        try
        {
            var first = Open(path);
            ConfigurePassword(first, "alice");
            var second = Open(path);
            first.MaxFailedAttempts = 1;
            second.MaxFailedAttempts = 1;

            Assert.Null(first.Authenticate("alice", "incorrect-password"));
            Assert.Null(second.Authenticate("alice", "correct-password"));
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void AdminAliasAndAdministratorShareTheSameLockout()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.AllowAdminAlias = true;
            store.MaxFailedAttempts = 1;
            store.SetUserPassword(AuthenticationBuiltinIds.AdministratorUser, "correct-password");
            store.SetUserStatus(AuthenticationBuiltinIds.AdministratorUser, enabled: true, lockout: false);

            Assert.Null(store.Authenticate("admin", "incorrect-password"));
            Assert.Null(store.Authenticate("Administrator", "correct-password"));
        }
        finally { DeleteFile(path); }
    }

    private static void ConfigurePassword(JsonSecurityPrincipalProvider store, string userName)
    {
        store.SaveUser(new AuthenticationUserInfo { UserName = userName, Enabled = true });
        store.SetUserPassword(userName, "correct-password");
    }

    private static string NewIdentityFile()
    {
        var path = Path.Combine(Path.GetTempPath(),
            "passero-security-test-" + Guid.NewGuid().ToString("N") + ".json");
        JsonSecurityPrincipalProvider.Save(path, new JsonSecurityIdentityDocument());
        return path;
    }

    private static JsonSecurityPrincipalProvider Open(string path) =>
        new JsonSecurityPrincipalProvider(path, () => string.Empty);

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
