using System.Data.Common;
using FlexLabs.EntityFrameworkCore.Upsert.IntegrationTests.Base;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FlexLabs.EntityFrameworkCore.Upsert.Tests.EF;

public abstract partial class DbTestsBase
{
    [Fact]
    public void Upsert_ReturnResult_Single()
    {
        Require(Capability.ReturningRecords);

        using var dbContext = Arrange();

        var dashTable = new DashTable
        {
            DataSet = "Test",
            Updated = _now,
        };

        var result = dbContext.DashTable.Upsert(dashTable)
            .On(c => c.DataSet)
            .RunAndReturn();

        result.Should().ContainEquivalentOf(new DashTable
        {
            ID = result.First().ID,
            DataSet = "Test",
            Updated = _now,
        });
    }

    [Fact]
    public void Upsert_ReturnResult_Multiple()
    {
        Require(Capability.ReturningRecords);

        using var dbContext = Arrange(new DashTable { DataSet = "Test1" });

        var dashTables = new[]
        {
            new DashTable
            {
                DataSet = "Test1",
                Updated = _now,
            },
            new DashTable
            {
                DataSet = "Test2",
                Updated = _now,
            }
        };

        var result = dbContext.DashTable.UpsertRange(dashTables)
            .On(c => c.DataSet)
            .RunAndReturn();

        result.Should().HaveCount(2);

        dbContext.DashTable.Should().HaveCount(2);
    }

    [Fact]
    public void Upsert_ReturnResult_TracksChanges()
    {
        Require(Capability.ReturningRecords);

        using var dbContext = Arrange(new DashTable { DataSet = "Test" });

        var dashTable = new DashTable
        {
            DataSet = "Test",
            Updated = _now,
        };

        var result = dbContext.DashTable.Upsert(dashTable)
            .On(c => c.DataSet)
            .RunAndReturn();

        result.Single().Updated = _now.AddYears(1);
        dbContext.SaveChanges();

        var updatedResult = dbContext.DashTable.Single();
        updatedResult.Updated.Should().Be(_now.AddYears(1));
    }

    [Fact]
    public async Task Upsert_WithUpdate_RunAndReturnAsync_ReturnsUpdatedValuesNotTrackedValues()
    {
        Require(Capability.ReturningRecords);

        // Arrange - Insert initial record with Visits = 10
        await using var dbContext = Arrange();

        var initialVisit = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 10,
            FirstVisit = _now,
            LastVisit = _now,
        };

        dbContext.PageVisits.Add(initialVisit);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act - UPSERT with delta +5 (should result in Visits = 15)
        var upsertEntity = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 5,  // Delta to add
            FirstVisit = _now,
            LastVisit = _now.AddHours(1),
        };

        var result = await dbContext.PageVisits.Upsert(upsertEntity)
            .On(v => new { v.UserID, v.Date })
            .WhenMatched((existing, inserted) => new PageVisit
            {
                Visits = existing.Visits + inserted.Visits,  // 10 + 5 = 15
                LastVisit = inserted.LastVisit,
            })
            .RunAndReturnAsync(TestContext.Current.CancellationToken);

        // Assert - Should return the updated value from database (15), not the input value (5)
        result.Should().SatisfyRespectively(
            item => item.Visits.Should().Be(15, "RunAndReturnAsync should return fresh values from database after UPSERT, not stale tracked entities"));

        // Verify database actually has correct value
        var dbValue = await dbContext.PageVisits
            .AsNoTracking()
            .FirstAsync(v => v.UserID == 99 && v.Date == _today, TestContext.Current.CancellationToken);
        dbValue.Visits.Should().Be(15, "the database should have the correct value");
    }

    [Fact]
    public async Task Upsert_WithUpdate_RunAndReturnAsync_Expression_ReturnsUpdatedValuesNotTrackedValues()
    {
        Require(Capability.ReturningProjection);

        // Arrange - Insert initial record with Visits = 10
        await using var dbContext = Arrange();

        var initialVisit = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 10,
            FirstVisit = _now,
            LastVisit = _now,
        };

        dbContext.PageVisits.Add(initialVisit);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act - UPSERT with delta +5 (should result in Visits = 15)
        var upsertEntity = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 5,  // Delta to add
            FirstVisit = _now,
            LastVisit = _now.AddHours(1),
        };

        var result = await dbContext.PageVisits.Upsert(upsertEntity)
            .On(v => new { v.UserID, v.Date })
            .WhenMatched((existing, inserted) => new PageVisit
            {
                Visits = existing.Visits + inserted.Visits,  // 10 + 5 = 15
                LastVisit = inserted.LastVisit,
            })
            .RunAndReturnAsync((deleted, inserted) => new PageVisitResult(deleted.Visits, inserted.Visits)
                    { LastVisit = inserted.LastVisit },
                TestContext.Current.CancellationToken);

        // Assert - Should return the updated value from database (15), not the input value (5)
        result.Should().SatisfyRespectively(item =>
        {
            item.PreviousVisits.Should().Be(initialVisit.Visits,
                "RunAndReturnAsync should return old values from database after UPSERT, not stale tracked entities");
            item.CurrentVisits.Should().Be(initialVisit.Visits + upsertEntity.Visits,
                "RunAndReturnAsync should return fresh values from database after UPSERT, not stale tracked entities");
            item.LastVisit.Should().Be(upsertEntity.LastVisit,
                "RunAndReturnAsync should return fresh values from database after UPSERT, not stale tracked entities");
        });

        // Verify database actually has correct value
        var dbValue = await dbContext.PageVisits
            .AsNoTracking()
            .FirstAsync(v => v.UserID == 99 && v.Date == _today, TestContext.Current.CancellationToken);
        dbValue.Visits.Should().Be(15, "the database should have the correct value");
    }

    internal sealed record PageVisitResult(int? PreviousVisits, int CurrentVisits)
    {
        public DateTime LastVisit { get; set; }
    }

    [Fact]
    public async Task Upsert_WithUpdate_RunAndReturnAsync_Expression_RunsThroughTheInterceptorsOfTheContext()
    {
        Require(Capability.ReturningProjection);

        using (Arrange())
        {
        }

        var connectionInterceptor = new CountingConnectionInterceptor();
        var commandInterceptor = new CountingCommandInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_fixture.DataContextOptions)
            .AddInterceptors(connectionInterceptor, commandInterceptor)
            .Options;
        await using var dbContext = new TestDbContext(options);

        var visit = new PageVisit
        {
            UserID = 98,
            Date = _today,
            Visits = 1,
            FirstVisit = _now,
            LastVisit = _now,
        };

        var result = await dbContext.PageVisits.Upsert(visit)
            .On(v => new { v.UserID, v.Date })
            .RunAndReturnAsync((deleted, inserted) => new PageVisitResult(deleted.Visits, inserted.Visits),
                TestContext.Current.CancellationToken);

        // The connection is opened and the command is executed by EF Core, so the interceptors see them.
        result.Should().ContainSingle().Which.CurrentVisits.Should().Be(1);
        commandInterceptor.Commands.Should().ContainSingle(command => command.Contains("MERGE", StringComparison.Ordinal));
        connectionInterceptor.Opened.Should().BeGreaterThan(0);
    }

    private sealed class CountingConnectionInterceptor : DbConnectionInterceptor
    {
        public int Opened { get; private set; }

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
            => Opened++;

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Opened++;
            return Task.CompletedTask;
        }
    }

    private sealed class CountingCommandInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
    [Fact]
    public void Upsert_WithUpdate_RunAndReturn_Expression_ReturnsUpdatedValuesNotTrackedValues()
    {
        Require(Capability.ReturningProjection);

        // Arrange - Insert initial record with Visits = 10
        using var dbContext = Arrange();

        var initialVisit = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 10,
            FirstVisit = _now,
            LastVisit = _now,
        };

        dbContext.PageVisits.Add(initialVisit);
        dbContext.SaveChanges();

        // Act - UPSERT with delta +5 (should result in Visits = 15)
        var upsertEntity = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 5,  // Delta to add
            FirstVisit = _now,
            LastVisit = _now.AddHours(1),
        };

        var result = dbContext.PageVisits.Upsert(upsertEntity)
            .On(v => new { v.UserID, v.Date })
            .WhenMatched((existing, inserted) => new PageVisit
            {
                Visits = existing.Visits + inserted.Visits,  // 10 + 5 = 15
                LastVisit = inserted.LastVisit,
            })
            .RunAndReturn((deleted, inserted) => new PageVisitResult(deleted.Visits, inserted.Visits)
                    { LastVisit = inserted.LastVisit });

        // Assert - Should return the updated value from database (15), not the input value (5)
        result.Should().SatisfyRespectively(item =>
        {
            item.PreviousVisits.Should().Be(initialVisit.Visits,
                "RunAndReturn should return old values from database after UPSERT, not stale tracked entities");
            item.CurrentVisits.Should().Be(initialVisit.Visits + upsertEntity.Visits,
                "RunAndReturn should return fresh values from database after UPSERT, not stale tracked entities");
            item.LastVisit.Should().Be(upsertEntity.LastVisit,
                "RunAndReturn should return fresh values from database after UPSERT, not stale tracked entities");
        });

        // Verify database actually has correct value
        var dbValue = dbContext.PageVisits
            .AsNoTracking()
            .First(v => v.UserID == 99 && v.Date == _today);
        dbValue.Visits.Should().Be(15, "the database should have the correct value");
    }

    [Fact]
    public void Upsert_WithUpdate_RunAndReturn_ReturnsUpdatedValuesNotTrackedValues()
    {
        Require(Capability.ReturningRecords);

        // Arrange - Insert initial record with Visits = 10
        using var dbContext = Arrange();

        var initialVisit = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 10,
            FirstVisit = _now,
            LastVisit = _now,
        };

        dbContext.PageVisits.Add(initialVisit);
        dbContext.SaveChanges();

        // Act - UPSERT with delta +5 (should result in Visits = 15)
        var upsertEntity = new PageVisit
        {
            UserID = 99,
            Date = _today,
            Visits = 5,  // Delta to add
            FirstVisit = _now,
            LastVisit = _now.AddHours(1),
        };

        var result = dbContext.PageVisits.Upsert(upsertEntity)
            .On(v => new { v.UserID, v.Date })
            .WhenMatched((existing, inserted) => new PageVisit
            {
                Visits = existing.Visits + inserted.Visits,  // 10 + 5 = 15
                LastVisit = inserted.LastVisit,
            })
            .RunAndReturn();

        // Assert - Should return the updated value from database (15), not the input value (5)
        result.Should().SatisfyRespectively(
            item => item.Visits.Should().Be(15, "RunAndReturn should return fresh values from database after UPSERT, not stale tracked entities"));

        // Verify database actually has correct value
        var dbValue = dbContext.PageVisits
            .AsNoTracking()
            .First(v => v.UserID == 99 && v.Date == _today);
        dbValue.Visits.Should().Be(15, "the database should have the correct value");
    }
}
