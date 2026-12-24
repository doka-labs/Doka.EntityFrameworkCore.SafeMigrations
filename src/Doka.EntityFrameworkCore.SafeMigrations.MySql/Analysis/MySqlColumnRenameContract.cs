namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

/// <summary>Describes what one column rename has to restate, or what no longer blocks a rename or drop.</summary>
/// <remarks>The authored definitions are untrusted until the live catalog matches them.</remarks>
/// <param name="Dependents">The dependent columns whose old definition the same migration supplies.</param>
/// <param name="IndependentGeneratedColumns">Known generated columns that do not read the renamed column.</param>
/// <param name="SettledColumns">Columns whose dependency earlier operations of the stream already decided.</param>
/// <param name="SettledObjects">Check constraints and indexes that earlier operations of the stream drop.</param>
internal sealed record MySqlColumnRenameContract(
    IReadOnlyList<MySqlRestatedColumn> Dependents,
    IReadOnlyList<ExpectedColumnDefinition> IndependentGeneratedColumns,
    IReadOnlyCollection<string> SettledColumns,
    IReadOnlyCollection<string> SettledObjects
);

/// <summary>Pairs a dependent column's definition before and after the rename.</summary>
/// <param name="Current">The definition that reads the old column name.</param>
/// <param name="Restated">The same definition reading the new column name.</param>
/// <param name="ChangedEarlier">Whether an earlier operation of the stream already changes the column.</param>
internal sealed record MySqlRestatedColumn(
    ExpectedColumnDefinition Current,
    ExpectedColumnDefinition Restated,
    bool ChangedEarlier
);
