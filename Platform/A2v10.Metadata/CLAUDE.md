# A2v10.Metadata — decisions

> **Decisions**, not documentation: intent lives here, `.cs` is its compile target. Platform-wide goal and method: [/CLAUDE.md](../../CLAUDE.md). Open issues and design debts: [ISSUES.md](ISSUES.md). Analysis of the package: [REVIEW-2026-09-26.md](REVIEW-2026-09-26.md).
> The pages are a package of their own, `A2v10.Metadata.Xaml`: [design/metadata-xaml.md](../../design/metadata-xaml.md).

What holds everywhere in the layer, plus a map. **Before changing something a line of the map names, read its section.** `see CLAUDE.md, "X"` in a comment is the section X of the map.

## What holds everywhere

- **A wrong declaration is refused at load, naming the place.** Two candidates are a throw, never a guess; a key nothing reads is refused, never dropped.
- **Ask the shape, not the kind.** A property of the table or the column (`ColorColumn`, `RefSourceName`, `IsKey`, `HasZero`, `IsAdditive`) is one member with one answer; its readers do not branch on `TableKind`.
- **An author's column is found by its type, never by its name.** The platform adds a column only where it writes and reads it itself.
- **No trait where a column or a non-empty key already answers** (`Autonum`, `State`, `printForms`): a trait lives on the shape, which several operations share.
- **`$` is the platform's.** Whatever it adds beside an author's name — a table, an alias, a model member, a SQL parameter — carries it; no name from a file can.
- **Declared and resolved never share a field.** `DeclarationMetadata.Forms` is what the author wrote, `NormalEndpointMetadata.Forms` what the forms phase of the load resolved; one field in both roles hands out whichever was written last.
- **The far half of a reference resolves late.** A load has four phases (`DatabaseMetadataProvider.LoadAndCheckAsync`): build with the declaration's bake, link, forms, checks; published whole after them. The graph is cyclic, so the bake sees no target: it keeps a name (`inherit`'s `Source`), and a form, a check or whoever writes the SQL (`RefMapBuilder`) resolves it.
- **What a generator branches on and the seed does not carry, the deploy hash cannot see:** the database keeps the old object, silently. Such a fact goes into the seed, `Xtra` or a term of the hash.
- **After changing a SQL generator, run it:** `a2 meta validate` generates no SQL ([decisions/deploy.md](decisions/deploy.md), Validation).

## Map

**[decisions/endpoints.md](decisions/endpoints.md)** — the file, the address, the screen
- Declarations: rules by kind, layered by "mine wins" — `rules`, `properties`, `vat`, `storage`, `fixed`, the bake
- System endpoints: behaviour is a type, not a kind — `/tag`, `/operation`, `admin`, `/_profile`, an address without a file; the package's localization keys
- Forms: whole or nothing — `forms`, the default form, groups, tabs, which key a node reads
- Commands: a derived set, plus what the endpoint declares — toolbars, a new button or action
- Members: a form node shows members, not columns — what a name in `fields` may be; `Tags`
- Filters: a namespace on the shape, referenced by the form — a new filter, names of query keys and SQL parameters
- Two files in one folder: data from the shape, screen from model.json — `$meta`, a written view, template or command, `materialize`, the ts and xaml beams

**[decisions/fields.md](decisions/fields.md)** — columns and references
- Names: what every place a name lands in accepts — `CheckNames`
- NOT NULL: the domain's zero — `HasZero`, `EmptyLiteral`
- Computed columns: read by all, written by none — `sqlAs`
- Shown and chosen: `presentation` and `displayAs` — what a reference carries, `RefFields`
- Lookup: the other columns a row is chosen by — `lookup`, channels, the fetch
- Links: part and belonging, and one naming rule — `Master` against `Owner`
- Nested details: a row holds rows — `details` in `details`, `is: rows`, `GUID`/`ParentGUID`
- Owner: the picker filters, the save holds — `Owner`, `Company`, rule `owner`
- Stamps: typed by what a walk asks, written by name — who and when
- Logins: a reference with a fixed target — `ColumnType.User`, `/user`, the current user
- Images: a type, and a door in the synthesized model.json — `image`, blob doors, `DescribeAsync`
- Colour: a property of the row, never of the reference — badges, painted selectors

**[decisions/posting.md](decisions/posting.md)** — what a document writes
- Storno: what adds up is negated — `IsAdditive`
- Posting by procedure: a box with two ports — `post: { sql, journals }`, the transaction
- Fill: the second verb — `fill`
- Transactions: a projection of `post`, not a screen — `ShowTrans`, a ref map over several tables
- References to a document: a view per table, carrying the address — `$Ref`, `$Url`, `$Icon`
- Monikers: the key of a writer with a table of its own — `a2app.Monikers`, `WriterColumn`
- Chart of accounts: a kind with a natural key and a seed file — `accplan`, `Split`, one-leg postings, currency, the tree

**[decisions/documents.md](decisions/documents.md)** — a document's number, basis, paper, files
- Print forms: paper under one act — `printForms`, the `Model` section, its maps
- Autonums: a column and a key, never a trait — the numbering, the counter, the transaction of a save
- Birth on basis: the source offers, the url names the source, the load reads variables — `basedOn`, what is copied
- Attachments: a trait, and a system endpoint under base — `attachments`

**[decisions/sets.md](decisions/sets.md)** — closed sets and registries
- States: a kind for the set, a type for the column — roles, `Initial`, the two filters
- Rows declared with the table: one mechanism, four grammars — `values`, `autonums`, `seed`, operations; the merge

**[decisions/access.md](decisions/access.md)** — who may
- Roles: rows of a platform table, declared in app.json
- Grants: rows of a platform table, declared on the endpoint — `useGrants`, the menu
- Gate: a line of the batch's own text — every new batch; a record belongs to the address

**[decisions/deploy.md](decisions/deploy.md)** — the database, the schemas, the checks
- Seed: what the database is told about itself — `a2meta`, the hash, `SyncSchema`, referrers
- JSON schemas: one original, copies by build — where to edit them, the subset
- Validation: the endpoint assembled, never the file parsed — the stages of `a2 meta validate`
- Localization check: every key the application shows, one language
- Test environment: a service of the test host — scenarios, the `_Test` database

**[decisions/mcp.md](decisions/mcp.md)**
- MCP: the entities the model sees — `mcp.json`, each family of tools

**[ISSUES.md](ISSUES.md)** — decided, not built
- Cases: the lifecycle the user owns — `/case/<name>`, 3.13
- Registers: what holds over an interval, written as two rows — `/register/<name>`, 3.14

## Writing here

- **A decision goes to its section in `decisions/`, not into this file.** A new section is a `##` there and a line in the map with the same heading.
- **The rule, its reason in a clause, what was refused and why.** The road to it — "used to", dates, the story of a fix — is git's; the text before the split: `git show 6a535547:Platform/A2v10.Metadata/CLAUDE.md`.
- **A changed decision replaces the text,** it is not added beside it.
