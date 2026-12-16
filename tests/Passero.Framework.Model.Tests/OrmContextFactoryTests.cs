using Passero.Framework.Base;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Offline ORM routing tests. No database connection is opened.
/// </summary>
public sealed class OrmContextFactoryTests
{
    private const string FakePubsConnection = "Server=(local);Database=pubs;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1";

    [Fact]
    public void CreateDapper_UsesDapperContext()
    {
        using var context = ORMContextFactory.Create(ORMType.Dapper, FakePubsConnection, new[] { typeof(Author) });
        Assert.IsType<DapperDbContext>(context);
        Assert.Equal(ORMType.Dapper, context.ORMType);
    }

    [Fact]
    public void CreateEntityFramework_SelectsEfCoreOnNet8()
    {
        using var context = ORMContextFactory.Create(ORMType.EntityFramework, FakePubsConnection, new[] { typeof(Author) });
        Assert.Equal(ORMType.EntityFrameworkCore, context.ORMType);
    }

    [Fact]
    public void CreateEntityFrameworkCore_ReportsExpectedProvider()
    {
        using var context = ORMContextFactory.Create(ORMType.EntityFrameworkCore, FakePubsConnection, new[] { typeof(Author) });
        Assert.Equal(ORMType.EntityFrameworkCore, context.ORMType);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Create_RejectsMissingConnectionString(string connectionString)
    {
        Assert.Throws<ArgumentNullException>(() => ORMContextFactory.Create(ORMType.Dapper, connectionString));
    }
}
