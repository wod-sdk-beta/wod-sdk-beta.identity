using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;

namespace Identity.Tests.Architecture.Deletion;

/// <summary>
/// One account deletion pipeline: erasing a person is <see cref="UserPersonalDataService.DeleteAsync"/>, the one public
/// entry. It runs the product's handlers, ends the sessions, removes every relation row, scrubs the row and tells the
/// access changes. Nothing else deletes an account, so a caller cannot take a shorter path that keeps the name, the
/// passkeys or the memberships and tells nobody. Two nets hold that: a method that takes a user or a user id and is named
/// like a deletion, and any source that writes the account's deletion time or removes the account row.
/// </summary>
public sealed partial class AccountDeletionPipelineTests
{
    private const BindingFlags AllPublic = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const BindingFlags AllMembers = AllPublic | BindingFlags.NonPublic;

    private static readonly string[] DeletingPrefixes = ["Delete", "Erase", "Remove", "Purge"];

    /// <summary>
    /// A slice's store (<c>…Repository</c>, <c>…Store</c>, <c>…Ledger</c>) deletes rows of its own table, which a deletion handler or
    /// a service step calls (<c>DeleteAccountAsync(userId)</c> of the notices, <c>RemoveAllOfAsync(userId)</c> of the trusted
    /// contacts). It cannot touch <c>identity_users</c>: the source scan below refuses that. The user store is no slice's store.
    /// </summary>
    private static readonly string[] StoreSuffixes = ["Repository", "Store", "Ledger"];

    private static readonly string[] UserStores = [nameof(IUserRepository), nameof(EfUserRepository)];

    /// <summary>
    /// The services and routes that take a user (or a user id) and are named like a deletion, yet remove one thing of the
    /// account or hand the account to the pipeline. Each entry is <c>Type.Method</c>; a new entry needs a reason a reviewer accepts.
    /// </summary>
    private static readonly Dictionary<string, string> OneThingOfTheAccount = new()
    {
        ["OrganizationService.RemoveMemberAsync"] = "removes one membership",
        ["OrganizationEndpointRouteBuilderExtensions.RemoveMemberAsync"] = "the route of removing one membership",
        ["PasskeyEndpoints.RemoveAsync"] = "the route of removing one passkey",
        ["UserPasskeyService.RemoveAsync"] = "removes one passkey",
        ["UserClaimService.RemoveClaimAsync"] = "removes one claim",
        ["UserRoleService.RemoveFromRoleAsync"] = "removes one role",
        ["UserPasswordService.RemovePasswordAsync"] = "clears the password of a live account",
        ["ServiceAccountDeletionService.DeleteAsync"] = "the service route's entry: it checks the caller and calls UserPersonalDataService.DeleteAsync",
    };

    /// <summary>The source files that may write the deletion time: its property, and the pipeline's scrub.</summary>
    private static readonly string[] DeletionTimeWriters = ["Module/Core/IdentityUserEntity.cs", "Module/Core/PersonalData/UserPersonalDataService.cs"];

    [Fact]
    public void UserAccountService_ShouldExposeNoDelete()
    {
        typeof(UserAccountService).GetMethods(AllPublic)
            .Should().NotContain(method => method.Name == "DeleteAsync", "the one deletion entry is UserPersonalDataService.DeleteAsync");
    }

    [Fact]
    public void UserPersonalDataService_ShouldHoldTheOnePublicDeleteAsync()
    {
        var entries = typeof(UserPersonalDataService).GetMethods(AllPublic).Where(method => method.Name == "DeleteAsync").ToList();

        entries.Should().ContainSingle("one public deletion entry, not an overload per caller");
        entries[0].GetParameters().Select(parameter => parameter.ParameterType)
            .Should().Equal(typeof(IdentityUserEntity), typeof(CancellationToken));
    }

    [Fact]
    public void NoMethod_ShouldTakeAUser_AndBeNamedLikeADeletion_ExceptThePipeline()
    {
        // Any visibility, any name after the prefix, a user or a user's id: a service cannot grow a second, shorter deletion
        // under RemoveAsync(user) or EraseByIdAsync(id), and the user store has none either (IUserRepository.DeleteAsync is gone).
        var offenders = typeof(IdentityDbContext).Assembly.GetTypes()
            .Where(type => type != typeof(UserPersonalDataService) && !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .SelectMany(type => type.GetMethods(AllMembers).Select(method => (type, method)))
            .Where(entry => !entry.method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Where(entry => DeletingPrefixes.Any(prefix => entry.method.Name.StartsWith(prefix, StringComparison.Ordinal)))
            .Where(entry => entry.method.GetParameters().Any(IsAUser))
            .Where(entry => !IsASliceStore(entry.type))
            .Select(entry => $"{entry.type.Name}.{entry.method.Name}")
            .Where(name => !OneThingOfTheAccount.ContainsKey(name))
            .Distinct()
            .Order()
            .ToList();

        offenders.Should().BeEmpty("every account deletion goes through UserPersonalDataService.DeleteAsync; found {0}", string.Join(", ", offenders));
    }

    [Fact]
    public void NoSource_ShouldWriteTheDeletionTime_OrRemoveTheAccountRow_ExceptThePipeline()
    {
        var root = SourceRoot();
        var scanned = new List<string>();
        var offenders = new List<string>();
        var pipelineWrites = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "packages"), "*.cs", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(Path.Combine(root, "service"), "*.cs", SearchOption.AllDirectories)))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
                continue;

            scanned.Add(relative);
            var code = CodeOf(File.ReadAllText(file));
            var isWriter = DeletionTimeWriters.Any(writer => relative.EndsWith(writer, StringComparison.Ordinal));
            if (DeletionTimeWrite().IsMatch(code))
            {
                if (isWriter)
                    pipelineWrites++;
                else
                    offenders.Add($"{relative}: writes the deletion time");
            }

            if (code.Split(';').Any(statement => AccountRowRemoval().IsMatch(statement)))
                offenders.Add($"{relative}: removes the account row");
        }

        scanned.Should().Contain(path => path.EndsWith("Module/Core/PersonalData/UserPersonalDataService.cs", StringComparison.Ordinal), "the scan must see the pipeline");
        pipelineWrites.Should().BeGreaterThan(0, "the scan must see the pipeline's own write, or it matches nothing");
        offenders.Should().BeEmpty("only UserPersonalDataService stamps deleted_at, and nothing else removes an identity_users row; found {0}", string.Join("; ", offenders));
    }

    private static bool IsASliceStore(Type type)
        => !UserStores.Contains(type.Name) && StoreSuffixes.Any(suffix => type.Name.EndsWith(suffix, StringComparison.Ordinal));

    private static bool IsAUser(ParameterInfo parameter)
        => parameter.ParameterType == typeof(IdentityUserEntity)
            || ((parameter.ParameterType == typeof(Guid) || parameter.ParameterType == typeof(Guid?))
                && parameter.Name is { } name
                && (name.Equals("id", StringComparison.OrdinalIgnoreCase) || UserKeyName().IsMatch(name)));

    /// <summary>The source without its line and block comments, so a doc line that names the deletion time never matches.</summary>
    private static string CodeOf(string source)
        => BlockComment().Replace(LineComment().Replace(source, string.Empty), string.Empty);

    private static string SourceRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Identity.BackendServices.slnx")))
                return folder.FullName;
        }

        throw new InvalidOperationException("Identity.BackendServices.slnx was not found above the test's folder, so the source cannot be scanned.");
    }

    [GeneratedRegex("user|person|account|member|subject", RegexOptions.IgnoreCase)]
    private static partial Regex UserKeyName();

    [GeneratedRegex(@"//[^\r\n]*")]
    private static partial Regex LineComment();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex BlockComment();

    /// <summary>A code mention of the entity's deletion time, or SQL that assigns the column.</summary>
    [GeneratedRegex(@"\bDeletedAt\b|\bdeleted_at\s*=(?!=)")]
    private static partial Regex DeletionTimeWrite();

    /// <summary>One statement that removes the user set's rows or a user entity: <c>Users.Remove</c>, <c>Set&lt;IdentityUserEntity&gt;()…ExecuteDelete</c>, <c>Remove(user)</c>.</summary>
    [GeneratedRegex(
        @"\bUsers\s*\.\s*(?:Remove|RemoveRange)\s*\(|\bUsers\b[^;]*\.\s*ExecuteDelete(?:Async)?\s*\(|Set\s*<\s*IdentityUserEntity\s*>\s*\(\s*\)[^;]*\.\s*(?:Remove|RemoveRange|ExecuteDelete|ExecuteDeleteAsync)\s*\(|\.\s*(?:Remove|RemoveRange)\s*\(\s*user\b",
        RegexOptions.Singleline)]
    private static partial Regex AccountRowRemoval();
}
