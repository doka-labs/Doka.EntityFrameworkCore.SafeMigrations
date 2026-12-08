using Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;
using Xunit.v3;

[assembly:
    DesignTimeServicesReference(
        "Doka.EntityFrameworkCore.SafeMigrations.MySql.MySqlSafeMigrationDesignTimeServices, "
        + "Doka.EntityFrameworkCore.SafeMigrations.MySql",
        "Doka.EntityFrameworkCore.MySql")]
[assembly: AssemblyFixture(typeof(MySqlEngineContainerFixture))]
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerClass)]
[assembly: Parallelization(MaxThreads = 4)]
