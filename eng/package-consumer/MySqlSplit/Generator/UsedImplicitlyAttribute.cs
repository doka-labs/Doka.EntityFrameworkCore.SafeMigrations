namespace JetBrains.Annotations;

/// <summary>Marks a symbol that only reflection uses, so code inspection does not report it as unused.</summary>
/// <remarks>
/// ReSharper recognizes the annotation by its full name. This isolated package consumer declares it in source
/// instead of referencing the JetBrains.Annotations package, so its dependencies stay those of a real consumer.
/// https://www.jetbrains.com/help/resharper/Code_Analysis__Code_Annotations.html
/// </remarks>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class UsedImplicitlyAttribute : Attribute;
