# Fields and references

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Names: what every place a name lands in accepts

A name from a file — `schema`, `table`, `model`, `fields`, `details` keys and their `kinds` — is letters, digits and `_`, not starting with a digit. Refused at load (`CheckNames`, after `SetDefaults`).

- **A whitelist, not a ban on `$`.** SQL brackets a name; a TS type, a model member and a binding path do not; `.` and `!` are data-model metacharacters, `]` breaks the brackets.
- **`$` is why it exists:** an author name holding one could spell `cat.[Agent$TagEntries]`, and two `CREATE TABLE`s would collapse silently.
- **Letters of any script.** A JS identifier allows them, SQL quotes them.
- **A row set's table is `<owner model><key>`, inside a row `<row's table><key>`, and no key writes it** (`SetDetailDefaults`). A row set has no endpoint, folder or file. A `table` key there would be overwritten silently, and a schema cannot catch that, so the key is not in the schema.
- An alias inside generated SQL takes `$` too (`[$Kind]`). Tables built in code never pass the check.

## NOT NULL: the domain's zero

A column is `NOT NULL DEFAULT 0` exactly when its domain has a zero: `TableColumn.HasZero`. No `default` or `notNull` key on a field. Norm: skill `metadata.md` → «`NOT NULL`».

- **A zero:** `Amount`, `Qty`, `Price`, `Percent`, `Factor`, `Money`, `Decimal`, `Float` — 0 is none, not unknown; `Boolean` — false is 'no'; the platform's `Void`, `Done`, `IsSystem`.
- **None: a key, a code, a reference, a date, a string** (`Integer`, `BigInt`, `Ref`, …). Their 'nothing' is an absence, NULL.
- **By meaning, not by the client.** The client sends 0 for every number, but also '' and a zero date — asked that way, NOT NULL would spread to everything.
- **`Factor` is 0, not its neutral 1.** DEFAULT 1 would reach only an insert past the platform: the client builds a row with 0 and the merge writes every column. A rate of 1 is the author's `initialValues`.
- **A statement that names such a column with nothing for it writes the zero** (`EmptyLiteral`): a ledger leg that does not name a measure, a seed row that does not name a column, a save that left the key out (`SentValue` — a model through MCP does that, the browser does not). NULL there is refused.
- **No `Bit`, no `Number`.** `Bit` was `Boolean` spelled by SQL; the number without semantics is `Decimal`.

## Computed columns: read by all, written by none

`"sqlAs": "<T-SQL>"` makes the column `as cast((<expr>) as <type of the domain>)` (`TableColumn.SqlAs`, `HasSqlAs`, `SqlExtensions.SqlAsDefinition`). The chart's `DisplayName` is one, declared in the baseline as an author would. Norm: skill `metadata.md` → the invariants of a field.

- **A column, so every reader is unchanged.** `Presentation` is an identifier inside SQL (map, fetch, search, a reference column in another grid); an expression there would rewrite each of them. A `$` property is not a column and stays out of these positions.
- **Not a property.** `properties` is the form's: a Vue computed over a column the save writes. This one is the database's and nothing sends it. One word for both was refused: beside `this.Qty * this.Price` a model writes JS into the database key by analogy. Both may stand on one field; the author keeps them in step.
- **The cast makes the declared type the stored one**; otherwise the database infers its own (`nvarchar(64) + nvarchar(255)` is 320) and the seed lies. Price: a longer string is truncated silently — the author sets `length`.
- **Written by nothing.** Out of `IsSentColumn`, `IsFieldUpdated`, the details merge, the birth's inserts, journal auto-mapping. As a target refused at load: `initialValues`, `fixed`, `inherit`, `basedOn.document`, a posting's `document`/`row`, a ledger leg, a seed row. No default, nullable whatever the domain.
- **The birth computes it too:** its table variables declare it with the same definition, so the card shows it before the save.
- **The expression is not parsed.** A wrong one fails the deploy. Its own row only: SQL Server refuses a subquery there.
- **Added, never altered.** `a2meta.Columns.[sql_as]` carries the text, so a new one moves the hash; `SyncSchema` adds it after the plain columns, which it may read. A changed expression of an existing column is not applied: the catalog keeps it normalized and the seed is overwritten before `SyncSchema`, so there is nothing to compare with. Deferred.
- **Shown read-only:** `Static` in the card and in a row.

## Shown and chosen: `presentation` and `displayAs`

A reference is SHOWN (a cell of another index, the transactions, a blank) by `presentation`, or CHOSEN (a selector in a card, a row or a filter, the combo of a set, the typed text, the model's find) by `displayAs`, which defaults to the former. Norm: skill `metadata.md` → `presentation` / `displayAs`.

- **Two keys, because one column could not answer both:** a chart is read by code in a list and chosen by code and name; with one column every Acc/CorrAcc became 'code name'. Every place knows statically which of the two it is.
- **One element carries both.** `Name` is the presentation; the choice column rides beside it under its own name (`SqlBuilder.ChoiceField`, through `RefFields`). Not under a `$` member: an element picked in the browse is a row of the target and has the column already.
- **`TableMetadata.ChoiceProperty` is null when the two are one column** — then the control's own default, `Name`, and nothing is written into an ejected view. A selector and the combo of a set take `DisplayProperty = ChoiceProperty`. The filter's combo (its value is the code) and the state picker (no `DisplayProperty`) keep an item template and spell `?? Name`.
- **`displayAs: "Name"` with another presentation is refused at load:** the element's `Name` is the presentation, the two would be one property.
- **Allowed wherever `presentation` is, sets included;** refused where it is (a journal: nothing references it).
- **The fetch searches and orders by the choice column; the index searches a reference column by the presentation** — what the cell shows.
- **Not reached:** the selector of a report filter, the operations list (a registry with Name only).

## Lookup: the other columns a row is chosen by

`lookup` on the TARGET, beside `displayAs`: field → `contains` | `equal` (`TableMetadata.Lookup`, checked in `SetDefaults`). Norm: skill `metadata.md` → `lookup`; the refused: a2v10-md-skill, `mechanics/metadata.md`.

- **On the target:** "what am I chosen by" is its answer, as `displayAs` is; the places of choice do not know who chooses.
- **A channel is a column of input of the reference** (`MemberKind.Channel`, `<Ref>.<channel>`, edit forms only — `MemberMetadata.WithChannels`).
  - `contains` — the reference's own picker showing the channel (`DisplayProperty`).
  - `equal` — a text box over `<Ref>.<channel>`, and a generated `.change` (`ScriptBuilder.LookupEvents`) asking the target's `lookup` command: found — `$merge`; empty or not found — `$empty`.
  - Driven from the form: a channel it does not show has no handler. The default edit form puts the channels right after each reference (`DefaultFormBuilder.EditNames`) — why forms are built in phase 3, after the link.
- **Carried where the target is chosen, never where it is shown:** the card's map (`RefMapBuilder.CarriedColumns`), its type (an `equal` channel writable), the fetch. Not an index map, not a blank.
- **One fetch for every channel:** `displayAs` and `contains` by substring, `equal` by the whole text, ordered by `displayAs`; no channel parameter. The exact search is the `lookup` command (`SqlBuilder.LookupSqlText`): named channel, `top(2)`, two rows is `Error.Lookup.NotUnique`, never the first — `unique` has no index under it (ISSUES 3.9).
- **`equal` requires `unique`;** a channel may not be a reference, `displayAs`, or `Name` under another presentation.
- **The candidates are a grid when the target has channels** (`XamlBuilder.LookupPanel`): the choice column, the channels, the presentation. No `ListSize` yet.
- The target's own index is untouched: its search box searches its string columns.

## Links: part and belonging, and one naming rule

A details row and a tag entry are **part of** their record: platform-emitted, dead when it dies, never shown. A subordinate catalog record **belongs to** an entity: own save, own card, referenceable, several such links per table, each with a declared target.

- **`Master` is the part, `Owner` the belonging.** Opposite lifecycle, opposite data path (loaded and saved inside the master's model vs by itself), the FK target derived vs declared.
- **Told apart by shape:** `Master` carries no `target` (only `SqlDbGenerator.DeployTables` knows it), `Owner` requires one.
- **A link column is named for what it POINTS AT:** `[Document]` on a waybill's rows, `[Agent]` on an agent's tag entries, `[Agent]` on a ref. The name is therefore no marker: `PostStatements` and `RefMapBuilder` find the column by its type.
- **`MasterField` is held, not derived; exactly two factories write it** — `SetDetailDefaults` and `CreateTagEntriesTable`, where the master is in hand. An empty string is an answer: hangs under nobody. Price: the tag SQL spells `Table.Model` at the reader sites, as `TagEntriesTableName(Table.Model)` does.
- **`master` cannot be declared in a file** and is not in the schema's `ColumnType` enum. `owner` is declared like any reference.

## Nested details: a row holds rows

`details` inside `details`, any depth: a collection that is part of a row. A general mechanism, it knows nothing of what the inner rows mean. Norm: skill `metadata.md` → `details`, `forms.md` → `rows`.

- **One walk, `TableMetadata.AllDetails`:** a master before what is inside it, each node by its path of keys (`Rows.Parts`, `DetailsNode`). A key alone is no address: two collections may each hold `Parts`. Deploy, checks, load, save, template and TS read it; a walker that stops at the first level loses rows silently.
- **Names.** The table is `<master's table><key>`: the model of a row is `Row` in every document, and `RowParts` of two documents of one schema would be one table. The type is the whole path of models. A row model is unique across the record (`CheckNames`), and two collections landing in one table are refused.
- **The foreign key to the row cascades.** The save deletes the rows the card no longer has, and what is inside goes with them. Nothing cascades from the record: it is voided, never deleted.
- **The save ties a new row to its inner rows by GUID** (`TableMetadata.LinkColumns`: `GUID`, `ParentGUID` of the table types, written by `DataTableBuilder`, a client's value is not read). The merge of the master outputs `inserted.Id` beside the GUID sent (`DetailsNode.IdMap`), the merge of the inner rows joins to it. Ids are not issued ahead: on a guid base the key is `newsequentialid()`, which is only a default.
  - Master first, then what is inside: a step between the two merges has its place.
  - Under a master with kinds the inner rows arrive in one parameter: their row knows its kind.
- **The load writes a collection once per type of its master** (`!TStockRow.Parts!ParentId`), right after the master's rows: the reader puts a row into an object already read.
- **On the form it is `is: rows`, the content of a row and not one more tab.** It stands in a tab with `scope` or in another `rows`, `scope` is read from there. Drawn as a `TableRow` of its own across all columns (`ControlsXaml.InnerRowsLine`): a line and not a cell, so that a condition on the row can take the whole of it away.
- **A rule lands on a type or on a path** (`RuleScript.RowSets`, `RowPaths`): under kinds one type stands at two paths, so a property is written once and a validator or an event per path.
- **Refused at load:** `kinds` (a strip of tabs inside a row is a screen nobody designed), `vat` (its functions walk a collection of the record).
- **Not built:** posting over inner rows (`each.details` names a collection of the record); collapsing the block; copying them on birth ([documents.md](documents.md), Birth on basis).

## Owner: the picker filters, the save holds

A reference to an owned record picks among those whose owner is the value of the matching field beside it — a contract by the document's agent. Norm: skill `metadata.md` → `Owner`.

- **One behaviour, on the REFERENCING side:** filter on the picker, check on the save. The owner itself is an ordinary nullable, editable reference: consistency is held by who points at the record, so a contract entered under the wrong agent can be corrected.
- **Only a catalog is subordinate.** `MetadataExtensions.OwnerColumns` is the one answer (read by `OwnerLinks` and `FetchOwners`): `Owner` and `Company` of a catalog, nothing of any other kind; `owner` elsewhere is refused at load (`CheckOwnerColumn`). A document's `Company` is the enterprise of its books (counter, `{p}`, posting); "the same company as the referenced document" is a match of values, which the platform does for nothing.
- **`Company` of a catalog is an owner with a fixed target.** The counter and `{p}` are its extra.
- **An empty owner is everyone's** — a store of every company. `SqlExtensions.OwnerMatch` (`owner = value or owner is null`) is one predicate for the fetch, the browse and, negated, the save. Where "shared" is meaningless the record holds its owner by `required`.
- **The field is found, not declared** (`MetadataExtensions.OwnerLinks`): Company by TYPE, Owner by TARGET compared as the table (a second address over the same catalog still holds the owner). Where the reference sits first, then outwards — the row it is inside of, the header (`TableMetadata.ScopesAt`, `OwnerLink.Level`); the nearest scope that has the field ends the search, an empty field too. None is no filter; two throw, naming the rule below. Resolved where SQL and screens are written, never in the bake.
- **Where it cannot be found, the scope names it — rule `owner`:** `"rules": { "owner": { "Contract": "Debtor" } }`, reference → the field holding its owner. A rule and not a key of the field: one column `Contract` holds the debtor's contract in a debit row and the creditor's in a credit row. Layered by key as `inherit`.
  - Near half in the bake (`DeclarationBake.BuildOwners` → `OwnerDescriptor`), far half in `OwnerLinks` before the search: a named field whose target is no `Owner` target of the picked records is refused, not left to the guess.
  - Company is never named. Refused under `when` and in an operation file: the check is SQL over what was sent, no condition runs there.
  - Each reader takes the rules of its row set: `OwnerCheck(table, declaration)`, `EditTemplate.OwnerProperties`, `Reach.Owners`.
- **Two roads to the candidates, one query.** The template gives the record `$<Ref>Owners` — `{ Agent: this.Agent.$id }`, `this.$parent.$parent` for one in the row that holds this one, `this.$root.<Model>` for a header owner — bound to the selector's `Data`: the browse turns it into its url, the fetch receives it as arguments (`SqlBuilder.FetchOwners`). The id and not the element: the fetch reads JSON, where an element arrives whole. An empty id is no filter.
- **The check runs over what was SENT, before the merge** (`SqlBuilder.OwnerCheck`), an inner row joined to its holder by the GUID both were sent with. An empty field checks nothing. Message `UI:@[Error.Owner]`.
- **Not built: the page of an owner** — its subordinates as tabs (`show` in the skill). A tab is the index of another endpoint filtered by this record, which the index does by url.

## Stamps: typed by what a walk asks, written by name

Who + when on every record the user keeps: creation and modification on a catalog, a document, folders and tags; posting on a document. Not on details, tag entries, journals.

- **Four types, because nullability is a type's answer** (`DeployNullable`): the posting stamp differs in it alone, hence `StampUserNull` / `StampDateNull`. WHICH stamp a column is stays its name: every statement writing one names it, no walk dispatches on it.
- **Never sent:** out of the table type and the DataTable by one predicate (`IsSentColumn`), whose column order must match. Written by the merge (insert: both; `when matched`: modification), by Void, by post; unpost empties the posting stamp.
- **A default is what makes a stamp not null** (`0`, `getutcdate()`): `DeployNullable` reads `DeployDefault`, `CreateTable` writes the same expression.
- **'Who' is bigint, FK on `a2security.Users(Id)`**, as `ColumnType.User`.
- **The system user (Id 0) is seeded by the application deploy, before the keys.** Not by the platform script: its administrator seed is guarded by "the table is empty", which an earlier row would turn off silently.
- **Not history.** A stamp names the author of the current state. `TableTrait.Audit` is to mean the change history (a `$History` table and a trigger); not built.

## Logins: a reference with a fixed target

`ColumnType.User` is a login — `a2security.Users` and nothing more: no position, phone or department, ever. `/user` is a system endpoint like `/operation`: a shape (`TableMetadataDefaults.UsersTable`), a browse and a fetch (`UserEndpointBuilder`), no file, no `target`.

- **A login is one entity, a person is another, and the second is the application's.** A document points at a person — a `ref` onto a catalog of employees. That catalog carries a **nullable** `user` column; the link runs employee → login and never back, because `a2security` is not ours to widen.
- **The picker has no gate:** a reference is picked by everyone who edits the record, and `/admin/user` is the admin's alone. It shows the login beside the name: two people of one name are told apart by it.
- **A third key domain, `UserKey`:** the map's type reads it (`ScriptBuilder.RefTsProperties`, `Id: number`); `ColumnType.Id` would claim platformid over a bigint key.
- **The view resolves, it does not offer.** Resolution returns everyone ever stored — blocked, dismissed, Id 0 — or last year's document opens with an empty `Manager`. Whom one may pick now is the picker's filter (`SqlBuilderUserPicker`: not void, not 0, not blocked, not an API key). `a2security.ViewUsers` is the admin's and hides Id 0, so this is a second view: `Id` bigint, a display name (`isnull(PersonName, UserName)`), all rows. The picker reads the name from it too.
- **The view lives in `a2meta`, in `a2v10_metadata.sql`:** its only reader is this layer (`UsersRefSourceName`), and that script is stamped with this package's version (`EnsurePlatformVersionAsync`), so the two cannot drift. The platform script comes in four variants, none locked to this package.
- **The table, not the view, is the storage's `SqlTableName`:** the foreign key and the seed name `a2security.Users` by the general rule; `RefSourceName` answers the view for `TableKind.User`.
- **'The current user' is `InitialSource.Context`, `currentUser` → `@UserId`,** into a `user` column only. The person of the current login is `source: "sql"` over the catalog's `user` column (`... where [User] = @UserId`).

## Images: a type, and a door in the synthesized model.json

`"type": "image"` is a column holding one blob of `a2blob.Blobs`; `maxSize` (KB) on the field, none — no limit. The rest of blobs: [design/blobs.md](../../../design/blobs.md).

- **A reference to a platform table, not a `Ref`.** `bigint` as `Blobs.Id`, FK `FK_{Table}_{Col}_Blobs`; in the card load `[X!TRBlob!RefId]` and one map `[!TRBlob!Map]` with `Id, Name, Mime, [Token!!Token]` (`SqlBuilderPlain.BlobMap`), for the load, the save's tail and the birth. Not `IsRef`: that brings a selector, a filter, fetch and inherit, and `RefMapBuilder` has no slot for the token. Names in `Constants.Blobs`; price: an author model named `Blob` takes the same type.
- **The card alone.** Out of the grids (`IsIndexColumn`), the index `.d.ts` (`TsProperties(card: false)`), MCP. Refused at load (`CheckImageColumns`): in a row set — unaddressed, so unchecked by Save; outside a catalog or a document; `maxSize` on another type.
- **The form: `BlobImage` with `Url` = the endpoint's path**; the bound property is the door key. No label: the control has none.
- **The doors are born where the platform writes the model.json of a folder that has none — `ModelJsonReader.CreateMetaAsync`.** The layer is asked once, by address: `IAppRuntimeBuilder.DescribeAsync` → `EndpointDescriptor(RequireBase, Blobs)`, a door being key → model, accept, maxSize. One record, so a new fact is a member, not a method. The answer comes from the endpoint's type (`EndpointMetadata.RequireBase`, `.Blobs`) and the shape. Everything below — the upload door, `IModelView.BlobDoors`, the Save check, the root's roles — is classic and never learns it was synthesized. `accept` is `image/*`: svg included, never served inline.
- **The door carries its model:** `$meta` routes and names no data, so a synthesized door holds the shape's `Model`, and the Save check reads the door's.
- **A model.json the author wrote is never added to.** Beside a `metadata.json` with an `image` field, that field has a door only if the file declares one; forgotten, its Save goes unchecked.
- **Refused:** a door-less upload of an image (`_blob/image`) — the door carries `maxSize`; the layer taking doors from a `$meta` model.json — it would have to know model.json, and the split is the reader's.

## Colour: a property of the row, never of the reference

A row whose table carries a `ColumnType.Color` column draws as a badge in that colour — on its own name in its own index, and wherever anything references it. Nothing is declared on the referring side.

- **`TableMetadata.ColorColumn` is the one answer**, read by the SQL that sends the colour (`SqlBuilder.RefFields`) and the grid that draws it. A state has it by baseline, a catalog because the author wrote one. `Role` is still the state's own: a role is not drawing.
- **The TS type of a reference is the map's shape, nothing more:** `RefTsProperties` spells what `RefFields` and the inherits send. It once promised every column of the target, and nothing noticed until `tsc` did.
- **Price: no opt-out.** Every reference to a table with a colour is a badge. "Just the name here" has no spelling; do not declare the column.
- **Two colour columns are not an answer:** nothing is painted, each draws as an ordinary column. Decided in `ColorColumn`, not at its readers.
- **The colour paints the NAME, and then it is not a column of its own** — as the tags splice, through one `NameContent`. A colour column that paints nothing draws ITSELF: style and text are the one value.
- **`ColumnType.Color` is a style from the platform's vocabulary, not the colour of a thing:** the value lands in `:class`. A product's «морська хвиля» is a `string`. The `ColorPicker` is the type's control in a card and a row.
- **Nothing referenced, nothing drawn:** the badge binds `If` to the reference's `Id`, not its name, which may legitimately be empty.
- **A selector is painted, not badged:** its closed value is the text of a search input. `ColorProperty = ColorColumn?.Name` on every selector whose target has one (card, row, index filter); the client puts `color color-<value>` on the value and on each row of the list (`colorOf`), drawn as an outline badge (`.palette-outline`) from the variables of `themes/tabbed/Palette.less`. Not on the control or its input group: their border belongs to focus and invalid. Refused: the `ComboBox` style (loses choosing by typing), a badge over the field out of focus (a rewrite of the control), a filled row (rejected on sight). The `hyperlink` style keeps its link colour. The fetch sends the column by `ColorField`, since it reads the table and not the reference view. Not reached: a report filter's selector.
- **Deferred: choosing in place.** The candidates do not ride with the page. That is one declaration away — a type meaning "the candidates arrive with the record"; `pick` is the word.
