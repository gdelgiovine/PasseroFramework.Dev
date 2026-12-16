using System;
using System.Reflection;
using Passero.Framework.Base;

namespace Passero.Framework.Controls
{
    // One instance per control. No process-global resolver, principal cache
    // or interpretation of the designer's legacy lists as authorization.
    internal sealed class GDGTextBoxSecurityBinding
    {
        private readonly ModelAuthorizationPolicy policy;
        private readonly string resourceId;
        private readonly bool hasPublicSetter;

        internal GDGTextBoxSecurityBinding(ModelAuthorizationPolicy policy, string propertyName)
        {
            this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
            if (string.IsNullOrWhiteSpace(propertyName))
                throw new ArgumentException("A model property name is required.", nameof(propertyName));

            // Same resource ID convention as ControlsUtilities. Require an
            // actual readable, public instance property, not arbitrary ACL text.
            var property = policy.ModelType.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || property.GetGetMethod() == null || property.GetIndexParameters().Length != 0)
                throw new ArgumentException("A readable public model property is required.", nameof(propertyName));

            resourceId = SecurityAuthorization.GetResourceId(policy.ModelType) + "." + property.Name;
            hasPublicSetter = property.GetSetMethod() != null;
        }

        internal (bool CanRead, bool CanEdit) Evaluate()
        {
            try
            {
                // Capture only the current service, not identity or a permission
                // result. The service resolves its current principal each time.
                var service = policy.SecurityService;
                bool canRead = CanRepository(service, AccessPermission.Read) &&
                    CanProperty(service, AccessPermission.Read);
                bool canEdit = canRead && hasPublicSetter &&
                    (CanRepository(service, AccessPermission.Insert) || CanRepository(service, AccessPermission.Write)) &&
                    CanProperty(service, AccessPermission.Write);

                return (canRead, canEdit);
            }
            catch (Exception ex)
            {
                // Resolver/provider failures must not leave the previous
                // user's allowed UI state in place. Do not log ACLs or identity.
                System.Diagnostics.Trace.TraceWarning("GDGTextBox security evaluation failed: " + ex.GetType().Name);
                return (false, false);
            }
        }

        private bool CanRepository(ISecurityService service, AccessPermission permission)
        {
            try
            {
                SecurityAuthorization.DemandRepositoryOperation(service, policy.ModelType, policy.ViewModelType, permission);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private bool CanProperty(ISecurityService service, AccessPermission permission)
        {
            return !service.IsEnabled || service.IsAllowed(SecurityScope.Property, resourceId, permission);
        }
    }
}
