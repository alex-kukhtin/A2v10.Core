// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal class BalanceCheckReportPage(ReportMetadata report, String label, ReportGrouping grouping, TableMetadata surface)
    : ReportPage(report, label, grouping)
{
    /* Where a balance went to the wrong side: a row per account and object - the account's code, a column per
     * reference of the leg (BalanceCheckReportBuilder.Grain), the first day it went wrong, the worst day and
     * balance, the balance at the end. No total: a worst balance summed over objects means nothing. The
     * company spans two columns, so that the parameters above, a label over two columns, begin their values
     * inside it.
     */
    public override UIElement CreatePage()
    {
        var grain = BalanceCheckReportBuilder.Grain(surface);
        var acc = Constants.FieldNames.Acc;

        static Int32 Span(TableColumn c) => c.Type == ColumnType.Company ? 2 : 1;

        static SheetCell Text(String content, Int32 colSpan = 1) => new() { Content = content, ColSpan = colSpan };

        static SheetCell Number(String path) => new()
        {
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path))
        };

        static SheetCell Day(String path) => new()
        {
            Align = TextAlign.Center,
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind(path) { DataType = DataType.Date })
        };

        static SheetCell Named(String path, TextAlign align, String tip, Int32 colSpan = 1) => new()
        {
            Align = align,
            ColSpan = colSpan,
            Wrap = WrapMode.NoWrap,
            Bindings = b =>
            {
                b.SetBinding(nameof(SheetCell.Content), new Bind(path));
                b.SetBinding(nameof(SheetCell.Tip), new Bind(tip));
            }
        };

        String Name(TableColumn c) => $"{c.Name}.{Constants.FieldNames.Name}";

        return new Page()
        {
            Title = _label,
            CssClass = "report-page",
            UserSelect = true,
            Background = BackgroundStyle.White,
            Toolbar = CreateToolbar(),
            Taskpad = CreateTaskpad(),
            Children = [
                new Block() {
                    CssClass = "sheet-page sheet-report",
                    Children = [
                        new Sheet()
                        {
                            GridLines = GridLinesVisibility.Both,
                            Wrap = WrapMode.NoWrap,
                            Bindings = b => {
                                b.SetBinding(nameof(Sheet.If), new Bind("Filter.Run"));
                                b.SetBinding(nameof(Sheet.Stale), new Bind("Root.$AlertVisible"));
                            },
                            Columns = [
                                new SheetColumn("Fit"),
                                .. grain.SelectMany(c => Span(c) == 2 ? new[] { new SheetColumn("Fit"), new SheetColumn("Auto") } : [new SheetColumn("Auto")]),
                                new SheetColumn("Fit"), new SheetColumn("Fit"),
                                new SheetColumn("Auto+A"), new SheetColumn("Auto+A")
                            ],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Text($"@[{acc}]"),
                                                .. grain.Select(c => Text(c.Header, Span(c))),
                                                Text("@[BalanceCheck.FirstDate]"), Text("@[BalanceCheck.MinDate]"),
                                                Text("@[BalanceCheck.MinBalance]"), Text("@[TrialBalance.End]")
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Bindings = b => b.SetBinding(nameof(SheetSection.ItemsSource), new Bind("RepData.Items")),
                                    Children = [
                                        new SheetRow() {
                                            Align = TextAlign.Right,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Named($"{acc}.{Constants.FieldNames.Id}", TextAlign.Center, $"{acc}.{Constants.FieldNames.Name}"),
                                                .. grain.Select(c => Named(Name(c), TextAlign.Left, Name(c), Span(c))),
                                                Day("FirstDate"), Day("MinDate"),
                                                Number("MinBalance"), Number("End")
                                            ]
                                        }
                                    ]
                                }
                            ]
                        }
                    ]
                },
                CreateNonRunPanel()
            ]
        };
    }
}
