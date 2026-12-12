# AccountDeletion

Deletes a person for a product's deletion client. `ServiceAccountDeletionService` decides one call and writes its audit row:
a client reaches only a person who authorized one of its product's clients, so a leaked deletion secret cannot erase another
product's people.

- Order of the decision: no authorization for a product client (`NotThisProductsPerson`), an organization or instance role (`HoldsAccess`), authorizations for other products' clients (`Kept`: the product's are revoked with their tokens), otherwise `Erased`, which a retry meets again.
- Every call writes a sign-in log row (`ServiceDeletionAuditConstants`).
- Settings `Identity:AccountDeletion`: `Audience` (HTTPS resource URI; none maps no route) and `Clients` by client id, each with `ProductClientIds`. `AddServiceAccountDeletion(configuration)` registers and validates them.
- The route (`DELETE /api/service/people/{personId}`) is the host's, over `AddServiceTokenRoute` in Server; the Module holds no HTTP.
- The grant managers are OpenIddict's, so the Module takes `OpenIddict.Abstractions` for this slice and needs the Server's stores at run time.
