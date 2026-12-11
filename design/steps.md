# Steps — a line of stages, horizontal or vertical, the step's content a template

> Decisions, why, and what was refused. Names marked *working* may change. Decided 2026-12-11 from the tender screen ([cardlist.md](cardlist.md)): a horizontal line in the card row (`Планування → Збір → Комітет → Переможець → Завершено`) and a vertical one in the expanded card (`Хід тендера`, who and when per stage). Not built; nothing like it exists in Core or in the A2v10_Net48 sources (only the icon `ico-steps`).

## The cut

- **Refused: `Wizard`'s header.** Chevrons tied to `WizardPage` and navigation; this is a display.
- **Refused: a fixed anatomy of a step** — `Content`/`Description` paths, a label plus a line under it. The same mistake as named zones of a card ([cardlist.md](cardlist.md)): the next screen wants a third line.
- **One control, two orientations.** The vertical line is not another control: the same steps, the same states, another layout.

## Shape

```xml
<Steps ItemsSource="{Bind Stages}" Value="{Bind Stage}" Orientation="Vertical">
  <StackPanel>                                   <!-- the step's content: any element, scope = the step -->
    <Text Bold="True" Content="{Bind Name}"/>
    <Text Content="{Bind Responsible.Name}"/>
    <Text If="{Bind $pending}">попереду</Text>
  </StackPanel>
</Steps>
```

- `Steps*working*`: `ItemsSource` (the steps), `Value` (the current one), `Orientation` (`Horizontal` by default, `Vertical`), the content — one template for both orientations.
- **Orientation is layout only**: the content under the marker in a horizontal line, beside it in a vertical one, the connector between markers in either direction. Horizontal content is usually just the name; vertical takes as many lines as the template has.
- **The current step is the item whose `$id` equals `Value`'s.** The state of each step is its index against the current one: `done` before, `current`, `pending` after.
- **The state is a class on the step's root and three flags in the template's scope**: `$done`, `$current`, `$pending`. The class is enough for colour — accent for the current, grey for the pending. The flags are for words: "виконано"/"попереду" are written by the template by `If`, not put into the data by the procedure.
- **Flags, not a `$state` string.** A binding is a path: the XAML reader takes no comparison inside `{Bind}`, so `If` can test a flag and nothing else. The three names are reserved in the template; a step's field of the same name is out of reach.
- **No clicks.** A click on a step would be a state change, and transitions are not built. Display only.

## Where the items come from

- **Horizontal: the set of stages** (`Root.Stages`) and the record's reference (`Tender.Stage`). Nothing per record beyond the reference.
- **Vertical: per-stage data of this record** — who, when: history, a nested array `Tender.Stages`, one row per stage. **Its rows are keyed by the stage**, or `Value` (the record's current stage) finds no step in it. One control, two different `ItemsSource` on one screen.

## Failure

- **A `Failure` value is not a step on the line.** As the line's end a cancelled tender would read as one that reached the finish. For such a record the line goes dark beside a failure mark; **where it failed cannot be shown** — the column holds only the current code, there is no history.
- **The generic control knows no roles**: what it draws is the array it is given. Leaving `Failure` values out of the steps is the metadata layer's decision, by role (States in `Platform/A2v10.Metadata/CLAUDE.md`).

## In the metadata layer

- A `ColumnType.State` column drawn as `Steps` — the second way to show it, beside the badge; switched on by a declared form, the badge stays the default. Not designed further.
- **The vertical line shows names only.** Transitions and their history are not built, so there is no per-stage data to put under them.

## Open

- A narrow horizontal line with long names: wrap, ellipsis, or names of the current step only. Not decided.
