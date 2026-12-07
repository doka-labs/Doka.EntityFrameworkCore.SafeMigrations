namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Names the consumer projects and the ways a consumer references the EF Core design-time packages.</summary>
internal static class PackageConsumerProfile
{
    /// <summary>The consumer references <c>Microsoft.EntityFrameworkCore.Design</c>.</summary>
    internal const string Design = "Design";

    /// <summary>The consumer references <c>Microsoft.EntityFrameworkCore.Tools</c>.</summary>
    internal const string Tools = "Tools";

    /// <summary>The consumer references the design package but excludes the build assets of SafeMigrations.</summary>
    internal const string DesignWithoutSafeBuildAssets = "DesignWithoutSafeBuildAssets";

    /// <summary>The consumer references no EF Core design-time package.</summary>
    internal const string None = "None";

    /// <summary>The database adapters, each with one consumer project.</summary>
    internal static readonly string[] Providers = ["MySql", "PostgreSql", "Sqlite", "SqlServer"];

    /// <summary>All four profiles.</summary>
    internal static readonly string[] All = [Design, Tools, DesignWithoutSafeBuildAssets, None];

    /// <summary>The profiles with which the EF Core tools can scaffold.</summary>
    internal static readonly string[] DesignTime = [Design, Tools];

    /// <summary>Returns whether the package registers its design-time services for a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>True for the two design-time profiles.</returns>
    internal static bool RegistersDesignTimeServices(
        string profile
    ) => profile is Design or Tools;

    /// <summary>Returns the project file name of a consumer.</summary>
    /// <param name="provider">The database adapter.</param>
    /// <returns>The file name.</returns>
    internal static string ProjectFile(
        string provider
    ) => $"Doka.EntityFrameworkCore.SafeMigrations.{provider}.PackageConsumer.csproj";
}
