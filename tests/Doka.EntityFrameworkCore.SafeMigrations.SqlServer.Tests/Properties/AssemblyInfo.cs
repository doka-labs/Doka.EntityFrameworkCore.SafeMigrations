using Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;
using Xunit.v3;

[assembly:
    DesignTimeServicesReference(
        "Doka.EntityFrameworkCore.SafeMigrations.SqlServer.SqlServerSafeMigrationDesignTimeServices, "
        + "Doka.EntityFrameworkCore.SafeMigrations.SqlServer",
        "Microsoft.EntityFrameworkCore.SqlServer")]
[assembly: AssemblyFixture(typeof(SqlServerContainerFixture))]
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerClass)]
[assembly: Parallelization(MaxThreads = 4)]
