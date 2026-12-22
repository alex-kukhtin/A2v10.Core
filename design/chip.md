# Chip — a filter drawn as a button with text: a style of three controls, done in CSS

> Decisions, why, and what was refused. Decided 2026-12-11 from the filter row of the tender screen ([cardlist.md](cardlist.md)): `Метод: усі`, `Категорія: усі`, `Період: за весь час`. Built 2026-12-12; the live sample is the filter row of `MetaAppStand/MainApp/cardlist` (a client `CollectionView`).

## The cut

- **A look, not a control.** The three filters are three kinds of value — an enum list, a reference, a period with a calendar. A "filter combobox" would have to be all three. Refused.
- **The axis already exists: `Style="Hyperlink"`** on `ComboBox`, `Selector`, `PeriodPicker` — value as text, the control's own dropdown on click. `Chip` is a second value on that axis.
- **Each control does `Chip` by the mechanism its `Hyperlink` already uses.** Two today: a CSS class (`combo-hyperlink`, `pp-hyperlink`) and a `mode` attribute read by the component (`Selector`). Unifying them is not this task.

```xml
<ComboBox     Style="Chip" Label="Метод" Value="{Bind Parent.Filter.Method}"> ... </ComboBox>
<Selector     Style="Chip" Label="Категорія" Value="{Bind Parent.Filter.Category}" .../>
<PeriodPicker Style="Chip" Label="Період" Value="{Bind Parent.Filter.Period}" Display="Name"/>
```

## What Chip draws

- **The label inside the button**: `Label: value`. The `<label>` is already a sibling of `.input-group` inside the root of all three templates, so it is layout: root `inline-flex` on the baseline, the frame on the root, the colon by `label span::after`.
- **Active = the value is not empty**, drawn by `has-value`. Empty is "all": nothing is declared as a default — an empty filter IS no filter.
- **`Chip` turns `:highlight` on by itself, on all three.** `has-value` is drawn only under `highlight` — `highlight && hasValue` in the base `cssClass()`, `hasValue` checks it in `a2-selector` and `a2-period-picker`. An author must not have to remember `Highlight="True"`; and a control that is not a chip stays unpainted (the base `.has-value .input-group` rule would paint every period picker with a period set).
- **No caret.** The frame says "button". `selector-open` is hidden too, `ShowCaret` notwithstanding.
- **Long values**: `max-width` + ellipsis. The full value in `title` is `combobox`'s only (its `select`'s); see below. The button's width still changes with the value; accepted.

## Per control (read from the templates in `main.js`, 2026-12-11)

| | click on the whole button | active state |
|---|---|---|
| `combobox` | the native `select` covers only `.input-group`; under `Chip` `.input-group` is `position: static`, the `select` stretches over the root | `has-value` |
| `a2-selector` | opening is on `.selector-combo`; its `::after` over the root takes the click on the label | `has-value` |
| `a2-period-picker` | `@click` is already on the root | `has-value`, added to the template — see below |

- **`ComboBox`, `PeriodPicker`**: `Chip` renders a class, as `Hyperlink` does (`combo-chip`, `pp-chip`).
- **`ComboBox`: the "all" option's value is `''`, not `null`.** `getText()` returns `''` for a `null` value before looking at the options, so a `null` "all" draws `Метод:` with nothing. `''` finds the option by `value=""` and is empty for `hasValue`: `FilterItem DataType="String"` + `<ComboBoxItem Content="усі" Value=""/>`.
- **`Selector`: `Chip` renders `mode="hyperlink"`, the class `selector-chip` and `:all-item`** — never `:has-clear`; `:use-all` only when the author writes `UseAll`. `mode="chip"` would not be recognized: `isCombo` asks for `combo-box` and `hyperlink` only, and the control would draw an input. `:all-item`: a filter has "all"; how it is reached and what it writes, below.
- **`Selector`: the pane is `max-content` wide, at most `24rem`.** `Selector.less` makes it at least as wide as the control; a narrow chip broke the items by letter.
- **`PeriodPicker`: the empty period names itself** ("For all time" from the locale), so no text is declared. Its pane is its own, not a native `select`: the side it drops to is its existing `Placement` (`DropDownPlacement`). The pane is ~570px wide — a chip at the left of the row drops to the right, one at the right drops to the left.

## Outside CSS (the client, A2v10_Net48 sources)

- **`a2-period-picker` could not show an active filter.** Its root has a static `class="control-group period-picker"` plus `{open, disabled}`; the base `cssClass()` is not called. Now `'has-value': hasValue` in the template, `hasValue` a computed: `highlight && !period.isAllData()`. A computed, not an expression in the template: the template moves to Vue 3 as it is.
- **`Selector`: reset by the list's first item, under `allItem` or `UseAll`.** In a combo mode (`combo-box`, `hyperlink`) "all" is the first item of the list and the text of the empty value (`null`, `Id === -1`, `$isEmpty`, in a plain holder an object without `Id`). Its name: `Placeholder`, else the locale's `$All` (a new key in all seven). The other two chips reset the same way — an option, a menu item — so a user resets every chip by one gesture. In the input mode nothing changed: "all" is reached by erasing the text.
  - Refused: **a cross (×)** — a second gesture only the selector would have, and a small target inside a button clickable all over. **A new XAML attribute** for the item: `Chip` always has it.
- **`Selector`: in a plain holder the value is replaced, never merged into.** `hit()` merged the picked row into the current value whenever the value had `$merge`. A model element's object property is its own instance, so that is right there; a plain holder — a `CollectionView`'s filter, `{Stage: null}` — got a reference to a row of the source on the first pick, and the second pick `$merge`d into that row (seen: in `Root.Stages` "Збір" became "Комітет"); `clear()` would `$empty()` it. `ownsValue` = the holder is a model element (`_meta_`); otherwise `hit()` does `platform.set`, `clear()` writes `null`, under `UseAll` a new `{ Id: -1, Name: '' }`, over `null` too; a number stays a number, `0` or `-1`. Model elements: unchanged.
- **What the reset writes is `UseAll`'s alone, in any style (2026-12-22).** `UseAll` = "all" (`-1`) differs from "not set" (`null`): a procedure that puts the current user in for a missing parameter can be reset only by `-1`. Without it empty is "all". 8680 wrote `null` in both cases, and `Chip` turned `UseAll` on by itself: with `-1` a chip's filter `f.Stage && …` gave an empty list. A chip whose filter has a default from the server is written with `UseAll="True"`.

## The icon (decided 2026-12-12, not built)

- **`FilterList` on every chip, fixed.** It says "a filter", as the frame says "a button": a part of the look, not of the control's content.
- **CSS on the root's `::before`**, first item of the `inline-flex` root, before the label — on the root, not on `<label>`: a chip without `Label` keeps it. Grey as `ico-inline`, the frame's accent colour under `has-value`.
- **No code point in `Chip.less`**: `&::before:extend(.ico, .ico-filter-list:before) {}` adds the chip's selector to the rules of `Font.less`, so the glyph lives in one place and a regenerated font is picked up. (The first version deferred the icon for a hand-written code point; `:extend` removes that.)
- **Refused for now: a configurable icon.** `::before` takes no per-instance value: it would be an `Icon` on three controls and an `<i>` in three client templates in A2v10_Net48. When a chip needs its own icon (a calendar on the period), it is that template change, the fixed one its default.
- **The row height jumps** (seen by the author); the cause is not measured. The icon alone fixes it only if it is the tallest item of every chip; `height: @control-height` on the root — the height of `RadioGroup`'s segments — is the candidate. Check on the stand when built.

## Not in the first version

- **The full value in `title` on `Selector` and `PeriodPicker`.** Their value spans have none; a template change.
- **The keyboard does not reach the selector's "all" item.** The arrows walk `items`, the item is outside them.
- **Whether the metadata layer's default filter panel draws chips** — a decision for Filters in `Platform/A2v10.Metadata/CLAUDE.md`, not here.
