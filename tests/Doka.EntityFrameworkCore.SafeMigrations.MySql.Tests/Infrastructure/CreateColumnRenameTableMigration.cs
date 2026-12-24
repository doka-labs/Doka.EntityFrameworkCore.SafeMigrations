namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Creates the table with both dependent columns.</summary>
[DbContext(typeof(ColumnRenameDbContext))]
[Migration(ColumnRenameDbContext.CreateMigrationId)]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CreateColumnRenameTableMigration : Migration
{
    /// <inheritdoc />
    protected override void Up(
        MigrationBuilder migrationBuilder
    ) => migrationBuilder.CreateTableIfNotExists(
        ColumnRenameDbContext.TableName,
        table => new
        {
            id = table.Column<int>("int", nullable: false),
            old_source = table.Column<int>("int", nullable: true),
            result = table.Column<int>("int", nullable: true, defaultValueSql: "(`old_source` + 1)"),
            twice = table.Column<int>("int", nullable: true, computedColumnSql: "`old_source` * 2", stored: true),
        },
        constraints: table => table.PrimaryKey("PRIMARY", row => row.id));

    /// <inheritdoc />
    protected override void Down(
        MigrationBuilder migrationBuilder
    ) => migrationBuilder.DropTableIfExists(ColumnRenameDbContext.TableName);

    /// <inheritdoc />
    protected override void BuildTargetModel(
        ModelBuilder modelBuilder
    ) => ColumnRenameDbContext.ConfigureModel(modelBuilder, "old_source");
}
