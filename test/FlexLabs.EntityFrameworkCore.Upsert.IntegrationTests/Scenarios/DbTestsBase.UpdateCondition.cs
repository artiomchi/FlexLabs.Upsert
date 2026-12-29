using FlexLabs.EntityFrameworkCore.Upsert.IntegrationTests.Base;

namespace FlexLabs.EntityFrameworkCore.Upsert.Tests.EF;

public abstract partial class DbTestsBase
{
    [Fact]
    public void Upsert_UpdateCondition_Constant()
    {
        var dbItem = HelloWorldEntity();

        using var dbContext = Arrange(dbItem);

        var newItem = WhoWhereEntity();

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .WhenMatched((e1, e2) => new TestEntity
            {
                Num2 = e2.Num2,
            })
            .UpdateIf((ed, en) => en.Num2 == 2)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem, num2: newItem.Num2));
    }

    [Fact]
    public void Upsert_UpdateCondition_New()
    {
        using var dbContext = Arrange();

        var newItem = HelloWorldEntity();

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .WhenMatched((e1, e2) => new TestEntity
            {
                Num2 = e2.Num2,
            })
            .UpdateIf((ed, en) => ed.Num2 != en.Num2)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(newItem));
    }

    [Fact]
    public void Upsert_UpdateCondition_New_AutoUpdate()
    {
        using var dbContext = Arrange();

        var newItem = HelloWorldEntity();

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => ed.Num2 != en.Num2)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(newItem));
    }

    [Fact]
    public void Upsert_UpdateCondition_Update()
    {
        var dbItem = HelloWorldEntity();

        using var dbContext = Arrange(dbItem);

        var newItem = WhoWhereEntity();

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .WhenMatched((e1, e2) => new TestEntity
            {
                Num2 = e2.Num2,
            })
            .UpdateIf((ed, en) => ed.Num2 != en.Num2 || ed.Text1 != en.Text1)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem, num2: newItem.Num2));
    }

    [Fact]
    public void Upsert_UpdateCondition_AutoUpdate()
    {
        var dbItem = HelloWorldEntity();

        using var dbContext = Arrange(dbItem);

        var newItem = WhoWhereEntity();

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => ed.Num2 != en.Num2)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(newItem));
    }

    [Fact]
    public void Upsert_UpdateCondition_NoUpdate()
    {
        var dbItem = HelloWorldEntity();

        using var dbContext = Arrange(dbItem);

        var newItem = new TestEntity
        {
            Num1 = 1,
            Num2 = 7,
            Text1 = "who",
            Text2 = "where",
        };

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => ed.Num2 != en.Num2)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem));
    }

    [Fact]
    public void Upsert_UpdateCondition_NullCheck()
    {
        var dbItem1 = new TestEntity
        {
            Num1 = 1,
            Num2 = 2,
            Text1 = "hello",
        };
        var dbItem2 = new TestEntity
        {
            Num1 = 2,
            Num2 = 3,
            Text1 = null
        };

        using var dbContext = Arrange(dbItem1, dbItem2);

        dbContext.TestEntities.UpsertRange(dbItem1, dbItem2)
            .On(j => j.Num1)
            .WhenMatched(j => new TestEntity
            {
                Num2 = j.Num2 + 1,
            })
            .UpdateIf(j => j.Text1 != null)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem1, num2: dbItem1.Num2 + 1),
            test => test.Should().MatchModel(dbItem2));
    }

    [Fact]
    public void Upsert_UpdateCondition_ValueCheck()
    {
        var dbItem1 = new TestEntity
        {
            Num1 = 1,
            Num2 = 2,
            Text1 = "hello",
        };
        var dbItem2 = new TestEntity
        {
            Num1 = 2,
            Num2 = 3,
            Text1 = null
        };

        using var dbContext = Arrange(dbItem1, dbItem2);

        dbContext.TestEntities.UpsertRange(dbItem1, dbItem2)
            .On(j => j.Num1)
            .WhenMatched((j, i) => new TestEntity
            {
                Num2 = j.Num2 + 1,
            })
            .UpdateIf(j => j.Text1 == "hello")
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem1, num2: dbItem1.Num2 + 1),
            test => test.Should().MatchModel(dbItem2));
    }

    [Fact]
    public void Upsert_UpdateCondition_ValueCheck_UpdateColumnFromCondition()
    {
        var dbItem1 = new TestEntity
        {
            Num1 = 1,
            Num2 = 2,
            Text1 = "hello",
        };
        var dbItem2 = new TestEntity
        {
            Num1 = 2,
            Num2 = 3,
            Text1 = null
        };

        using var dbContext = Arrange(dbItem1, dbItem2);

        dbContext.TestEntities.UpsertRange(dbItem1, dbItem2)
            .On(j => j.Num1)
            .WhenMatched((j, i) => new TestEntity
            {
                Num2 = j.Num2 + 1,
                Text1 = "world",
            })
            .UpdateIf(j => j.Text1 == "hello")
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem1, num2: dbItem1.Num2 + 1, text1: "world"),
            test => test.Should().MatchModel(dbItem2));
    }

    [Theory]
    [InlineData(null, "who", true)]
    [InlineData("hello", null, true)]
    [InlineData("hello", "who", true)]
    [InlineData("hello", "hello", false)]
    [InlineData(null, null, false)]
    public void Upsert_UpdateCondition_NotEqual_NullableColumn(string existing, string incoming, bool updated)
    {
        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, Text1 = existing };
        var newItem = new TestEntity { Num1 = 1, Num2 = 2, Text1 = incoming };

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => ed.Text1 != en.Text1)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(updated ? newItem : dbItem));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(5, 5, true)]
    [InlineData(5, 6, false)]
    [InlineData(null, 5, false)]
    [InlineData(5, null, false)]
    public void Upsert_UpdateCondition_Equal_NullableColumn(int? existing, int? incoming, bool updated)
    {
        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, NumNullable1 = existing };
        var newItem = new TestEntity { Num1 = 1, Num2 = 2, NumNullable1 = incoming };

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => ed.NumNullable1 == en.NumNullable1)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(updated ? newItem : dbItem));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("hello", true)]
    [InlineData("locked", false)]
    public void Upsert_UpdateCondition_NotEqualToValue_NullableColumn(string existing, bool updated)
    {
        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, Text1 = existing };
        var newItem = WhoWhereEntity();

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf(j => j.Text1 != "locked")
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(updated ? newItem : dbItem));
    }

    [Theory]
    [InlineData(null, 5, false)]
    [InlineData(5, 5, true)]
    [InlineData(null, null, true)]
    public void Upsert_UpdateCondition_NestedComparison_NullableColumn(int? existing, int? incoming, bool updated)
    {
        Require(Capability.ComparisonAsValue);

        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, NumNullable1 = existing };
        var newItem = new TestEntity { Num1 = 1, Num2 = 2, NumNullable1 = incoming };

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf((ed, en) => (ed.NumNullable1 == en.NumNullable1) != false)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(updated ? newItem : dbItem));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(5, true)]
    public void Upsert_UpdateCondition_NotEqualToConditionalNull_NullableColumn(int? existing, bool updated)
    {
        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, NumNullable1 = existing };
        var newItem = WhoWhereEntity();

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .UpdateIf(j => j.NumNullable1 != (j.Num1 > 0 ? (int?)null : 1))
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(updated ? newItem : dbItem));
    }

    [Fact]
    public void Upsert_UpdateCondition_NullCheck_UpdateColumnFromCondition()
    {
        var dbItem = new TestEntity { Num1 = 1, Num2 = 7, Text1 = null };
        var newItem = WhoWhereEntity();

        using var dbContext = Arrange(dbItem);

        dbContext.TestEntities.Upsert(newItem)
            .On(j => j.Num1)
            .WhenMatched((ed, en) => new TestEntity
            {
                Text1 = en.Text1,
                Num2 = en.Num2,
            })
            .UpdateIf(j => j.Text1 == null)
            .Run();

        dbContext.TestEntities.OrderBy(t => t.ID).Should().SatisfyRespectively(
            test => test.Should().MatchModel(dbItem, num2: newItem.Num2, text1: newItem.Text1));
    }
}
