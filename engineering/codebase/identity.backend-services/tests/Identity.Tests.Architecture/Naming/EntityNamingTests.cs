using System.Reflection;
using WoW.Two.Sdk.Beta.Be.Identity.Core;
using WoW.Two.Sdk.Beta.Be.Testing.Architecture;

namespace Identity.Tests.Architecture.Naming;

/// <summary>Entity rule over the Module, the one assembly that holds Identity's entities: each ends with <c>Entity</c>.</summary>
public sealed class EntityNamingTests : EntityNamingTestBase
{
    protected override IEnumerable<Assembly> Assemblies => [typeof(IdentityDbContext).Assembly];
}
