using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using FlexLabs.EntityFrameworkCore.Upsert.Internal.Expressions;
using FlexLabs.EntityFrameworkCore.Upsert.Runners;
using FlexLabs.EntityFrameworkCore.Upsert.Tests.Runners.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace FlexLabs.EntityFrameworkCore.Upsert.Tests.Runners;

/// <summary>
/// Tests for GenerateCommand with returnColumns (deleted/inserted projection) for SQL Server,
/// and tests that unsupported providers throw the expected exceptions.
/// </summary>
public class ReturnWithProjectionTests
{
    private readonly SqlServerUpsertCommandRunner _sqlServerRunner = new();
    private readonly PostgreSqlUpsertCommandRunner _postgresRunner = new();
    private readonly MySqlUpsertCommandRunner _mysqlRunner = new();
    private readonly OracleUpsertCommandRunner _oracleRunner = new();

    // Minimal entity data for GenerateCommand
    private static ICollection<ICollection<(string ColumnName, ConstantValue Value, string? DefaultSql, bool AllowInserts)>> MakeEntities()
    {
        var cv = new ConstantValue(1); cv.ArgumentIndex = 0;
        return [[(ColumnName: "ID", Value: cv, DefaultSql: null, AllowInserts: true),]];
    }

    private static ICollection<(string ColumnName, bool IsNullable)> MakeJoinColumns()
        => [("ID", false)];

    private static IEntityType BuildEntityType()
    {
        var options = new DbContextOptionsBuilder<TestEntityDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using var context = new TestEntityDbContext(options);
        return context.Model.FindEntityType(typeof(TestEntity))!;
    }

    private sealed class TestEntityDbContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<TestEntity> TestEntities { get; set; } = null!;
    }

    private sealed class ReaderMapperRunner : SqlServerUpsertCommandRunner
    {
        public static Func<DbDataReader, TOutput> CreateMapper<TOutput>(
            Expression<Func<TestEntity?, TestEntity?, TOutput>> expression,
            IProperty[]? columnProperties = null,
            IRelationalTypeMappingSource? typeMappingSource = null)
            => CreateReaderMapper<TestEntity, TOutput>(expression, columnProperties, typeMappingSource);
    }

    // TestEntity.Total is stored as a string, so the model type (int) differs from the provider type.
    private sealed class ConvertedDbContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<TestEntity> TestEntities { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<TestEntity>().Property(e => e.Total).HasConversion<string>();
    }

    // Creates the mapper through the EF Core type mappings, as the runner does.
    private static Func<DbDataReader, TOutput> CreateMappedMapper<TOutput>(Expression<Func<TestEntity?, TestEntity?, TOutput>> expression)
    {
        var options = new DbContextOptionsBuilder<ConvertedDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using var context = new ConvertedDbContext(options);

        var entityType = context.Model.FindEntityType(typeof(TestEntity))!;
        var properties = RelationalUpsertCommandRunner.ParseReturnExpression(expression, entityType).Select(c => c.Property).ToArray();

        return ReaderMapperRunner.CreateMapper(expression, properties, context.GetService<IRelationalTypeMappingSource>());
    }

    private static DbDataReader CreateReader(string column, Type type, object? value)
    {
        var table = new DataTable();
        table.Columns.Add(column, type);
        table.Rows.Add(value ?? DBNull.Value);

        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }

    private sealed class FieldInitDto
    {
        public string Name = string.Empty;
    }

    // ── SQL Server GenerateCommand with returnColumns ──────────────────────────

    [Fact]
    public void SqlServer_GenerateCommand_ReturnColumns_InsertedOnly()
    {
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("Name", false, "Name"),
            ("Total", false, "Total"),
        };

        var sql = _sqlServerRunner.GenerateCommand(
            "[TestEntity]",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns);

        Assert.Contains("OUTPUT inserted.[Name] AS [Name], inserted.[Total] AS [Total]", sql);
        Assert.DoesNotContain("inserted.*", sql);
    }

    [Fact]
    public void SqlServer_GenerateCommand_ReturnColumns_DeletedAndInserted()
    {
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("OldName", true, "Name"),
            ("NewName", false, "Name"),
        };

        var sql = _sqlServerRunner.GenerateCommand(
            "[TestEntity]",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns);

        Assert.Contains("OUTPUT deleted.[Name] AS [OldName], inserted.[Name] AS [NewName]", sql);
    }

    [Fact]
    public void SqlServer_GenerateCommand_EmptyReturnColumns_ReturnsAll()
    {
        // empty collection = returnResult=true (all columns via OUTPUT inserted.*)
        var sql = _sqlServerRunner.GenerateCommand(
            "[TestEntity]",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: []);

        Assert.Contains("OUTPUT inserted.*", sql);
    }

    [Fact]
    public void SqlServer_GenerateCommand_NullReturnColumns_NoOutput()
    {
        var sql = _sqlServerRunner.GenerateCommand(
            "[TestEntity]",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: null);

        Assert.DoesNotContain("OUTPUT", sql);
    }

    // ── PostgreSQL ────────────────────────────────────────────────────────────

    [Fact]
    public void PostgreSql_GenerateCommand_EmptyReturnColumns_ReturnsAll()
    {
        var sql = _postgresRunner.GenerateCommand(
            "\"TestEntity\"",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: []);

        Assert.Contains("RETURNING *", sql);
    }

    [Fact]
    public void PostgreSql_GenerateCommand_NonEmptyReturnColumns_Throws()
    {
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("Name", false, "Name"),
        };

        Assert.Throws<NotSupportedException>(() => _postgresRunner.GenerateCommand(
            "\"TestEntity\"",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns));
    }

    [Fact]
    public void MySql_GenerateCommand_ReturnColumns_Throws()
    {
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("Name", false, "Name"),
        };

        Assert.Throws<NotSupportedException>(() => _mysqlRunner.GenerateCommand(
            "`TestEntity`",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns));
    }

    [Fact]
    public void MySql_GenerateCommand_EmptyReturnColumns_Throws()
    {
        // Even empty collection (= returnResult=true) is not supported by MySQL
        Assert.Throws<NotImplementedException>(() => _mysqlRunner.GenerateCommand(
            "`TestEntity`",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: []));
    }

    [Fact]
    public void Oracle_GenerateCommand_ReturnColumns_Throws()
    {
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("Name", false, "Name"),
        };

        Assert.Throws<NotSupportedException>(() => _oracleRunner.GenerateCommand(
            "\"TestEntity\"",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns));
    }

    // ── ParseReturnExpression ─────────────────────────────────────────────────

    [Fact]
    public void ParseReturnExpression_MemberInit_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, TestEntity>> expr =
            (deleted, inserted) => new TestEntity { Name = deleted.Name };

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Single(columns);
        var col = columns.First();
        Assert.Equal("Name", col.Alias);
        Assert.True(col.IsDeletedParam);
        Assert.Equal("Name", col.ColumnName);
    }

    [Fact]
    public void ParseReturnExpression_AnonymousType_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, object>> expr =
            (deleted, inserted) => new { OldName = deleted.Name, NewName = inserted.Name };

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Equal(2, columns.Count);
        var list = columns.ToList();
        Assert.Equal("OldName", list[0].Alias);
        Assert.True(list[0].IsDeletedParam);
        Assert.Equal("Name", list[0].ColumnName);
        Assert.Equal("NewName", list[1].Alias);
        Assert.False(list[1].IsDeletedParam);
        Assert.Equal("Name", list[1].ColumnName);
    }

    [Fact]
    public void ParseReturnExpression_InsertedProperty_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, object>> expr =
            (deleted, inserted) => new { NewTotal = inserted.Total };

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Single(columns);
        var col = columns.First();
        Assert.Equal("NewTotal", col.Alias);
        Assert.False(col.IsDeletedParam);
        Assert.Equal("Total", col.ColumnName);
    }

    // ── ParseReturnExpression: parameterised constructor (NewExpression without Members) ──

    [Fact]
    public void ParseReturnExpression_CtorOnly_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, CtorOnlyDto>> expr =
            (deleted, inserted) => new CtorOnlyDto(deleted.Name, inserted.Total);

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Equal(2, columns.Count);
        var list = columns.ToList();
        Assert.Equal("oldName", list[0].Alias);
        Assert.True(list[0].IsDeletedParam);
        Assert.Equal("Name", list[0].ColumnName);
        Assert.Equal("newTotal", list[1].Alias);
        Assert.False(list[1].IsDeletedParam);
        Assert.Equal("Total", list[1].ColumnName);
    }

    // ── ParseReturnExpression: constructor + property bindings (MemberInitExpression with ctor args) ──

    [Fact]
    public void ParseReturnExpression_CtorPlusProps_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, CtorPlusPropsDto>> expr =
            (deleted, inserted) => new CtorPlusPropsDto(deleted.ID) { Name = inserted.Name, Total = inserted.Total };

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Equal(3, columns.Count);
        var list = columns.ToList();
        // Constructor arg comes first
        Assert.Equal("id", list[0].Alias);
        Assert.True(list[0].IsDeletedParam);
        Assert.Equal("ID", list[0].ColumnName);
        // Then property bindings
        Assert.Equal("Name", list[1].Alias);
        Assert.False(list[1].IsDeletedParam);
        Assert.Equal("Name", list[1].ColumnName);
        Assert.Equal("Total", list[2].Alias);
        Assert.False(list[2].IsDeletedParam);
        Assert.Equal("Total", list[2].ColumnName);
    }

    [Fact]
    public void ParseReturnExpression_CtorPlusProps_ReturnsProperty()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, CtorPlusPropsDto>> expr =
            (deleted, inserted) => new CtorPlusPropsDto(deleted.ID) { Name = inserted.Name };

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Equal(2, columns.Count);
        var list = columns.ToList();
        // Each column should carry the IProperty from the entity type
        Assert.Equal("ID", list[0].Property.Name);
        Assert.Equal("Name", list[1].Property.Name);
    }

    [Fact]
    public void CreateReaderMapper_FieldInit_Maps()
    {
        Expression<Func<TestEntity, TestEntity, FieldInitDto>> expression =
            (deleted, inserted) => new FieldInitDto { Name = inserted.Name };
        var mapper = ReaderMapperRunner.CreateMapper(expression);
        var table = new DataTable();
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add("new name");
        using var reader = table.CreateDataReader();
        reader.Read();

        var result = mapper(reader);

        Assert.Equal("new name", result.Name);
    }

    [Fact]
    public void CreateReaderMapper_ConversionOfTheExpression_IsAppliedToTheModelValue()
    {
        // The converter returns an int, which is converted to long as written in the expression. Unboxing the int as long would fail.
        var mapper = CreateMappedMapper<long>((deleted, inserted) => (long)inserted.Total);

        using var reader = CreateReader("Total", typeof(string), "44");

        Assert.Equal(44L, mapper(reader));
    }

    [Fact]
    public void CreateReaderMapper_CheckedConversionOfTheExpression_ThrowsOnOverflow()
    {
        var mapper = CreateMappedMapper<byte>((deleted, inserted) => checked((byte)inserted.Total));

        using var overflowReader = CreateReader("Total", typeof(string), "300");
        Assert.Throws<OverflowException>(() => mapper(overflowReader));

        using var reader = CreateReader("Total", typeof(string), "200");
        Assert.Equal((byte)200, mapper(reader));
    }

    [Fact]
    public void CreateReaderMapper_NullableConversion_MapsNullToNull()
    {
        var mapper = CreateMappedMapper<int?>((deleted, inserted) => (int?)deleted.Total);

        using var nullReader = CreateReader("Total", typeof(string), null);
        Assert.Null(mapper(nullReader));

        using var reader = CreateReader("Total", typeof(string), "7");
        Assert.Equal(7, mapper(reader));
    }

    [Fact]
    public void CreateReaderMapper_ReferenceTypeColumn_MapsNullToNull()
    {
        var mapper = CreateMappedMapper<string>((deleted, inserted) => inserted.Name);

        using var nullReader = CreateReader("Name", typeof(string), null);
        Assert.Null(mapper(nullReader));

        using var reader = CreateReader("Name", typeof(string), "name");
        Assert.Equal("name", mapper(reader));
    }

    [Fact]
    public void CreateReaderMapper_MemberInitWithBaseOutputType_CreatesTheConcreteType()
    {
        // TOutput is object, the expression creates a FieldInitDto.
        var mapper = ReaderMapperRunner.CreateMapper<object>((deleted, inserted) => new FieldInitDto { Name = inserted.Name });

        using var reader = CreateReader("Name", typeof(string), "new name");

        var result = Assert.IsType<FieldInitDto>(mapper(reader));
        Assert.Equal("new name", result.Name);
    }

    // ── SQL Server GenerateCommand with constructor-based returnColumns ────────

    [Fact]
    public void SqlServer_GenerateCommand_CtorPlusProps_OutputClause()
    {
        // Simulates the columns ParseReturnExpression would produce for:
        //   new CtorPlusPropsDto(deleted.ID) { Name = inserted.Name, Total = inserted.Total }
        var returnColumns = new List<(string Alias, bool IsDeletedParam, string ColumnName)>
        {
            ("id", true, "ID"),
            ("Name", false, "Name"),
            ("Total", false, "Total"),
        };

        var sql = _sqlServerRunner.GenerateCommand(
            "[TestEntity]",
            MakeEntities(),
            MakeJoinColumns(),
            updateExpressions: null,
            updateCondition: null,
            returnColumns: returnColumns);

        Assert.Contains("OUTPUT deleted.[ID] AS [id], inserted.[Name] AS [Name], inserted.[Total] AS [Total]", sql);
    }

    // ── ParseReturnExpression: scalar projections ─────────────────────────────

    [Fact]
    public void ParseReturnExpression_ScalarProperty_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, string>> expr =
            (deleted, inserted) => inserted.Name;

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Single(columns);
        var col = columns.First();
        Assert.False(col.IsDeletedParam);
        Assert.Equal("Name", col.ColumnName);
    }

    [Fact]
    public void ParseReturnExpression_ScalarWithConvert_Parses()
    {
        var entityType = BuildEntityType();

        Expression<Func<TestEntity, TestEntity, int?>> expr =
            (deleted, inserted) => (int?)deleted.Total;

        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        Assert.Single(columns);
        var col = columns.First();
        Assert.True(col.IsDeletedParam);
        Assert.Equal("Total", col.ColumnName);
    }

    [Fact]
    public void ValidateDeletedReturnProjection_RejectsNonNullableValueType()
    {
        var entityType = BuildEntityType();
        Expression<Func<TestEntity, TestEntity, int>> expr =
            (deleted, inserted) => deleted.Total;
        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        var exception = Assert.Throws<ArgumentException>(() =>
            RelationalUpsertCommandRunner.ValidateDeletedReturnProjection(columns, "returnExpression"));

        Assert.Contains("can be NULL", exception.Message);
        Assert.Equal("returnExpression", exception.ParamName);
    }

    [Fact]
    public void ValidateDeletedReturnProjection_AllowsNullableValueType()
    {
        var entityType = BuildEntityType();
        Expression<Func<TestEntity, TestEntity, int?>> expr =
            (deleted, inserted) => (int?)deleted.Total;
        var columns = RelationalUpsertCommandRunner.ParseReturnExpression(expr, entityType);

        RelationalUpsertCommandRunner.ValidateDeletedReturnProjection(columns, "returnExpression");
    }
}
