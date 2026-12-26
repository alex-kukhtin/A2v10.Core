# MCP

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## MCP: the entities the model sees

`mcp.json` lists the endpoints open to the model; everything else is derived, and an optional `mcp` key of an endpoint's `metadata.json` corrects what derives wrong. One provider (`MetadataMcpToolProvider`, `Mcp/`) gives `domain_info` and three families by kind: `catalog_*` — what a word means, `document_*` — what a number is made of, `report_*` — how much there is (`Mcp/RecordTools.cs`: one class per verb, the family a parameter). Interface, handlers, roles, clients: [A2v10.Mcp/CLAUDE.md](../../../A2v10.Mcp/CLAUDE.md). Why this set and what was rejected: skill `concepts/mcp`, "Тули". Run on the stand by `MetaAppStand/Tests/McpToolsTests.cs`, through the provider, no OAuth.

### What is open, and to whom

- **`mcp.json` in the application root: `endpoints`, a list of paths** — the inclusion and the cheap index, no folder walk. Schema: `mcp-json-schema.json`.
- **The instructions are `mcp-instructions.txt` beside it** (`MetadataMcpInstructions`): plain text, JSON has no multi-line literal. Read per request without a cache. The contract: A2v10.Mcp/CLAUDE.md, "Descriptions".
- **Derived.** Name: the second segment of the path (`agent`); two equal names are refused. `catalog`/`document` from the first segment, through the `app.json` aliases. Roles: the root `roles` of the folder's `model.json`, by `ModelJson.CheckRoles`; none — open to all.
- **Rejected sources.** `menu.json`: navigation of a screen, and a menu may live in the database (`MENU_PROC`). The `description` of `metadata.json`: notes for the developing model. A list of entities with descriptions and roles in `mcp.json`: the endpoint repeated far from itself.
- **`mcp` in `metadata.json` holds only what derives wrong:** `description` — when the folder's name is not enough; `measures` on a report — when a measure's name and type do not say what it is (`Sum`: the cost or the revenue). Read by the index (`McpIndex`, `McpDeclarationMetadata`), not by the endpoint load: the key is per address, nothing layers it from `storage`.
- **Lazy.** The index is loaded at the first `tools/list` and cached with the metadata: `ClearAll` drops it, the watcher drops it alone on an edit of `mcp.json` or a `model.json`. An endpoint is loaded at the first call that needs it; `domain_info` loads every listed catalog and document the user reaches.
- **Two checks, by what each can see.**
  - The index load: a path of two segments, of kind catalog, document or report, with a `metadata.json`; no equal names. A refusal fails the whole `tools/list`. Not in `a2 meta validate`, which never takes the application.
  - An `mcp` stage of `a2 meta validate <endpoint>` (not built): a listed endpoint resolves; `mcp` written on an unlisted one is refused.
- **Per user, in the provider.** The tools exist for everyone (`Roles = null`); the entities the user's roles reach are the enums of their schemas. No entity of a kind reached — no family of that kind; none at all — no tools.

### One projection of a record (`McpProjection`)

- **What `*_info` shows, and named as the rows of `*_query` and `*_load` come.** Every column but `TableColumn.IsMcpColumn`'s exclusions: `rv`, `Void`, `Master` and `RowKind` of a collection row, the stamps (a bare user id and a time; "posted or not" is `Done`, "entered yesterday" is a filter).
- **A reference as `{Id, Name}`**, `Name` the target's presentation. **Record data is named as in the shape; the tool's own vocabulary is camelCase** (`rows`, `totalCount`, `type`, `values: [{id, name}]`): the model writes back what it reads. **An enum or a state as its code** (`IsSetRef`); what it means is in `*_info`.
- **Row kinds are their composed collections** (`StockRows`, `ServiceRows`), each with its own rules (`RowSetDeclaration`). A flat collection would say "required when Kind = Stock". On write the platform sets `Kind` from the collection's name.
- **A collection inside a row is `collections` of its collection,** told under every kind of the row: that is where the model puts it. Every check over sent rows goes by one walk, `RecordTool.Rows`, and names the place: `StockRows[1].Parts[2].Item`.
- **Not the form:** a form is a screen and may hide a field for layout. Price over a shared `/document`: `waybillout` shows `StoreTo` of the move.
  - **Open:** every run stumbled on this price, sighted and blind — why a receipt has `StoreFrom`, a move `Agent`, `Contract` and `ServiceRows`. Not yet weighed against "not the form".

### `domain_info`

- **No parameters: the listed endpoints the user's roles reach** — name, `catalog`/`document`, `title`, `operations`, `description` when written. Its description says: call once at the start of a task. The glossary lives here, not in `instructions`: it depends on roles.
- **`title` and `operations` are the screens' own words.** A document: `@[Operation.<name>]`; its operations `@[Operation.<document>.<operation>]`; a catalog: `@[<Model>]`; a report: `@[Reports.<folder>]`. One spelling, `MetadataExtensions.OperationLabel`/`RecordLabel`/`ReportLabel`, read by the XAML builders too. Localized in the user's locale; a key without a translation is KEPT: dropping it would hide the one place it is seen. No `mcp.title`: a missing word is a missing translation.
- **`operations` are `{ name, title }`:** the title is the user's word, the name what `document_create` and `?Op=` take.

### `catalog_info`, `document_info`

- **`type` (camelCase), `required`, `computed`, `get`, `readOnly`, `default`, `catalog`/`document`/`unavailable`, `values`; `collections` of a document; `filters`** (`Table.Filters`, `{name, kind}`). An optional key is absent, never null or false.
- **A reference names its target under the key of its kind** (`catalog`, `document`): the kind and the next tool's parameter at once. Matched by the exact path among the listed entities the user reaches: a second address with `fixed` (`catalog/customer`) is not its table's other address.
- **Otherwise — not listed, hidden by roles, not a data endpoint — `unavailable`, with no name:** the model learns before create that it cannot fill the field, and a hidden entity is not named.
- **`computed`** — the database computes it (`HasSqlAs`), nothing sent reaches it. **`get`** — the expression of a `properties` key, which runs in the browser alone: the model computes and sends the value. **`default`** — what fills an empty field: a literal, `today`, `from Item.Unit` for an `inherit`; an initial chosen by the url has none.
- **`readOnly`** — written by the platform or fixed by the address: `Id`, `Done`, `IsSystem`, `Operation`, a state, `RowNo`, the number when the endpoint declares a numbering, `basedOn` in the header, a `fixed` field. Not sent on a create; on a save back as it came.
- **An enum carries its values inline** — the living ones, without the filter's `All` row (key `''`), from the file. A state too, for reading, and is `readOnly`.
- Open: a value's `name` may be a resource key (`@…`), shown as is.

### `catalog_query`, `document_query`

- **The index through its door** (`EndpointDataService.ListAsync`, the browser's road), so the gate, the address's `fixed`, `Void` and the rows are the builder's.
- **`indexpartial`, not `index`:** `index` of a catalog with folders is the tree and an empty collection.
- **A name the builder would drop is refused, with the list; the answer says what was applied:** `rows` (a page), `total`, `filter`, `sort`, `desc`, `take`, `skip`. The builder ignores an unknown name, right for a screen; a model reads silence as obeyed and does not check the echo. The rules are the builder's: `filter` — `Table.Filters` and `Fragment`; `sort` — `TableMetadata.SortColumn`.
- **`desc` not written is ascending,** in every query tool. The door sends `Order` and `Dir`, the names the index reads; its answer names them `SortOrder`/`SortDir`. `IndexQuery.Desc` null is the index's own order, as a screen opens — the scenario runner reads the list that way.
- **`filter` has one form in and out:** the echo goes back as it came, so it keeps only the names the tool takes (the builder's carries what the address fixes too). A reference is an id or `{Id, Name}`, an untouched condition null. Dates of the echo are unwrapped by `ModelInfoFit`: `"\/…\/"` is the browser's reviver.
- **No condition is no restriction.** A screen opens on today (`isnull(@From, getdate())`); no `Period` here is what a screen sends for all the data (`utils.date.minDate`, `maxDate`).
- **Wide search on purpose.** `Fragment` looks at the `IsSearchable` columns and the names of references, so "яблука" finds items by their category.
- **The limit is in the description:** a page is not a balance, an unposted document moves nothing.
- Not built: a `words` mode (all words, any order). Waits for a stand run that counts the retries.

### `catalog_load`, `document_load`

- **One record by id through the door, the model's main object alone** (`TRoot.MainObject`).
- **An id of the model is what the SQL parses as one, and not empty** (`RecordTool.IdAsync`): `*_load`, the existence check of `*_save` and of the actions. The door puts it into `edit/{id}`, where `?` starts a query and `0`, `new`, `''` are a new record: `new?BasedOn=..&Base=/document/order` loaded a birth from a document the model is not shown. Not escaped in the door: `PlatformUrl` does not unescape. `basedOn.id` goes as a query value, escaped, its source checked among the listed.
- **What `*_save` takes back:** the save writes a record whole and checks `rv` only when it is sent. So `rv` and an `Image` stay though `*_info` does not name them.

### `catalog_create`, `document_create`, `catalog_save`, `document_save`

- **Create: the instance the screen starts from with the fields laid over it** (`DataResult.With`). `Id` or `rv` in the record is refused: the merge would rewrite that record. `operation` and `basedOn` are the url of a new document (`?Op=`, `?BasedOn=&Base=`), so the builder refuses what is not offered; the source is resolved among the listed, a hidden one reads as absent. `document_info` names under `basedOn` what can be born. With `basedOn` the record is optional.
- **Save: the record back, whole,** separate from create by schema and risk. **No overlay:** a key left out would mean "keep", and the whole question of a partial row set with it.
- **Save refuses, as a list, when a key would be erased:** `Id`, `rv`, every `IsFieldUpdated` column, `Tags`, every row set, every `IsRowFieldUpdated` column and every inner collection of a row with an `Id`. A row with no `Id` is new. The builder has no such rule: it was written for a browser that sends the model entire.
- **Save loads first:** the merge inserts an id it does not find, so a record gone meanwhile would come back as new.
- **`required`, by both,** refused as a list, over the instance on a create. The builder trusts the browser. A `when` is not checked: its test is an expression for the browser.
- **Rows are numbered by the tools** (`RowNo` by position in each row set).

### `document_post`, `document_unpost`, `document_void`

- **A screen's button by id (`DocumentActionTool`), one tool each:** a client asks permission per tool. A load first: the frame reports a missing document as a posted one, a void of nothing passes in silence. The first two answer the record with its new rv.

### `report_info`, `report_query`

`report_query(report, groupBy, filter, sort, desc, take, skip, choose)` (`Mcp/ReportTools.cs`) — a listed report of any type.

- **The boundary is what `report_info` returned.** A name outside it is refused with the list — every name, also `sort` (a group or a number of the row).
- **The screen's own road:** `BaseReportBuilder.Create` by the report's `type`, the gate on the report's address, so the number cannot differ from the page.
- **A required filter is the batch's refusal** (`required`, `BaseReportBuilder.FilterStartSql`): `report_info` marks it, `report_query` without it gets the page's `UI:` message. A report's `initialValues` start a filter only on open (no `Run`); `report_query` is a run and gets none.
- **A type's meaning to the model is on its builder** (`Reading`, `Measures`, `RowNumbers`, `RowDetails`, `RowGroups`, `RowGroup`), abstract where a new type must answer: `Mcp/` never asks the type.
- **Flat:** the leaves of the screen's tree and its root; subtotals are another `groupBy`. `total` is the number of rows; the sums are `summary`, over all rows. Page and sort are the tool's, over the finished result.
- **`url` is this very call on the screen:** the browser's query plus `Run=true`. Only the names the report reads get on the address. The host is `Application:PublicUrl`, not `Mcp:PublicUrl`: the two may stand apart; absent — a refusal naming the key.
- **Every row counts,** also of a document this user cannot open: hiding it would break the balance. An `Operation` carries `document` only when that document is reached. A static list of a report's writers was rejected: the Clr provider enumerates nothing at runtime.
- **A breakdown by date is a group** (`Date.Month`), no granularity argument. Its value is `{Id, Name}` — the bucket's first day, its label; rows without a sort order by the day. Why, the window, the dense rows: skill `concepts/report`, «Період»; the query: `TurnoverReportBuilder`.
- **What else the screen picks is the builder's `Choices`** (`ReportChoice`: name, values, default) — a pivot's measure and cell. `report_info` lists them, `report_query` takes `choose` by name, the url carries them, `expect report` passes them on; the page's radios read the same list. Why a pick: skill `concepts/report`, «Ключ у колонках — `pivot`».
- **Not built:** a filter by a set of values — first in the report.
