namespace Doka.EntityFrameworkCore.SafeMigrations;

internal sealed partial class SafeMigrationCSharpMigrationOperationGenerator
{
    /// <summary>Preserves the native generator for all operations outside the explicitly registered types.</summary>
    private void GenerateValidated(
        string builderName,
        IReadOnlyList<MigrationOperation> operations,
        IndentedStringBuilder builder
    )
    {
        var handlers = _configuration.Handlers;
        if (handlers.Length == 0)
        {
            base.Generate(builderName, operations, builder);

            return;
        }

        foreach (var operation in operations)
        {
            if (builder.Length > 0)
            {
                builder
                    .AppendLine()
                    .AppendLine();
            }

            var type = operation.GetType();
            if (!Array.Exists(handlers, extension => extension.OperationType == type))
            {
                base.Generate(builderName, [operation], builder);

                continue;
            }

            var handler = SafeMigrationExtensionOperation.Resolve(
                handlers,
                _configuration.ExtensionProvider,
                operation);

            var plan = new SafeMigrationExtensionPlan(handler, operation);
            var source = handler.GenerateCode(operation, builderName);
            ArgumentException.ThrowIfNullOrWhiteSpace(source);

            // WHY: Requiring a Safe-owned envelope prevents an absent registration from executing the
            // operation through a provider's unguarded handler when the compiled migration is replayed.
            builder.AppendLine(source);
            builder
                .Append("global::Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationExtensions.Bind(")
                .Append(builderName)
                .Append(", ")
                .Append(Dependencies.CSharpHelper.Literal(handler.ContractId))
                .Append(", ")
                .Append(handler.Version.ToString(CultureInfo.InvariantCulture))
                .Append(", ")
                .Append(Dependencies.CSharpHelper.Literal(plan.Fingerprint))
                .Append(");");
        }
    }
}
