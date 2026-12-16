using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using Passero.Framework;
using Passero.Framework.Controls;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Model.Tests;

public sealed class Phase27ControlsRobustnessTests
{
    private static QueryBuilderColumn Column(string field = "Name", QueryGridFieldType type = QueryGridFieldType.String)
        => new QueryBuilderColumn { Field = field, SqlFieldName = field, Label = field, Type = type };

    private static QueryBuilderRuleSet Rules(params QueryBuilderRuleNode[] nodes)
        => new QueryBuilderRuleSet { Condition = "and", Rules = nodes.ToList() };

    private static QueryBuilderRuleNode Rule(string field = "Name", string op = "contains", object? value = null)
        => new QueryBuilderRuleNode { Field = field, Operator = op, Value = value ?? "O'Brien" };

    private static QueryBuilderControl Builder()
    {
        var builder = new QueryBuilderControl { DefaultSQLQuery = "SELECT * FROM T WHERE tenant = @Tenant ORDER BY Name" };
        builder.DefaultSQLQueryParameters.Add("Tenant", 7);
        builder.SetColumns(new[] { Column(), Column("Other") });
        builder.LoadRules(Rules(Rule()));
        return builder;
    }

    [Theory]
    [InlineData("Retired", "equal")]
    [InlineData("Name", "not-a-real-operator")]
    [InlineData("", "equal")]
    public void InvalidSavedRuleDoesNotReplaceValidRuleOrPublishStaleSql(string field, string op)
    {
        using var builder = Builder();
        builder.GetParameterizedSqlWhere();
        Assert.Throws<InvalidOperationException>(() => builder.LoadRules(Rules(Rule(field, op))));
        Assert.Equal("Name", Assert.Single(builder.GetRules().Rules).Field);
        Assert.Empty(builder.SQLQuery);
        Assert.Empty(builder.Parameters.ParameterNames);
        var valid = builder.GetParameterizedSqlWhere();
        Assert.Contains("Name LIKE", valid.WhereClause);
        Assert.Equal(7, builder.Parameters.Get<int>("Tenant"));
    }

    [Theory]
    [InlineData("{\"condition\":\"and\",\"rules\":[{\"field\":\"Unknown\",\"operator\":\"equal\",\"value\":\"x\"}]}")]
    [InlineData("{\"condition\":\"and\",\"rules\":[{\"field\":\"Name\",\"operator\":\"unknown\",\"value\":\"x\"}]}")]
    [InlineData("{\"condition\":\"and\",\"rules\":[{\"condition\":\"or\",\"rules\":[{\"field\":\"Unknown\",\"operator\":\"equal\"}]}]}")]
    [InlineData("{\"condition\":\"xor\",\"rules\":[]}")]
    [InlineData("{\"rules\":null}")]
    [InlineData("{}")]
    public void InvalidJsonCannotSilentlyBecomeFirstColumnOrEmptyFilter(string json)
    {
        using var builder = Builder();
        var before = builder.GetRulesJson();
        builder.GetParameterizedSqlWhere();
        Assert.Throws<InvalidOperationException>(() => builder.LoadRulesJson(json));
        Assert.Equal(before, builder.GetRulesJson());
        Assert.Empty(builder.SQLQuery);
        Assert.Empty(builder.Parameters.ParameterNames);
    }

    [Fact]
    public void MissingOrAmbiguousCatalogEntryIsRejectedAtGeneration()
    {
        using var builder = Builder();
        builder.GetParameterizedSqlWhere();
        builder.Columns.Add(Column("NAME"));
        Assert.Throws<InvalidOperationException>(() => builder.GetParameterizedSqlWhere());
        Assert.Empty(builder.SQLQuery);
        Assert.Empty(builder.Parameters.ParameterNames);
        builder.Columns.RemoveAt(builder.Columns.Count - 1);
        builder.Columns.RemoveAt(0);
        Assert.Throws<InvalidOperationException>(() => builder.GetParameterizedSqlWhere());
    }

    [Fact]
    public void ColumnReplacementKeepsExistingRulesAndValuesOrRejectsRemoval()
    {
        using var builder = Builder();
        builder.SetColumns(new[] { Column("Other"), Column() });
        var rule = Assert.Single(builder.GetRules().Rules);
        Assert.Equal("Name", rule.Field);
        Assert.Equal("contains", rule.Operator);
        Assert.Equal("O'Brien", rule.Value);
        Assert.Throws<InvalidOperationException>(() => builder.SetColumns(new[] { Column("Other") }));
        Assert.Equal(2, builder.Columns.Count);
        Assert.Equal("Name", Assert.Single(builder.GetRules().Rules).Field);
        var result = builder.GetParameterizedSqlWhere();
        Assert.Contains("Name LIKE", result.WhereClause);
        Assert.Equal(7, builder.Parameters.Get<int>("Tenant"));
        Assert.DoesNotContain("O'Brien", builder.SQLQuery);
    }

    [Fact]
    public void ExplicitEmptyRuleSetStillUsesUnchangedBaseSqlAndParameters()
    {
        using var builder = Builder();
        builder.LoadRulesJson("{\"condition\":\"and\",\"rules\":[]}");
        var result = builder.GetParameterizedSqlWhere();
        Assert.Empty(result.WhereClause);
        Assert.Equal(builder.DefaultSQLQuery, builder.SQLQuery);
        Assert.Equal(7, builder.Parameters.Get<int>("Tenant"));
    }

    [Fact]
    public void TypeChangeAndOperatorNotAllowedForColumnAreRejected()
    {
        using var builder = Builder();
        Assert.Throws<InvalidOperationException>(() => builder.SetColumns(new[] { Column("Name", QueryGridFieldType.Number) }));
        var node = Rule();
        node.Type = "number";
        Assert.Throws<InvalidOperationException>(() => builder.LoadRules(Rules(node)));
    }

    public sealed class LookupRow
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
    }

    private static DbLookUpTextBox Lookup(bool sameColumn = false)
        => new DbLookUpTextBox { ValueMember = "Id", DisplayMember = sameColumn ? "Id" : "Label" };

    private static LookupRow Row(string id = "A") => new LookupRow { Id = id, Label = "Label " + id };

    [Fact]
    public void DynamicLookupExceptionClearsPreviousModelValueAndBoundText()
    {
        using var lookup = Lookup();
        using var output = new TextBox { Name = "output" };
        lookup.AddControl(output, nameof(TextBox.Text), nameof(LookupRow.Label));
        int events = 0;
        lookup.eLookUp += () => events++;
        lookup.DynamicDataSource = () => Row();
        Assert.True(lookup.LookUp());
        Assert.Equal("A", lookup.Value);
        Assert.Equal("Label A", output.Text);
        lookup.DynamicDataSource = () => throw new InvalidOperationException("source failure");
        Assert.False(lookup.LookUp());
        Assert.False(lookup.ValidLookUp);
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
        Assert.Empty(lookup.Text);
        Assert.Empty(output.Text);
        Assert.Equal(2, events);
    }

    [Fact]
    public void NullOrEmptyDataSourceDoesNotReturnPriorSuccessfulModel()
    {
        using var lookup = Lookup();
        lookup.DataSource = new List<LookupRow> { Row() };
        Assert.True(lookup.LookUp());
        lookup.DataSource = new List<LookupRow>();
        Assert.False(lookup.LookUp());
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
        Assert.Empty(lookup.Text);
    }

    [Fact]
    public void FailedGenericResultWithRowsIsNotAccepted()
    {
        using var lookup = Lookup(true);
        lookup.Text = "A";
        lookup.DynamicDataSource = () => new ExecutionResult<List<LookupRow>>
        {
            ResultCode = ExecutionResultCodes.Failed,
            Value = new List<LookupRow> { Row() }
        };
        Assert.False(lookup.LookUp(true));
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
    }

    [Fact]
    public void SuccessfulGenericResultUsesValuePropertyAndDoesNotPersistAutomaticPredicate()
    {
        using var lookup = Lookup(true);
        lookup.Text = "B";
        lookup.DynamicDataSource = () => new ExecutionResult<List<LookupRow>>
        {
            Value = new List<LookupRow> { Row("A"), Row("B") }
        };
        Assert.True(lookup.LookUp(true));
        Assert.Equal("B", lookup.Value);
        lookup.DynamicDataSource = () => new List<LookupRow> { Row("C") };
        Assert.True(lookup.LookUp());
        Assert.Equal("C", lookup.Value);
    }

    [Fact]
    public void CallerFilterSurvivesGenericResult()
    {
        using var lookup = Lookup(true);
        lookup.SetFilter(x => ((LookupRow)x).Id == "B");
        lookup.Text = "A";
        lookup.DynamicDataSource = () => new ExecutionResult<List<LookupRow>>
        {
            Value = new List<LookupRow> { Row("A"), Row("B") }
        };
        Assert.True(lookup.LookUp());
        Assert.Equal("B", lookup.Value);
        lookup.DynamicDataSource = () => new List<LookupRow> { Row("C"), Row("B") };
        Assert.True(lookup.LookUp());
        Assert.Equal("B", lookup.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NullAssignmentAndExplicitClearInvalidateSuccessfulLookup(bool assignNull)
    {
        using var lookup = Lookup();
        lookup.DynamicDataSource = () => Row();
        Assert.True(lookup.LookUp());
        if (assignNull) lookup.Value = null!;
        else lookup.ClearControls();
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
        Assert.False(lookup.ValidLookUp);
    }

    [Fact]
    public void MissingBoundPropertyFailsAndClearsOtherMappedControls()
    {
        using var lookup = Lookup();
        using var output = new TextBox { Name = "first" };
        using var invalid = new TextBox { Name = "second" };
        lookup.DynamicDataSource = () => Row();
        lookup.AddControl(output, nameof(TextBox.Text), nameof(LookupRow.Label));
        lookup.AddControl(invalid, nameof(TextBox.Text), "Missing");
        Assert.False(lookup.LookUp());
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
        Assert.Empty(output.Text);
    }

    [Fact]
    public void AssignedKeyIsUsedForEnhancedGenericLookup()
    {
        using var lookup = Lookup();
        lookup.DynamicDataSource = () => new ExecutionResult<List<LookupRow>>
        {
            Value = new List<LookupRow> { Row("A"), Row("B") }
        };
        lookup.Value = "B";
        Assert.True(lookup.ValidLookUp);
        Assert.Equal("B", lookup.Value);
        Assert.Equal("Label B", lookup.Text);
        lookup.Value = "A";
        Assert.True(lookup.ValidLookUp);
        Assert.Equal("A", lookup.Value);
        Assert.Equal("Label A", lookup.Text);
    }

    [Fact]
    public void ChangingSourceInvalidatesPreviousLookupAndAllowsSameKeyRefresh()
    {
        using var lookup = Lookup(true);
        lookup.DynamicDataSource = () => Row("A");
        lookup.Value = "A";
        Assert.True(lookup.ValidLookUp);
        lookup.DynamicDataSource = () => new LookupRow { Id = "A", Label = "new" };
        Assert.False(lookup.ValidLookUp);
        Assert.Null(lookup.Model);
        Assert.Null(lookup.Value);
        lookup.Value = "A";
        Assert.True(lookup.ValidLookUp);
        Assert.Equal("new", lookup.Model["Label"]);
    }

    public sealed class TrackedTextBox : TextBox
    {
        internal static int Created;
        internal static int Disposed;
        public TrackedTextBox() => Created++;
        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed++;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public void TemporaryControlsAreDisposedAndOneFailedResetDoesNotSkipOthers()
    {
        using var lookup = Lookup();
        using var broken = new TrackedTextBox { Name = "broken" };
        using var valid = new TrackedTextBox { Name = "valid", Text = "stale" };
        lookup.AddControl(broken, "MissingProperty", nameof(LookupRow.Label));
        lookup.AddControl(valid, nameof(TextBox.Text), nameof(LookupRow.Label));
        int created = TrackedTextBox.Created, disposed = TrackedTextBox.Disposed;
        lookup.ClearControls();
        Assert.Equal(created + 2, TrackedTextBox.Created);
        Assert.Equal(disposed + 2, TrackedTextBox.Disposed);
        Assert.Empty(valid.Text);
        Assert.False(lookup.ValidLookUp);
    }
}
