using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;
using Xunit.v3;

[assembly:
    DesignTimeServicesReference(
        "Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationDesignTimeServices, Doka.EntityFrameworkCore.SafeMigrations",
        "Npgsql.EntityFrameworkCore.PostgreSQL")]
[assembly: AssemblyFixture(typeof(PostgreSqlContainerFixture))]
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerClass)]
[assembly: Parallelization(MaxThreads = 4)]
