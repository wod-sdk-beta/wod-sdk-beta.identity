namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>One claim of a cached principal, in a shape every cache serializer round-trips.</summary>
/// <param name="Type">The claim type.</param>
/// <param name="Value">The claim value.</param>
/// <param name="ValueType">The claim value type.</param>
internal sealed record CachedClaim(string Type, string Value, string ValueType);
