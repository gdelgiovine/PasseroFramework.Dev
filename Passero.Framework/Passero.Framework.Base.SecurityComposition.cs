using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;

namespace Passero.Framework.Base
{
    /// <summary>
    /// Repository/model/view-model authorization without a dependency on Wisej UI.
    /// The service is evaluated on each operation to honor changes in ownership
    /// and permission context. Absence of a service fails closed.
    /// </summary>
    public sealed class ModelAuthorizationPolicy
    {
        private readonly Func<ISecurityService> _getSecurityService;

        public ModelAuthorizationPolicy(Type modelType, Type viewModelType,
            Func<ISecurityService> getSecurityService)
        {
            ModelType = modelType ?? throw new ArgumentNullException(nameof(modelType));
            ViewModelType = viewModelType;
            _getSecurityService = getSecurityService ?? throw new ArgumentNullException(nameof(getSecurityService));
        }

        public Type ModelType { get; }
        public Type ViewModelType { get; }

        public ISecurityService SecurityService =>
            _getSecurityService() ?? UnavailableSecurityService.Instance;

        public bool Can(AccessPermission permission)
        {
            try
            {
                Demand(permission);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        public void Demand(AccessPermission permission)
        {
            SecurityAuthorization.DemandRepositoryOperation(
                SecurityService, ModelType, ViewModelType, permission);
        }
    }

    /// <summary>
    /// Adapts a trusted authenticated HTTP principal to the existing ACL system.
    /// In REST APIs inject the per-request validated bearer principal, never
    /// an application-global principal or an unauthenticated username.
    /// </summary>
    public sealed class ClaimsSecurityPrincipalProvider : ISecurityPrincipalProvider
    {
        private readonly Func<ClaimsPrincipal> _getPrincipal;

        public ClaimsSecurityPrincipalProvider(Func<ClaimsPrincipal> getPrincipal)
        {
            _getPrincipal = getPrincipal ?? throw new ArgumentNullException(nameof(getPrincipal));
        }

        public IEnumerable<string> GetEffectivePrincipalIds()
        {
            var principal = _getPrincipal();
            if (principal?.Identity?.IsAuthenticated != true)
                return new[] { WellKnownPrincipalIds.Everyone, AuthenticationBuiltinIds.AnonymousRole };

            var name = principal.Identity.Name
                ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? principal.FindFirst("sub")?.Value;
            // A principal with no stable identifier must not be treated as
            // authenticated for ACL evaluation, even if IsAuthenticated=true.
            if (string.IsNullOrWhiteSpace(name))
                return new[] { WellKnownPrincipalIds.Everyone, AuthenticationBuiltinIds.AnonymousRole };

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                WellKnownPrincipalIds.Everyone,
                AuthenticationBuiltinIds.AuthenticatedRole,
                "user:" + name.Trim()
            };

            foreach (var claim in principal.Claims)
            {
                if (claim == null || string.IsNullOrWhiteSpace(claim.Value))
                    continue;
                if (claim.Type == ClaimTypes.Role ||
                    string.Equals(claim.Type, "role", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(claim.Type, "roles", StringComparison.OrdinalIgnoreCase))
                    ids.Add(WithPrefix("role:", claim.Value));
                else if (string.Equals(claim.Type, "group", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(claim.Type, "groups", StringComparison.OrdinalIgnoreCase))
                    ids.Add(WithPrefix("group:", claim.Value));
            }

            return ids.ToArray();
        }

        private static string WithPrefix(string prefix, string value)
        {
            var normalized = value.Trim();
            return normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? normalized
                : prefix + normalized;
        }
    }

    /// <summary>
    /// Reusable composition root for JSON-backed ACLs. Use the same service
    /// from a view model, repository, or REST handler by injecting the
    /// appropriate principal provider. Never derive identity from a raw
    /// username parameter supplied by an HTTP client.
    /// </summary>
    public static class JsonSecurityServiceFactory
    {
        public static ISecurityService CreateForWisej(
            string configuredAclPath,
            string configuredIdentityPath,
            Func<string> authenticatedUserName,
            string defaultAclPath,
            string defaultIdentityPath = "Security/UsersAndRoles.json",
            string baseDirectory = null)
        {
            if (authenticatedUserName == null)
                throw new ArgumentNullException(nameof(authenticatedUserName));

            var aclPath = ResolveFile(configuredAclPath, defaultAclPath, baseDirectory);
            var identityPath = ResolveFile(configuredIdentityPath, defaultIdentityPath, baseDirectory);

            return Create(new JsonSecurityPrincipalProvider(identityPath, authenticatedUserName),
                aclPath, () => ToCurrentUserPrincipalId(authenticatedUserName()));
        }

        public static ISecurityService Create(
            ISecurityPrincipalProvider principalProvider,
            string aclFilePath,
            string currentUserPrincipalId = null)
        {
            if (principalProvider == null)
                throw new ArgumentNullException(nameof(principalProvider));
            return new AccessControlSecurityService(
                principalProvider, new JsonAccessControlListProvider(aclFilePath, currentUserPrincipalId));
        }

        public static ISecurityService Create(
            ISecurityPrincipalProvider principalProvider,
            string aclFilePath,
            Func<string> currentUserPrincipalIdProvider)
        {
            if (principalProvider == null)
                throw new ArgumentNullException(nameof(principalProvider));
            if (currentUserPrincipalIdProvider == null)
                throw new ArgumentNullException(nameof(currentUserPrincipalIdProvider));
            return new AccessControlSecurityService(
                principalProvider, new JsonAccessControlListProvider(aclFilePath, currentUserPrincipalIdProvider));
        }

        private static string ToCurrentUserPrincipalId(string userName)
        {
            return string.IsNullOrWhiteSpace(userName) ? null : "user:" + userName.Trim();
        }

        /// <summary>Resolve a configured or default file from host/runtime roots.</summary>
        public static string ResolveFile(string configuredPath, string defaultPath,
            string baseDirectory = null)
        {
            var path = string.IsNullOrWhiteSpace(configuredPath)
                ? defaultPath : configuredPath.Trim();
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A security file path is required.", nameof(defaultPath));

            if (Path.IsPathRooted(path))
            {
                var full = Path.GetFullPath(path);
                if (File.Exists(full))
                    return full;
                throw new FileNotFoundException("Security file not found: " + full);
            }

            var roots = new List<string>();
            if (!string.IsNullOrWhiteSpace(baseDirectory))
                roots.Add(baseDirectory);
            roots.Add(AppDomain.CurrentDomain.BaseDirectory);
            roots.Add(Directory.GetCurrentDirectory());

            // Include conventional development output folders for the
            // four supported runtimes, without hardcoding view-specific paths.
            foreach (var root in roots.ToArray())
                foreach (var tfm in new[] { "net48", "net481", "net8.0", "net9.0", "net10.0" })
                    foreach (var config in new[] { "Debug", "Release" })
                        roots.Add(Path.Combine(root, "bin", config, tfm));

            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var candidate = Path.GetFullPath(Path.Combine(root, path));
                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException("Security file not found in configured runtime roots: " + path);
        }
    }
}
