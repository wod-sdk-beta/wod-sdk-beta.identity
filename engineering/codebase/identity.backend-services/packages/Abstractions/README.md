# WoD.Sdk.Beta.Be.Identity.Abstractions

The Identity contract: `IdentityErrorCodeConstants` and their ru/uz texts (`IdentityErrorTextConstants`), the
organization claim types and readers (`OrganizationClaimTypeConstants`, `OrganizationClaimsPrincipalExtensions`), the
`amr` values a sign-in records (`AuthenticationMethodConstants`), the session claim `sid` (`SessionClaimTypeConstants`),
the first broker, `IAppNoticeBroker` (`Notices/`: an app's notice to a person through the instance's Telegram bot, its
body, delivery, statuses, codes and limits), and `IMemberBroker` (`Members/`: an organization's members as a service reads
them — `sub`, role, Telegram flag — with the route, scope and codes). It references the kernel `WoD.Sdk.Beta.Be.Abstractions`
only. A product's Domain and Application projects reference this package; its composition root picks an
implementation:

- `WoD.Sdk.Beta.Be.Identity.Module` — Form 1, in process, over the product's own database.
- `WoD.Sdk.Beta.Be.Identity.Client` — Forms 2 and 3, against a running Identity instance.

```bash
dotnet add package WoD.Sdk.Beta.Be.Identity.Abstractions --prerelease
```

Namespaces are the ones these types had in the be sdk (`WoD.Sdk.Beta.Be.Identity.Core`, `…Core.Organizations`);
app notices are `WoD.Sdk.Beta.Be.Identity.Notices`, members `WoD.Sdk.Beta.Be.Identity.Members`.
