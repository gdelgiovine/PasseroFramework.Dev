using System;
using Passero.Framework;
using Passero.Framework.Base;
using Wisej.Web;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// Presentation-only mapping of existing repository/model ACL decisions
    /// to Wisej navigation and bound controls. No business authorization
    /// decision is implemented in a View or inferred from button state.
    /// </summary>
    public static class ModelSecurityViewBinder
    {
        public static void Apply(DataNavigator navigator, Control root,
            BindingSource bindingSource, ModelAuthorizationPolicy policy)
        {
            if (navigator == null) throw new ArgumentNullException(nameof(navigator));
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (bindingSource == null) throw new ArgumentNullException(nameof(bindingSource));
            if (policy == null) throw new ArgumentNullException(nameof(policy));

            var read = policy.Can(AccessPermission.Read);
            var insert = policy.Can(AccessPermission.Insert);
            var update = policy.Can(AccessPermission.Write);
            var delete = policy.Can(AccessPermission.Delete);
            var edit = insert || update;

            navigator.FindEnabled = read;
            navigator.RefreshEnabled = read;
            navigator.PrintEnabled = read;
            navigator.AddNewEnabled = insert;
            navigator.SaveEnabled = edit;
            navigator.DeleteEnabled = delete;
            navigator.UndoEnabled = edit;

            ControlsUtilities.ApplyPropertySecurityToBoundControls(
                root, bindingSource, policy.ModelType, policy.SecurityService, edit);
        }
    }
}
