using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using FlexLabs.EntityFrameworkCore.Upsert.Internal.Expressions;
using FlexLabs.EntityFrameworkCore.Upsert.Runners;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace FlexLabs.EntityFrameworkCore.Upsert.Tests.Runners;

/// <summary>
/// Custom runners are a documented extension point. The projection overloads must not break the runners that were written
/// before they existed, and the reader mapper must read the values like EF Core does.
/// </summary>
public class ProjectionCompatibilityTests
{
    private static readonly ICollection<ICollection<(string ColumnName, ConstantValue Value, string? DefaultSql, bool AllowInserts)>> _entities = [];
    private static readonly ICollection<(string ColumnName, bool IsNullable)> _joinColumns = [];

    // A runner that implements the interface as it was before the projection overloads.
    private sealed class LegacyRunner : IUpsertCommandRunner
    {
        public bool Supports(string providerName) => true;

        public int Run<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs)
            where TEntity : class => throw new NotImplementedException();

        public ICollection<TEntity> RunAndReturn<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs)
            where TEntity : class => throw new NotImplementedException();

        public Task<int> RunAsync<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs, CancellationToken cancellationToken)
            where TEntity : class => throw new NotImplementedException();

        public Task<ICollection<TEntity>> RunAndReturnAsync<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs, CancellationToken cancellationToken)
            where TEntity : class => throw new NotImplementedException();
    }

    // A relational runner that implements GenerateCommand with the returnResult flag only.
    private sealed class FlagOnlyRunner : RelationalUpsertCommandRunner
    {
        public bool? ReturnResult { get; private set; }

        protected override string SourcePrefix => string.Empty;
        protected override string TargetPrefix => string.Empty;
        protected override string EscapeName(string name) => name;
        public override bool Supports(string providerName) => true;

        public override string GenerateCommand(
            string tableName,
            ICollection<ICollection<(string ColumnName, ConstantValue Value, string? DefaultSql, bool AllowInserts)>> entities,
            ICollection<(string ColumnName, bool IsNullable)> joinColumns,
            ICollection<(string ColumnName, IKnownValue Value)>? updateExpressions,
            KnownExpression? updateCondition,
            bool returnResult = false)
        {
            ReturnResult = returnResult;
            return "sql";
        }
    }

    [Fact]
    public async Task RunnerOfTheOldInterface_RejectsProjections()
    {
        IUpsertCommandRunner runner = new LegacyRunner();

        Assert.Throws<NotSupportedException>(() => runner.RunAndReturn<Models.TestEntity, int>(null!, null!, [], null!, (deleted, inserted) => 1));
        await Assert.ThrowsAsync<NotSupportedException>(() => runner.RunAndReturnAsync<Models.TestEntity, int>(null!, null!, [], null!, (deleted, inserted) => 1, CancellationToken.None));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void RunnerWithTheFlagOverload_ReceivesTheFlag(bool emptyCollection, bool expected)
    {
        var runner = new FlagOnlyRunner();
        ICollection<(string Alias, bool IsDeletedParam, string ColumnName)>? returnColumns = emptyCollection ? [] : null;

        runner.GenerateCommand("T", _entities, _joinColumns, null, null, returnColumns);

        Assert.Equal(expected, runner.ReturnResult);
    }

    [Fact]
    public void RunnerWithTheFlagOverload_RejectsProjectionColumns()
    {
        var runner = new FlagOnlyRunner();
        ICollection<(string Alias, bool IsDeletedParam, string ColumnName)> returnColumns = [("Name", false, "Name")];

        Assert.Throws<NotSupportedException>(() => runner.GenerateCommand("T", _entities, _joinColumns, null, null, returnColumns));
        Assert.Null(runner.ReturnResult);
    }

    // ── Reader mapper ──────────────────────────────────────────────────────────

    private sealed class MappedRunner : SqlServerUpsertCommandRunner
    {
        public static Func<DbDataReader, TOutput> CreateMapper<TEntity, TOutput>(DbContext context, Expression<Func<TEntity?, TEntity?, TOutput>> expression)
            where TEntity : class
        {
            var entityType = context.Model.FindEntityType(typeof(TEntity))!;
            var properties = ParseReturnExpression(expression, entityType).Select(c => c.Property).ToArray();

            return CreateReaderMapper(expression, properties, context.GetService<IRelationalTypeMappingSource>());
        }
    }

    private sealed class MappedEntity
    {
        public int ID { get; set; }

        // The model type is float and SQLite returns a double.
        public float Ratio { get; set; }

        // A converter that maps a sentinel to null.
        public int? Sentinel { get; set; }
    }

    private sealed class MappedContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<MappedEntity> Entities { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<MappedEntity>().Property(e => e.Sentinel).HasConversion(v => v ?? -1, v => v == -1 ? null : v);
    }

    private static Func<DbDataReader, TOutput> CreateMappedMapper<TOutput>(Expression<Func<MappedEntity?, MappedEntity?, TOutput>> expression)
    {
        var options = new DbContextOptionsBuilder<MappedContext>().UseSqlite("Data Source=:memory:").Options;
        using var context = new MappedContext(options);

        return MappedRunner.CreateMapper(context, expression);
    }

    private static DbDataReader CreateReader(Type type, object value)
    {
        var table = new DataTable();
        table.Columns.Add("Value", type);
        table.Rows.Add(value);

        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }

    [Fact]
    public void ReaderMapper_UsesTheReaderMethodOfTheTypeMapping()
    {
        var mapper = CreateMappedMapper<float>((deleted, inserted) => inserted.Ratio);

        // EF Core reads a float with GetFloat. Providers that store a different type (e.g. a double property of a real column on SQL Server)
        // fail with GetFieldValue<T>, because the reader does not convert.
        var reader = Substitute.For<DbDataReader>();
        reader.IsDBNull(0).Returns(false);
        reader.GetFloat(0).Returns(1.5f);
        reader.GetFieldValue<float>(0).Throws(new InvalidCastException());

        Assert.Equal(1.5f, mapper(reader));
    }
    [Fact]
    public void ReaderMapper_ConverterResultNull_IsAllowedForANullableProperty()
    {
        var mapper = CreateMappedMapper<int?>((deleted, inserted) => inserted.Sentinel);

        using var sentinelReader = CreateReader(typeof(int), -1);
        Assert.Null(mapper(sentinelReader));

        using var reader = CreateReader(typeof(int), 5);
        Assert.Equal(5, mapper(reader));
    }
}