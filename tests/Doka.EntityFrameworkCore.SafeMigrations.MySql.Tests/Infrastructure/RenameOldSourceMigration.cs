namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Renames the column in the order EF Core scaffolds.</summary>
[DbContext(typeof(ColumnRenameDbContext))]
[Migration(ColumnRenameDbContext.FirstRenameMigrationId)]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RenameOldSourceMigration : Migration
{
    /// <inheritdoc />
    protected override void Up(
        MigrationBuilder migrationBuilder
    ) => Rename(migrationBuilder, "old_source", "source");

    /// <inheritdoc />
    protected override void Down(
        MigrationBuilder migrationBuilder
    ) => Rename(migrationBuilder, "source", "old_source");

    /// <inheritdoc />
    protected override void BuildTargetModel(
        ModelBuilder modelBuilder
    ) => ColumnRenameDbContext.ConfigureModel(modelBuilder, "source");

    /// <summary>Renames the column and then supplies the new definition of both dependents.</summary>
    /// <param name="migrationBuilder">The builder of the owning migration.</param>
    /// <param name="source">The current column name.</param>
    /// <param name="target">The new column name.</param>
    internal static void Rename(
        MigrationBuilder migrationBuilder,
        string source,
        string target
    )
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.RenameColumnIfExists(source, ColumnRenameDbContext.TableName, target);
        migrationBuilder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
            "twice",
            ColumnRenameDbContext.TableName,
            "int",
            nullable: true,
            computedColumnSql: $"`{target}` * 2",
            stored: true,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true,
            oldComputedColumnSql: $"`{source}` * 2",
            oldStored: true));

        migrationBuilder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
            "result",
            ColumnRenameDbContext.TableName,
            "int",
            nullable: true,
            defaultValueSql: $"(`{target}` + 1)",
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true,
            oldDefaultValueSql: $"(`{source}` + 1)"));
    }
}
