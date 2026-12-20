using FlexLabs.EntityFrameworkCore.Upsert.Internal;
using Microsoft.EntityFrameworkCore;

namespace FlexLabs.EntityFrameworkCore.Upsert.Tests.Internal;

public class RelationalTableTests
{
    public class Guild
    {
        public int Id { get; set; }
        public GuildSettings Settings { get; set; } = null!;
    }

    public class GuildSettings
    {
        public Guild Owner { get; set; } = null!;
        public int MaxMembers { get; set; }
    }

    private class OwnedCycleContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSqlite("Data Source=:memory:");

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Guild>()
                .OwnsOne(g => g.Settings);
        }
    }

    [Fact]
    public void OwnedEntityInverseNavigation_DoesNotRecurse()
    {
        using var context = new OwnedCycleContext();
        var entityType = context.Model.FindEntityType(typeof(Guild))!;

        var table = new RelationalTable(entityType, "Guilds", false);

        table.Columns.Select(c => c.ColumnName).Should().Contain("Settings_MaxMembers");
    }
}
