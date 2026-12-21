# Posting

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Storno: what adds up is negated

`"storno": true` on a mapped leg writes the movement negated in the same direction. One predicate, `TableColumn.IsAdditive`; a separate list of "measures" had drifted and lost `Qty`.

- **Negated: `Amount`, `Qty`, `Money`.** `Direction` never: the leg keeps its side.
- **Not negated: `Price`, `Percent`, `Factor`** — rates.
- **Not negated: `Float`, `Decimal`** — numbers without business meaning. A column meant to flip is declared `Amount` or `Qty`.
- **A ledger posting: the posting's, never a leg's.** The values are signed in the CTE, before the mirror reads them; a storno of one leg would write two debits.
- **"Does it add up" is not "is it a number".** Alignment and column role ask the second — `IsNumber` (XamlExtensions); the format splits on `IsCurrency`: `Amount`, `Price`, `Money` show two decimals, `Qty` as many as it has.

## Posting by procedure: a box with two ports

Some postings are not a mapping — a cost calculation reads the journal it is about to write. So `post` has a second spelling: `sql: { post, unpost }` plus `journals`. A box, because its ports are declared.

- **The journals are declared even though the procedure writes them:** the transactions dialog and the derived unpost read them. A journal named here carries provenance (`ColumnType.Document` or `Moniker`) whoever writes it. An unverified promise — the whole price of this spelling.
- **`unpost` is optional; the derived delete is the default.** Write it only for an inverse that is not a delete.
- **Two ports, `@Id` and `@UserId`; a third, `@Moniker bigint`, when the writer keys a declared journal by moniker** (post and unpost alike). Anything more is a fact taken without being declared.
- **The transaction and the `Done` flag stay the platform's.** `begin tran` → `update Done` (which IS the lock) → `exec` → `commit`. The procedure never meets a second caller and need not be idempotent. It does not own the transaction: `commit` there only decrements `@@TRANCOUNT`, `rollback` makes the platform's commit fail far from the cause. Failure is a `throw`.
- **One `sql` entry, never mixed with mapped legs:** mixed, nothing says which wrote a row, and the unpost has no order. Two procedures are one calling two. Refused at load.
- **The procedure name is verified nowhere:** the first posting fails loudly, and a deploy-time round trip would buy a message the database already gives.
- **Nothing outside changes** — commands, `$invoke('post')`, the buttons, the dialog: `PostStatements` hands out the BODY, the frame is written once.

## Fill: the second verb

`fill: [{ title, sql }]` on a document: procedures that fill the saved record — «Заповнити» on a reconciliation act, rows from the ledger.

- **A verb, not an "author command":** a name, a procedure and an `enum` parameter was the first case's grammar dressed as a mechanism. A mode is an entry, so no parameter is needed.
- **Each entry is a menu item; one entry runs from the button.** The list is alternatives, not a sequence as in `post`. The button is `@[Fill]`, the item's caption is `title` — required of several, shown nowhere for one.
- **The entry is its procedure.** The request names it by `sql`, the server finds it in the list (`FillOf`) and refuses anything else. Not by index: reordering the list under an open card would run another fill, and a fill replaces rows. Not by a `name`: a second identity. Two entries with one procedure are refused.
- **Saved first, never validated; two ports, `@Id` and `@UserId`.** What the procedure finds wanting it refuses itself; `ValidRequired` would be a second judge, and a fill of a half-made document is the common case.
- **The frame decides what the procedure may not.** Gate `edit`; the record check; then a claim, `update … set Done = 0 where Done = 0 and Void = 0` — a no-op write holding the row as posting does, so a post from another tab waits. A posted or deleted document is refused. Domain refusals are the procedure's.
- **The question is always asked** (`@[Confirm.Document.Fill]`): "only when there are rows" would be an expression in JSON.
- **What the procedure writes is not declared:** nobody reads it; the card is read again whole.
- **A document's card only.** A catalog's card is a dialog (no bar), has `IsSystem` rows and no `Done` to claim; a grid row was not saved by the user before the click. Each a frame of its own, when a case asks.
- **Rejected: a mapping spelling** (source → rows): the case is a balance and turnovers over a subtree of accounts — domain logic a mapping would only approximate.
- **Not built:** the fill as an MCP tool (`concepts/capabilities`).

## Transactions: a projection of `post`, not a screen

`ShowTrans` shows what one document put into the journals, all derived: tabs = the journals `post` targets, rows = found by the provenance column, columns = the journal's own. No form, no `forms` key.

- **Its own projection, not the journal's index embedded.** Rejected: `Include` on the journal's `indexpartial` with `?Document=<id>`: the projection drops what the document fixes, a fact of the pair (document, journal); on the journal's side it needs a flag "I am embedded".
- **A column the document FIXES is dropped:** `Document`, `Moniker`, `Date`, `Operation`, by `ColumnType`. Not "filled from the header": a journal's `Agent` is too, and it is what the dialog is opened to read. Not "any column pinned by an equality filter": on the journal's own index the filter is clearable, and a column vanishing as you pick one is a worse screen.
- **A journal is called by its FOLDER — not `Model`, not `Table`.** One word names the array, the row type, the tab's value and the localization key. `Model` is a shape several journals may share; `Table` renames only through a migration.
- **The ref map spans several tables.** The WHERE lives on `RefMapItem`; one `@map`, one resolve per target, so a catalog three journals point at is fetched once. The columns are a parameter: a map resolves what a recordset SENT.
- **`@map`'s slots come from the widest source, not the first.**
- **`Post`, `UnPost`, `ShowTrans` exist when the endpoint posts** — one group with its own separator, emitted only for a declared `post`; why the default form builder is handed the declaration.

## References to a document: a view per table, carrying the address

A reference to a document resolves to `Id`, `Name`, `Done`, `$Url`, `$Icon`, read from `<schema>.[<Table>$Ref]`, deployed by `CreateRefViewsScript` right after `SyncSchema` (a view binds to the columns that exist when it is created).

- **The address is the DOCUMENT's, never the storage's or the operation's.** Over a shared storage the row's operation says whose it is (`left join doc.Operations`); a table with no operation column is one document and its address is a literal.
- **The registry keeps the document twice: `Document` (name) and `Path` (address).** They differ under an alias: `invoice` is `/sale/invoice` (`KindFolders`). The name is what a document compares its own rows by, the address is where a reference opens.
- **A view and not an expression in the resolve:** one place for every reader — the map, a mart's `Document` dimension (concepts/mart), `sql: { post }` procedures, BI. Not a `union all` over all documents: ids are per table, and the client map is keyed by `Id` alone.
- **`$Icon` is how the reference draws, decided in the view:** `success-outline-green` posted, `warning-outline-yellow` not (without the colour suffix they draw blue). `Done` stays beside it: the fact for logic, the icon for the eye. In a journal it is always green, and that marks the cell as a document.
- **`$Url`, not `Url`:** no author column can take `$`, and the client's `toJson` drops `$` members, so it never travels back.
- **Which table a reference reads is a property of the target** (`TableMetadata.RefSourceName`), asked by `RefMapBuilder` and by the index's search and sort joins. `$Url` is not a column, so the TS type promises it by name (`ScriptBuilder.RefTsProperties`).
- **In a grid the cell is a link, wherever the reference is shown** (`IndexPageXaml.DocumentLink`): `Open` with `Url={Bind X.$Url}`, `Argument={Bind X}`. Chosen by the target, before the badge. `If` on `Id`: an empty link would open `/edit/null`. The journal's own `Edit` still opens its row.
- **The view reaches a database only when the hash moves, so its members are in the hash:** `Constants.FieldNames.RefViewMembers`, read by the resolve, the TS type and the Xtra of every document table. On the table, not the operations registry: an application of documents with their own tables deploys no registry. An edit of an expression alone (another icon name) stays seed-blind — move the hash by hand.

## Monikers: the key of a writer with a table of its own

`document` keys the documents of ONE table, its `target`. A document with a table of its own is keyed by a column of type `moniker`: a bigint into `a2app.Monikers` (platform script `a2v10_app_simple.sql`), one row per `(ObjectType = writer's Path, ObjectId)`, carrying `ObjectUrl` and an unlocalized `DisplayName`.

- **Which key a writer writes is a property of the pair** (`PostStatements.WriterColumn`): the writer's table is the `target` of `document` → `Document`; else `Moniker`; neither → refused at load.
- **The frame merges the moniker before the inserts and hands `@Moniker` on,** to mapped inserts and `sql` procedures alike. Unpost deletes by a subquery on `(ObjectType, ObjectId)`. Deleting the writer deletes its moniker row (`SqlBuilderDbRemove`).
- **One key per row, held by the database** (`CliDatabaseCreator.CreateChecks`, `CK_<Table>_Writer`): a row with both is deleted by the unpost of either, a row with none by no unpost. T-SQL compares no booleans: the form is `and`/`or`.
- **`DisplayName` is stored as a template, localized on reading:** `@[OpShort.<code>] @[NSign] <Number> @[BySign] @[Date:yyyy-MM-dd]`. The date macro is `BaseLocalizer`'s, `"d"` in the reader's culture. `NSign`/`BySign`/`NoNo` are the package's keys; `OpShort.<code>` is the application's, no fallback — code = the row's operation, else the endpoint name.
- **A moniker reference is not a document reference.** It reads `a2app.Monikers` itself: presentation `DisplayName`, plus `ObjectUrl` + `ObjectId` (`TableMetadataDefaults.MonikerLinkMembers`, via `RefColumns`); no `Done`, `$Url`, `$Icon`. Drawn by `ControlsXaml.MonikerHyperlink`, opening `ObjectUrl` handed `ObjectId` (its own `Id` is the `a2app` key); `OpenHyperlink` picks by the target's kind.
- **A moniker has no address to pick from** (`MonikersTarget.Path` throws), so only a picker may ask a target for one: a report asks for a filter, not for a group (`ReportGrouping`); the card draws a moniker as the link.

## Chart of accounts: a kind with a natural key and a seed file

`/accplan/<name>` — a table keyed by the account code, its rows declared in `seed.json` beside `metadata.json` and merged by the deploy. Design and refused: `a2v10-md-skill/concepts/ledger/README.md`. Not built: user sub-accounts (no create at all in v1), the `Account` domain.

- **The key is `ColumnType.NaturalKey`, the column is still `Id`:** the role of `Id`, another domain — `nvarchar(64)`, no sequence. Whoever means "the key" asks `TableColumn.IsKey`. Not a length facet on `Id`, which would silently turn platformid into nvarchar. Not `Key` (the category's name), not `Code` (taken).
- **A self link is spelled as the key of its own table:** `Parent` carries `KeyType` (`TableDefaultColumns`), read by `ToSqlDbTypeInfo`. `Parent` gets a foreign key on its own table, for every kind.
- **`seed` is a key of every table, processed per kind:** required on `accplan`, refused elsewhere. Checked at load without a database: keys against columns, values against the column's literal, the closed sets, the tree, no `.` in a code (it separates what a user adds).
- **`AccountType` and `NormalBalance` are stored by name, without a CHECK:** only the deploy writes them, from values checked at load.
- **`Split` is a fourth `NormalBalance`, not `Both` plus a key.** `Both` is one balance whose sign picks the side (441); `Split` is a debit and a credit balance at once, one per object of `SplitBy` (361) — netted, receivables hid behind payables. `SplitBy` sits on the account: a fact of accounting about 361; on the ledger it needed coverage and inheritance rules. Price: every ledger over the chart has the columns (`CheckLedgerColumns`).
  - The file writes an array, the column keeps it joined by ','; the report and the checks read the file (`SeedRow.SplitBy`), since the list shapes a `group by`.
  - A leg with a literal `Split` account names every `SplitBy` column (`CheckAccountLeg`); a field account and a procedure are not seen.
  - The report changes only the grain of `J` (`TrialBalanceReportBuilder.SplitGrain`). Norm: skill `concepts/ledger` → «Розгорнуте сальдо».
- **One leg: `{}` says this side of the posting does not exist** — an opening balance, an off-balance account. Not a left-out key, which is refused, and not `null`, which Newtonsoft reads as left out. When to write it is the norm's. One row, `CorrAcc` null; the trial balance keeps an `OffBalance` row out of the total (`InTotal`), the chessboard skips a null `CorrAcc`. Norm: skill `concepts/ledger` → «Одностороння проводка».
- **Currency is the leg's, by a key of the ledger.** `currency` names a catalog and brings `Currency` (ref) and `CurSum` (amount) into the baseline. On the leg, not the posting: buying currency debits 312 in USD and credits 311 in none. Norm: skill `concepts/ledger` → «Валюта».
  - `CurSum` goes where `Sum` goes: read from the same block (another is refused — the header under `each` would be summed N times), summed in the collapse and out of its key.
  - `CurSum` without `Currency` is refused; the reverse is a revaluation leg.
  - `IsCurrency` on the account (a JSON boolean) asks every ledger over the chart for the key and a literal leg for both columns (`CheckLedgerColumns`, `CheckAccountLeg`). Not the currency OF the account: one 312 holds dollars and euros.
  - Reports read `Sum` only until the mart rule (`CurSum` aggregated only under one `Currency`).
- **The index is a tree, and the tree is a form node: `is: treeGrid`.** The default index of `accplan` is one `TreeGrid`, no pager, no filters. Not refused on kinds without tree SQL.
- **The tree is read whole, parents first:** hundreds of rows, one select (`LoadAccountTreeModelAsync`). `ParentId` attaches a node to one already read, so a CTE counts the level and rows go `order by Level, Id` — never an order read off the code.
- **A `CollectionView` exists only for a `DataGrid`** (`Parent.ItemsSource`, `Parent.Pager`); a tree binds to its collection directly.
- **The closed sets travel as localization keys:** the tree sends `N'@[AccountType.' + a.[AccountType] + N']'` — a binding cannot compose a key; the card shows a `ComboBox` of the enum's members under the same keys.
- **Read-only is `[!!ReadOnly]` of the system recordset, for any table with `IsSystem`** — the slot a posted document uses. The flag closes a form only; the save refuses by the same flag (`ReadOnlyFlag`). The index bar has `Edit` and `Reload` only.
- **`Parent` travels as `ParentElem`:** `Parent` is reserved by the data model. `TableColumn.ModelName` is the one place that renames. The save still reads `Parent` — to be settled with user sub-accounts.
- **A natural key is headed `@[Code]`**, not `#` (`TableColumn.Header`), and does not wrap in the tree.
