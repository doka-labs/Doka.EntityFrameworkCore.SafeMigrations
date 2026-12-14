namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Pairs an object group's observed state with bounded catalog evidence for rejected transitions.</summary>
[PublicAPI]
public sealed class SafeMigrationExtensionEvidence
{
    /// <summary>Records one bounded difference without exposing raw SQL or application data.</summary>
    /// <param name="state">The catalog state of the complete object group.</param>
    /// <param name="difference">A bounded metadata difference for an unknown or mismatched group.</param>
    public SafeMigrationExtensionEvidence(
        SafeMigrationExtensionState state,
        SafeMigrationFacetDifference? difference = null
    )
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }

        if (difference is not null
            && state is SafeMigrationExtensionState.Absent or SafeMigrationExtensionState.Present)
        {
            throw new ArgumentException("Only a rejected state can carry a difference.", nameof(difference));
        }

        State = state;
        Difference = difference;
    }

    /// <summary>Gets the catalog state of the complete object group.</summary>
    public SafeMigrationExtensionState State { get; }

    /// <summary>Gets the representative difference, when reported by the handler.</summary>
    public SafeMigrationFacetDifference? Difference { get; }
}
