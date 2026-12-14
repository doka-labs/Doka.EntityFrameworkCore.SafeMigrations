namespace Doka.EntityFrameworkCore.SafeMigrations.Sample;

internal sealed class UserRecord
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    public string? DisplayName { get; init; }
}

internal sealed class OrderRecord
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public decimal Total { get; init; }
}
