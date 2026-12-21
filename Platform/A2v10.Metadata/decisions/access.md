# Access

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Roles: rows of a platform table, declared in app.json

`app.json` `roles` — a map `Key → { Name, Memo }` — is the application's closed dictionary of roles; the deploy writes it into `a2security.Roles`. Norm: skill `permissions.md` → «Роль».

- **Not a kind:** a role has no address, screen, fields or forms. A map, not an array: no order, and the key is what `grants` names.
- **The table is the platform script's** (`Platform/SqlScripts/a2v10_struct_simple.sql`), so roles never enter the `TableMetadata` walk, which creates, syncs and keys every table it holds. They travel beside the tables (`DeclaredRolesAsync` → `SqlDbGenerator.CreateRolesScript`); the script joins the hash itself, empty without `roles`.
- **Checked at load, without a database** (`Meta/AppRoles.cs`): PascalCase key, compared ordinal (the CI collation would not tell `accountant` from `Accountant`); `Admin` and `Everyone` refused (`AppRoles.Predefined`); `Name`/`Memo` only; the column lengths.
- **The merge voids, never deletes:** `UserRoles` holds the row. The predefined two are inserted by `a2v10_admin_simple.sql` and never voided. `Admin` passes everything; `Everyone` is assigned to nobody and held by every user, so opening an endpoint to all is one explicit line. No `roles` key — the table is left alone; `{}` voids every role.
- **Roles reach the claims through `ViewUsers.Roles`** (void ones left out); the security stamp validation rebuilds the principal every interval, so an assignment works without a new login.

## Grants: rows of a platform table, declared on the endpoint

`grants` in an endpoint's `metadata.json` — `Role → [verbs]` — becomes rows of `a2security.Grants` (`Endpoint`, `Role`, `Can*` bits). Norm: skill `permissions.md` → «`grants`».

- **On `EndpointMetadata`, not on the data endpoint** (`Grants`, `null` = not written ≠ `{}`): a right is held on an address, and a report has one. Read before `MergeDeclaration`: never layered from `storage`, absent from the operation file.
- **Verb → bit by value** (`Meta/EndpointGrants.cs`): `CanPost` is `CanApply`, one bit under two names. An unknown verb fails the load; nothing else is checked yet (skill `TODO.md`). A role missing from `roles` fails the deploy on `FK_Grants_Role_Roles`, so the grants script runs after the roles'.
- **Written always, whatever `useGrants` says:** turning the switch on needs no deploy.
- **The merge deletes** (`SqlDbGenerator.CreateGrantsScript`): the table is derived and equals the files, so with nothing declared it is emptied. Rows sorted by `(Endpoint, Role)`; the script joins the hash.
- **`useGrants` has two readers** — the menu (Platform.Web `JsonMenuRoot.LoadAsync` through `IAppRuntimeBuilder.UseGrantsAsync`) and the gate (`BuilderDescriptor.UseGrants`). app.json is read once into `Meta/AppJson.cs` and cached whole (`DatabaseMetadataCache._appJson`): a new key is a field there.
- **The menu asks two things** (`JsonMenuRoot.Transform`): an entry by `CanView`, a first-level section also by its `roles` — whose workplace it is. By `CanView` alone a catalog open to `Everyone` for its picker keeps another role's section alive.
- **Collected in `AllElementsMetadata` before both of its filters:** a report is not a `NormalEndpointMetadata`, a document over a storage has no own shape. `Endpoint` = `EndpointMetadata.Path`, the folder the file lies in, alias included.

## Gate: a line of the batch's own text

With `useGrants`, every batch a builder runs calls `a2security.[Permission.Check] @UserId, @Url, @Flag` (`a2v10_security_simple.sql`) right after its `set`s; it throws `UI:@[UIError.AccessDenied]` unless a role of the user (assigned, not void, and `Everyone`) grants the flag; the admin passes. Norm: skill `permissions.md` → «Перевірка».

- **In the text, not glued on where the batch runs.** Each builder writes `{GateSql(Gate.X)}` (`Database/Gate.cs`, `SqlBuilder.GateSql`); `PrintSqlBuilder`, text without DI, takes it as `head`. An `EndpointDb` prefixing every batch was built and removed: the gate stood ahead of the `set`s and outside the text an eject would take.
- **The flag is the act's** (`Gate`): `View` for every read — a card, print, transactions, fetch, `.unique`, a report; `Create` for a new card, a new folder, a birth; `Delete`, `Post`, `Unpost`. A save is `Edit` when the row is already in the TABLE, `Create` otherwise (`Gate.Save`): forked on the id that was sent, a made-up id passes as an edit and the merge inserts it. `exec` takes no expression, so only the save's flag goes through `@_flag`.
- **`UseGrants` is `required` on `BuilderDescriptor`:** a descriptor is made in five places, and one forgetting the switch would open every batch it builds. Reports take it through `BaseReportBuilder.Create`.
- **The procedure stays dumb.** The six spellings are held against its `case` by a test, not by a branch in SQL. No mask, no outputs yet (the toolbar flags, `[!!Permissions]`, come next).
- **The tag dictionary** is the model's, a grant is an address's. `/tag/settings?Base=<screen>` carries the screen the dialog opened from: `Edit` of the screen on the open and on the save (`SqlBuilderTags`). `Params.For` stays the model.
- **Not gated:** `admin` (its own `AdminGate`), the operations registry.

**A record belongs to the address** — a second check, always, whatever `useGrants` says: about what an address holds, not who asks. An id is per table, so over a shared table `/document/waybillin/edit/<id of a waybillout>` passed the waybillin gate.

- **`SqlBuilder.RecordCheck(id)` after the gate:** a row with this id that is NOT one of this document's operations (`OwnOperations`, the index's predicate) is refused; a missing row is an empty load or a create. In the card, print, transactions, delete, post, unpost and the save. The operation a save sends must be this document's (`SentOperationCheck`).
- **Operations, not `fixed`:** a link to `/catalog/customer/edit/<id>` must still open an agent no longer a customer.
- **The refusal says no more than the gate's:** `AccessDenied`.
- **A birth reads its source whole,** so it carries the source's `View` gate and the check that `@BasedOn` is the source's row (`GateSql(gate, endpoint)`, `RecordCheck(endpoint, id)`).
- **A row is merged into its own record only:** the details merges match on `Id` AND the master (`MergeDetailsSql`). Matched on `Id` alone, a row id of another document updated that document's row. Unmatched, it is inserted here as new.
