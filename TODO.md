# A2v10.Core — TODO

## Xaml: grouping (`GroupDescription`, `DataGrid.GroupBy`, `CollectionView.GroupBy`)

Help documents `DataGrid.GroupBy` as a comma-separated string only, until these are settled.

- **`GroupDescription.Collapsed` is dead.** Declared, never emitted by `GetJsValue`. Client reads `source.expanded === false` (`main.js`, data-grid `$groups`). Fix: `if (Collapsed) yield return "expanded: false";`.
- **Two separators for one list.** Xaml string → `GroupDescriptionsConverter` splits on `,`. Bound string → client splits on `-` (`$groupCount`, `$groups`). Same `"A,B"` through `Bind` = one group on field `"A,B"`; a field name with `-` breaks bound grouping. Pick one separator.
- **`CollectionView.GroupBy` is dead.** Renders `:initial-group`; no client component declares `initialGroup` (build 20261111: `collection-view-server-url` is the same object as `collection-view-server`; earlier it declared the prop and never read it). Remove, or wire it.
- **Open question: server grouping.** `collection-view-server-url` exposes `Parent.Grouping.GroupBy` and sends `group` in the query → `ModelInfo.GroupBy`. Is `DataGrid GroupBy="{Bind Parent.Grouping.GroupBy}"` the intended pairing (would explain the `-` separator)? If yes — what value does the server return in `GroupBy`.
- `GroupDescription.Title` placeholders `{Value}`, `{Count}`: `String.replace` with a string — first occurrence only.

## Identity: the admin's user acts are open to any signed-in user (2026-12-08)

Found by the demo account's password changed through `/admin/user/user` of NovaEra. Closed so far: `ChangePasswordEnabled = 0` refuses the admin's set password too (`SetPasswordHandler`, `AppUserAdmin.SetPasswordAsync`); another tenant's user is not found by `SetPasswordHandler` and `AppUserAdmin.FindAsync`. The other handlers still lack the tenant check.

- **No admin check in the classic clr handlers** (`Identity.UI/Handlers`): `SetPassword`, `CreateUser`, `InviteUser`, `SendInviteAgain`, `EditUser`, `DeleteUser`, `CreateApiUser`, `DeleteApiUser` take the target from the request and act. `model.json` with no `roles` lets every signed-in user invoke them (`DataService.CheckAccess`); NovaEra's `admin/user/user` has none.
- **`IsAdmin` cannot be the check.** The `Admin` claim comes from `ViewUsers.Roles` (`AppUserStore.cs:361`), which only the `simple` script has: on MT (`platform`, `mt_*`) it is false for everyone; `TenantAdmin` is commented out (`AppUserStore.cs:339`). The tenant admin is `a2security.Tenants.[Admin]`.
- **Cross-tenant.** MT `FindUserById` filters by `@Id` alone (catalog, every tenant's users): a user of tenant A finds and acts on a user of tenant B. Fix in C#, no SQL (done for set password): the found `AppUser.Tenant` differs from `ICurrentUser.Identity.Tenant` → refuse. Single-tenant: both null, passes.
- **Proposed for "is admin":** one procedure per platform script variant, `a2security.[User.CheckAdmin] @UserId` → `AccessDenied`. Simple: `Admin` in `UserRoles`. MT (catalog script): `Tenants.Admin = @UserId`. Called, with the tenant check, by one C# function from every admin handler and `AppUserAdmin`. From the database, not the claim (it lags the stamp; `AdminGate` reads `UserRoles` for the same reason). Price: four script variants and their version; an application not redeployed fails loudly on the missing procedure.
- **`NotSelf` on set password** in both admins (`UserAdminBuilder.cs:101` has none, unlike block and delete): one's own password only through `ChangePassword`, which asks the old one.
- **Open: `TwoFactorAuthenticatorHandler`** takes `UserId` from args - whose: one's own or any.
- `"ChangePasswordNotAllowed"` is spelled in three places (`AccountController`, `SetPasswordHandler`, `AppUserAdmin`).

## Client (`main.js`)

- **`utils.text.maxChars` truncates text that fits.** `if (text.length < length)` → text of exactly `length` chars loses its last char to `…`. Fix: `<=`. Seen via `PropertyGrid(Item).NameMaxChars`/`ValueMaxChars` (`$maxChars`).
- **`TreeGrid MarkerStyle="Marker"` shows nothing.** tree-grid `rowMarkClass` (marker cell `td.c-m`) and `rowMarker` (row) both gate on `isMarkRow`; with `Marker` the cell is rendered (`isMarkCell`) but never gets the `Mark` class. Fix: gate `rowMarkClass` on `isMarkCell`. `Both` and `Row` work.
- **`TreeViewItem.IsFolder` is an alias of `IsGroup`** (`TreeView.cs`), while the folder flag is `IsFolder2` (→ client `isFolder`). Help documents it as is; consider renaming before the names spread.
- **`ParentCollectionView` is never empty.** `collection-view-server` `parentCw` walks `$parent` while `_componentTag` is set and not `collection-view-server*`; with no such ancestor it stops at the first component without a tag (usually the root vm) and returns it. Expected: `undefined`. Seen in tabmain.js build 20261111.
- **Check: `$requeryNew` in a dialog.** Commits `setnewid` unconditionally → `history.replaceState` rewrites the page URL under the dialog. `$save` guards the same commit with `if (!self.inDialog)`.
