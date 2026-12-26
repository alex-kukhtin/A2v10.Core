# Deploy, schemas, checks

> Part of the decisions of the metadata layer; the map and the rules that hold everywhere — [../CLAUDE.md](../CLAUDE.md).

## Seed: what the database is told about itself

`a2meta.Tables` / `a2meta.Columns` are the deploy's own picture of the schema. The walk over every file (`AllElementsMetadata`) runs inside the deploy alone (`CheckDeployAsync` on the first request, `a2 meta deploy`); a question asked later, by a request, is answered by SQL from the seed.

- **A fact enters the seed only when SQL must answer it for the whole application at once.** Referrers and the part-of edge (`master_schema`/`master_table`/`master_column`) qualify; `kind`, `traits`, `model` do not.
- **The edge comes from the walk that builds the foreign keys** (`SqlDbGenerator.DeployTables`), so seed and DDL cannot disagree. Written only where a link column exists: the walk hands a master to the autonum counters too, and those have no link.
- **It answers "used" for hanging tables.** A details row has no `Void`; the record is at the end of the chain of masters, so `DbRemove` joins up to it (`TableReferrer.Level`, a row of `GetFkReferrers` per step): a row of a voided document stops holding what it points at.
- **The seed-blind class** ([../CLAUDE.md](../CLAUDE.md)): `$TagEntries` is in the seed so that turning the trait on deploys. Hashing the whole script was refused: three of its generators follow the file system's order, and a moved folder would redeploy.
- **The table types join the hash themselves** (`TableTypesFingerprint`): a type is positional and the seed holds no order — two fields swapped in the file put each value into the other's column, silently. The term is the type scripts, the list `CreateTableTypesScript` walks (`TypedTables`), ordered by table name.
- **The referrer set is a cache of the database, dropped with the file caches** (`ClearAll`); `_metadataDirty` is set in the same block, so the first `DbRemove` after a deploy reads it fresh. A stale set permits voiding a referenced row, and a soft delete trips no foreign key.
- **`SyncSchema` adds columns and nothing else** (`a2v10_metadata.sql`). A changed type or a dropped column does not reach an existing table: drop it by hand.
- **Read with a left join, never inner:** a missing `Tables` row must not DROP a referrer. `GetFkReferrers` aliases its columns to the property names of `TableReferrer`: the list loader matches ordinally, and a lower-case one arrives empty.

## JSON schemas: one original, copies by build

- **The original is `Platform/A2v10.App.Assets2026/Application/@schemas`.** An application's `@schemas` is build output, copied from the RESTORED PACKAGE (`CopyAssetsToProject`): an edit there is lost, and a copy one version behind is normal. The stand copies from this tree (`MainApp.csproj`); `sync-json-schemas.cmd` is the same copy without a build.
- **A schema that references another FILE by a relative `$ref` carries no `$id`:** the reference would resolve against it, onto the network. `$id` elsewhere does nothing. Definitions are referenced, never copied.
- **One spelling per enum, camelCase.** The loader is case-insensitive, so the schema is the only place a spelling is held.
- **Written in the draft-07 subset `JsonSchemaSet` reads.** A keyword outside it refuses the schema at load: skipped, it would be a silent drop. `oneOf` is refused — a value failing every branch is reported against all; branches are `if`/`then` on the key that tells them apart (`post`). Nothing beside `$ref`; `definitions`, not `$defs`. `JsonSchemaSetTests` loads every schema of the package.

## Validation: the endpoint assembled, never the file parsed

`EndpointValidator` builds everything the layer can produce for one endpoint and throws the text away; what it reports is what threw. The CLI leaf: [Tools/A2v10.Cli/CLAUDE.md](../../../Tools/A2v10.Cli/CLAUDE.md).

- **The unit is the ENDPOINT, never `metadata.json`:** a declaration layers over its `storage`, carries `seed`, points at `/autonum` and `/state/<name>`. Hence an address, not a path.
- **Stopping at the bake would declare healthy a page that throws on opening** — a legal declaration, a generated index over an ambiguity (`ColumnType.Operation`). So the stages are the artifacts.
- **Stages are chained by dependency and stopped at the first throw:** for a data endpoint `declaration → schema → screen → print → localization`. One error per run: the generators throw rather than accumulate, and teaching `Bake` to accumulate is a rewrite of the one walk every kind goes through.
- **The STAGE SET is a property of the endpoint's type, established by the load:** `declaration` first, the rest once the type is known. The dispatch is a second one beside `ModelBuilderFactory`'s, because every member of `IModelBuilder` is an action against data. A type nobody taught this tool brings no stages, which reads as "nothing was checked".
- **A report is checked by building its query and its page** (`BaseReportBuilder.Create`, `ReportPage.Create` — two, so a host without the view engine runs the query). A ledger report over a non-ledger surface is refused by the constructor; every declared filter, group and data column resolves against the surface. Built with NO parameters, the first open. Written to XAML for the localization check (`ScreenTexts`). No `print` stage.
- **`schema` is the one stage that reads the text.** One file is read by several types (`TableMetadata`, `DeclarationMetadata`, `ReportMetadata`), each drops the others' keys, so none can tell a typo — why `MissingMemberHandling = Error` was refused and the loader stays lenient. Checked: `metadata.json` and its operation files, each against the schema of the FOLDER's kind, never the one `$schema` names, from the application's `@schemas`. A schema missing or outside the subset is the tool failing, not a finding.
- **Nothing is parsed** — neither the generated SQL nor the author text spliced into it (`properties`, `visible`, filter expressions), which is verified by executing it. `ScriptDom` and `SET PARSEONLY` were weighed and refused.
- **There is no `sql` stage.** It needs public ports on `internal` builders, and "the generator did not throw" is weaker than running it. Consequence: the SAVE generator has no beam here; it is caught by the first save on a stand.
- **`print` is the only stage with no other beam:** a broken blank is seen by nobody until someone prints.
- **`localization` checks the one name the author writes by hand:** the dictionary is typed from what the author thinks the model is, the localizer compares ordinally, and a merged folder (`bankaccount`) gives `Bankaccount` where the head gives `BankAccount`. Refused is only `Model` or `CollectionName` spelled nowhere exactly and somewhere in another case. `model` required everywhere was refused: a line per endpoint for a defect of one consumer. The dictionary is the server's (`ILocalizer.Dictionary`, `AppLocale`), so the CLI registers `WebLocalizer`.
- **The screens are the BAKED FORMS, not a list of actions:** a set or a numbering has none, and the stage passes.
- **The base an Id is typed by is read from `app.json`, never from the database;** without it validate refuses to run — the TOOL failing, the only throw it lets out. The load takes a declared base with no round trip; a declaration disagreeing with the database is refused at the deploy (`DeployInputsAsync`).
- **`--database` is one more stage, not another mode, and is deferred:** every action of the endpoint loaded with `Id=0` through the ordinary path. A stale deploy fails the select, a bad expression fails the execution; `edit` with `Id=0` is where defaults, `initials`, `fixed`, an empty autonum and a state's `Initial` land at once. Not save or post: a check writes no data.

## Localization check: every key the application shows, one language

`LocalizationValidator` lists the keys the application shows that the dictionary of one language does not translate. The CLI leaf: `a2 localization validate <locale>`, [Tools/A2v10.Cli/CLAUDE.md](../../../Tools/A2v10.Cli/CLAUDE.md).

- **A key is missing when the localizer answers it with itself** — the answer the page gets, no second lookup rule.
- **Two sources, one regex over both.**
  - What the AUTHOR wrote: every file of the modules, whatever its extension (a menu is often seeded in SQL). Not read: `IsBuildOutput`, `SqlDbGenerator.ScriptsFolder`, folders `@…` (`@schemas` spell `@[Key]`), `node_modules`.
  - What the PLATFORM generates and no file holds: `ScreenTexts` — the texts the `screen` stage of validate builds; and the keys written into data, each listed by its generator: `TableMetadata.Rows`, `OperationLabel` of `DocumentOperations`, `PostStatements.MonikerKeys`, `BaseReportBuilder.DataKeys` (`NoDataKey` of every group, picked or not).
- **A data key has one spelling for both readers:** `MonikerKey` and `NoDataKey` compose the SQL and the key from one place, or the check approves a key the SQL no longer writes.
- **A key is a dotted name.** `@[Date:…]` and the head of a composed key (`@[OpShort.' + …`) are not keys. A key composed at run time in the author's SQL or TS is not seen, and `--help` says so.
- **Nothing is run, the database is not read.** `platformid` comes from `app.json` (`RequireDeclaredPlatformIdAsync`, shared with validate), not by `GetPlatformIdAsync`: a connection timeout reads as a hang.
- **The platform's dictionaries are files of the build** (`wwwroot/localization`). A key of each — `@Save` of `default.*`, `@Report.Run` of `metadata.*` — is asked first; its absence is the tool not running, not a finding.
- **A broken endpoint does not stop the check:** it goes to `unscanned` with its error.

## Test environment: a service of the test host

`Testing/TestEnvironment` — the database a run owns and the scenarios over it. Registered by `UseTestEnvironment()` (it brings `UseEndpointDataServices`), which only a test harness calls.

- **The test database is protected by its NAME, and the name has one owner.** The harness points the host's `Default` at `TestConnectionString(app's)`, which appends `_Test`; `CreateTestDatabaseAsync` refuses a name without it. A run against the application's data is not expressible.
- **Recreated at the start, never dropped:** after a failure the state is still there to open the application on.
- **`full.sql` runs through the deploy's executor**, `SqlDbGenerator.DeployDatabaseAsync`, as `a2 meta deploy --full`. The caller deploys the metadata after it: `deploydatabase.sql` inside `full.sql` may be older.
- **The host is built before the database exists,** so the database is created by a service of the host rather than in a configuration callback.
- **`ScenarioRunner` and `Door` are internal.** The scenario format is the contract (the skill's `tests.md`). Every step opens its own scope, as a request does.
- **`expect report` reads a report through `McpReport.RowsAsync`,** before its names, paging and link. The run's database is shared: rows count only when a filter or a group is a record of the scenario, otherwise the step is refused. Journal and ledger are not opened — their rows restate `post`.
- **The runner knows no platform convention; `EndpointDataService` does** (`DataAt`: index, load, create, save, post, unpost; one service for API, CLI and tests). A new record is `edit/new`, never `edit/0`: the client treats `/0` as new only in a dialog. The record is found by `!MainObject`.
- **The user and the module paths are the host's.** The harness registers `DefaultAdminUser` and gives absolute module paths; nothing resolves against the current directory.
