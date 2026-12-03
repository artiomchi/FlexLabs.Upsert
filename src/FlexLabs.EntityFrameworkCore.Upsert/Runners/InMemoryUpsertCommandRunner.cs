using System.Linq.Expressions;
using System.Reflection;
using FlexLabs.EntityFrameworkCore.Upsert.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FlexLabs.EntityFrameworkCore.Upsert.Runners;

/// <summary>
/// Upsert command runner for the Microsoft.EntityFrameworkCore.InMemory provider
/// </summary>
public class InMemoryUpsertCommandRunner : UpsertCommandRunnerBase
{
    /// <inheritdoc/>
    public override bool Supports(string providerName) => providerName == "Microsoft.EntityFrameworkCore.InMemory";

    private static IEnumerable<TEntity> RunCore<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs)
        where TEntity : class
    {
        // The relational providers resolve default values in the source row, before matching and updating,
        // so the same needs to happen here to make sure that all of the logic below sees the same values
        foreach (var entity in entities)
            NormaliseDefaults(entityType, entity);

        // Find matching entities in the dbContext
        var matches = FindMatches(entityType, entities, dbContext, commandArgs.MatchExpressions);

        Action<TEntity, TEntity>? updateAction = null;
        Func<TEntity, TEntity, bool>? updateTest = commandArgs.UpdateCondition?.Compile();
        if (commandArgs.UpdateExpression != null)
        {
            // If update expression is specified, create an update delegate based on that
            if (commandArgs.UpdateExpression.Body is not MemberInitExpression entityUpdater)
                throw new ArgumentException(Resources.FormatArgumentMustBeAnInitialiserOfTheTEntityType("updater"), nameof(commandArgs));

            var properties = entityUpdater.Bindings.Select(b => b.Member).OfType<PropertyInfo>();
            var updateFunc = commandArgs.UpdateExpression.Compile();
            updateAction = (dbEntity, newEntity) =>
            {
                var tmp = updateFunc(dbEntity, newEntity);
                foreach (var prop in properties)
                {
                    var property = entityType.FindProperty(prop.Name);
                    prop.SetValue(dbEntity, prop.GetValue(tmp) ?? property?.GetDefaultValue());
                }
            };
        }
        else if (!commandArgs.NoUpdate)
        {
            // Otherwise create a default update delegate that updates all non match, non auto generated, non excluded columns
            var properties = entityType.GetProperties()
                .Where(p => p.ValueGenerated == ValueGenerated.Never)
                .Select(p => typeof(TEntity).GetProperty(p.Name))
                .Where(p => p != null)
                .Except(commandArgs.MatchProperties.Select(c => c.PropertyInfo))
                .Except(commandArgs.ExcludeProperties.Select(c => c.PropertyInfo));
            updateAction = (dbEntity, newEntity) =>
            {
                foreach (var prop in properties)
                {
                    var property = entityType.FindProperty(prop!.Name);
                    prop.SetValue(dbEntity, ApplyDefault(property, prop.GetValue(newEntity)));
                }
            };
        }

        foreach (var match in matches)
        {
            if (match.DbEntity == null)
            {
                dbContext.Add(match.NewEntity);
                continue;
            }

            if (updateTest?.Invoke(match.DbEntity, match.NewEntity) == false)
                continue;

            updateAction?.Invoke(match.DbEntity, match.NewEntity);
        }

        return matches.Select(m => m.DbEntity ?? m.NewEntity);
    }

    // A value that is null, or equal to the property sentinel, is replaced by the configured default value (if there is one)
    private static object? ApplyDefault(IProperty? property, object? value)
        => property != null &&
            (value == null || property.IsSentinel(value)) &&
            property.TryGetUsableDefaultValue(out var defaultValue)
            ? defaultValue
            : value;

    private static void NormaliseDefaults<TEntity>(IEntityType entityType, TEntity entity)
        where TEntity : class
    {
        // Properties without a setter (mapped to a backing field) are supported by writing to the field
        foreach (var property in entityType.GetProperties().Where(p => !p.IsShadowProperty()))
        {
            var value = property.GetGetter().GetClrValue(entity);
            var newValue = ApplyDefault(property, value);
            if (Equals(newValue, value))
                continue;

            if (property.PropertyInfo is { SetMethod: not null } propertyInfo)
                propertyInfo.SetValue(entity, newValue);
            else
                property.FieldInfo?.SetValue(entity, newValue);
        }
    }

    private record struct EntityMatch<TEntity>(
        TEntity? DbEntity,
        TEntity NewEntity
    );

    private static EntityMatch<TEntity>[] FindMatches<TEntity>(IEntityType entityType, IEnumerable<TEntity> entities, DbContext dbContext,
        Expression<Func<TEntity, object?>>? matchExpression)
        where TEntity : class
    {
        if (matchExpression != null)
        {
            return entities.AsQueryable()
                .GroupJoin(dbContext.Set<TEntity>().IgnoreQueryFilters().ToList(), matchExpression, matchExpression, (newEntity, dbEntity) => new { dbEntity, newEntity })
                .SelectMany(x => x.dbEntity.DefaultIfEmpty(), (x, dbEntity) => new EntityMatch<TEntity>(dbEntity, x.newEntity))
                .ToArray();
        }

        // If we're resorting to matching on PKs, we'll have to load them manually
        var primaryKeyProperties = entityType.FindPrimaryKey()?.Properties;
        if (primaryKeyProperties == null)
            return [];

        object?[] getPKs(TEntity entity)
        {
            return primaryKeyProperties
                .Select(p => p.PropertyInfo?.GetValue(entity))
                .ToArray();
        }
        return entities
            .Select(e => new EntityMatch<TEntity>(dbContext.Find<TEntity>(getPKs(e)), e))
            .ToArray();
    }

    /// <inheritdoc/>
    public override int Run<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities, UpsertCommandArgs<TEntity> commandArgs)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(commandArgs);

        RunCore(dbContext, entityType, entities, commandArgs);
        return dbContext.SaveChanges();
    }

    /// <inheritdoc/>
    public override ICollection<TEntity> RunAndReturn<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities,
        UpsertCommandArgs<TEntity> commandArgs)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(commandArgs);

        var result = RunCore(dbContext, entityType, entities, commandArgs);
        dbContext.SaveChanges();

        return result.ToArray();
    }

    /// <inheritdoc/>
    public override Task<int> RunAsync<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities,
        UpsertCommandArgs<TEntity> commandArgs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(commandArgs);

        RunCore(dbContext, entityType, entities, commandArgs);
        return dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task<ICollection<TEntity>> RunAndReturnAsync<TEntity>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities,
        UpsertCommandArgs<TEntity> commandArgs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(commandArgs);

        var result = RunCore(dbContext, entityType, entities, commandArgs);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return result.ToArray();
    }

    /// <inheritdoc/>
    public override ICollection<TOutput> RunAndReturn<TEntity, TOutput>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities,
        UpsertCommandArgs<TEntity> commandArgs, Expression<Func<TEntity?, TEntity?, TOutput>> returnExpression)
        where TEntity : class =>
        throw new NotSupportedException(Resources.ReturnWithDeletedNotSupported);

    /// <inheritdoc/>
    public override Task<ICollection<TOutput>> RunAndReturnAsync<TEntity, TOutput>(DbContext dbContext, IEntityType entityType, ICollection<TEntity> entities,
        UpsertCommandArgs<TEntity> commandArgs, Expression<Func<TEntity?, TEntity?, TOutput>> returnExpression, CancellationToken cancellationToken)
        where TEntity : class =>
        throw new NotSupportedException(Resources.ReturnWithDeletedNotSupported);
}
