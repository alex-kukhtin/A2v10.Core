// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using A2v10.Xaml;
using XTable = A2v10.Xaml.Table;

namespace A2v10.Metadata;

internal partial class XamlBuilder
{
    // the rules of the row set a node is anchored to; null - the node is about the record
    private RowSetDeclaration? RowSetOf(FormElement elem) =>
        elem.DetailsPath == null ? null
            : Endpoint.Declaration.DetailsAt(elem.DetailsPath).RowSets.First(rs => rs.Kind == elem.Kind);

    // what this part of the form inherits, by the reference that drives it: the row set's own, or the endpoint's
    private Dictionary<String, InheritDescriptor[]> InheritsOf(FormElement elem) =>
        RowSetOf(elem)?.Inherits ?? Endpoint.Declaration.Inherits;

    /* A selector picks by typing as well as from the dialog, and the two have to hand the row
     * the same object. The dialog returns the element whole; fetch returns Id and Name, so what
     * else this reference feeds has to be named to it - and it is named here, because the
     * catalog on the other end has no way to know who is picking from it.
     *
     * The names are the SOURCE columns - what the catalog is asked for - not the fields they
     * land in here. Both spellings exist because they are different tables.
     */
    private static String SelectorUrl(Dictionary<String, InheritDescriptor[]> inherits, TableColumn column)
    {
        var path = column.RefTableCheck.Path;
        return inherits.TryGetValue(column.Name, out var inh) && inh.Length > 0
            ? $"{path}?inherit={String.Join(',', inh.Select(x => x.Source))}"
            : path;
    }

    /* The picker of a reference, by whatever it shows: the choice column (null - the element's Name)
     * or a 'contains' channel of the target (ChannelControl). One reference, one value, one address
     * - only what is typed into it differs.
     */
    SelectorSimple RefSelector(TableColumn column, Reach at, Dictionary<String, InheritDescriptor[]> inherits,
        String? display, String? label, String? cssClass)
    {
        var target = column.RefTableCheck.Storage;
        return new SelectorSimple()
        {
            Label = label,
            CssClass = cssClass,
            Url = SelectorUrl(inherits, column),
            DisplayProperty = display,
            ColorProperty = target.ColorColumn?.Name,
            ItemsPanel = LookupPanel(target),
            Bindings = b =>
            {
                b.SetBinding(nameof(SelectorSimple.Value), new Bind($"{at.Prefix}{column.ModelName}") { DataType = column.Type.ToXamlDataType() });
                // the owner is found in the editor's own scope first, then outwards to the header
                if (column.OwnerLinks(at.Scopes, at.Owners).Count > 0)
                    b.SetBinding(nameof(SelectorSimple.Data), new Bind($"{at.Prefix}{column.OwnersName()}"));
            }
        };
    }

    /* The candidates of a target with channels: a grid of what it is chosen by - the choice column,
     * the channels - and what it is shown by, so a candidate typed by its barcode is told apart by
     * its name. What the fetch sends (SqlBuilder.ChoiceSqlText), nothing more. Without channels the
     * list is the selector's own, one line a candidate.
     */
    private static DataGrid? LookupPanel(TableMetadata target)
    {
        if (target.Lookup.Count == 0)
            return null;
        var chosen = target.ChoiceProperty is { } choice ? [target.AllColumns().First(c => c.Name == choice)] : Array.Empty<TableColumn>();
        var columns = chosen.Concat(target.LookupColumns).DistinctBy(c => c.Name)
            .Select(c => (c.Header, Path: c.Name, Type: c.Type))
            .Append((target.AllColumns().First(c => c.Name == target.Presentation).Header, Path: Constants.FieldNames.Name, Type: ColumnType.String));
        return new DataGrid()
        {
            Compact = true,
            Columns = [.. columns.Select(c => new DataGridColumn()
            {
                Header = c.Header,
                Bindings = b => b.SetBinding(nameof(DataGridColumn.Content), new Bind(c.Path) { DataType = c.Type.ToXamlDataType() })
            })]
        };
    }

    /* A channel of a reference (MemberKind.Channel): 'contains' - the reference's own picker, showing
     * the channel and searching the target's fetch; 'equal' - a text box over the channel of the
     * element, and the exact search runs from the template on its change (ScriptBuilder.LookupEvents).
     */
    UIElementBase ChannelControl(MemberDescriptor member, Reach at, Dictionary<String, InheritDescriptor[]> inherits)
    {
        var channel = member.ChannelCheck;
        var label = at.InRow ? null : member.Header;
        return channel.Match switch
        {
            LookupMatch.Contains => RefSelector(member.ColumnCheck, at, inherits, channel.Column.Name, label, null),
            LookupMatch.Equal => new TextBox()
            {
                Label = label,
                Bindings = b => b.SetBinding(nameof(TextBox.Value), new Bind($"{at.Prefix}{member.ModelName}"))
            },
            _ => throw new InvalidOperationException($"Invalid lookup match '{channel.Match}'")
        };
    }

    /* A referenced document drawn as a link to it - in a grid cell and as the basis on a card. It
     * opens at the document's own address (SqlBuilder.RefFields), handed the reference itself.
     * Nothing referenced, nothing drawn: an empty link navigates to '/edit/null'. 'reference' is the
     * path to the property holding it.
     */
    internal static Hyperlink DocumentHyperlink(String reference) => new()
    {
        Bindings = b =>
        {
            b.SetBinding(nameof(Hyperlink.If), new Bind($"{reference}.{Constants.FieldNames.Id}"));
            b.SetBinding(nameof(Hyperlink.Content), new Bind($"{reference}.{Constants.FieldNames.Name}"));
            b.SetBinding(nameof(Hyperlink.Icon), new Bind($"{reference}.{Constants.FieldNames.Icon}"));
            var open = new BindCmd() { Command = CommandType.Open };
            open.BindImpl.SetBinding(nameof(BindCmd.Url), new Bind($"{reference}.{Constants.FieldNames.Url}"));
            open.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(reference));
            b.SetBinding(nameof(Hyperlink.Command), open);
        }
    };

    /* A moniker drawn as the link to the writer it stands for: the label and the address the post wrote,
     * handed the writer's Id - the moniker's own is a key of a2app. No icon: a writer seen through a
     * journal is posted, there is no state to show.
     */
    internal static Hyperlink MonikerHyperlink(String reference) => new()
    {
        Bindings = b =>
        {
            b.SetBinding(nameof(Hyperlink.If), new Bind($"{reference}.{Constants.FieldNames.Id}"));
            b.SetBinding(nameof(Hyperlink.Content), new Bind($"{reference}.{Constants.FieldNames.Name}"));
            var open = new BindCmd() { Command = CommandType.Open };
            open.BindImpl.SetBinding(nameof(BindCmd.Url), new Bind($"{reference}.{TableMetadataDefaults.MonikerObjectUrl}"));
            open.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind($"{reference}.{TableMetadataDefaults.MonikerObjectId}"));
            b.SetBinding(nameof(Hyperlink.Command), open);
        }
    };

    // a reference that opens what it stands for, by the kind of its target
    internal static Hyperlink OpenHyperlink(String reference, TableMetadata target) =>
        target.IsMoniker ? MonikerHyperlink(reference) : DocumentHyperlink(reference);

    // who wrote a row, as a link per key it may be written by - a row has one of them set (CliDatabaseCreator.CreateChecks)
    internal static UIElement WriterHyperlinks(IEnumerable<TableColumn> writers)
    {
        var links = writers.Select(w => OpenHyperlink(w.Name, w.RefTableCheck.Storage)).ToList();
        return links is [var one] ? one : new Group() { Children = [.. links] };
    }

    /* The picker for a state, in the three places one appears - the card, a row of a collection,
     * the filter panel. Everything but the reach is the same, and the one difference that matters
     * is the ITEM's value: in the card and in a row the property holds the element resolved through
     * the map, so the item binds to the element itself; in the filter it holds the bare code, which
     * is what the WHERE compares (see FilterKind.Set).
     *
     * A ColorComboBox and not a ComboBox with a colour: the list is what a state IS, and the grid
     * draws the same badge. The control is old - it is what the tags dialog picks a colour with -
     * so the kind added a vocabulary entry, not a control. An item reads the column the set is
     * chosen by (TableMetadata.ChoiceProperty): a list to pick from is a place of choice. 'Name'
     * spelled out, because this control has no default - the item template is its only way to
     * be told a property.
     */
    static ColorComboBox StatePicker(String itemsSource, String? choice, Bind value, Bind itemValue,
        String? label = null, String? cssClass = null) => new()
    {
        Label = label,
        CssClass = cssClass,
        Children = [
            new ColorComboBoxItem()
            {
                Outline = true,
                Bindings = b =>
                {
                    b.SetBinding(nameof(ColorComboBoxItem.Content), new Bind(choice ?? Constants.FieldNames.Name));
                    b.SetBinding(nameof(ColorComboBoxItem.Value), itemValue);
                    b.SetBinding(nameof(ColorComboBoxItem.Color), new Bind(Constants.FieldNames.Color));
                }
            }
        ],
        Bindings = b =>
        {
            b.SetBinding(nameof(ColorComboBox.ItemsSource), new Bind(itemsSource));
            b.SetBinding(nameof(ColorComboBox.Value), value);
        }
    };

    /* A member nothing can type into: a getter without a setter, a column the database computes.
     * Shown, never edited - what was typed would not be kept. 'path' is where the value is, from
     * the scope the control stands in.
     */
    static Static ShownControl(MemberDescriptor member, String path, String? label = null) => new()
    {
        Label = label,
        Align = member.Type.ToXamlAlign(),
        CssClass = member.Type.ToXamlSemanticClass(),
        Bindings = b => b.SetBinding(nameof(Static.Value), new Bind(path) { DataType = member.Type.ToXamlDataType() })
    };

    // a '$' property with a setter: typed into like a column of its type, with nothing to pick
    static TextBox PropertyControl(MemberDescriptor member, String path, String? label = null) => new()
    {
        Label = label,
        Align = member.Type.ToXamlAlign(),
        CssClass = member.Type.ToXamlSemanticClass(),
        Bindings = b => b.SetBinding(nameof(TextBox.Value), new Bind(path) { DataType = member.Type.ToXamlDataType() })
    };

    /* Where a member's control stands - the card, or a cell of a collection's table - as the facts
     * the controls read: the path a value is reached by (the record's name, or nothing - a cell is
     * bound in the row's own scope); the reach of the model root (a set's candidates are an array at
     * the root, which a row names 'Root.' - $data, RenderContext.GetNormalizedPath); the table the
     * control's own scope is and what it is inside of, out to the header (an owner is found in the row
     * first, then outwards) with the rule 'owner' in force there - a row set's own, a kind can name another
     * field; and whether it stands in a cell, where the column gives the width and the header
     * the caption, so a control takes neither.
     */
    private sealed record Reach(String Prefix, String Root, IReadOnlyList<TableMetadata> Scopes,
        IReadOnlyDictionary<String, OwnerDescriptor> Owners, Boolean InRow)
    {
        public TableMetadata Scope => Scopes[0];
    }

    private Reach Card => new($"{Table.Model}.", String.Empty, [Table], Endpoint.Declaration.Owners, InRow: false);
    private Reach Row(FormElement rows) => new(String.Empty, "Root.", Table.ScopesAt(rows.DetailsPath), RowSetOf(rows)!.Owners, InRow: true);

    /* The one place a member becomes a control, wherever it stands - see CLAUDE.md, "Members". A
     * column goes to the editor table below; what a trait or a property contributes has a control
     * of its own, and a label where there is room for one.
     */
    UIElementBase MemberControl(MemberDescriptor member, Reach at, Dictionary<String, InheritDescriptor[]> inherits)
    {
        var label = at.InRow ? null : member.Header;
        return member.Kind switch
        {
            _ when member.IsShownOnly => ShownControl(member, $"{at.Prefix}{member.ModelName}", label),
            MemberKind.Column => Editor(member.ColumnCheck, at, inherits, TypedUnder(member, at)),
            MemberKind.Channel => ChannelControl(member, at, inherits),
            MemberKind.Property => PropertyControl(member, $"{at.Prefix}{member.Name}", label),
            // value is the record's own tags, candidates the root 'Tags' array - the pair Load emits
            MemberKind.Tags => new TagsControl()
            {
                Label = label,
                Placeholder = "@[Tag.Choose]",
                SettingsText = "@[Tag.Settings]",
                Bindings = b =>
                {
                    b.SetBinding(nameof(TagsControl.Value), new Bind($"{at.Prefix}{member.Name}"));
                    b.SetBinding(nameof(TagsControl.ItemsSource), new Bind(member.Name));
                    var cmd = new BindCmd()
                    {
                        Command = CommandType.Dialog,
                        Action = DialogAction.Show,
                        Url = TagEndpointMetadata.SettingsUrl(Endpoint.Path)
                    };
                    b.SetBinding(nameof(TagsControl.SettingsCommand), cmd);
                }
            },
            _ => throw new InvalidOperationException($"Invalid member kind '{member.Kind}'")
        };
    }

    // the flag a rule lets the member be typed under, as the control reaches it - a header's from a row through the root
    String? TypedUnder(MemberDescriptor member, Reach at)
    {
        if (member.Rule?.TypedUnder is not { } flag)
            return null;
        var field = $"{flag.Column.ModelName}{(flag.RefField != null ? $".{flag.RefField}" : "")}";
        return flag.IsRoot ? $"{at.Root}{Table.Model}.{field}" : $"{at.Prefix}{field}";
    }

    // the rows a node shows, from the scope it stands in: a tab - the record, a 'rows' - the row it is inside of
    String RowsPath(FormElement rows) => rows.Is == FormElementKind.Rows ? rows.RowSet! : $"{Table.Model}.{rows.RowSet}";

    /* A collection inside a row: a line of its own under the row, across every column of it. A line
     * and not a cell, so that a condition on the row's data can take the whole of it away. The
     * caption is here because nothing else names the block - a tab has its button.
     */
    TableRow InnerRowsLine(FormElement rows, Int32 columns) => new()
    {
        Cells = [
            new TableCell()
            {
                ColSpan = columns,
                Content = new StackPanel()
                {
                    Children = [
                        new Toolbar(_xamlServiceProvider)
                        {
                            Children = [new Header() { Size = ControlSize.Mini, Content = $"@[{rows.Scope}]" }, AddRowButton(rows)]
                        },
                        CreateDetailsTable(rows)
                    ]
                }
            }
        ]
    };

    XTable CreateDetailsTable(FormElement tab)
    {
        var inherits = InheritsOf(tab);
        // inside a row the table is as high as its rows: the outer one scrolls
        var inner = tab.Is == FormElementKind.Rows;

        TableCell RemoveRowCell()
        {
            var removeCmd = new BindCmd()
            {
                Command = CommandType.Remove,
                Confirm = new Confirm() { Message = "@[Confirm.Delete.Row]" }

            };
            removeCmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind());
            return new TableCell()
            {
                Align = TextAlign.Center,
                Content = new Hyperlink()
                {
                    Content = "✕",
                    Bindings = b => b.SetBinding(nameof(Hyperlink.Command), removeCmd)
                }
            };
        }

        return new Table()
        {
            GridLines = GridLinesVisibility.Both,
            StickyHeaders = !inner,
            Height = inner ? null : Length.FromString("100%"),
            Bindings = b => b.SetBinding(nameof(XTable.ItemsSource), new Bind(RowsPath(tab))),
            Header = [
                new TableRow()
                {
                    Cells = [..tab.Members.Select(m =>
                        new TableCell() {
                            Content = m.Header
                        }),
                        new TableCell()
                    ]
                }
            ],
            Rows = [
                new TableRow()
                {
                    Cells = [..tab.Members.Select(m => MemberControl(m, Row(tab), inherits)), RemoveRowCell()]
                },
                ..tab.Elements.Select(rows => InnerRowsLine(rows, tab.Members.Count + 1))
            ]
        };
    }

    Button AddRowButton(FormElement tab)
    {
        var addRowCommand = new BindCmd() { Command = CommandType.Append };
        addRowCommand.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(RowsPath(tab)));
        return new Button()
        {
            Content = "@[AddRow]",
            Icon = Icon.Plus,
            Bindings = b => b.SetBinding(nameof(Button.Command), addRowCommand)
        };
    }

    Switch CreateTabsScope(FormElement tabs)
    {
        return new Switch()
        {
            Bindings = b => b.SetBinding(nameof(Switch.Expression), new Bind($"{Table.Model}.{tabs.TabState}")),
            Cases = [..tabs.Elements.Select(tab =>
                new Case()
                {
                    Value = tab.TabValue,
                    // a page of the record is laid out as a group; a row set, as its grid
                    Children = tab.RowSet == null ? [CreateGroupPanel(tab)] : [
                        new Grid(_xamlServiceProvider)
                        {
                            Rows = RowDefinitions.FromString("Auto,1*"),
                            MinHeight = Length.FromString("0"),
                            Height = Length.FromString("100%"),
                            Children = [
                                new Toolbar(_xamlServiceProvider)
                                {
                                    Children = [AddRowButton(tab)]
                                },
                                CreateDetailsTable(tab)
                            ]
                        }
                    ]
                })
            ]
        };
    }

    // one control per filter, by KIND: the panel can no longer be handed a column it cannot draw
    UIElementBase CreateFilterControl(FilterDescriptor filter)
    {
        return filter.Kind switch
        {
            FilterKind.Period => new PeriodPicker()
            {
                Label = $"@[{filter.Name}]",
                Placement = DropDownPlacement.BottomRight,
                Display = DisplayMode.Name,
                Bindings = b =>
                {
                    b.SetBinding(nameof(PeriodPicker.Value), new Bind($"Parent.Filter.{filter.Name}"));
                    b.SetBinding(nameof(PeriodPicker.Description), new Bind($"Parent.Filter.{filter.Name}.Name"));
                }
            },
            FilterKind.Ref => new SelectorSimple()
            {
                Label = filter.ColumnCheck.RefTableCheck.Storage.RecordLabel(),
                ShowClear = true,
                Highlight = true,
                Placeholder = $"@[{filter.ColumnCheck.RefTableCheck.Storage.Model}.All]",
                Url = filter.ColumnCheck.RefTableCheck.Path,
                DisplayProperty = filter.ColumnCheck.RefTableCheck.Storage.ChoiceProperty,
                ColorProperty = filter.ColumnCheck.RefTableCheck.Storage.ColorColumn?.Name,
                Bindings = b => b.SetBinding(nameof(SelectorSimple.Value), new Bind($"Parent.Filter.{filter.Name}")),
            },
            /* The whole set arrives with the page, so the candidates are an array in the model and
             * not an address to browse - which is the entire difference from the branch above.
             *
             * What lands in the Filter is the CODE and not an object: it is what the column stores
             * and what the WHERE compares, and it lets the set's own 'All' row (Id = N'') be a
             * value like any other instead of a state the control would have to invent.
             */
            /* The same badge the grid draws, so the panel and the rows read as one thing. The item's
             * value is the CODE here and the element everywhere else - the line above says why.
             */
            /* The operations of a document listing several are the file's list, so the items are
             * written from it, as Create's menu is (XamlBuilder.ButtonCreate) - one list on one page
             * from one source. The value is the code, as in any set filter; 'All' is written with them,
             * the registry has no such row to give.
             */
            FilterKind.Set when filter.ColumnCheck.IsOperation => new ComboBox()
            {
                Label = filter.ColumnCheck.RefTableCheck.Storage.RecordLabel(),
                Highlight = true,
                Children = [
                    new ComboBoxItem() { Content = $"@[{filter.ColumnCheck.RefTableCheck.Storage.Model}.All]", Value = String.Empty },
                    .. Endpoint.Declaration.OperationDeclarations.Select(op => new ComboBoxItem()
                    {
                        Content = MetadataExtensions.OperationLabel(op.Id),
                        Value = op.Id
                    })
                ],
                Bindings = b => b.SetBinding(nameof(ComboBox.Value), new Bind($"Parent.Filter.{filter.Name}"))
            },
            FilterKind.Set when filter.ColumnCheck.Type == ColumnType.State => StatePicker(
                filter.ColumnCheck.RefTableCheck.Storage.CollectionName, filter.ColumnCheck.RefTableCheck.Storage.ChoiceProperty,
                new Bind($"Parent.Filter.{filter.Name}"), new Bind(Constants.FieldNames.Id),
                label: filter.ColumnCheck.RefTableCheck.Storage.RecordLabel()),
            FilterKind.Set => new ComboBox()
            {
                Label = filter.ColumnCheck.RefTableCheck.Storage.RecordLabel(),
                Highlight = true,
                Children = [
                    new ComboBoxItem()
                    {
                        Bindings = b =>
                        {
                            // the value is the code, which only the item template can say - and with it the name path
                            b.SetBinding(nameof(ComboBoxItem.Content), new Bind(filter.ColumnCheck.RefTableCheck.Storage.ChoiceProperty ?? Constants.FieldNames.Name));
                            b.SetBinding(nameof(ComboBoxItem.Value), new Bind(Constants.FieldNames.Id));
                        }
                    }
                ],
                Bindings = b =>
                {
                    b.SetBinding(nameof(ComboBox.ItemsSource),
                        new Bind(filter.ColumnCheck.RefTableCheck.Storage.CollectionName));
                    b.SetBinding(nameof(ComboBox.Value), new Bind($"Parent.Filter.{filter.Name}"));
                }
            },
            /* The one filter whose candidates are not data: the roles are a closed set of the
             * platform, so the items are written out here and no recordset carries them. 'All' is
             * written out with them for the same reason - a set gets that row from the deploy,
             * this list has no deploy to get it from.
             *
             * The keys name the set, as a value's do ('@[{Model}.{Id}]'): two enums with a member
             * called 'Initial' must not collapse into one translation.
             */
            FilterKind.Role => new ComboBox()
            {
                Label = $"@[{nameof(StateRole)}]",
                Highlight = true,
                Children = [
                    // 'All' is written out with them: a set is given that row by the deploy, and
                    // this list has no deploy to be given anything by
                    new ComboBoxItem() { Content = $"@[{nameof(StateRole)}.All]", Value = String.Empty },
                    .. Enum.GetNames<StateRole>().Select(n => new ComboBoxItem()
                    {
                        Content = $"@[{nameof(StateRole)}.{n}]",
                        Value = n
                    })
                ],
                Bindings = b => b.SetBinding(nameof(ComboBox.Value), new Bind($"Parent.Filter.{filter.Name}"))
            },
            // candidates are rows, not a shape: ItemsSource is the root 'Tags' recordset, unprefixed
            FilterKind.Tags => new TagsFilter()
            {
                Label = $"@[{filter.Name}]",
                Placeholder = "@[Filter.Tag.All]",
                Bindings = b =>
                {
                    b.SetBinding(nameof(TagsFilter.Value), new Bind($"Parent.Filter.{filter.Name}"));
                    b.SetBinding(nameof(TagsFilter.ItemsSource), new Bind(filter.Name));
                }
            },
            _ =>
                throw new InvalidOperationException($"Invalid filter kind '{filter.Kind}'")
        };
    }

    UIElementBase ElementToControl(FormElement elem)
    {
        return elem.Is switch
        {
            FormElementKind.Toolbar => new Toolbar(_xamlServiceProvider)
            {
                Children = [.. elem.Commands.Select(c => ToolbarControl(c, CommandScope.Grid))]
            },
            FormElementKind.DataGrid => new DataGrid()
            {
                FixedHeader = true,
                Sort = true,
                Bindings = b =>
                {
                    b.SetBinding(nameof(DataGrid.ItemsSource), new Bind("Parent.ItemsSource"));
                },
                Columns = [.. IndexColumnsXaml(Table, elem.Members)]
            },
            // the whole tree is in the model: bound to the collection itself, not to a collection view
            FormElementKind.TreeGrid => new TreeGrid()
            {
                Hover = true,
                StickyHeaders = true,
                Height = Length.FromString("100%"),
                GridLines = GridLinesVisibility.Horizontal,
                ItemsProperty = Constants.FieldNames.Items,
                Bindings = b => b.SetBinding(nameof(TreeGrid.ItemsSource), new Bind(Table.CollectionName)),
                Columns = [.. elem.Members.Select(m => m.ColumnCheck).Select((col, ix) => new TreeGridColumn()
                {
                    Header = col.Header,
                    // the first column carries the expand toggle
                    ShowButton = ix == 0,
                    Fit = col.IsKey,
                    Wrap = col.IsKey ? WrapMode.NoWrap : WrapMode.Default,
                    Bindings = b => b.SetBinding(nameof(TreeGridColumn.Content),
                        new Bind(col.DisplayPath) { DataType = col.Type.ToXamlDataType() })
                })]
            },
            FormElementKind.Pager => new Pager()
            {
                Bindings = b => b.SetBinding(nameof(Pager.Source), new Bind("Parent.Pager"))
            },
            FormElementKind.Group => CreateGroupPanel(elem),
            FormElementKind.Tabs => new Grid(_xamlServiceProvider)
            {
                Rows = RowDefinitions.FromString("Auto,1*"),
                MinHeight = Length.FromString("0"),
                Height = Length.FromString("100%"),
                Children = [
                    new TabBar()
                    {
                        Bindings = b => b.SetBinding(nameof(TabBar.Value), new Bind($"{Table.Model}.{elem.TabState}")),
                        Buttons = [.. elem.Elements.Select<FormElement, TabButton>(tab =>
                            new TabButton() {
                                // caption keys off the part the user sees named - the page, the kind,
                                // or the collection when there are none
                                Content = $"@[{tab.Name ?? tab.Kind ?? tab.Scope}]",
                                ActiveValue= tab.TabValue,
                                // a count of rows; a page of the record has none
                                Bindings = tab.RowSet == null ? null
                                    : b => b.SetBinding(nameof(TabButton.Badge), new Bind($"{Table.Model}.{tab.RowSet}.Count"))
                            })
                        ]
                    },
                    CreateTabsScope(elem)
               ]
            },
            FormElementKind.Filters => new Panel()
            {
                Collapsible = true,
                Header = "@[Filters]",
                Style = PaneStyle.Transparent,
                Children = [.. elem.BakedFilters.Select(CreateFilterControl)]
            },
            FormElementKind.Taskpad => new Taskpad()
            {
                Children = [.. elem.Elements.Select(ElementToControl)]
            },
            _ => throw new InvalidOperationException($"Invalid control {elem.Is}")
        };
    }
    /* A group lays out members and groups alike: 'fields' are the editors it carries itself,
     * 'elements' the groups under it - a row of two columns is one of these inside another, and
     * that is the ordinary way to lay out a card. Fields come first because the file is read top to
     * bottom and they are written first; two keys cannot interleave, so the order is decided once
     * here rather than guessed per form.
     *
     * A nested group is never scoped - CheckElement refuses a scope anywhere but on a tab - so what
     * it inherits is the record's own, the same thing the group above it reads.
     */
    FlowPanel CreateGroupPanel(FormElement elem)
    {
        var inherits = InheritsOf(elem);
        return new FlowPanel(_xamlServiceProvider)
        {
            Axis = elem.Axis == FlowAxis.Columns ? Xaml.FlowAxis.Columns : Xaml.FlowAxis.Rows,
            LabelAt = elem.LabelAt == LabelAt.Top ? FlowLabelAt.Top : FlowLabelAt.Left,
            Children = [
                .. elem.Members.Select(m => MemberControl(m, Card, inherits)),
                .. elem.Elements.Select(ElementToControl)
            ]
        };
    }

    /* ONE table from the type of a column to the control that edits it, read for the card and for
     * a row of a collection alike. The arms read Reach where the place matters - a label, a width,
     * the lines of a memo, a basis shown in a header and picked in a row - and nothing else about the
     * place is decided here. It used to be two tables, one per place, and they drifted on what they
     * never meant to decide differently: a boolean in a row was edited as text, a memo in a row lost
     * its lines, a document in a row was a text box over an object.
     */
    UIElementBase Editor(TableColumn column, Reach at, Dictionary<String, InheritDescriptor[]> inherits, String? typedUnder = null)
    {
        var valueBind = new Bind($"{at.Prefix}{column.ModelName}")
        {
            DataType = column.Type.ToXamlDataType(),
        };
        var label = at.InRow ? null : column.Header;
        var cssClass = column.Type.ToXamlSemanticClass();
        // what rides with the record - a set's candidates, an operation's - from the model's own root
        String Candidates() => $"{at.Root}{column.RefTableCheck.Storage.CollectionName}";

        /* A closed set of the platform, stored by name: the items are the enum's members, the text
         * their localization keys - the same keys the tree sends.
         */
        ComboBox ClosedSet<T>() where T : struct, Enum => new()
        {
            Label = label,
            Children = [.. Enum.GetNames<T>().Select(n => new ComboBoxItem()
            {
                Content = $"@[{column.Name}.{n}]",
                Value = n
            })],
            Bindings = b => b.SetBinding(nameof(ComboBox.Value), valueBind)
        };

        // the chart's own columns; an author field of the same name elsewhere is an ordinary string
        if (at.Scope.Kind == TableKind.AccPlan && column.Name == Constants.FieldNames.AccountType)
            return ClosedSet<AccountType>();
        if (at.Scope.Kind == TableKind.AccPlan && column.Name == Constants.FieldNames.NormalBalance)
            return ClosedSet<NormalBalance>();

        return column.Type switch
        {
            // a row's number, drawn and never typed
            ColumnType.RowNumber => new TableCell()
            {
                Align = TextAlign.Right,
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(TableCell.Content), new Bind(column.Name) { DataType = DataType.Number })
            },
            /* A width on the card, for the same reason the colour has one: a date is a control of a
             * known size, and in a row everything that names no width takes the leftover. In a cell
             * the column decides.
             */
            ColumnType.Date => new DatePicker()
            {
                Label = label,
                //Width = at.InRow ? null : Length.FromString("15rem"),
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(DatePicker.Value), valueBind)
            },
            // the card's title field, first in its tab order; in a cell one of the row's own
            ColumnType.Name when at.InRow => new TextBox()
            {
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(TextBox.Value), valueBind)
            },
            ColumnType.Name => new TextBox()
            {
                Label = label,
                Bold = true,
                TabIndex = 1,
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(TextBox.Value), valueBind)
            },
            // a cell is one line; the card gives a memo its three
            ColumnType.Memo => new TextBox()
            {
                Label = label,
                Multiline = !at.InRow,
                Rows = at.InRow ? null : 3,
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(TextBox.Value), valueBind)
            },
            /* One implicit operation IS the document, so its name is the page's title. A list is what
             * the user switches between, so it is picked like a set's value: the candidates ride with
             * the record (SqlBuilderPlain), the value is the element, and the title is the document's
             * (DocumentPageXaml).
             */
            ColumnType.Operation when Endpoint.Declaration.OperationDeclarations.Count > 0 => new ComboBox()
            {
                Label = label,
                Children = [
                    new ComboBoxItem()
                    {
                        Bindings = b =>
                        {
                            b.SetBinding(nameof(ComboBoxItem.Content), new Bind(Constants.FieldNames.Name));
                            b.SetBinding(nameof(ComboBoxItem.Value), new Bind());
                        }
                    }
                ],
                Bindings = b =>
                {
                    b.SetBinding(nameof(ComboBox.ItemsSource), new Bind(Candidates()));
                    b.SetBinding(nameof(ComboBox.Value), valueBind);
                }
            },
            ColumnType.Operation => new Header()
            {
                Bindings = b => b.SetBinding(nameof(Header.Content), new Bind($"{at.Prefix}{column.Name}.Name"))
            },
            /* The control the tags dialog has picked a colour with all along, so the vocabulary and
             * what draws it are the same on both roads. Compact in a cell - the tags dialog's own shape.
             */
            ColumnType.Color => new ColorPicker()
            {
                Label = label,
                Compact = at.InRow,
                Width = at.InRow ? null : Length.FromString("8rem"),
                CssClass = cssClass,
                Bindings = b => b.SetBinding(nameof(ColorPicker.Value), valueBind)
            },
            // in a header set by birth and by nothing else: shown, not picked; in a row picked - an allocation over several
            ColumnType.BasedOn when !at.InRow => DocumentHyperlink($"{at.Prefix}{column.Name}"),
            // written by the post, never picked - and there is nothing to pick from: a link to its writer, as in the grid
            ColumnType.Moniker => MonikerHyperlink($"{at.Prefix}{column.Name}"),
            ColumnType.Ref or ColumnType.Company or ColumnType.Owner or ColumnType.Document or ColumnType.Account
                or ColumnType.BasedOn or ColumnType.User =>
                RefSelector(column, at, inherits, column.RefTableCheck.Storage.ChoiceProperty, label, cssClass),
            // the folders of this endpoint are its own actions: Folder turns the url into browsefolder / fetchfolder
            ColumnType.Folder => new SelectorSimple()
            {
                Label = label,
                CssClass = cssClass,
                Url = Endpoint.Path,
                Folder = true,
                Bindings = b => b.SetBinding(nameof(SelectorSimple.Value), valueBind)
            },
            /* The set arrives with the record, so there is nothing to browse - the same reason the
             * filter is a ComboBox. The value is the ELEMENT and not its Id: what the property holds
             * stays an object, resolved through the map like every other reference, so the save reads
             * its Id the way it does for all of them. That is the combo's own default with no item
             * template, so none is written - only DisplayProperty, and that only when the set is chosen
             * by another column than its Name. The filter is the opposite case and for its own reason -
             * there the value IS the code.
             */
            // the whole list rides with the record, as an enum's does; what it adds is the colour
            ColumnType.State => StatePicker(Candidates(), column.RefTableCheck.Storage.ChoiceProperty, valueBind, new Bind(),
                label: label, cssClass: cssClass),
            ColumnType.Enum => new ComboBox()
            {
                Label = label,
                CssClass = cssClass,
                DisplayProperty = column.RefTableCheck.Storage.ChoiceProperty,
                Bindings = b =>
                {
                    b.SetBinding(nameof(ComboBox.ItemsSource), new Bind(Candidates()));
                    b.SetBinding(nameof(ComboBox.Value), valueBind);
                }
            },
            /* A blank number on a new card reads as something forgotten, so the box says who will
             * fill it. A placeholder and not a value: it is what a field shows INSTEAD of one, and
             * the number arrives on save - writing anything into the binding would send that text
             * back as a number the user typed.
             *
             * Only where a numbering is declared. The same column without one is numbered by hand,
             * and '(Auto)' there is a promise nobody keeps.
             */
            ColumnType.Autonum => new TextBox()
            {
                Label = label,
                CssClass = cssClass,
                Placeholder = String.IsNullOrEmpty(Endpoint.Declaration.Autonum)
                    ? null
                    : "@[Autonum.Auto]",
                Bindings = b => b.SetBinding(nameof(TextBox.Value), valueBind)
            },
            // the url is the endpoint: its doors are the Image fields, the bound property is the door key
            ColumnType.Image => new BlobImage()
            {
                Url = Endpoint.Path,
                Height = Length.FromString("10rem"),
                Bindings = b => b.SetBinding(nameof(BlobImage.Value), valueBind)
            },
            ColumnType.Done or ColumnType.Boolean => new CheckBox()
            {
                Label = label,
                Bindings = b => b.SetBinding(nameof(CheckBox.Value), valueBind)
            },
            // a rule's member is an amount (DeclarationBake.BuildVat), so this arm is the one that gates
            _ => new TextBox()
            {
                Label = label,
                Align = column.Type.ToXamlAlign(),
                CssClass = cssClass,
                Bindings = b =>
                {
                    b.SetBinding(nameof(TextBox.Value), valueBind);
                    if (typedUnder != null)
                        b.SetBinding(nameof(TextBox.Disabled), new Bind($"!{typedUnder}"));
                }
            }
        };
    }
}
