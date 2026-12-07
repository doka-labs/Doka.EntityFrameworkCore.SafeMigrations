namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>States what the source of a scaffolded file must and must not contain.</summary>
/// <param name="Required">Texts the source must contain.</param>
/// <param name="Forbidden">Texts the source must not contain.</param>
internal sealed record ScaffoldedSourceExpectation(
    IReadOnlyList<string> Required,
    IReadOnlyList<string> Forbidden
)
{
    /// <summary>Gets texts that exactly one line of the source must contain.</summary>
    public IReadOnlyList<string> OnExactlyOneLine { get; init; } = [];

    /// <summary>Gets whether the source must declare a file-scoped namespace.</summary>
    public bool FileScopedNamespace { get; init; }
}
