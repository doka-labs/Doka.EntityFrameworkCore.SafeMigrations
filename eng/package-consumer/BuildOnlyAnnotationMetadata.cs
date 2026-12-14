/// <summary>Checks a shipping assembly image for metadata that only the build may use.</summary>
internal static class BuildOnlyAnnotationMetadata
{
    /// <summary>Reads metadata without loading optional design-time dependencies or creating attributes.</summary>
    /// <param name="assemblyPath">The shipping assembly image whose complete metadata is checked.</param>
    internal static void Verify(
        string assemblyPath
    )
    {
        // WHY: GetTypes/GetCustomAttributes can require intentionally private EF Design dependencies.
        // Reading the PE tables examines every member without executing or loading those contracts.
        using var stream = File.OpenRead(assemblyPath);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();

        foreach (var handle in metadata.AssemblyReferences)
        {
            var reference = metadata.GetAssemblyReference(handle);
            if (StringComparer.Ordinal.Equals(metadata.GetString(reference.Name), "JetBrains.Annotations"))
            {
                throw new InvalidOperationException("A build-only annotation assembly reference was emitted.");
            }
        }

        foreach (var handle in metadata.CustomAttributes)
        {
            var attribute = metadata.GetCustomAttribute(handle);
            var owner = attribute.Constructor.Kind switch
            {
                HandleKind.MemberReference => metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor)
                    .Parent,
                HandleKind.MethodDefinition => metadata
                    .GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor)
                    .GetDeclaringType(),
                _ => throw new InvalidOperationException("An attribute constructor has unsupported metadata."),
            };

            var attributeNamespace = owner.Kind switch
            {
                HandleKind.TypeReference => metadata.GetString(
                    metadata.GetTypeReference((TypeReferenceHandle)owner)
                        .Namespace),
                HandleKind.TypeDefinition => metadata.GetString(
                    metadata.GetTypeDefinition((TypeDefinitionHandle)owner)
                        .Namespace),
                _ => null,
            };

            if (StringComparer.Ordinal.Equals(attributeNamespace, "JetBrains.Annotations"))
            {
                throw new InvalidOperationException("A build-only annotation attribute was emitted.");
            }
        }
    }
}
