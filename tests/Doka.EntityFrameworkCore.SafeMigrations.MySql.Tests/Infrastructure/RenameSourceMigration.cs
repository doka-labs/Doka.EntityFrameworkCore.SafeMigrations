namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Renames the same column again in the next pending migration.</summary>
[DbContext(typeof(ColumnRenameDbContext))]
[Migration(ColumnRenameDbContext.SecondRenameMigrationId)]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RenameSourceMigration : Migration
{
    /// <inheritdoc />
    protected override void Up(
        MigrationBuilder migrationBuilder
    ) => RenameOldSourceMigration.Rename(migrationBuilder, "source", "origin");

    /// <inheritdoc />
    protected override void Down(
        MigrationBuilder migrationBuilder
    ) => RenameOldSourceMigration.Rename(migrationBuilder, "origin", "source");

    /// <inheritdoc />
    protected override void BuildTargetModel(
        ModelBuilder modelBuilder
    ) => ColumnRenameDbContext.ConfigureModel(modelBuilder, "origin");
}
