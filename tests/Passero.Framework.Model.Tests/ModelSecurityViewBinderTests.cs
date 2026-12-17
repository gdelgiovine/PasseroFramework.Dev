using System;
using System.Collections.Generic;
using Passero.Framework;
using Passero.Framework.Base;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// ModelSecurityViewBinder maps Insert/Write permissions to the active view
/// model state and preserves the ViewModel primary-key control state.
/// </summary>
public sealed class ModelSecurityViewBinderTests
{
    [Fact]
    public void BinderUsesWriteOutsideAddNewAndPreservesPrimaryKeyState()
    {
        var fixture = new BinderFixture();
        try
        {
            ModelSecurityViewBinder.Apply(fixture.Navigator, fixture.Host,
                fixture.BindingSource, fixture.Policy);

            Assert.True(fixture.Navigator.SaveEnabled);
            Assert.True(fixture.Navigator.AddNewEnabled);
            Assert.False(fixture.NameBox.ReadOnly);
            // The ViewModel primary-key state wins over the property security pass.
            Assert.True(fixture.PrimaryKeyBox.ReadOnly);
            Assert.True(fixture.PrimaryKeyBox.Enabled);

            fixture.Permissions.Deny(AccessPermission.Write);
            ModelSecurityViewBinder.Apply(fixture.Navigator, fixture.Host,
                fixture.BindingSource, fixture.Policy);

            Assert.False(fixture.Navigator.SaveEnabled);
            Assert.True(fixture.Navigator.AddNewEnabled);
            Assert.True(fixture.NameBox.ReadOnly);
            Assert.True(fixture.PrimaryKeyBox.ReadOnly);

            fixture.ViewModel.AddNewState = true;

            Assert.True(fixture.Navigator.SaveEnabled);
            Assert.False(fixture.NameBox.ReadOnly);
            Assert.False(fixture.PrimaryKeyBox.ReadOnly);
            Assert.True(fixture.PrimaryKeyBox.Enabled);

            fixture.ViewModel.AddNewState = false;

            Assert.False(fixture.Navigator.SaveEnabled);
            Assert.True(fixture.NameBox.ReadOnly);
            Assert.True(fixture.PrimaryKeyBox.ReadOnly);
        }
        finally { fixture.Dispose(); }
    }

    [Fact]
    public void BinderFollowsAddNewStateWhenInsertPermissionIsDenied()
    {
        var fixture = new BinderFixture();
        try
        {
            fixture.Permissions.Deny(AccessPermission.Insert);
            ModelSecurityViewBinder.Apply(fixture.Navigator, fixture.Host,
                fixture.BindingSource, fixture.Policy);

            Assert.True(fixture.Navigator.SaveEnabled);
            Assert.False(fixture.Navigator.AddNewEnabled);
            Assert.False(fixture.NameBox.ReadOnly);

            fixture.ViewModel.AddNewState = true;

            Assert.False(fixture.Navigator.SaveEnabled);
            Assert.True(fixture.NameBox.ReadOnly);

            fixture.ViewModel.AddNewState = false;

            Assert.True(fixture.Navigator.SaveEnabled);
            Assert.False(fixture.NameBox.ReadOnly);
        }
        finally { fixture.Dispose(); }
    }

    [Fact]
    public void BinderMapsReadAndDeletePermissionsToNavigatorCommands()
    {
        var fixture = new BinderFixture();
        try
        {
            fixture.Permissions.Deny(AccessPermission.Read);
            fixture.Permissions.Deny(AccessPermission.Write);
            fixture.Permissions.Deny(AccessPermission.Delete);
            ModelSecurityViewBinder.Apply(fixture.Navigator, fixture.Host,
                fixture.BindingSource, fixture.Policy);

            Assert.False(fixture.Navigator.FindEnabled);
            Assert.False(fixture.Navigator.RefreshEnabled);
            Assert.False(fixture.Navigator.PrintEnabled);
            Assert.False(fixture.Navigator.DeleteEnabled);
            Assert.False(fixture.NameBox.Visible);
            Assert.True(fixture.NameBox.ReadOnly);
        }
        finally { fixture.Dispose(); }
    }

    private sealed class BinderFixture : IDisposable
    {
        public BinderFixture()
        {
            ViewModel = new ViewModel<Author>(Name: "vmAuthor");
            var author = new Author { au_id = "A", au_fname = "first" };
            ViewModel.ModelItems = new List<Author> { author };
            ViewModel.ModelItemsShadow = new List<Author>
            {
                new Author { au_id = "A", au_fname = "first" }
            };
            ViewModel.CurrentModelItemIndex = 0;

            BindingSource = new BindingSource { DataSource = ViewModel.ModelItems };
            ViewModel.SetBindingSource(BindingSource);

            Form = new Form();
            Host = new Panel();
            Form.Controls.Add(Host);

            PrimaryKeyBox = new TextBox { Name = "au_id" };
            NameBox = new TextBox { Name = "au_fname" };
            PrimaryKeyBox.DataBindings.Add(nameof(TextBox.Text), BindingSource, nameof(Author.au_id));
            NameBox.DataBindings.Add(nameof(TextBox.Text), BindingSource, nameof(Author.au_fname));
            Host.Controls.Add(PrimaryKeyBox);
            Host.Controls.Add(NameBox);

            Grid = new DataGridView();
            Navigator = new DataNavigator();
            Assert.True(Navigator.AddViewModel(ViewModel, DataGridView: Grid).Success);
            Navigator.SetActiveViewModel(ViewModel);

            Permissions = new PermissionSecurityService();
            Policy = new ModelAuthorizationPolicy(
                typeof(Author), ViewModel.GetType(), () => Permissions);
        }

        public ViewModel<Author> ViewModel { get; }
        public BindingSource BindingSource { get; }
        public Form Form { get; }
        public Panel Host { get; }
        public TextBox PrimaryKeyBox { get; }
        public TextBox NameBox { get; }
        public DataGridView Grid { get; }
        public DataNavigator Navigator { get; }
        public PermissionSecurityService Permissions { get; }
        public ModelAuthorizationPolicy Policy { get; }

        public void Dispose()
        {
            Navigator.Dispose();
            Grid.Dispose();
            Host.Dispose();
            Form.Dispose();
            BindingSource.Dispose();
        }
    }

    private sealed class PermissionSecurityService : ISecurityService
    {
        private AccessPermission _denied;

        public bool IsEnabled => true;

        public void Deny(AccessPermission permission) => _denied |= permission;

        public bool IsAllowed(SecurityScope scope, string resourceId, AccessPermission requestedPermissions)
        {
            return (requestedPermissions & _denied) == AccessPermission.None;
        }
    }
}
