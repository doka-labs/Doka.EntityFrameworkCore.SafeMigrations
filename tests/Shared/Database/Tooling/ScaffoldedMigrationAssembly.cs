namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Reads migrations out of a test assembly that was built in a tooling workspace.</summary>
/// <remarks>
/// WHY: A migration that <c>dotnet ef migrations add</c> scaffolded exists only in the workspace build of the
/// test assembly, not in the running one. Loading that build into its own load context lets a test execute
/// the scaffolded operations in-process; every dependency resolves to the assemblies the test process already
/// loaded, so the operations are objects of the same EF Core and SafeMigrations types.
/// </remarks>
internal static class ScaffoldedMigrationAssembly
{
    /// <summary>Returns where a workspace build puts the assembly of a project.</summary>
    /// <param name="workspaceRoot">The root directory of the workspace.</param>
    /// <param name="projectName">The project name, which is also the assembly name.</param>
    /// <returns>The full path of the assembly file.</returns>
    internal static string PathOf(
        string workspaceRoot,
        string projectName
    ) => Path.Combine(
        workspaceRoot,
        "artifacts",
        "bin",
        projectName,
        EfToolingWorkspace.Configuration.ToLowerInvariant(),
        projectName + ".dll");

    /// <summary>Reads the operations of the one migration with a given name.</summary>
    /// <param name="assemblyPath">The assembly file that contains the migration.</param>
    /// <param name="migrationName">The migration name without its timestamp.</param>
    /// <param name="activeProvider">The provider the migration builds its operations for.</param>
    /// <returns>The operations of the migration's <c>Up</c> method.</returns>
    /// <exception cref="InvalidOperationException">No migration or more than one has that name.</exception>
    internal static IReadOnlyList<MigrationOperation> ReadUpOperations(
        string assemblyPath,
        string migrationName,
        string activeProvider
    )
    {
        // WHY: The default Load of a plain context returns null, which hands every dependency to the default
        // context. Loading from a stream keeps the file unlocked, so the workspace can be deleted afterwards.
        var loadContext = new AssemblyLoadContext("scaffolded migrations of " + Path.GetFileName(assemblyPath));
        using var image = File.OpenRead(assemblyPath);
        var assembly = loadContext.LoadFromStream(image);
        var suffix = "_" + migrationName;
        var types = assembly
            .GetTypes()
            .Where(type => !type.IsAbstract
                && type.IsAssignableTo(typeof(Migration))
                && type.GetCustomAttribute<MigrationAttribute>() is { } attribute
                && attribute.Id.EndsWith(suffix, StringComparison.Ordinal))
            .ToArray();

        if (types is not [var migrationType])
        {
            throw new InvalidOperationException(
                $"Expected exactly one migration named {migrationName} in {Path.GetFileName(assemblyPath)}, "
                + $"found {types.Length}.");
        }

        var migration = (Migration)Activator.CreateInstance(migrationType)!;
        migration.ActiveProvider = activeProvider;

        return migration.UpOperations;
    }
}
