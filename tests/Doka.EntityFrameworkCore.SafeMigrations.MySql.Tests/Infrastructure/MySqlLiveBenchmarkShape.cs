namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Names the size and table prefixes of the live catalog workload.</summary>
/// <remarks>The benchmarks build and verify the workload; the MySQL tests also check its shape.</remarks>
internal static class MySqlLiveBenchmarkShape
{
    /// <summary>The number of tables the workload manages.</summary>
    internal const int ManagedTableCount = 100;

    /// <summary>The number of unrelated tables in the noisy catalog.</summary>
    internal const int ForeignTableCount = 1000;

    /// <summary>The name prefix of the managed tables.</summary>
    internal const string ManagedTablePrefix = "expected_perf_";

    /// <summary>The name prefix of the unrelated tables.</summary>
    internal const string ForeignTablePrefix = "foreign_perf_";
}
