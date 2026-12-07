# Samples

## Prerequisites

- The .NET SDK that `global.json` pins.

The sample opens no database connection, so it needs no database server.

## Example catalog

| Sample | Shows | Needs | Run |
| --- | --- | --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations.Sample](Doka.EntityFrameworkCore.SafeMigrations.Sample/README.md) | A provider-neutral context, a convergence baseline of safe operations and the registration of all four adapters | nothing | `dotnet run --project samples/Doka.EntityFrameworkCore.SafeMigrations.Sample` |
