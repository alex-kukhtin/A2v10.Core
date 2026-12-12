# A2v10.Core

A .NET platform for enterprise web applications (author — Oleksandr Kukhtin); NuGet packages converging on `A2v10.Infrastructure`.

The core is an end-to-end **data-binding engine** (IDataModel: SQL ↔ C# ↔ reactive Vue), not the metadata layer. `_data/*` → `DataService` → `IDbContext.LoadModelAsync` builds a hierarchical IDataModel from a procedure's recordsets by naming conventions; `VueDataScripter` bakes it into a self-contained Vue component; Save posts it back via a TVP.

`Platform/A2v10.Metadata` — an **active** declarative ERP/scaffolding layer over that core, not a stub. From `TableMetadata` (Catalog/Document/Operation/Journal/Details) it either renders pages at runtime (SQL generated on the fly, same IDataModel pipe) or generates sources (model.json/vxaml/ts) and DDL.

---

> A durable artifact of **decisions**, not documentation. Intent lives here; `.cs` is its compile target. Decisions go here, under git — not into memory (`~/.claude`).

## Primary goal: an LLM-aware platform

LLM-aware through **small, relative add-ons**: a simple decision fork, real applications built fast and cheap. Not "add AI" — **trust is structural**, a property of the loop rather than of the model: drift visible and cheap to catch ⇒ safe in real code.

1. **A tight, authoritative feedback loop.** Validate + instantiate + result-JSON in ~1-2ms. **Loop first, facade second** — without a ground-truth beam an LLM-aware DSL is a DSL the model drifts across beautifully.
2. **High decision density at the surface.** The platform absorbs boilerplate decisions; only the domain "what" is left on top.
3. **Frozen judgment inside the platform.** A good cut baked in; an LLM working inside inherits it free.

### The axis: bounded vs ambient (NOT declarative vs imperative)

The danger is **ambient authority** — code reaching for what is not in its signature (DB, file, globals, clock, network). Imperative code is fine in any amount **inside a box**: typed in/out, zero ambient authority, body unread, verified at the seams. The author's imperative code already sits behind such interfaces, so the expensive part is done. Extending: a new capability arrives as a box with declared ports, never as an ambient hatch.

### Where the risk remains

Boxes are safe by construction; only **composition** can lie — a wrong graph of correct boxes, which is where the human sits. So the beam (#1) verifies the **assembled result at the assembly seam**, not individual boxes.

## Working method

Little code, many decisions — the reverse of typical enterprise. No legacy because of the author's cuts, not because of generation.

- **Code is a compile target.** Wrong output → fix the intent (this file / a test), regenerate. Never patch `.cs` to silence a symptom. Correctness is behaviour (test green, expected JSON), not the look of generated code.
- **Make decisions, don't hand them back.** Obvious cut → cut, and say what was cut. No menu of two tracks. Default **"don't build"** over "build the general case"; typical, not exhaustive; defer dead code.
- **Don't touch working code you weren't pointed at.**
- **`A2v10.Infrastructure` is a published contract, not a shared drawer.** Any change there is named before the commit: every package built on it silently requires a version that may not exist. "Two assemblies need it" places a type by the dependency graph, not by its owner.
- **Probe, don't theorize.** Beam first (build / test / validate+JSON), assertion second.
- **Don't extend to the uncomfortable end for beauty** — that is agreement-as-performance. Restraint is the judgment being asked for.

Labor: the human designs boxes and holds composition/intent; the LLM fills boxes with imperative code; the platform guards the frame.

## Where the decisions live

A decision sits next to the code it compiles into. This file keeps what holds for the whole repo — goal, axis, method — and a map; an area file is read deliberately, by the line that names it. No `@`-imports: they would inline eagerly and this file would be the same size again.

- [Platform/A2v10.Metadata/CLAUDE.md](Platform/A2v10.Metadata/CLAUDE.md) — Declarations: rules by kind, layered by "mine wins" · System endpoints: behaviour is a type, not a kind · Forms: whole or nothing · Commands: a derived set, plus what the endpoint declares · Members: a form node shows members, not columns · Filters: a namespace on the shape, referenced by the form · Storno: what adds up is negated · Posting by procedure: a box with two ports · Transactions: a projection of `post`, not a screen · Print forms: paper under one act · Autonums: a column and a key, never a trait · Chart of accounts: a kind with a natural key and a seed file · States: a kind for the set, a type for the column · Colour: a property of the row, never of the reference · Cases: the lifecycle the user owns · Registers: what holds over an interval, written as two rows · Links: part and belonging, and one naming rule · Two files in one folder: data from the shape, screen from model.json · Names: what every place a name lands in accepts · Stamps: typed by what a walk asks, written by name · Logins: a view to resolve by, a module to choose in · Images: a type, and a door in the synthesized model.json · Attachments: a trait, and a system endpoint under base · Rows declared with the table: one mechanism, four grammars · Seed: what the database is told about itself · JSON schemas: one original, copies by build · Validation: the endpoint assembled, never the file parsed · MCP: the entities the model sees
- [Extensions/A2v10.Scheduling/CLAUDE.md](Extensions/A2v10.Scheduling/CLAUDE.md) — The command queue is FIFO, so "after a batch" is just a later command · Run time: `UtcDateStarted`, never `LockDate` · Ordering inside one queue call: not built
- [Identity/A2v10.Web.Identity.UI/CLAUDE.md](Identity/A2v10.Web.Identity.UI/CLAUDE.md) — Pages on a framework: a framework-free box, a view per framework
- [ReportEngines/CLAUDE.md](ReportEngines/CLAUDE.md) — Report expressions: a path, or JS with one scope · Report images: one value, one resolver
- [A2v10.Mcp/CLAUDE.md](A2v10.Mcp/CLAUDE.md) — One call, two mechanisms · The public URL comes from configuration · Access token: a ticket of the MCP scheme, not a JWT · Stateless transport: the tool sees the request's user · No new tables · RotateToken: the check is the delete · Consent: the screen knows nothing of OAuth · Tools: C# boxes behind one interface, registered in code · Hints and title: what the client shows the human · Rights: roles from the ticket, on the tool · Clients: the Code tab of Claude Desktop is the one we build for · Descriptions: the only text the model reads · Open (tools) · Idea: the whole system in 5k tokens · Implementation status
- [Tools/A2v10.Cli/CLAUDE.md](Tools/A2v10.Cli/CLAUDE.md) — The `a2` CLI: shape of the command tree · `meta validate`: one endpoint, no switches, all checks listed
- [design/](design/) — a large block that spans several assemblies gets one file here instead of an area file. [aspnet-nuxt.md](design/aspnet-nuxt.md) — an application on the metadata layer, ASP.NET + Nuxt: the host with the data layer alone, controllers per entity, the shape at build and data on the wire, one entity one folder, screens of components; the stand MetaAspNetStand. [cardlist.md](design/cardlist.md) — a collection of cards whose zones are columns of the collection: `CardList` + `CardColumn` on CSS subgrid, at least one `1*`, no `If` on a column, expand as view state, no selection; the probe; the screen around it: one working set bounded by the customer's rule instead of a pager, list ↔ kanban as a `RadioGroup` on a root value over one array, questions to the customer. [radiogroup.md](design/radiogroup.md) — a scalar value from a few visible options, a filter's or the page's (the list ↔ kanban switch): a `ValuedControl` on native radios in a `fieldset` rendered by XAML, `RadioItem.Badge` as the existing `Badge` element, `RadioItem.Icon` and `Tip` (the `aria-label` of an icon-only item), "all" as `""`; segments drawn by `:has()`; not `TabBar`, not a `ComboBox` style. [steps.md](design/steps.md) — a line of stages: `Steps` with `ItemsSource` + `Value`, one template for both orientations, the state by index as a class and the flags `$done`/`$current`/`$pending` in scope; horizontal over the stage set, vertical over per-record history keyed by stage; `Failure` is not a step. [chip.md](design/chip.md) — a filter as a button with text: `Style="Chip"` on `ComboBox`/`Selector`/`PeriodPicker`, done in CSS on their existing templates, active by `has-value` under `highlight`; outside CSS: the period's active state, the selector's reset by an "all" item under `UseAll`, a plain holder's value replaced, not merged into. [blobs.md](design/blobs.md) — files and images: storage · `Blobs`/`BlobLinks` · token on Save · `base` · upload and read · browser compression · controls · printing. [metadata-xaml.md](design/metadata-xaml.md) — the metadata layer without the view engine: `A2v10.Metadata.Xaml`, the `IPageRenderer` seam, data-only hosts, reports in two halves, the cache slot, the colour list. [view-engines.md](design/view-engines.md) — direction: the axes of change (each in one shelf, sums not products); the client on Vue 3 split into shelves (model core with no framework, platform, primitives, view engine with its components, metadata pages, shell), each a package with only its own dependencies and the seven contracts between them; the Vue 2 / Vue 3 switch as one value of the host passed to the renderer (`Framework`, its difference in `RenderContext`), Fiori an engine of its own; extension layers by named nodes; the table by the ideas of A2v10.SpreadSheet; ideas from Odoo. [platformid.md](design/platformid.md) — the type of the application's keys: declared by the author in `_sql/platformid.sql`, first in `full.sql`; the cycle it breaks; the error that teaches. [roadmap.md](design/roadmap.md) — the step-by-step plan: close the cut → contracts as code → the Vue 3 platform → the XAML engine on Vue 3 → extension layers → Fiori → the SPA canon → Odoo ideas; each step with its beam. [texteditor.md](design/texteditor.md) — a comment editor: `a2-text-editor`/`a2-text-view` and XAML wrappers · three-element markdown · hooks `UploadImage`/`ImageUrl`/`Submit` · editor behaviour

Open issues and design debts of the metadata layer: [Platform/A2v10.Metadata/ISSUES.md](Platform/A2v10.Metadata/ISSUES.md).

## Release: one version

`Version.props` (root) is the version of the packages an application references together and of the `a2` CLI; each imports it. The nuspecs and the `a2meta` stamp cannot — `TestsMetadata/VersionTests` holds them.

## Skills as spec: a firewall between two instances

Skills (stubs for the application developer building on the platform) are a **contract for the target state**, not instructions to execute. Their value is that they work for a reader who **cannot see the implementation**. Two roles, two contexts:

- **This repo (knows the implementation)** — skills are read-only, never edited here. Friction found → **build an anchor in the platform** so the skill's promise becomes true; don't touch the spec text. If the text looks off, that is an **observation for the blind instance**: my judgment of the skill's self-sufficiency is compromised by knowing the implementation.
- **The blind instance (knows nothing)** — in a separate context, assembles a real application from the skill plus the platform's anchors. Where it stumbles is the signal; **skill edits belong to it**.

Skills live outside `.claude/skills/` (read, not invoked) — in the root `SKILLS/` folder: local read-only junctions to the canon repos, gitignored. One canon stub: `a2v10-skill`, the whole platform, metadata-driven layer included. (`a2v10-md-skill` was a development artifact; decided 2026-06 to discard it — retirement in progress, don't build on it.) The junction points at the repo's **`skill/` subfolder only**, the published surface, so the firewall is enforced by the setup rather than by my behavior. Entry point: `SKILLS/<repo>/SKILL.md`; glob to discover.

Junction wiring (local, not portable — recorded so it can be rebuilt):
- `SKILLS/a2v10-skill` → `c:\Claude\a2v10-skill\skill`
- `SKILLS/a2v10-md-skill` → `c:\Claude\a2v10-md-skill\skill` (still wired while retirement is in progress)

Recreate after loss (no admin needed): `mklink /J SKILLS\<name> c:\Claude\<name>\skill`.
