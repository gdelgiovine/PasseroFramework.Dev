using System;
using System.Reflection;
using Passero.Framework.Base;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// A QBEForm accepts IPasseroRepository<T> (including EF/custom providers).
/// Its private accessor must not silently cast all repositories to Dapper.
/// </summary>
public sealed class QbeRepositoryContractTests
{
    [Fact]
    public void DefaultDapperRepositoryIsNotReplaced()
    {
        using var form = new QBEForm<Author>();
        Assert.NotNull(form.InternalRepository);
        Assert.IsType<Passero.Framework.Repository<Author>>(form.InternalRepository);
        Assert.Same(form.InternalRepository, GetInternalAccessor(form));
    }

    [Fact]
    public void InjectedNonDapperRepositoryRemainsAccessibleThroughPrivateAccessor()
    {
        using var form = new QBEForm<Author>();
        var customRepository = DispatchProxy.Create<IPasseroRepository<Author>, RepositoryProxy>();
        form.InternalRepository = customRepository;

        Assert.Same(customRepository, form.InternalRepository);
        Assert.Same(customRepository, GetInternalAccessor(form));
    }

    private static object GetInternalAccessor(QBEForm<Author> form)
    {
        var property = typeof(QBEForm<Author>).GetProperty(
            "Repository", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(property);
        return property!.GetValue(form)!;
    }

    // No database calls: this verifies the declared repository interface,
    // without introducing a provider, external SQL dependency or test fixture.
    public class RepositoryProxy : DispatchProxy
    {
        public System.Data.IDbConnection? Connection { get; set; }
        public int Assignments { get; private set; }
        public bool RejectChange { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "Dispose")
                return null;
            if (targetMethod?.Name == "get_DbConnection")
                return Connection;
            if (targetMethod?.Name == "set_DbConnection")
            {
                Assignments++;
                if (RejectChange)
                    throw new NotSupportedException("Connection is context-owned.");
                Connection = (System.Data.IDbConnection?)args![0];
                return null;
            }
            throw new NotSupportedException("The repository is not executed in this contract test.");
        }
    }
    [Fact]
    public void ConnectionAssignmentRetainsInjectedProvider()
    {
        using var form = new QBEForm<Author>();
        var repository = DispatchProxy.Create<IPasseroRepository<Author>, RepositoryProxy>();
        var proxy = (RepositoryProxy)(object)repository;
        var first = DispatchProxy.Create<System.Data.IDbConnection, ConnectionProxy>();
        var second = DispatchProxy.Create<System.Data.IDbConnection, ConnectionProxy>();
        proxy.Connection = first;
        form.InternalRepository = repository;

        form.DbConnection = second;

        Assert.Same(repository, form.InternalRepository);
        Assert.Same(second, form.DbConnection);
        Assert.Equal(1, proxy.Assignments);
    }

    [Fact]
    public void ContextOwnedConnectionDoesNotInvokeSetterIfUnchanged()
    {
        using var form = new QBEForm<Author>();
        var repository = DispatchProxy.Create<IPasseroRepository<Author>, RepositoryProxy>();
        var proxy = (RepositoryProxy)(object)repository;
        var connection = DispatchProxy.Create<System.Data.IDbConnection, ConnectionProxy>();
        proxy.Connection = connection;
        proxy.RejectChange = true;
        form.InternalRepository = repository;

        form.DbConnection = connection;

        Assert.Same(repository, form.InternalRepository);
        Assert.Equal(0, proxy.Assignments);
    }

    [Fact]
    public void RejectedConnectionDoesNotReplaceCustomRepository()
    {
        using var form = new QBEForm<Author>();
        var repository = DispatchProxy.Create<IPasseroRepository<Author>, RepositoryProxy>();
        var proxy = (RepositoryProxy)(object)repository;
        var first = DispatchProxy.Create<System.Data.IDbConnection, ConnectionProxy>();
        var second = DispatchProxy.Create<System.Data.IDbConnection, ConnectionProxy>();
        proxy.Connection = first;
        proxy.RejectChange = true;
        form.InternalRepository = repository;

        Assert.Throws<NotSupportedException>(() => form.DbConnection = second);

        Assert.Same(repository, form.InternalRepository);
        Assert.Same(first, form.DbConnection);
        Assert.Equal(1, proxy.Assignments);
    }

    [Fact]
    public void QueryBuilderParametersKeepMandatoryBaseValues()
    {
        var baseline = new Dapper.DynamicParameters();
        baseline.Add("Tenant", "abr", System.Data.DbType.String, size: 16);
        var filters = new System.Collections.Generic.Dictionary<string, object>
        {
            ["f_1"] = "O'Brien"
        };

        var merged = MergeQueryParameters(baseline, filters);

        Assert.Equal("abr", merged.Get<string>("Tenant"));
        Assert.Equal("O'Brien", merged.Get<string>("f_1"));
        Assert.Equal("abr", baseline.Get<string>("Tenant"));
        Assert.DoesNotContain("f_1", baseline.ParameterNames);
    }

    [Fact]
    public void QueryBuilderEquivalentNamesCannotOverrideMandatoryValues()
    {
        var baseline = new Dapper.DynamicParameters();
        baseline.Add("Tenant", "abr", System.Data.DbType.String, size: 16);
        var equal = new System.Collections.Generic.Dictionary<string, object> { ["@tenant"] = "abr" };
        var merged = MergeQueryParameters(baseline, equal);
        Assert.Single(merged.ParameterNames);
        Assert.Equal("abr", merged.Get<string>("Tenant"));

        var conflicting = new System.Collections.Generic.Dictionary<string, object> { [":TENANT"] = "other" };
        var ex = Assert.Throws<TargetInvocationException>(
            () => MergeQueryParameters(baseline, conflicting));
        Assert.IsType<InvalidOperationException>(ex.InnerException);
        Assert.Equal("abr", baseline.Get<string>("Tenant"));
    }

    private static Dapper.DynamicParameters MergeQueryParameters(
        Dapper.DynamicParameters baseline,
        System.Collections.Generic.Dictionary<string, object> filters)
    {
        var method = typeof(QBEForm<Author>).GetMethod(
            "MergeQueryBuilderParameters", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return Assert.IsType<Dapper.DynamicParameters>(
            method!.Invoke(null, new object[] { baseline, filters }));
    }

    public class ConnectionProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            throw new NotSupportedException("No database connections are opened in these tests.");
        }
    }

}
