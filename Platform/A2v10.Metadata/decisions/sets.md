# Sets and registries

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## States: a kind for the set, a type for the column

A closed set of codes at `/state/<name>`, each value carrying a colour and a role in the lifecycle; a column pointing at one is `ColumnType.State`. Not built: transitions, and a screen over the set.

- **What separates it from `enum` is the transitions, not the colour:** once they exist, a picker offering every value is a lie. The kind also buys a json schema whose text teaches the concept.
- **The kind says what the rows are, the column type what the reference has.** The load checks the two agree, by one table — the kind a type requires and the address to suggest — that `enum` and `account` are asked by too.
- **No `TableTrait.Stateful`:** a column of that type is the whole answer.
- **The colour is checked at load against `Palette.Colors`,** the list that matches the CSS (`PaletteTests`), so an accepted name always renders. The list is the layer's own, not the XAML enum `TagLabelStyle`: a declaration has readers that are not XAML.
- **The 'All' row is white, and a state with no colour is not.** The filter draws 'All' with the same picker, and no colour draws as nothing at all, which reads as a control that failed. A declared state with no colour draws as a plain label. 'All' is a row of the set like the others (`SetRows`), so it is in the hash.
- **A value's role is a closed set of four, and the cardinalities are the design.** `Initial`, `InProgress`, `Success`, `Failure`: exactly one `Initial`, exactly one `Success`, any number of the others, counted over the living values. Success is measured, so it is single and conversion falls out of the set; failure is classified, so it is plural. Price: a lifecycle with two good endings tells them apart by another field.
- **The column is `Role`.** Not `StateType` (says nothing), `Kind` (taken), `Phase` (breaks on the endings), not one-letter codes (a second dictionary between the file, the database and the predicate). `InProgress` and not `Processing`: "something is processing this record".
- **The role answers what a flag would have.** Terminal is `Success`/`Failure`; "open" is `Initial`/`InProgress`, never a `Closed` column — a second `Done`. The starting value is the set's: an `initials` entry or `fixed` on a state column is refused at load.
- **What is written in the file is what is stored.** `role` is spelled as the member of `StateRole` — it lands in the column and in a generated `exists`; `color` in lower case — it lands in a CSS class. `columnType`, `trait`, `postDirection` die at deserialization and are camelCase like the keys.
- **The model of a set is composed:** `/state/order` gives `OrderState`. The candidates arrive as an array in the ROOT of the page, where `Orders` is already the records — one name for two arrays, two types and one key space, all silent. A set of states is always named after something with a screen; an enum is named after a concept (`vatrate`).
- **The SQL schema is `state`, written into `ToSqlSchema`** rather than left to its fall-through, which means "this string is already a SQL schema name".
- **Two filters on one column.** `State` compares the code on this table; `StateRole` asks the SET (`exists`), hence `FilterKind.Role`. Its candidates are four members of a platform enum, written out with their `All`. Named after the column (`{Column}Role`). Not given: "open" — two roles, so a multi-select or a two-valued entry of its own, wherever it is asked. Deferred until a screen asks.
- **The default panel shows the states only;** a declared form names `{Column}Role`. The CollectionView and the index SQL carry both.
- **The initial state is resolved where the SQL is written, never in the bake:** the code is the far half. `MetadataExtensions.AllInitials` is one answer for the defaults recordset and the map; the document's operation is there too.
- **The column stays nullable.** NOT NULL needs a default, and the only one is the set's `Initial` — a value from another endpoint's DATA, which no `create table` can follow once it changes. An insert past the platform leaves null, as for any reference.
- **A transition is a verb the platform declares,** not a procedure an application names. One table may carry two state columns exactly when the verb names its column.

## Rows declared with the table: one mechanism, four grammars

A set's `values`, the `autonums` of `/autonum`, a chart's `seed` file and the operation codes the deploy walk collects are rows the file declares with the table. `TableMetadata.Rows` — the key and the columns the row names, as text (`SeedRow`) — filled by the load (`Meta/Rows/RegistryRows`), read by the hash and by one merge.

- **The grammar stays per registry, the result does not.** `SetRows`, `AutonumRows`, `AccountRows`, `OperationRows`: the typed form the file writes, its own checks, and the normalization into rows. `Values` and `Autonums` keep the typed form for readers that ask what a value IS; `Rows` is what is written.
- **A cell is read once for every grammar** (`RowCells`). A row names any column of the author's `fields`: a column of the table, written by the file, without `sqlAs`, holding a scalar the column's literal accepts; a `color` cell is in the palette whatever table it is on. A set's value and a numbering collect the keys their record does not declare (`[JsonExtensionData] Cells`), so a key that is no column fails the load instead of being dropped by the parser.
- **What a set's author declared rides with every reference** (`TableMetadata.RefColumns`): a set has no screen, so it is `row.VatRate.Rate` or nowhere. One list for the SQL (`SqlBuilder.RefFields`) and the type (`ScriptBuilder.RefTsProperties`). Not a set's references: the map would send a key where the type promised an element. An inherit source already carried is not added again (`InheritSources`).
- **The arms of the merge are read off the BASELINE, never off the kind.** A new registry buys a grammar file and no arm.
  - A row of the file writes every column the deploy may write (not a stamp, `rv`, `sqlAs`): the baseline's as named or their empty, `IsSystem` as 1, the author's only where named (a `$`-bit per column).
  - A row that left the file: `Void = 1` where the baseline has `Void`; `IsSystem = 0, Void = 1` where it has `IsSystem` too — kept for the postings holding it; nothing where it has neither. With `IsSystem`, only rows holding 1 are touched: 0 is the user's.
  - Emitted for an empty file too: emptying it is the last arm for every row.
- **Decided at load, once, in the normalizer:** the `All` row of a set, the default name `@[{Model}.{Id}]`, the position becoming `Order`, a key fitting the key column.
