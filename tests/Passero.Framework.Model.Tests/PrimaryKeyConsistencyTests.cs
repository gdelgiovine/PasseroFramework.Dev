using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Dapper.ColumnMapper;
using Dapper.Contrib.Extensions;
using Microsoft.EntityFrameworkCore;
using Passero.Framework;
using Passero.Framework.Base;
using PasseroDemo.Models;
using Xunit;
using DapperKey = Dapper.Contrib.Extensions.KeyAttribute;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Contratto condiviso delle chiavi fra Repository, Utilities ed EF Core.
/// Questi test non aprono alcuna connessione SQL.
/// </summary>
public class PrimaryKeyConsistencyTests
{
    public sealed class ExplicitMapped : ModelBase
    {
        [ExplicitKey, ColumnMapping("physical_code")]
        public string Code { get; set; } = "";
    }

    public sealed class IdentityMapped : ModelBase
    {
        [DapperKey] public int Id { get; set; }
    }

    public sealed class DataAnnotationsOnly : ModelBase
    {
        [System.ComponentModel.DataAnnotations.Key, Column("database_id")]
        public string ExternalId { get; set; } = "";
    }

    public sealed class CompositeMapped : ModelBase
    {
        [ExplicitKey, ColumnMapping("first_key")]
        public string First { get; set; } = "";

        [ExplicitKey, Column("second_key")]
        public string Second { get; set; } = "";
    }

    [Theory]
    [InlineData(typeof(ExplicitMapped), "Code", "physical_code")]
    [InlineData(typeof(IdentityMapped), "Id", "Id")]
    [InlineData(typeof(DataAnnotationsOnly), "ExternalId", "database_id")]
    [InlineData(typeof(Salesmaster), "ord_num", "ord_num")]
    public void RepositoryAndUtilitiesRecognizeSameSingleKey(Type modelType, string propertyName, string columnName)
    {
        var properties = Utilities.GetModelPrimaryKeysPropertiesInfo(modelType);
        Assert.Equal(propertyName, Assert.Single(properties).Name);
        Assert.Equal(propertyName, Utilities.GetModelPrimaryKeyNames(modelType));
        Assert.Equal(propertyName, Utilities.GetModelPrimaryKeyNamesNC(modelType));

        var repositoryType = typeof(Repository<>).MakeGenericType(modelType);
        using var repository = (IDisposable)Activator.CreateInstance(repositoryType)!;
        Assert.Equal(propertyName, repositoryType.GetMethod("GetKeyPropertyName")!.Invoke(repository, null));
        Assert.Equal(columnName, repositoryType.GetMethod("GetKeyColumnName")!.Invoke(repository, null));
    }

    [Fact]
    public void CompositeKeyHasOrderedNamesAndDoesNotSilentlyChooseOne()
    {
        var keys = Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(CompositeMapped)).Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "First", "Second" }, keys);
        Assert.Equal("First,Second", Utilities.GetModelPrimaryKeyNames(typeof(CompositeMapped)));
        Assert.Equal(new[] { "First", "Second" }, Utilities.GetModelPrimaryKeyNamesList(typeof(CompositeMapped)));

        using var repository = new Repository<CompositeMapped>();
        Assert.Equal(new[] { "First", "Second" }, repository.GetKeyPropertyNames());
        Assert.Equal(new[] { "first_key", "second_key" }, repository.GetKeyColumnNames());
        Assert.Throws<InvalidOperationException>(() => repository.GetKeyPropertyName());
        Assert.Throws<InvalidOperationException>(() => repository.GetKeyColumnName());
    }

    [Fact]
    public void ExcludingKeysRemovesDapperAndDataAnnotationsKeys()
    {
        using var explicitRepository = new Repository<ExplicitMapped>();
        Assert.DoesNotContain(explicitRepository.GetProperties(excludeKey: true), p => p.Name == "Code");
        Assert.DoesNotContain("Code", explicitRepository.GetPropertyNames(excludeKey: true));
        Assert.DoesNotContain("physical_code", explicitRepository.GetColumns(excludeKey: true));

        using var identityRepository = new Repository<IdentityMapped>();
        Assert.DoesNotContain(identityRepository.GetProperties(excludeKey: true), p => p.Name == "Id");

        Assert.DoesNotContain(Utilities.GetModelPropertiesInfo2(typeof(ExplicitMapped), excludeKey: true),
            p => p.Name == "Code");
        Assert.DoesNotContain("ExternalId", Utilities.GetModelPropertyNames(typeof(DataAnnotationsOnly), excludeKey: true));
    }

    [Theory]
    [InlineData(typeof(ExplicitMapped), "Code", "physical_code")]
    [InlineData(typeof(IdentityMapped), "Id", "Id")]
    [InlineData(typeof(DataAnnotationsOnly), "ExternalId", "database_id")]
    public void EfCoreUsesSameKeyAndPhysicalColumn(Type type, string property, string column)
    {
        const string fakeConnection = "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True";
        using var context = ORMContextFactory.Create(ORMType.EntityFrameworkCore, fakeConnection, new[] { type });
        var ef = context.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>();
        var entity = ef.Model.FindEntityType(type);
        Assert.NotNull(entity);
        var key = entity!.FindPrimaryKey();
        Assert.NotNull(key);
        Assert.Equal(property, Assert.Single(key!.Properties).Name);
        Assert.Equal(column, entity.FindProperty(property)!.GetColumnName());
    }

    [Theory]
    [InlineData(typeof(DataAnnotationsOnly), "database_id", "ExternalId_shadow")]
    [InlineData(typeof(ExplicitMapped), "physical_code", "Code_shadow")]
    [InlineData(typeof(IdentityMapped), "Id", "Id_shadow")]
    public void GeneratedUpdateSqlAlwaysUsesDeclaredPrimaryKey(Type type, string column, string parameter)
    {
        var sql = Utilities.GetUpdateSqlCommand(type, new ProviderFeatures());
        Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(column, sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(parameter, sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WHERE ()", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EfCoreCompositeKeyMatchesSharedMetadata()
    {
        const string fakeConnection = "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True";
        using var context = ORMContextFactory.Create(ORMType.EntityFrameworkCore, fakeConnection, new[] { typeof(CompositeMapped) });
        var entity = context.GetDbContext<Microsoft.EntityFrameworkCore.DbContext>().Model.FindEntityType(typeof(CompositeMapped));
        Assert.NotNull(entity);
        Assert.Equal(new[] { "First", "Second" }, entity!.FindPrimaryKey()!.Properties.Select(p => p.Name));
    }
}
