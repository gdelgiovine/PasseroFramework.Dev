using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Passero.Framework.Base;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Regression tests for JSON ACL hardening: exception/entry merge, principal
/// identifier validation and dynamic $currentUser resolution.
/// </summary>
public sealed class SecurityAclProviderTests
{
    private const string ModelResource = "Passero.Framework.Model.Tests.ModelResource";

    [Fact]
    public void ExceptionRulesMergeWithExplicitEntriesForTheSameResource()
    {
        var path = NewAclFile();
        try
        {
            JsonAccessControlListProvider.Save(path, new AccessControlListDocument
            {
                Entries = new List<AccessControlEntryDefinition>
                {
                    new AccessControlEntryDefinition
                    {
                        PrincipalId = "user:alice",
                        Scope = SecurityScope.Model,
                        ResourceId = ModelResource,
                        Permissions = AccessPermission.Read,
                        Effect = AccessControlEffect.Allow
                    }
                },
                Exceptions = new List<AccessControlExceptionDefinition>
                {
                    new AccessControlExceptionDefinition
                    {
                        Scope = SecurityScope.Model,
                        ResourceId = ModelResource,
                        InheritDefaults = false,
                        Rules = new List<AccessControlRuleDefinition>
                        {
                            new AccessControlRuleDefinition
                            {
                                PrincipalId = "role:authenticated",
                                Permissions = AccessPermission.Write,
                                Effect = AccessControlEffect.Allow
                            }
                        }
                    }
                }
            });

            var acl = new JsonAccessControlListProvider(path)
                .GetAccessControlList(SecurityScope.Model, ModelResource);

            Assert.NotNull(acl);
            Assert.Equal(2, acl!.Entries.Count);
            Assert.True(acl.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));
            Assert.True(acl.IsAllowed(new[] { "role:authenticated" },
                SecurityScope.Model, ModelResource, AccessPermission.Write));
        }
        finally { DeleteFile(path); }
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("role:")]
    [InlineData("group:")]
    [InlineData("user: ")]
    [InlineData("passero:unknown")]
    [InlineData("")]
    public void InvalidEntryPrincipalIdentifiersAreRejected(string principalId)
    {
        var document = new AccessControlListDocument
        {
            Entries = new List<AccessControlEntryDefinition>
            {
                new AccessControlEntryDefinition
                {
                    PrincipalId = principalId,
                    Scope = SecurityScope.Model,
                    ResourceId = ModelResource,
                    Permissions = AccessPermission.Read,
                    Effect = AccessControlEffect.Allow
                }
            }
        };

        Assert.Throws<InvalidDataException>(() => JsonAccessControlListProvider.Serialize(document));
    }

    [Theory]
    [InlineData("$currentUser")]
    [InlineData("passero:everyone")]
    [InlineData("passero:administrators")]
    [InlineData("user:alice")]
    [InlineData("role:authenticated")]
    [InlineData("group:users")]
    public void ValidPrincipalIdentifiersAreAccepted(string principalId)
    {
        var document = new AccessControlListDocument
        {
            Defaults = new List<AccessControlDefaultDefinition>
            {
                new AccessControlDefaultDefinition
                {
                    Scope = SecurityScope.Model,
                    ResourcePattern = "*",
                    Rules = new List<AccessControlRuleDefinition>
                    {
                        new AccessControlRuleDefinition
                        {
                            PrincipalId = principalId,
                            Permissions = AccessPermission.Read,
                            Effect = AccessControlEffect.Allow
                        }
                    }
                }
            }
        };

        var json = JsonAccessControlListProvider.Serialize(document);
        Assert.False(string.IsNullOrWhiteSpace(json));
    }

    [Fact]
    public void DefaultRulesWithInvalidPrincipalAreRejected()
    {
        var document = new AccessControlListDocument
        {
            Defaults = new List<AccessControlDefaultDefinition>
            {
                new AccessControlDefaultDefinition
                {
                    Scope = SecurityScope.Model,
                    ResourcePattern = "*",
                    Rules = new List<AccessControlRuleDefinition>
                    {
                        new AccessControlRuleDefinition
                        {
                            PrincipalId = "alice;role:authenticated",
                            Permissions = AccessPermission.Read,
                            Effect = AccessControlEffect.Allow
                        }
                    }
                }
            }
        };

        Assert.Throws<InvalidDataException>(() => JsonAccessControlListProvider.Serialize(document));
    }

    [Fact]
    public void CurrentUserPlaceholderIsResolvedAtEveryLookup()
    {
        var path = NewAclFile();
        try
        {
            JsonAccessControlListProvider.Save(path, new AccessControlListDocument
            {
                Entries = new List<AccessControlEntryDefinition>
                {
                    new AccessControlEntryDefinition
                    {
                        PrincipalId = "$currentUser",
                        Scope = SecurityScope.Model,
                        ResourceId = ModelResource,
                        Permissions = AccessPermission.Read,
                        Effect = AccessControlEffect.Allow
                    }
                }
            });

            var currentUser = "user:alice";
            var provider = new JsonAccessControlListProvider(path, () => currentUser);

            var first = provider.GetAccessControlList(SecurityScope.Model, ModelResource);
            Assert.Contains(first!.Entries, entry => entry.PrincipalId == "user:alice");
            Assert.True(first.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));
            Assert.False(first.IsAllowed(new[] { "user:bob" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));

            currentUser = "user:bob";
            var second = provider.GetAccessControlList(SecurityScope.Model, ModelResource);
            Assert.Contains(second!.Entries, entry => entry.PrincipalId == "user:bob");
            Assert.True(second.IsAllowed(new[] { "user:bob" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));
            Assert.False(second.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void CurrentUserPlaceholderInDefaultsIsResolvedAtEveryLookup()
    {
        var path = NewAclFile();
        try
        {
            JsonAccessControlListProvider.Save(path, new AccessControlListDocument
            {
                Defaults = new List<AccessControlDefaultDefinition>
                {
                    new AccessControlDefaultDefinition
                    {
                        Scope = SecurityScope.Model,
                        ResourcePattern = "Passero.*",
                        Rules = new List<AccessControlRuleDefinition>
                        {
                            new AccessControlRuleDefinition
                            {
                                PrincipalId = "$currentUser",
                                Permissions = AccessPermission.Read,
                                Effect = AccessControlEffect.Allow
                            }
                        }
                    }
                }
            });

            var currentUser = "user:alice";
            var provider = new JsonAccessControlListProvider(path, () => currentUser);

            var first = provider.GetAccessControlList(SecurityScope.Model, "Passero.Resource");
            Assert.True(first!.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, "Passero.Resource", AccessPermission.Read));
            Assert.False(first.IsAllowed(new[] { "user:bob" },
                SecurityScope.Model, "Passero.Resource", AccessPermission.Read));

            currentUser = "user:bob";
            var second = provider.GetAccessControlList(SecurityScope.Model, "Passero.Resource");
            Assert.True(second!.IsAllowed(new[] { "user:bob" },
                SecurityScope.Model, "Passero.Resource", AccessPermission.Read));
            Assert.False(second.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, "Passero.Resource", AccessPermission.Read));
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void StaticCurrentUserOverloadStillResolvesPlaceholder()
    {
        var path = NewAclFile();
        try
        {
            JsonAccessControlListProvider.Save(path, new AccessControlListDocument
            {
                Entries = new List<AccessControlEntryDefinition>
                {
                    new AccessControlEntryDefinition
                    {
                        PrincipalId = "$currentUser",
                        Scope = SecurityScope.Model,
                        ResourceId = ModelResource,
                        Permissions = AccessPermission.Read,
                        Effect = AccessControlEffect.Allow
                    }
                }
            });

            var acl = new JsonAccessControlListProvider(path, "user:alice")
                .GetAccessControlList(SecurityScope.Model, ModelResource);

            Assert.Contains(acl!.Entries, entry => entry.PrincipalId == "user:alice");
            Assert.True(acl.IsAllowed(new[] { "user:alice" },
                SecurityScope.Model, ModelResource, AccessPermission.Read));
        }
        finally { DeleteFile(path); }
    }

    [Fact]
    public void DemoSecurityFilesPassValidation()
    {
        var securityDirectory = FindDemoSecurityDirectory();
        if (securityDirectory == null)
            return;

        var tempDirectory = Path.Combine(Path.GetTempPath(),
            "passero-demo-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            var aclPath = Path.Combine(tempDirectory, "Authors.acl.json");
            var identityPath = Path.Combine(tempDirectory, "UsersAndRoles.json");
            File.Copy(Path.Combine(securityDirectory, "Authors.acl.json"), aclPath);
            File.Copy(Path.Combine(securityDirectory, "UsersAndRoles.json"), identityPath);

            var provider = new JsonAccessControlListProvider(aclPath, "user:test");
            var emailAcl = provider.GetAccessControlList(
                SecurityScope.Property, "PasseroDemo.Models.Author.email");
            Assert.NotNull(emailAcl);
            Assert.True(emailAcl.IsAllowed(
                new[] { "role:authenticated" },
                SecurityScope.Property,
                "PasseroDemo.Models.Author.email",
                AccessPermission.Write));
            Assert.False(emailAcl.IsAllowed(
                new[] { "role:anonymous" },
                SecurityScope.Property,
                "PasseroDemo.Models.Author.email",
                AccessPermission.Read));

            var identity = new JsonSecurityPrincipalProvider(identityPath, () => string.Empty);
            Assert.NotNull(identity.GetUser("test"));
            Assert.NotNull(identity.GetUser("Administrator"));
        }
        finally
        {
            Directory.Delete(tempDirectory, true);
        }
    }

    [Fact]
    public void DemoAclTreatsAnonymousAsReadOnly()
    {
        var securityDirectory = FindDemoSecurityDirectory();
        if (securityDirectory == null)
            return;

        var provider = new JsonAccessControlListProvider(
            Path.Combine(securityDirectory, "Authors.acl.json"), (string)null);
        var anonymous = new[] { WellKnownPrincipalIds.Everyone, AuthenticationBuiltinIds.AnonymousRole };

        var model = provider.GetAccessControlList(SecurityScope.Model, "PasseroDemo.Models.Author");
        Assert.True(model!.IsAllowed(anonymous, SecurityScope.Model,
            "PasseroDemo.Models.Author", AccessPermission.Read));
        Assert.False(model.IsAllowed(anonymous, SecurityScope.Model,
            "PasseroDemo.Models.Author", AccessPermission.Write));
        Assert.False(model.IsAllowed(anonymous, SecurityScope.Model,
            "PasseroDemo.Models.Author", AccessPermission.Delete));

        var email = provider.GetAccessControlList(SecurityScope.Property, "PasseroDemo.Models.Author.email");
        Assert.False(email!.IsAllowed(anonymous, SecurityScope.Property,
            "PasseroDemo.Models.Author.email", AccessPermission.Read));

        var name = provider.GetAccessControlList(SecurityScope.Property, "PasseroDemo.Models.Author.au_fname");
        Assert.True(name!.IsAllowed(anonymous, SecurityScope.Property,
            "PasseroDemo.Models.Author.au_fname", AccessPermission.Read));
        Assert.False(name.IsAllowed(anonymous, SecurityScope.Property,
            "PasseroDemo.Models.Author.au_fname", AccessPermission.Write));
    }

    private static string FindDemoSecurityDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, "PasseroDemo.Views", "Security");
            if (File.Exists(Path.Combine(candidate, "Authors.acl.json")))
                return candidate;
            directory = directory.Parent;
        }
        return null;
    }

    private static string NewAclFile()
    {
        return Path.Combine(Path.GetTempPath(),
            "passero-acl-test-" + Guid.NewGuid().ToString("N") + ".json");
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
