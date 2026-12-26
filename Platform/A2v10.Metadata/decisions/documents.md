# Documents: number, basis, paper, files

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Print forms: paper under one act

`printForms` is a flat list on the endpoint's declaration: path to a file in a foreign format plus a title. The platform reads exactly one section of that file, `Model`, and hands the rest to a report engine.

- **Per endpoint, never inherited from `storage`:** a blank is paper under an ACT, and two operations over one table print different papers. Not named in `MergeDeclaration`, as `post` is not.
- **No trait:** a trait lives on the SHAPE, shared by several operations. A non-empty `printForms` is the whole answer.
- **One command; the screen is a parameter.** `Print` sits on both toolbars; `CommandScope` tells the builder whether to hand it the record or the selected row. Not two entries in `EntityCommandType`, and not a lookup of the current action.
- **Depth is `RefId` + chained Maps, not dotted names:** a dotted property carries exactly ONE type name and the loader refuses a third segment (`FieldInfo`, `DataModelReader.ProcessComplexMetadata`). A `RefId` inside a Map row makes the next placeholder and the next Map fills it. Order-free (`RefMapper`); a null reference yields an empty object.
- **One map per TABLE, over the union of every path onto it.** Every written path is walked first, each reading the ids its own parent selects, and only then grouped by table. Emitting a table when first reached dropped the later path silently; driving the walk by the merged maps never ended on a path back into a mapped table (`Agent.Store.Agent`).
- **Every column of every predicate is qualified.** A container's predicate is reused inside the subquery below it, and an unqualified name binds to the innermost scope that HAS the column: a silent wrong answer. Hence an alias per recordset, a map's alias fixed to its table.
- **A collection is addressable under both names:** the `details` key is every row, the composed name of a kind (`ServiceRows`) that kind alone. The one place composed names are allowed (`TableMetadata.ComposedRowSetHint`): the layout binds a `Range` to an ARRAY.
- **`Id` is implicit, everything else is written** — `RowNo` too: the paper wants it, the machine does not.
- **`?Form=` names a declared blank, and is required.** Never a path from the client. No first-blank default: a plausible wrong document.
- **The declared path carries no extension.** Which file it is, `PrintRequest.BlankOf` probes; the format is the first byte's: a workbook in JSON, a page in XAML. `Model` is the same JSON in both — a top-level key, or `<Page.Model>` on the root — so `PrintModel`'s parser knows no formats.
- **The layout is NEVER parsed:** a cell reads fields inside JS, so no reading of it could answer what to fetch. Price: a cell reading what `Model` does not carry renders empty and says nothing.
- **Not baked into the declaration:** a typo in a blank would take down the document's index and card. The viewer's host page loads only `Id`; the blank is read once, by the report handler.
- **A PDF layout failure is passed through as it is.** QuestPDF's `DocumentLayoutException` names no place and has many causes; a diagnosis would name an innocent one with confident numbers.

## Autonums: a column and a key, never a trait

A document's number is an ordinary field the user may correct; the platform fills it on insert when empty. Which numbering — `autonum` on the declaration; its pattern and period are declared once, at `/autonum`.

- **No trait.** A column of `ColumnType.Autonum` is the whole answer to "is this numbered". The author names it, the platform finds it BY TYPE; two in one table throw.
- **The check runs one way only.** `autonum` with no such column — throw; a column with no `autonum` is numbered by hand.
- **Issued when the record first has the counter's whole key, and only if empty.** Without a `Company` column that is the insert; with one, the save where the company goes from empty to filled (`deleted` vs `inserted` in the merge's output): a draft without a company would draw from the no-company counter. An event, not emptiness: a document whose company is set is never numbered by an edit. No unique index: operations over one storage may sit on different autonums.
- **The save is one transaction; the number is issued last inside it.** `begin tran` → header → details → tags → number → `commit` → the select. The counter's lock is held for one `update`. A rollback returns the number; gaps from deletes are not fought. The row-version check reads the record `with (updlock)` in the same transaction: the second of two saves is refused.
- **The pointer is enum-shaped, not storage-shaped.** `"autonum": "waybill"` resolves to a VALUE inside `/autonum`, checked at load as `CheckLiteralInitials` does. The key layers: an operation may number from its own.
- **The key in that file is `autonums`.** Not `values` (the record is id, name, pattern, period), `series` (batch accounting's), `sequences` (`SQ_<table>` is one), `numerator` (a Russism).
- **The counter is split by the company, with no key for it.** `{p}` is only how the number reads. The counters carry the company as `ColumnType.PlatformId`, no FK, so one application keeps its companies in one catalog, checked at deploy (`CheckOneCompanyCatalog`). `{p}` is refused at load unless the endpoint's table has a `Company` column and its catalog one `Prefix` column (`CheckPrefix`, per endpoint).
- **The pattern is in the file; only the counter is data.** `{p}` is read from the company row at issue time and substituted last. A human-edited pattern arrives with the screen that edits it.
- **No `void` on an entry:** nobody picks an autonum at run time. A key deleted from the file keeps its row: the counter must not restart.
- **The screen over the counters is not built.** It would exist only for the current counter per period.
- **Schema, table and model default** (`SetDefaults`); written, they win. Rows land in the document schema. In `CheckShapeSource`, `storage` and `surface` are refused here, `table` is optional.

## Birth on basis: the source offers, the url names the source, the load reads variables

A document created from another: the menu 'create on basis' on the source, and a new record filled from it. Norm: skill `metadata.md` → `BasedOn`, «`basedOn`»; design and rejected: a2v10-md-skill `concepts/basedon`.

- **`ColumnType.BasedOn` is a reference whose target must be a document** (`TargetOf`): the type picks the kind of target, not a table. In a header it is set by birth alone, so the card draws a link (`ControlsXaml.DocumentHyperlink`); in a row it is picked — an allocation. Not `Document`: that is a journal's provenance.
- **Declared on the SOURCE, in the document's own file** (`DeclarationMetadata.BasedOn`): the command is read off the file of the screen it shows on. Not in an operation file: the menu is built once per screen, before the row is known. The order is the menu's; a target is offered once. `operation` is written exactly when the target lists operations.
- **Phase 4 checks only in the direction the file points** (`ResolveBasedOnAsync`): the target is a document, its operation, the pair, what is copied (`BasedOnMapping.CheckDocument`, `.Rows`). The field the basis lands in is found by the target at birth: the two documents usually point at each other, mid-load in one walk.
- **The url names the source: `new?BasedOn=<id>&Base=<path>`.** Ids are per table, so one number does not say where to read. PascalCase keys (`Constants.FieldNames`), as `Op`.
- **The copy is one law asked twice** (`BasedOnMapping.SourceOf`): at the source's load, which refuses, and at birth, which writes. Author columns on both sides (`Columns`, never baseline); the number, the operation and the row kind are issued, not copied; `document` holds the deviations; the rest by name and domain, a name meeting another domain passed over. Rows from the source's collection of the same name into the target's kinds named in `each`.
- **Rows inside a row are not copied, and a pair that would lose them is refused** (`BasedOnMapping.Rows`): both sides hold a collection of one name inside the copied rows. The card would open without them and nothing on it would say so. Held by one side alone, there is nothing to lose.
- **Birth fills table variables of the TARGET's shape, then the stored load reads them** (`LoadRows`; `Stored` is the tables and `@Id`). Nothing past the fill knows the record is new. The map reads the variables and not the source: an inherited reference (`VatRate` from `Item`) exists only there. One variable per table of the document; a collection not copied stays empty.
- **The record's key is the base's Empty** (`AppPlatformId.Empty`: `0`, the zero guid): non-null, so the rows hang under it (`ParentId`); empty, so the client and the save take it for new. The rows' keys are null.
- **Initial values are NOT written by the fill;** the column is left null and `$Defaults` fills it: A2v10.Data applies defaults to an object with an empty key, into empty fields. Written by the fill, `today` bypassed `!!Utc` and took yesterday's date after midnight. Order: source, inherit (into empty fields), defaults.
- **Not built:** the menu grouped by category (a static `DropDownMenu` has no headers, `DropDownMegaMenu` groups only over `ItemsSource`); the journal of execution; the rest of the source instead of its rows.

## Attachments: a trait, and a system endpoint under base

`"traits": ["attachments"]` gives a record its files: rows of `a2blob.BlobLinks` under `base` = the address of its table and `LinkId` = its id ([design/blobs.md](../../../design/blobs.md)). Open: [ISSUES 3.21](../ISSUES.md).

- **Classic, as-is, through the synthesized model.json.** `/attachment` is a system endpoint (`AttachmentEndpointMetadata`, recognised by schema as `tag` is) whose type says what its model.json would: `RequireBase => true`, one door `Upload` with no model. So `BlobService.UploadLinkAsync`, `BaseAccess` and the token are the classic ones. A folder `attachment/` with a model.json shadows it.
- **`base` is the table's address** (`TableMetadata.Path`), never the endpoint's: every address over one table shows the same files. A base that names no endpoint fails in the reader.
- **The builder serves two things** (`AttachmentEndpointBuilder`): `index` — `Owner {Id, Base}`, the links with `[Blob!TRBlob!RefId]` and the blob map, by base + owner; `delete` — by link + base + owner, never by the link alone. The dialog and the template are code (`XamlAttachmentsBuilder`, `AttachmentsTemplateBuilder`).
- **The right is the base's**, with `useGrants`: `View` on the list, `Edit` on a delete — an attachment is a part of the record. The base comes from the client, so the gate takes it as a parameter (`Gate.SqlAt`), never as text.
- **The button is on the document page's bar** (`EntityCommandType.Attachments`, before Reload): `Dialog Show` on `AttachmentEndpointMetadata.IndexUrl(Table.Path)`, the record as the argument, `SaveRequired` — a new record has no owner yet.
