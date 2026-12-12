# CardList — a collection of cards whose zones are columns of the collection

> Decisions, why, and what was refused. Names marked *working* may change. Decided 2026-12-11 from a tender screen (a list of cards with a stage line, expandable in place; a kanban beside it); the screen is the example, not the shape. Built 2026-12-12 (`Controls/CardList.cs`, `Scripts/cardlist.js`, `themes/tabbed/CardList.less`); the live sample is `MetaAppStand/MainApp/cardlist`.

## The cut

- **Columns belong to the collection, not to the card.** Zones of every card line up vertically across the list; that holds only if one place declares the widths. A card that declares its own widths aligns by the accident of every row being equal.
- **The number of zones is free.** Named slots (`Header`/`Content`/`Aside`/`Status`) were the anatomy of one screen; a fourth zone would have been a platform change. Refused.
- **Refused: `Grid` inside a card.** Widths per row, the accident above. A `Columns` string on the card was a second `Grid` under another name.
- **Refused: `<table>`.** A card is radius, shadow and a gap; `tr` takes none of them reliably, and an expanded card is two `tr` (summary + `colspan` details) drawn as one. The table is `DataGrid`; a new control exists because the row is a card.
- **Refused: `List` + `RowDetails` from `DataGrid`.** `RowDetailsActivate.ActiveRow` opens the `$selected` row: arrows through the list open every row passed, a second click does not close. Not the semantics of a card.
- **Refused: `List` + `ListCard` item.** Same alignment accident; superseded by this.

## Shape

```xml
<CardList ItemsSource="{Bind Tenders}" Mark="{Bind Attention}">
  <CardColumn Width="1*">    <StackPanel> title, subline </StackPanel> </CardColumn>
  <CardColumn Width="Auto">  <TagLabel .../> </CardColumn>
  <CardColumn Width="280px"> stage line </CardColumn>
  <CardColumn Width="Auto">  <Badge .../> </CardColumn>
  <CardList.Details> any markup </CardList.Details>
</CardList>
```

- `CardList` — a new container (`ViewEngines/A2v10.ViewEngine.Xaml/Controls`). Carries `ItemsSource`, `Mark`, `EmptyPanel` as `List` does, with another body. Not `List` with a style: the columns are its own.
- **`CardColumn` holds its width next to its content.** Refused: `Columns="…"` plus children in order — two lists that must agree in length, i.e. a check for a rule that need not exist.
- **`CardColumn.Width` is `GridLength`** (`Base/Length.cs`), the type of `Grid`'s columns: one parser for `1*`/`Auto`/`280px`.

## Layout: CSS subgrid

- Container: `display: grid; grid-template-columns: <widths>`. Card: `grid-column: 1 / -1; display: grid; grid-template-columns: subgrid`. Details: `grid-column: 1 / -1` inside the card.
- **`Auto` is legal.** The container sizes the track by the widest content over all rows — the behaviour of a table.
- **A column header row would align for free.** Not built.

## Rules, from the probe

Probe 2026-12-11, headless Edge, 1400px window, widths of the four tracks with row 2 collapsed → expanded:

| columns | details | collapsed | expanded |
|---|---|---|---|
| `1fr auto 280px auto` | long nowrap text | 801,71,280,161 | 801,71,280,161 — text spills past the card |
| `1fr auto 280px auto` | 1400px box | 801,71,280,161 | 801,71,280,161 — box spills, page scrolls |
| `auto auto 280px auto` | long nowrap text | 459,242,280,332 | 713,497,280,586 — every row moves |
| `1fr auto 280px auto` | 1400px box, details `min-width:0; overflow:auto` | 801,71,280,161 | 801,71,280,161 — inside the card |

- **At least one `1*` column; refused at XAML load otherwise.** Without it an expanded row widens the `Auto` tracks of every row, and even collapsed the `Auto` tracks are stretched evenly. Checkable because the widths are `CardColumn`'s own.
- **Details get `min-width: 0; overflow: auto` from the platform's CSS**, not from the author: otherwise wide details leave the card and scroll the page.
- **A `CardColumn` always renders its cell; `If` on a `CardColumn` is refused at load.** A cell missing in one row shifts the following zones left in that row only — the alignment breaks silently. Hide the content inside the zone; the empty cell keeps its place.

## Expand

- **"Expanded" is view state: `data()` of the card component.** No model flag: `$selected` is not touched, `$expanded` (tree elements only) is not invented for plain arrays.
- A click on the card toggles; any number open; arrows open nothing.
- **A click consumed by an interactive element inside a zone does not toggle** (a button, a link, a chip with a command).
- `Details` render by `v-if` — only when open, so a lazy array inside loads on first open.
- **No selection.** No `Select`/`AutoSelect`: opening is the click, "open the record" is a button in a zone or in `Details`. Selection would bring back the arrows-versus-expand conflict.

## The screen: one working set, two views

- **The screen shows the working set, and that bound is the whole answer to paging.** The kanban keeps the filters, so both views read one array under one filter. A `Pager` contradicts the kanban (page 2 reshuffles every lane; a lane count of 4 lies when the set holds 31); a cap (`TOP N`) truncates at random and the lane counts lie the same way. What is "in work" is the customer's rule (questions below); it lives in the procedure and no filter lifts it, so "all" means "all in work". Old closed records are an archive — another screen, a register with `DataGrid` + `Pager`.
- **Refused: two sources** (the list paged by `CollectionView`, the board an `Include` with its own procedure, top N per lane). Two sources need two filters — two rows on the screen, or one object lifted to the root and read alike by two procedures.
- **Refused: a `View` filter value.** It existed only to give the two views different data; with one array the switch changes no data.
- **List ↔ kanban is a `RadioGroup`** over a client-only property of the root (`'TRoot.$$ViewMode': String`, `''` is the list), the views under a `Switch` on it; F5 returns to the list, accepted. The view is a scalar chosen from two visible options — what `RadioGroup` is; its strip of segments is already the switch's look, and the items are `RadioItem Icon` + `Tip` with no text ([radiogroup.md](radiogroup.md)).
- **Refused: `TabBar`** for the switch (decided first). It renders links, not radios, and its one segmented style `ButtonGroup` is full width with a dark active segment: a new `TabBar` style and `TabButton.Icon` would have built a second look of the same strip.
- **The filters**: the scope is `RadioGroup` ([radiogroup.md](radiogroup.md)); method, category, period are `Style="Chip"` of the existing controls ([chip.md](chip.md)). All are items of one `CollectionView` filter.
- **Lane counts are counted on the client** over the same array. The scope badges ("Потребують уваги 3") count outside the current filter, or the badge of an unselected option would always be 0: on the client under `RunAt="Client"`, from the server under `Server`.
- **The kanban is `KanbanBoard`** (`Lanes` = the stage set, `Items`, `StateProperty`). No `DropDelegate`: a drop is a state transition, transitions are not built; a card that can be dragged but not dropped is worse than none.
- **The stage line is `Steps`** in a zone of the row, horizontal; vertical in `Details` — [steps.md](steps.md).

### Questions to the customer

1. What is "in work": every tender not closed (planning, collection, committee, winner), whatever its age?
2. How long do completed ones stay: a calendar month (the tile "Завершено за місяць"), or the last 30 days?
3. Cancelled and failed tenders: in the same window as completed, or not shown?
4. Which date does "Період" filter by: created, collection deadline, completed?
5. How many open tenders at once at peak: tens, hundreds, thousands? Thousands break "the whole working set on one screen".

The answer to 5 decides `RunAt`: tens or hundreds — `Client` (loaded once; filters and badge counts on the client, no round trip); near a thousand — `Server` without `PageSize`.

## Open

- Narrow screens: fixed zones squeeze the `1*` track to nothing; subgrid wraps nothing.
- After `$reload` open cards survive: seen on the stand (Reload keeps them open).
- A lazy array inside `Details` loading on first open: inferred from `v-if` + `v-lazy`, not checked.
- `GroupBy`: a group header is an element on `1 / -1` of the same grid. Not built.
- `KanbanBoard` matches `item[StateProperty].$id` to the lane's `$id`: a reference into the lane set, as `Steps.Value`.
