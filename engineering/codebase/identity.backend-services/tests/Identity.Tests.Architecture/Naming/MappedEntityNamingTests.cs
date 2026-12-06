using Microsoft.EntityFrameworkCore;
using WoW.Two.Sdk.Beta.Be.Identity.Core;
using WoW.Two.Sdk.Beta.Be.Testing.Data.Architecture;

namespace Identity.Tests.Architecture.Naming;

/// <summary>Mapped-entity rule over <see cref="IdentityDbContext"/>: each entity it maps ends with <c>Entity</c>.</summary>
public sealed class MappedEntityNamingTests : MappedEntityNamingTestBase
{
    // The provider points at a host that does not exist: building the model never connects.
    protected override DbContext CreateContext() => new IdentityDbContext(
        new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql("Host=127.0.0.1;Port=1;Database=architecture").Options,
        new IdentityDatabaseOptions());
}
