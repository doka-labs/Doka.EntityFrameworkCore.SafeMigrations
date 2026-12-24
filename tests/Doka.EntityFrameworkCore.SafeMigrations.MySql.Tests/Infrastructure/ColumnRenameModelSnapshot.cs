namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Records the model after the last rename.</summary>
[DbContext(typeof(ColumnRenameDbContext))]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ColumnRenameModelSnapshot : ModelSnapshot
{
    /// <inheritdoc />
    protected override void BuildModel(
        ModelBuilder modelBuilder
    ) => ColumnRenameDbContext.ConfigureModel(modelBuilder, "origin");
}
