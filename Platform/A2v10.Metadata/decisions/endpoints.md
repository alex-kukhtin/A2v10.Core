# Endpoints and their screens

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Declarations: rules by kind, layered by "mine wins"

One `metadata.json`, deserialized twice: `TableMetadata` (the shape), `DeclarationMetadata` (what this endpoint declares about it). A key sits in both only when it answers two questions; today one does: `table` ("was it written" / "what is it").

- **A rule is keyed by KIND, not by field.** `required` = names, `visible` = field→expression, `inherit` = field→source; each kind carries its own shape, a new kind widens nothing shared. Field→bag-of-rules failed twice: a bag has a level where `applyIf` guards nothing.
- **A property is not a rule: `properties` beside `fields` and `rules`** — a member whose value is JS, Vue's computed: `{ get }` or `{ get, set }`. Norm: skill `rules.md` → `properties`.
  - The key is a field (the property stands over its column; the save sends what `get` returns) or a `$` name (no column, never sent; only there is `type` written).
  - Not a rule because the AUTHOR names it, where `visible` is named by the platform.
  - A collection's own scope is `details.<C>.array.properties` (and `kinds.<K>.array`): `$` names only, `type` a domain or `any`, a getter only. A node, not a key, so the array has the vocabulary of every scope. Refused on the root and in an operation file.
  - Layered by key on both axes (`RuleMetadata.ByKey`). Declared on a document over a storage freely: it is not storage. Refused in an operation file: one type serves every operation, so it would be a test of `Operation` nobody generates.
  - In the form a getter without a setter is shown, not edited (`MemberDescriptor.IsShownOnly`, with `sqlAs`); a `$` name is a member of the edit form only (`MemberKind.Property`).
- **Layering is one sentence — mine wins — and one implementation** (`RuleMetadata.Merge`: storage under operation, collection under row kind). **Lists union:** a requirement that does not hold for all is written in the wrong layer; overriding failed silently, unioning fails loudly, as a visible validator. **Maps override by key:** two kinds computing `Sum` alike and a third differently = one formula plus one override.
- **`vat` is one map, role → path; the path carries the scope.** `[$root.<Model>.]Field[.Field]`; the roles are a table (`VatRoles`: input/output, domain, required). A layer replaces the map whole — by key a kind could not drop `Qty`/`Price`. Outputs are the row's own fields. The far name is checked in phase 4 (`CheckVatHops`): it must be in the target's `RefColumns`. Generated in both edit templates (`Script/RuleScript.cs`): one function per row set, one `.change` per path, inherit first; the form disables `Vat` outside `Manual` (`WrittenByRule`). Design and refused: a2v10-md-skill, concepts/vat.
- **The bake rebuilds, never fills.** A node it walks may belong to another, already published endpoint (an operation gets the storage's by reference). Every level returns a new record (`with`).
- **`storage` is a second address over one table, and not only for operations:** one `TableMetadata` instance, no deploy of its own, the declaration layered on top, screens under its own URL. An operation adds a code in the rows. Without `fixed` it is a second WINDOW on the same rows. A reference may target the second address: same foreign key, a different picker. Sets stay out — no screen.
- **`fixed` says which SUBSET an address is about, in one key with two derivations.** `"fixed": { "IsCustomer": true }`: the WHERE of the index and of the fetch (`SqlBuilder.FixedPredicate`), and a literal initial of a new record, folded into `Initials` by the bake (every reader of initials reads that, not `InitialValues`) — without it a new record vanishes from the address on save.
  - The card is not filtered: a foreign id in the URL opens. A document's card is, by its operations ([access.md](access.md), Gate): an operation is what a record IS, a fixed field is not.
  - The value is spelled by the COLUMN. A field cannot be both fixed and given an initial. The form is untouched: unticking the field moves the record out of the set, which is data.
  - Not named `where`: that explains the predicate and not the initial.
- **Driven from the shape, so the result is total:** every collection gets a node, every row set an entry, mentioned in the file or not. No `if (declared == null)` in the generators.

## System endpoints: behaviour is a type, not a kind

Addresses served by the platform itself: no `metadata.json`, no declaration, no generated forms. `/tag/settings`, `/operation` (registry of operation codes, one `browse`), `/user`, `/attachment`, `/_profile`, the `admin` namespace.

- **A subtype of `EndpointMetadata`, turned into a builder at one seam,** `ModelBuilderFactory.BuildAsync` — the only place knowing the kinds; everything above holds one `IModelBuilder`.
- **The builder contract refuses by default; only `Path` is required.** Every action on `IModelBuilder` throws `'{action}' is not supported for '{path}'`. A default interface member and not an abstract base: it is not reachable through the class, so a concrete builder's surface does not claim what it cannot do.
- **An endpoint has a type and no kind.** `TableKind` is the TABLE's: which baseline it carries and what is done with its rows. The endpoint is recognised by its type before the folder is asked; the folder's kind is `ToTableKind` (null for `tag`, `operation`, `report`); an unknown folder is refused by name at the load.
- **The container carries a shape only when it is pointed at.** Every document's `operation` column resolves to the registry, so it has one; the tag dialog carries only its address. Hence `IRefTarget` (`Storage`, `Path`), all that readers of `RefTable` ask for. A report does not implement it.
- **A code-declared table ≠ a system endpoint.** `TagsTable()` and `OperationsTable()` are tables the deploy and the builders read; system means the ENDPOINT is described nowhere.
- **The operation registry stays out of the generated pipeline.** `ColumnType.Operation` is both the identity of an operation and a reference to one, `IsRef` says yes to both; the generated index threw on its own key.
- **Asking one for a shape fails in one place, loudly:** `GetNormalEndpointAsync` throws "is not a data endpoint", `ShapeOf` throws on an unknown type.
- **The address obeys the grammar:** two segments (`ParsePath` takes no more), the second a noun, because `edit` names an action everywhere else. Identity rides in the query (`?Base=/catalog/agent`): a single segment cannot address an entity in a two-segment namespace.
- **`admin` is a namespace of screens, and the right is the namespace's.** A screen is a subtype of `AdminEndpointMetadata` chosen by name in its `Create`. "Only an admin" is checked once, in `BuildAsync`, before any admin builder exists (`AdminGate`). From `UserRoles`, not the claim, which lags the stamp by up to five minutes — these screens are where roles are given. No `grants`.
- **The users screen does not write the account, it asks Identity** (`IAppUserAdmin` from DI: create, password, block, delete); this assembly holds no Identity reference. It writes the card's columns and `UserRoles`. Refused: block, delete or dropping `Admin` on yourself — the last admin would leave nothing but SQL. Invitation waits for a stand with mail: the default `NullMailService` drops the letter silently.
- **The boundary on the card is one recordset and one TVP, a merge per dimension.** `Boundary` rows of every dimension of app.json `boundary`, keyed by the dimension's Path (unique by AppJson; a Model may repeat across aliases). `a2security.[UserBoundary.TableType]` comes from the deploy: its `Id` is `platformid`. The value table, `{catalog schema}.[{Model}$Boundary] (UserId, {Model})`, is written by `CreateBoundaryScript`, not as a `TableMetadata`; the script joins the hash. Nothing ticked is the whole network: a mode switch would be a second truth beside the rows.
- **`/_profile` is the user's own page, at the address the shell already opens** (`ProfilePageEndpointMetadata`, `_internalEndpoints`; `MainController.HasProfile` is true on a metadata application; an authored `_profile/model.json` wins). No gate: every query is keyed by `@UserId` (`SqlBuilderProfile`).
  - The account's part — name, locale, theme — is written by Identity (`IAppUserProfile`, also called by `SetPreferencesHandler`) and refreshes the sign-in, so the page reloads the shell. A locale or theme is accepted only if offered (`ProfileTemplateBuilder.Locales`/`Themes`). `a2security.ViewUsers` must carry `Theme`, or it is lost at the next sign-in.
  - The slots — `profile/metadata.json`, kind `profile`, table `usr.Profile`, key `Id` = the user (`ColumnType.User`) — are left-joined and merged by TVP and `SentValue`; editors are the card's (`XamlBuilder.SlotEditors`). `model` is fixed like `table`, since `User` sits beside it. `ModelBuilderFactory` refuses `/profile/...`, which would open anyone's row.
  - One section is edited at a time: Cancel reloads the model.
- **The text this package generates is its own, in `Localization/metadata.{lang}.txt`,** put beside `default.{lang}.txt` by `A2v10.Metadata.targets` (`wwwroot/localization`). A host by `ProjectReference` imports no `.targets` and copies by its own step (`A2v10.Core.Web.Site.csproj` → `CopyMetadataLocalization`, the stand's `WebApp.csproj` → `StandLoc`). Not appended to `default.*.txt`: `A2v10.Web.Assets` overwrites those on every build.
  - Ours: every literal key, `UI:` errors included, and every key composed from a set the platform fixes — `StateRole`, `AccountType`, `NormalBalance`, the platform's columns (`Parent`, `Folder`, `InOut`, `Acc`, `CorrAcc`, `SplitBy`), `Operation` and `Account`/`Accounts` with `.All`, `.Browse`. The application's: a key composed from its names (`@[{Model}.Browse]`, `@[Operation.<code>]`, `@[Error.{Collection}.Duplicate.{Field}]`).
  - No key repeats one of `default.*.txt`: the folder is read in no defined order. An application overrides ours: its `_localization` is read later (`WebLocalizerDictionary`, last write wins).
  - Held by `Tests/TestsMetadata/LocalizationTests`: the seven files have one key set and none of default's; every literal key and every value of the three enums is in `metadata.uk.txt` or `default.uk.txt`.

## Forms: whole or nothing

A form is per **endpoint**, not per shape — an operation and its storage are one table and two screens. So `forms` lives in `DeclarationMetadata`.

- **A declared form replaces the default entirely.** A partial override adds "instead of, or on top of?" at every node, which the file cannot answer. A declared form must be readable without `DefaultFormBuilder` in your head.
- **Across endpoints it layers by form key; the value is all-or-nothing.** An operation declaring its own `edit` still shows the storage's `index`.
- **Declared and default take the same walk,** eagerly, in phase 3 of the load — after the link, before the checks and the publication (`DatabaseMetadataProvider.LoadAndCheckAsync`): a form reads what a reference brings, and a wrong form fails the load.
- **Price: the default must be obtainable as text** — [ISSUES 3.6](../ISSUES.md).
- **A tab strip's state belongs to the strip:** `$$Tab{the first tab's row set}`, written by the bake onto the node (`FormElement.TabState`), read by the XAML and the template; one state property per strip. So the default form puts every row set of the record under ONE strip, kinds and collections alike: mutually exclusive views of what is inside this record. Refused: two tabs on one value, a strip with no tabs, a tab with neither or both of `scope` and `name`, anything but a tab inside a strip.
- **A tab with `name` instead of `scope` is a page of the record:** content laid out as a group (`fields`, `elements`, `axis`, `labelAt`), caption `@[name]`, value the name (`FormElement.TabValue`). No badge, no add-row. Told apart by the WRITTEN key, and each form's keys are refused off it (`ContentKeys`): `name` off a tab, `kind` without `scope`. Not `title`: it gives the caption and leaves the switch value to the position.
- **A node refuses a key nothing reads** (`FormElement.CheckElement`): otherwise it renders empty without a trace. The table of what each kind reads is a second reading of `XamlBuilder.ElementToControl`; a kind absent from it is not described yet and refuses nothing. List-valued keys only: `axis` and `labelAt` default to their first member and cannot be told from absent.
- **A group lays out members and groups alike:** `fields` first, then `elements`; two keys cannot interleave, so the order is fixed in the builder.

## Commands: a derived set, plus what the endpoint declares

The form carries **references only**; definitions live on the endpoint, as `post` does.

- **One namespace per endpoint.** Platform entries derive from the kind, `traits`, `post`, `printForms`, `basedOn`; author entries are declared. A collision is an error: an overridable `delete` would stop meaning anything to who reads the form.
- **The standard bar is the template's, not the form's** (`XamlBuilder.StandardToolbar`); no form hides a command. Whether a command exists is the endpoint's fact; a hidden button would leave it true everywhere else. Not declarable yet (ISSUES 3.7).
- **The form's `toolbar` slot adds, in one place:** between the entity's commands and the chrome tail (`$sep, Reload [, aligner, Search]`), behind its own separator. One bar token, `$sep`. A standard name in the slot is a second, visible button, not an error.
- **A double click on an index row runs the bar's `Edit`** (`XamlBuilder.RowOpenCommand`); browse keeps `Select`. `Show` takes it when built, only where the endpoint declares `show` — by declaration, not by kind.
- **A `Toolbar` node in `body` is a second bar** of the author's own commands. The edit dialog has no bar: a `toolbar` slot on it fails the load.
- **No ambient hatches.** An author command composes declared verbs: navigation or a dialog onto an endpoint that must exist, or a verb the endpoint declares (`post`, `fill`). A new kind of action is a verb the platform declares once; a generic "author command" naming a procedure was built and withdrawn.

## Members: a form node shows members, not columns

`fields` is a list of names; a name resolves to a `MemberDescriptor` — a column, or something a trait contributes (`Tags`: rows in their own table, an array in the model).

- **Not a `ColumnType.Tags` on a fabricated column:** `ColumnType` feeds `SqlDataType()` for DDL, and tags are not stored on the table.
- **The candidate list is built per form, not by a predicate** (`DeclarationBake.BuildForms`): `index`/`browse` get index columns, `edit` gets edit columns plus `Tags`. A predicate on `TableColumn` cannot express a non-column member.
- **In the index grid tags are a second line inside `Name`,** not a member: a trait changing how a column draws is another act.
- **`Tags` is two entries with two controls.** Member: the record's own, `{Model}.Tags`, editable. Filter: `Parent.Filter.Tags`, candidates from the root recordset. Why `Filters` is its own property.

## Filters: a namespace on the shape, referenced by the form

Never a field list: three of four kinds have no column (`Fragment`, `Period`, `Tags`). Filters are their own namespace, derived; a form carries references into it.

- **The kind is how a filter lands in the WHERE, not what draws it.** Control and `DataType` follow from it. Anything that is not equality on a column of the table is a new kind, once.
- **Three consumers that do not see each other:** the index SQL, the CollectionView's `FilterDescription`, the taskpad panel. Only the panel goes through a form: a form can hide a filter, never invent one.
- **Derived from `TableMetadata` and the endpoint's declaration together** (`Filters(table, declaration)`): the operation column is a selector over every operation at the storage, a choice among the document's own where it lists `operations`, absent where the address IS the one operation.
- **SQL cannot follow a form:** one index procedure serves `index`, `indexpartial` and `browse`, and the last has its own form.
- **A column's filter may not be named as a key the index reads** (`Constants.QueryNames.All`, the reader's own constants; refused at the bake by `DeclarationBake.CheckFilterNames`, ignoring case). Filters ride in one flat query beside `Order`, `Dir`, `Offset`…; a ref column `Order` read the sort key and every reload came back empty. Escaping on the wire was weighed: the client drops `$`/`_` keys (`makeQueryString`), another prefix changes three places.
- **No collision check between platform names and column names inside the namespace.** Guarding two names of ten read as an invariant and was not one. A ref column `Period` gives two controls on one property, visible on the first page load.
- **The SQL parameter space is split instead of checked.** A parameter named after an author's column — a filter, a role, a picker's owner, a report filter — is `@$<name>` (`SqlExtensions.ColumnParam`); the platform's own (`@Order`, `@From`, `@Offset`, `@Fragment`, `@Tags`, …) stay bare.

## Two files in one folder: data from the shape, screen from model.json

`metadata.json` owns the data: SQL, deploy, commands. `model.json` owns the screen: `view`, `template`, roles, permissions, popups. The unit is the ACTION: `index` on a procedure and `edit` on the layer, both over the one table.

- **The switch is a value of `model`:** `""` (no model), a name (procedures), `$sql:key` (a text), `$meta` (the layer). It inherits as `model` always has: `$meta` on the root and a name on one action ejects that action, and the reverse. A root `$meta` with no actions is legitimate — there for roles, permissions or popups.
- **The endpoint's identity is the folder, and the file never repeats it:** `platformUrl.LocalPath`, two segments; a `$meta` deeper is refused by `ParsePath`.
- **`view` and `template` are taken one by one:** written, the file; absent, generated.
- **Price.** A hand-written view binds by string and loses the load-time check: a renamed field renders empty. A hand-written template loses the RULES — required, computed, inherit, totals, tab state are compiled into the generated one, and a rule added later never reaches the copy.
- **`model.json` is the box's hatch, and visible as one.** Its `commands` name procedures freely; the metadata form cannot reference them, a hand-written view can.
- **A command the file writes is the file's; only one it does not write is the layer's.** `$meta` is inherited by actions and dialogs, not by commands: a written command runs its procedure on the classic road, with its rights (`ModelJsonCommand.Synthesized`). A written name the layer serves (`post`, `fill`, `<field>.unique` — `BaseModelBuilder.Serves`, through `IAppRuntimeBuilder.ServesCommand`) is refused when the file is read: the generated template calls `$invoke('post')`. Routing by a global list of names was refused: every system builder serves names of its own.
- **The default is obtained as text by `a2 meta materialize <endpoint> <action> view|template`** (`EndpointMaterializer`), one thing per call, by the runtime's own builders, types printed. It never overwrites a file a human owns; the `.d.ts` map is rewritten every time. `model.json` is not edited: the fragment comes back in the result. `browse template` is refused with the line to write: `browse` runs the index one. The form-JSON rung (`meta form`, ISSUES 3.6) is not built.
- **Eject-as-sources is not owed:** generating `model.json`/ts/vxaml pays only if the SQL is ejected too, as procedures, and the layer writes none.
- **Generated output is checked only where something reads it back.** Two readers, neither a stage of `a2 meta validate`:
  - `Tests/TestsMetadata/TsBeamTests` — every template and map of TestApp through `tsc` (TypeScript from `Tests/TestsMetadata/ts`, `npm ci` once; not installed is red, not skipped).
  - `XamlBeamTests` — every screen written as text, read by the platform's reader (`IXamlPartProvider.GetXamlPartText`), written again; the two texts must be one. A control therefore never writes its DERIVED state: `SelectorSimple` keeps the `?inherit=` it moved into `Data` local. A declared value that begins with `{` is written behind `{}` (`A2v10.System.Xaml` ≥ 10.1.8058).
