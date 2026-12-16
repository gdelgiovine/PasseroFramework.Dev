using System;
using System.Reflection;
using Dapper;
using Passero.Framework;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Characterization of existing Wisej.NET 4.1 controls; no SQL connection is
/// required. Focus on a regression in the legacy lookup's SQL parameter copy.
/// </summary>
public sealed class ControlsSqlSafetyTests
{
    [Theory]
    [InlineData("EnsureSQLQueryValueMember", "ValueMember")]
    [InlineData("EnsureSQLQueryDisplayMember", "DisplayMember")]
    public void LegacyLookupPreservesAdditionalParameterValuesAndOwnLookupParameter(
        string builderMethod, string lookupParameter)
    {
        using var lookup = new DbLookUpTextBox
        {
            ModelClass = typeof(Author),
            ValueMember = "au_id",
            DisplayMember = "au_lname",
            WhereClause = "tenant = @Tenant AND region = @Region",
            Text = "O'Connor",
            DbParameters = new DynamicParameters()
        };
        lookup.DbParameters.Add("Tenant", "abr");
        lookup.DbParameters.Add("Region", 17);

        var method = typeof(DbLookUpTextBox).GetMethod(
            builderMethod, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(lookup, null);

        var field = typeof(DbLookUpTextBox).GetField(
            "parameters", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var actual = Assert.IsType<DynamicParameters>(field!.GetValue(lookup));

        Assert.Equal("abr", actual.Get<string>("Tenant"));
        Assert.Equal(17, actual.Get<int>("Region"));
        Assert.Equal("O'Connor", actual.Get<string>(lookupParameter));
        Assert.Contains("@Tenant", lookup.SQLQuery);
        Assert.Contains("@Region", lookup.SQLQuery);
        Assert.DoesNotContain("O'Connor", lookup.SQLQuery);
        Assert.Equal("abr", lookup.DbParameters.Get<string>("Tenant"));
    }

    [Fact]
    public void NavigatorFilterRemainsParameterizedWhenTextContainsSqlSyntax()
    {
        var parameters = new DynamicParameters();
        var result = NavFilterSqlEngine.BuildColumnPredicate(
            "au_lname",
            typeof(string),
            "O'Brien*",
            false,
            "author",
            parameters,
            new NavFilterSqlOptions(),
            new ProviderFeatures());

        Assert.True(result.Success, string.Join("; ", result.Errors.ConvertAll(e => e.TechnicalMessage)));
        Assert.Contains("LIKE", result.Sql);
        Assert.DoesNotContain("O'Brien", result.Sql);
        Assert.Single(parameters.ParameterNames);
        Assert.Equal("O'Brien%", parameters.Get<string>("author_1"));
    }

    [Fact]
    public void QueryBuilderKeepsFilterValuesAsParametersNotSqlLiterals()
    {
        using var builder = new QueryBuilderControl
        {
            DefaultSQLQuery = "SELECT * FROM Authors"
        };
        builder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "au_lname",
                SqlFieldName = "au_lname",
                Type = QueryGridFieldType.String
            }
        });
        builder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new System.Collections.Generic.List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname",
                    Operator = "contains",
                    Value = "O'Brien"
                }
            }
        });

        var result = builder.GetParameterizedSqlWhere();
        Assert.Contains("LIKE", result.WhereClause);
        Assert.DoesNotContain("O'Brien", result.WhereClause);
        Assert.Contains("WHERE", builder.SQLQuery);
        Assert.Contains(result.Parameters.Values,
            value => value is string text && text == "%O'Brien%");
    }
}
