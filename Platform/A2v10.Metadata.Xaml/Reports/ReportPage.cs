// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;

using A2v10.Xaml;
using A2v10.System.Xaml;

namespace A2v10.Metadata;

/* The page of a report, the XAML half of a report type; the query and the template are the builder's
 * (BaseReportBuilder). Drawn from the declaration and the picks of the url - a ReportGrouping of its
 * own, built from the same query the builder's is, so the two cannot see different picks.
 */
internal abstract class ReportPage(ReportMetadata report, String label, ReportGrouping grouping)
{
    protected readonly ReportMetadata _report = report;
    // the localization key of the title, MetadataExtensions.ReportLabel - the page, the sheet and the exported file
    protected readonly String _label = label;
    protected readonly ReportGrouping _grouping = grouping;
    protected readonly IServiceProvider _xamlServiceProvider = new XamlServiceProvider();

    /* The page half of what a report TYPE means; the query half is BaseReportBuilder.Create. The
     * validator builds both for every report, so a type taught to one of the two fails there.
     */
    internal static ReportPage Create(ReportEndpointMetadata endpoint, ExpandoObject prms)
    {
        var grouping = new ReportGrouping(endpoint.Report, endpoint.Surface, prms);
        var label = MetadataExtensions.ReportLabel(endpoint.Name);
        return endpoint.Report.Type switch
        {
            ReportType.Turnover => new TurnoverReportPage(endpoint.Report, label, grouping),
            ReportType.TrialBalance => new TrialBalanceReportPage(endpoint.Report, label, grouping),
            ReportType.Chessboard => new ChessboardReportPage(endpoint.Report, label, grouping),
            ReportType.AccountTurnover => new AccountTurnoverReportPage(endpoint.Report, label, grouping),
            ReportType.AccountSchema => new AccountSchemaReportPage(endpoint.Report, label, grouping),
            ReportType.AccountEntries => new AccountEntriesReportPage(endpoint.Report, label, grouping, endpoint.Surface),
            ReportType.AccountCard => new AccountCardReportPage(endpoint.Report, label, grouping, endpoint.Surface),
            ReportType.BalanceCheck => new BalanceCheckReportPage(endpoint.Report, label, grouping, endpoint.Surface),
            ReportType.Pivot => new PivotReportPage(endpoint.Report, label, grouping),
            _ => throw new NotImplementedException($"Invalid Report type '{endpoint.Report.Type}' for {endpoint.Path}")
        };
    }

    public abstract UIElement CreatePage();

    /* A turnover: the number, and a choice of the reports behind it when the report names any - always a
     * popover, a click alone opens nothing. 'entries' fit every row; a 'drilldown' report shows on the rows
     * of its accounts ($drilldownN of the row, TrialBalanceReportBuilder). 'row' is the node a command is
     * handed (BaseReportBuilder.OpenFunction); an item is named as the menu names the report.
     */
    protected SheetCell TurnoverCell(String path, String row)
    {
        String RowPath(String name) => row.Length == 0 ? name : $"{row}.{name}";

        Hyperlink Item(String target, String command, String? fits) => new()
        {
            Content = MetadataExtensions.ReportLabel(target.Split('/')[^1]),
            Wrap = WrapMode.NoWrap,
            Bindings = b =>
            {
                var open = new BindCmdExec(command);
                open.BindImpl.SetBinding(nameof(BindCmd.Argument), row.Length == 0 ? new Bind() : new Bind(row));
                b.SetBinding(nameof(Hyperlink.Command), open);
                if (fits != null)
                    b.SetBinding(nameof(Hyperlink.If), new Bind(RowPath(fits)));
            }
        };

        var drilldown = _report.DrilldownTargets;
        if (_report.Entries.Count == 0 && drilldown.Count == 0)
            return new SheetCell() { Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path)) };
        return new SheetCell()
        {
            Content = new Popover()
            {
                Background = PopoverBackgroundStyle.White,
                Bindings = b => b.SetBinding(nameof(Popover.Text), new BindSum(path)),
                Content = new StackPanel()
                {
                    Gap = GapSize.FromString("4px"),
                    Padding = Thickness.FromString("4px"),
                    Children = [
                        .. _report.Entries.Select((t, i) => Item(t, ReportMetadata.EntriesCommand(i), null)),
                        .. drilldown.Select((t, i) => Item(t, ReportMetadata.DrilldownCommand(i), ReportMetadata.DrilldownFits(i)))
                    ]
                }
            }
        };
    }


    protected Toolbar CreateToolbar()
    {
        return new Toolbar(_xamlServiceProvider)
        {
            CssClass = "report-toolbar bg-primary",
            Children = [
                new Button()
                    {
                        Icon = Icon.PlayOutline,
                        Content = "@[Report.Run]",
                        Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmdExec("generate"))
                    },
                    new Separator(),
                    new Button()
                    {
                        Icon = Icon.Print,
                        Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmd() { Command = CommandType.Print })
                    },
                    new Button()
                    {
                        Icon = Icon.ExportExcel,
                        Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmd() {
                            Command = CommandType.ExportTo,
                            Format = ExportToFormat.Excel,
                            FileName = _label
                        })
                    },
                    new ToolbarAligner(),
                    new Alert() {
                        Style = AlertStyle.Warning,
                        DropShadow = ShadowStyle.Shadow1,
                        Margin = Thickness.FromString("0,.5rem,0,0"),
                        Bindings = b => b.SetBinding(nameof(Alert.If), new Bind("Root.$AlertVisible")),
                        Content = new Text() 
                        {
                            Inlines = [
                                new Span() { Space = SpaceMode.After, Content = "@[Report.Param.Changed]" },
                                new Hyperlink() {
                                    Content = "@[Report.RunNow]",
                                    Bindings = b => b.SetBinding(nameof(Hyperlink.Command), new BindCmdExec("generate"))
                                },
                            ]
                        }
                    }
            ]
        };
    }
    protected Taskpad CreateTaskpad()
    {
        IEnumerable<UIElement> filters()
        {
            yield return new PeriodPicker()
            {
                Label = "@[Period]",
                Placement = DropDownPlacement.BottomRight,
                Display = DisplayMode.Name,
                Bindings = b => {
                    b.SetBinding(nameof(PeriodPicker.Value), new Bind("Filter.Period"));
                    b.SetBinding(nameof(PeriodPicker.Description), new Bind("Filter.Period.Name"));
                }
            };

            foreach (var r in _grouping.TypedReportItems(ReportItemKind.Filter))
            {
                yield return new SelectorSimple()
                {
                    Label = r.LocalizeLabel(),
                    Url = r.Endpoint,
                    ShowClear = true,
                    Highlight = true,
                    // empty is 'all' only where a run takes it; a required filter left empty is refused, so it asks -
                    // in the target's word, as the '.All' of a facet
                    Placeholder = _report.Required.Contains(r.Column) ? $"@[{r.Target!.Model}.Choose]" : $"@[{r.Column}.AllData]",
                    Bindings = b =>
                    {
                        b.SetBinding(nameof(SelectorSimple.Value), new Bind($"Filter.{r.Column}"));
                    }
                };
            }
        }
        if (!_report.ChoosesGroups && !_report.ChoosesData)
            return new Taskpad()
            {
                CssClass = "report-taskpad bg-primary",
                Width = Length.FromString("24rem"),
                Children = [
                    new Grid(_xamlServiceProvider) {
                        Children = [..filters()],
                    }
                ]
            };

        // the filters, then a tab per axis the type lets the user choose on
        List<(String Value, String Label, Func<UIElement> Pane)> tabs = [("", "@[Filters]", () => new Grid(_xamlServiceProvider) { Children = [.. filters()] })];
        if (_report.ChoosesGroups)
            tabs.Add(("g", "@[Grouping]", CreateGroupingPane));
        if (_report.ChoosesData)
            tabs.Add(("d", "@[Data]", CreateDataPane));

        return new Taskpad()
        {
            CssClass = "report-taskpad bg-primary",
            Width = Length.FromString("24rem"),
            Children = [
                new Grid(_xamlServiceProvider)
                    {
                        Padding = Thickness.FromString("0"),
                        Children = [
                            new TabBar() {
                                Margin = Thickness.FromString("-9px,0,0,11px"),
                                Bindings = b => b.SetBinding(nameof(TabBar.Value), new Bind("Filter.Tab")),
                                Buttons = [.. tabs.Select(t => new TabButton() { ActiveValue = t.Value, Content = t.Label })]
                            },
                            new Switch() {
                                Bindings = b => b.SetBinding(nameof(Switch.Expression), new Bind("Filter.Tab")),
                                Cases = [.. tabs.Select(t => new Case() { Value = t.Value, Children = [t.Pane()] })]
                            }
                        ]
                    }
            ]
        };
    }

    private Grid CreateGroupingPane()
    {
        var cmdUp = new BindCmd()
        {
            Command = CommandType.MoveSelected,
            CommandName = "up"
        };
        var cmdDown = new BindCmd()
        {
            Command = CommandType.MoveSelected,
            CommandName = "down"
        };
        cmdUp.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind("GroupingInfo"));
        cmdDown.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind("GroupingInfo"));

        return new Grid(_xamlServiceProvider)
        {
            Gap = GapSize.FromString("0"),
            AlignItems = AlignItem.Stretch,
            Columns = [
                new ColumnDefinition() { Width = GridLength.FromString("1*") },
                new ColumnDefinition() { Width = GridLength.FromString("Auto") }
            ],
            Children = [
                new List() {
                    Bindings = b => b.SetBinding(nameof(List.ItemsSource), new Bind("GroupingInfo")),
                    Width = Length.FromString("100%"),
                    Content = [
                        new StackPanel()
                        {
                            Gap = GapSize.FromString("6"),
                            Orientation = Orientation.Horizontal,
                            AlignItems = AlignItems.Center,
                            Children = [
                                new CheckBox() {
                                    Bindings = b => b.SetBinding(nameof(CheckBox.Value), new Bind("Checked"))
                                },
                                new Span() {
                                    Bindings = b => b.SetBinding(nameof(Span.Content), new Bind("Label"))
                                }
                            ]
                        }
                    ]
                },
                new Toolbar(_xamlServiceProvider) {
                    Orientation = ToolbarOrientation.Vertical,
                    Children = [
                        new Button() {
                            Icon = Icon.ArrowUp,
                            Bindings = b => b.SetBinding(nameof(Button.Command), cmdUp),
                        },
                        new Button() {
                            Icon = Icon.ArrowDown,
                            Bindings = b => b.SetBinding(nameof(Button.Command), cmdDown),
                        }
                    ]
                }
            ]
        };
    }

    // the measures the type lets the user choose, a tick each
    protected virtual UIElement CreateDataPane()
    {
        var cmdUp = new BindCmd()
        {
            Command = CommandType.MoveSelected,
            CommandName = "up"
        };
        var cmdDown = new BindCmd()
        {
            Command = CommandType.MoveSelected,
            CommandName = "down"
        };
        cmdUp.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind("DataInfo"));
        cmdDown.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind("DataInfo"));

        return new Grid(_xamlServiceProvider)
        {
            Gap = GapSize.FromString("0"),
            AlignItems = AlignItem.Stretch,
            Columns = [
                new ColumnDefinition() { Width = GridLength.FromString("1*") },
                new ColumnDefinition() { Width = GridLength.FromString("Auto") }
            ],
            Children = [
                new List() {
                    Bindings = b => b.SetBinding(nameof(List.ItemsSource), new Bind("DataInfo")),
                    Width = Length.FromString("100%"),
                    Content = [
                        new StackPanel()
                        {
                            Gap = GapSize.FromString("6"),
                            Orientation = Orientation.Horizontal,
                            AlignItems = AlignItems.Center,
                            Children = [
                                new CheckBox() {
                                    Bindings = b => b.SetBinding(nameof(CheckBox.Value), new Bind("Checked"))
                                },
                                new Span() {
                                    Bindings = b => b.SetBinding(nameof(Span.Content), new Bind("Label"))
                                }
                            ]
                        }
                    ]
                },
                new Toolbar(_xamlServiceProvider) {
                    Orientation = ToolbarOrientation.Vertical,
                    Children = [
                        new Button() {
                            Icon = Icon.ArrowUp,
                            Bindings = b => b.SetBinding(nameof(Button.Command), cmdUp),
                        },
                        new Button() {
                            Icon = Icon.ArrowDown,
                            Bindings = b => b.SetBinding(nameof(Button.Command), cmdDown),
                        }
                    ]
                }
            ]
        };
    }
    protected static EmptyPanel CreateNonRunPanel()
    {
        return new EmptyPanel()
        {
            Icon = Icon.WarningOutline,
            Margin = Thickness.FromString("10rem,0"),
            Content = new Text()
            {
                Inlines = [
                    new Span() { Content = "@[Report.NotYetBuild]", Block = true },
                    new Hyperlink() {
                        Content = "@[Report.RunNow]",
                        Bindings = b => b.SetBinding(nameof(Hyperlink.Command), new BindCmdExec("generate"))
                    }
                ]
            },
            Bindings = b => b.SetBinding(nameof(EmptyPanel.If), new Bind("!Filter.Run")),
        };
    }

    protected IEnumerable<SheetRow> CreateSheetHeader()
    {
        IEnumerable<SheetRow> ParameterRows()
        {
            yield return new SheetRow()
            {
                Style = RowStyle.Parameter,
                Cells = [
                    new SheetCell() {
                        ColSpan = 2,
                        Content = "@[Period]"
                    },
                    new SheetCell() {
                        ColSpan = 4,
                        Bold = true,
                        Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("Filter.Period.Name"))
                    }
                ]
            };
            foreach (var p in _grouping.Filters)
            {
                yield return new SheetRow()
                {
                    Style = RowStyle.Parameter,
                    Cells = [
                        new SheetCell() {
                            ColSpan = 2,
                            Wrap = WrapMode.NoWrap,
                            Content = p.LocalizeLabel()
                        },
                        new SheetCell() {
                            ColSpan = 4,
                            Bold = true,
                            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind($"Filter.{p.Column}.Name"))
                        }
                    ],
                    Bindings = b => b.SetBinding(nameof(SheetRow.If), new Bind($"Filter.{p.Column}.Id"))
                };
            }
        }

        yield return new SheetRow()
        {
            Style = RowStyle.Title,
            Cells = [
                new SheetCell() { 
                    ColSpan = 6,
                    Content = _label
                }
            ]
        };
        foreach (var r in ParameterRows())
            yield return r;
        yield return new SheetRow()
        {
            Style = RowStyle.Divider
        };
    }
}
