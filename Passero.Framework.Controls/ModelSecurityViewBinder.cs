using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Passero.Framework;
using Passero.Framework.Base;
using Wisej.Web;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// Presentation-only mapping of existing repository/model ACL decisions
    /// to Wisej navigation and bound controls. No business authorization
    /// decision is implemented in a View or inferred from button state.
    /// Edit permissions follow the active view model state: AddNew requires
    /// Insert, any other state requires Write (update).
    /// </summary>
    public static class ModelSecurityViewBinder
    {
        private static readonly ConditionalWeakTable<DataNavigator, StateBinding> Bindings =
            new ConditionalWeakTable<DataNavigator, StateBinding>();

        public static void Apply(DataNavigator navigator, Control root,
            BindingSource bindingSource, ModelAuthorizationPolicy policy)
        {
            if (navigator == null) throw new ArgumentNullException(nameof(navigator));
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (bindingSource == null) throw new ArgumentNullException(nameof(bindingSource));
            if (policy == null) throw new ArgumentNullException(nameof(policy));

            ApplyState(navigator, root, bindingSource, policy);
            TrackAddNewState(navigator, root, bindingSource, policy);
        }

        private static void ApplyState(DataNavigator navigator, Control root,
            BindingSource bindingSource, ModelAuthorizationPolicy policy)
        {
            var read = policy.Can(AccessPermission.Read);
            var insert = policy.Can(AccessPermission.Insert);
            var update = policy.Can(AccessPermission.Write);
            var delete = policy.Can(AccessPermission.Delete);
            var addNew = IsAddNewState(navigator);
            var edit = addNew ? insert : update;
            var editPermission = addNew ? AccessPermission.Insert : AccessPermission.Write;

            navigator.FindEnabled = read;
            navigator.RefreshEnabled = read;
            navigator.PrintEnabled = read;
            navigator.AddNewEnabled = insert;
            navigator.SaveEnabled = edit;
            navigator.DeleteEnabled = delete;
            navigator.UndoEnabled = edit;

            ControlsUtilities.ApplyPropertySecurityToBoundControls(
                root, bindingSource, policy.ModelType, policy.SecurityService, edit, editPermission);
            ApplyViewModelPrimaryKeyState(navigator);
        }

        private static void ApplyViewModelPrimaryKeyState(DataNavigator navigator)
        {
            object activeViewModel = navigator.ActiveViewModel;
            if (activeViewModel == null)
                return;

            var method = activeViewModel.GetType().GetMethod("ApplyPrimaryKeyControlsState",
                BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            method?.Invoke(activeViewModel, null);
        }

        private static bool IsAddNewState(DataNavigator navigator)
        {
            object activeViewModel = navigator.ActiveViewModel;
            if (activeViewModel == null)
                return false;

            var property = activeViewModel.GetType().GetProperty("AddNewState", BindingFlags.Public | BindingFlags.Instance);
            return property != null && property.PropertyType == typeof(bool) && (bool)property.GetValue(activeViewModel);
        }

        private static void TrackAddNewState(DataNavigator navigator, Control root,
            BindingSource bindingSource, ModelAuthorizationPolicy policy)
        {
            object activeViewModel = navigator.ActiveViewModel;
            if (!(activeViewModel is INotifyPropertyChanged viewModel))
                return;

            if (Bindings.TryGetValue(navigator, out var binding))
            {
                binding.Root = root;
                binding.BindingSource = bindingSource;
                binding.Policy = policy;
                binding.Attach(viewModel);
                return;
            }

            binding = new StateBinding(navigator, root, bindingSource, policy);
            Bindings.Add(navigator, binding);
            binding.Attach(viewModel);
        }

        private sealed class StateBinding
        {
            private readonly DataNavigator _navigator;
            private INotifyPropertyChanged _viewModel;

            public StateBinding(DataNavigator navigator, Control root,
                BindingSource bindingSource, ModelAuthorizationPolicy policy)
            {
                _navigator = navigator;
                Root = root;
                BindingSource = bindingSource;
                Policy = policy;
                navigator.Disposed += OnNavigatorDisposed;
            }

            public Control Root { get; set; }

            public BindingSource BindingSource { get; set; }

            public ModelAuthorizationPolicy Policy { get; set; }

            public void Attach(INotifyPropertyChanged viewModel)
            {
                if (ReferenceEquals(_viewModel, viewModel))
                    return;
                if (_viewModel != null)
                    _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
                _viewModel = viewModel;
                if (_viewModel != null)
                    _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            }

            private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.PropertyName) &&
                    !string.Equals(e.PropertyName, "AddNewState", StringComparison.Ordinal))
                    return;
                ApplyState(_navigator, Root, BindingSource, Policy);
            }

            private void OnNavigatorDisposed(object sender, EventArgs e)
            {
                _navigator.Disposed -= OnNavigatorDisposed;
                Attach(null);
                Bindings.Remove(_navigator);
            }
        }
    }
}
