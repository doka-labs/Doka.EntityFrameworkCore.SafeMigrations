namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>States what the source of a scaffolded file must and must not contain.</summary>
/// <param name="Required">Texts the source must contain.</param>
/// <param name="Forbidden">Texts the source must not contain.</param>
/// <param name="OnExactlyOneLine">Texts that exactly one line of the source must contain; null for none.</param>
/// <param name="FileScopedNamespace">Whether the source must declare a file-scoped namespace.</param>
internal sealed record ScaffoldedSourceExpectation(
    IReadOnlyList<string> Required,
    IReadOnlyList<string> Forbidden,
    IReadOnlyList<string>? OnExactlyOneLine = null,
    bool FileScopedNamespace = false
);
