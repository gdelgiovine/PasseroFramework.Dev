using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Regression tests for the authorization-hardening pass on the JSON identity
/// store: administrator invariant, system-managed memberships, legacy role
/// migration and builtin role protection.
/// </summary>
public sealed class SecurityIdentityInvariantTests
{
    private const string AdministratorRemainingMessage =
        "At least one enabled, unlocked administrator must remain.";

    [Fact]
    public void LastEnabledAdministratorCannotBeDisabledDeletedOrDemoted()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "alice",
                Enabled = true,
                Roles = new[] { AuthenticationBuiltinIds.AdministratorRole }
            });

            var status = Assert.Throws<InvalidOperationException>(
                () => store.SetUserStatus("alice", enabled: false, lockout: false));
            Assert.Equal(AdministratorRemainingMessage, status.Message);
            Assert.True(store.GetUser("alice")!.Enabled);

            Assert.Throws<InvalidOperationException>(() => store.DeleteUser("alice"));
            Assert.NotNull(store.GetUser("alice"));

            Assert.Throws<InvalidOperationException>(
                () => store.SetUserRoles("alice", Array.Empty<string>()));
            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                store.GetUser("alice")!.Roles);

            Assert.Throws<InvalidOperationException>(() => store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "alice",
                Enabled = false,
                Roles = new[] { AuthenticationBuiltinIds.AdministratorRole }
            }));
            Assert.True(Open(path).GetUser("alice")!.Enabled);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void AdministratorInvariantAlsoCoversGroupBasedAdministration()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveGroup(new SecurityGroupDefinition
            {
                Id = "group:admins",
                Name = "Admins",
                Roles = new List<string> { AuthenticationBuiltinIds.AdministratorRole }
            });
            store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "alice",
                Enabled = true,
                Groups = new[] { "group:admins" }
            });

            Assert.Throws<InvalidOperationException>(() => store.SaveGroup(new SecurityGroupDefinition
            {
                Id = "group:admins",
                Name = "Admins",
                Roles = new List<string>()
            }));

            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                store.GetGroups().Single(g => g.Id == "group:admins").Roles);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void NonBuiltinUsersAlwaysKeepTheUsersGroup()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveUser(new AuthenticationUserInfo { UserName = "bob", Enabled = true });
            Assert.Contains(AuthenticationBuiltinIds.UsersGroup, store.GetUser("bob")!.Groups);

            store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "bob",
                Enabled = true,
                Groups = new[] { AuthenticationBuiltinIds.GuestsGroup }
            });
            var saved = store.GetUser("bob")!.Groups;
            Assert.Contains(AuthenticationBuiltinIds.UsersGroup, saved);
            Assert.Contains(AuthenticationBuiltinIds.GuestsGroup, saved);

            store.SetUserGroups("bob", new[] { AuthenticationBuiltinIds.GuestsGroup });
            var reassigned = store.GetUser("bob")!.Groups;
            Assert.Contains(AuthenticationBuiltinIds.UsersGroup, reassigned);
            Assert.Contains(AuthenticationBuiltinIds.GuestsGroup, reassigned);
            Assert.Contains(AuthenticationBuiltinIds.UsersGroup,
                Open(path).GetUser("bob")!.Groups);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void BuiltinUserMembershipsAndRolesAreSystemManaged()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            Assert.Throws<InvalidOperationException>(() =>
                store.SetUserRoles(AuthenticationBuiltinIds.AdministratorUser,
                    new[] { AuthenticationBuiltinIds.AuthenticatedRole }));
            Assert.Throws<InvalidOperationException>(() =>
                store.SetUserGroups(AuthenticationBuiltinIds.AdministratorUser,
                    new[] { AuthenticationBuiltinIds.UsersGroup }));
            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                store.GetUser(AuthenticationBuiltinIds.AdministratorUser)!.Roles);
            Assert.Contains(AuthenticationBuiltinIds.AdministratorsGroup,
                store.GetUser(AuthenticationBuiltinIds.AdministratorUser)!.Groups);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void LegacyAdminRoleMigrationUpdatesUsersAndGroups()
    {
        var path = NewIdentityFile();
        try
        {
            File.WriteAllText(path, """
            {
              "SchemaVersion": 1,
              "Roles": [ { "Id": "role:admin", "Name": "admin" } ],
              "Groups": [ { "Id": "group:ops", "Name": "Ops", "Roles": [ "role:admin" ] } ],
              "Users": [
                { "UserName": "carol", "Roles": [ "role:admin" ], "Groups": [ "group:ops" ], "Enabled": true }
              ]
            }
            """);

            var store = Open(path);
            Assert.DoesNotContain(store.GetRoles(), role => role.Id == "role:admin");
            Assert.Contains(store.GetRoles(), role => role.Id == AuthenticationBuiltinIds.AdministratorRole);
            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                store.GetGroups().Single(g => g.Id == "group:ops").Roles);
            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                store.GetUser("carol")!.Roles);

            var reopened = Open(path);
            Assert.Contains(AuthenticationBuiltinIds.AdministratorRole,
                reopened.GetGroups().Single(g => g.Id == "group:ops").Roles);
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void NewRolesCannotBeCreatedAsBuiltin()
    {
        var path = NewIdentityFile();
        try
        {
            var store = Open(path);
            store.SaveRole(new SecurityRoleDefinition
            {
                Id = "role:custom",
                Name = "Custom",
                IsBuiltIn = true
            });

            var role = store.GetRoles().Single(r => r.Id == "role:custom");
            Assert.False(role.IsBuiltIn);

            store.SaveRole(new SecurityRoleDefinition { Id = "role:custom", Name = "Renamed" });
            Assert.Equal("Renamed", store.GetRoles().Single(r => r.Id == "role:custom").Name);

            Assert.Throws<InvalidOperationException>(() =>
                store.SaveRole(new SecurityRoleDefinition
                {
                    Id = AuthenticationBuiltinIds.AdministratorRole,
                    Name = "changed"
                }));
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void AdministratorsReceiveTheAdministratorsMarkerPrincipal()
    {
        var path = NewIdentityFile();
        var previousResolver = AuthenticatedSecuritySession.CurrentIdentityResolver;
        try
        {
            var store = Open(path);
            store.SaveUser(new AuthenticationUserInfo
            {
                UserName = "alice",
                Enabled = true,
                Roles = new[] { AuthenticationBuiltinIds.AdministratorRole }
            });
            store.SaveUser(new AuthenticationUserInfo { UserName = "bob", Enabled = true });

            AuthenticatedSecuritySession.CurrentIdentityResolver =
                () => new AuthenticatedSecurityIdentity("alice", "Test");
            Assert.Contains(WellKnownPrincipalIds.Administrators, store.GetEffectivePrincipalIds());

            AuthenticatedSecuritySession.CurrentIdentityResolver =
                () => new AuthenticatedSecurityIdentity("bob", "Test");
            Assert.DoesNotContain(WellKnownPrincipalIds.Administrators, store.GetEffectivePrincipalIds());
        }
        finally
        {
            AuthenticatedSecuritySession.CurrentIdentityResolver = previousResolver;
            DeleteFile(path);
        }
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
