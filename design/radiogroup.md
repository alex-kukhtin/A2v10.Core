# RadioGroup — a value chosen from a few options, all of them visible

> Decisions, why, and what was refused. Decided 2026-12-11 from the scope filter of the tender screen ([cardlist.md](cardlist.md)): `Потребують уваги (3) · Мої тендери · Усі тендери`. Built 2026-12-12 (`Controls/RadioGroup.cs`, `themes/tabbed/RadioGroup.less`); the live sample is the first filter of `MetaAppStand/MainApp/cardlist` (a client `CollectionView`) and the list ↔ kanban switch on the same row. `RadioItem.Icon` and `Tip` added the same day, for the switch.

## The cut

- **A scalar value, chosen from a few visible options.** A filter value — the same role as `ComboBox`, `Selector`, `PeriodPicker` ([chip.md](chip.md)), in the same row of filters; a `ComboBox` with every option visible. Or a value of the page: the list ↔ kanban switch is a `RadioGroup` on `Root.$$ViewMode` ([cardlist.md](cardlist.md)).
- **Refused: `TabBar`.** It renders links with a click, not radios. It was first given the list ↔ kanban switch; the switch is a value too, and the segments here are already its look.
- **Refused: `ComboBox Style="…"`.** `Chip` is a style because it lays CSS over the existing template; a `ComboBox` is a native `<select>`, and no CSS makes segments of it. A style hiding other markup is another control under a borrowed name.
- **Who chooses `RadioGroup` or `Chip`** — the author, by the number of options. Not a platform rule.

## Shape

```xml
<RadioGroup Value="{Bind Parent.Filter.Scope}">
  <RadioItem Value="attention">
    Потребують уваги
    <RadioItem.Badge>
      <Badge Content="{Bind Root.Counts.Attention}" If="{Bind Root.Counts.Attention}"/>
    </RadioItem.Badge>
  </RadioItem>
  <RadioItem Value="mine">Мої тендери</RadioItem>
  <RadioItem Value="all">Усі тендери</RadioItem>
</RadioGroup>

<RadioGroup Value="{Bind Root.$$ViewMode}">
  <RadioItem Value="" Icon="List" Tip="Список"/>
  <RadioItem Value="kanban" Icon="Board" Tip="Канбан"/>
</RadioGroup>
```

- `RadioGroup` — a `ValuedControl`: `Value` (a binding, required), `Label`. Options as `RadioItem` children, or `ItemsSource` with exactly one `RadioItem` — the template of every option, its `Value`, `Content`, `Badge` bound in the item's scope.
- **Refused: `DisplayProperty`.** Without a path to the value the radio's value is the whole element — an object, compared by identity.
- **`RadioItem.Value`** as `ComboBoxItem`'s: a literal is `value="…"`, a binding or a JS source `:value`; none is an error. A literal is a string: a number filter binds `:value` by a binding.
- **`RadioItem.Badge` is an element, the existing `Badge`** (`Text/Badge.cs`), not a string. `RadioItem` knows nothing of badges: colour, size, class belong to `Badge`, and a colour `Badge` lacks is added once for every badge of the platform. With `ItemsSource` the badge binds in the item's scope (`{Bind Count}`) — no `BadgeProperty`.
- **Refused: `Badge="…"` string + `BadgeProperty`** (the `TabButton` way, `RenderBadge`): the colour would need a property of its own on the option.
- **Hiding an empty badge is explicit** (`If`). `RenderBadge` hid it by `v-if`; `Badge` does not. Whether "0" shows is the screen's decision.
- **A named slot, not the badge inside `Content`**: `Content` is text or an element, and "text with a badge beside it" would be mixed content.
- **`RadioItem.Icon`** is drawn before the text by `RenderIcon`, as `Button`'s; a binding works. An item with an icon and no content draws no empty `span`, so the gap does not shift the icon off centre.
- **`RadioItem.Tip`** is `UIElementBase.Tip`: the label's `title`, the tooltip over the whole segment (the input is hidden). An icon-only item has no text to name its radio, so there `Tip` is also the input's `aria-label`; with text it is not, an `aria-label` would replace the visible name.

## Markup

- **Native radios**: `<fieldset class="radio-group" role="radiogroup"><span class="radio-group-label"/><label class="radio-item" title><input type="radio" name v-model value><i class="ico"/><span>text</span><badge/></label>…</fieldset>`. Arrows inside the group, focus and screen-reader semantics come from the browser (seen on the stand: the arrow moves the choice and the filter follows).
- **The root is a `fieldset`**: its `disabled` disables every radio inside. Written once, on the group, outside the item scope.
- **`v-model` is the page's path, resolved before the item scope.** Inside `ItemsSource` it would become `rgItem.Filter.Scope` (caught by a test).
- **`Label` is a `span` before the strip**, the colon by CSS as on `Chip`; the `label` attribute `Control` merges for a component is removed. `Hint`, `Popover`, `Link`, `AddOns`, `Description` are component slots: not rendered.
- **Rendered by XAML with `v-model` — no Vue component**, nothing in the A2v10_Net48 sources.
- **`name` is generated per instance.** Two groups on a page with one `name` take each other's choice.
- **Values are scalars** (string, number). A radio compares `:value` by equality; a reference object would compare by identity, not by `Id`. A filter by reference is `Selector Style="Chip"`.
- **"All" is `Value=""`**, as `Chip`'s: an empty `String` `FilterItem` starts as `''`, so "all" is checked on open and an empty filter IS no filter.

## The look (`RadioGroup.less`)

- **Segments of one strip**: neighbours share a border (`margin-left: -1px`), the outer corners rounded; the label outside the frame.
- **The input is already hidden**: `CheckBox.less` hides every `input[type="radio"]`, absolute — the segment is `position: relative`. Not `label.radio`: that draws the circle.
- **Checked and focus by `:has(> input:checked)`, `:has(> input:focus-visible)`** — no class from the client. The highlighted segment is lifted over its neighbour (`z-index`), so its whole border shows.
- **Chip's variables**: frame `@control-brd-color`, hover and checked `@control-focus-color`, checked fill `@active-bg-color-light`, height `@control-height`.
- **Disabled dims the group once**; `CheckBox.less`'s `:disabled + span` would dim the text a second time and not the badge — cancelled inside the group.
- **Not a `control-group`**: `.control-group label` is `display: block` and would stack the segments.

## Not in the first version

- **A group inside a repeated row** (a `DataGrid`, a `Repeater`): one `name` per render, so the rows' groups share it and take each other's choice.
- **The `sm`/`lg` sizes**: `Size` renders the class, nothing draws it.

## Open

- **One badge colour per style loses meaning**: the screen's amber says "attention". Settled by `Badge` getting a colour, not by `RadioItem`.
- **An icon-only segment is wider than high** (38×28 on the stand): the text items' horizontal padding. The CSS is to be tuned with the rest of the look.
