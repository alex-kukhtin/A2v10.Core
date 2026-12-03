// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal class AccountTurnoverReportPage(ReportMetadata report, String label, ReportGrouping grouping) : ReportPage(report, label, grouping)
{
    /* The layout of the hand-written account turnover: the tree of the groups picked; the opening
     * balance as a debit/credit pair; the debit turnover by corresponding account and its total, the
     * credit one likewise; the closing pair. The corresponding accounts are data: a column per key of
     * the cross, the same on every row and level (the reader gives every node an array of all the keys).
     */
    public override UIElement CreatePage()
    {
        static SheetCell Sum(String path, Boolean bold = false) => new()
        {
            Align = TextAlign.Right,
            Bold = bold ? true : null,
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path))
        };

        static SheetCell Text(String content, Int32? colSpan = null, Int32? rowSpan = null) => new()
        {
            Content = content,
            ColSpan = colSpan,
            RowSpan = rowSpan
        };

        // a cell per corresponding account, bound inside the cross array of the row
        static SheetCellGroup Cross(String source, SheetCell cell) => new()
        {
            Cells = { cell },
            Bindings = b => b.SetBinding(nameof(SheetCellGroup.ItemsSource), new Bind(source))
        };

        static SheetCell Spanned(String content, String span) => new()
        {
            Content = content,
            Bindings = b => b.SetBinding(nameof(SheetCell.ColSpan), new Bind(span))
        };

        // the numbers of a node, the total row's under RepData.
        static ISheetCell[] Numbers(String prefix) => [
            Sum($"{prefix}DtStart"), Sum($"{prefix}CtStart"),
            Cross($"{prefix}DtCross", Sum("Sum")), Sum($"{prefix}DtSum", bold: true),
            Cross($"{prefix}CtCross", Sum("Sum")), Sum($"{prefix}CtSum", bold: true),
            Sum($"{prefix}DtEnd"), Sum($"{prefix}CtEnd")
        ];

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
                            // the totals of the turnover colored by side, the cross columns before each repeat as the data does
                            Columns = [
                                new SheetColumn() { Width = Length.FromString("16px") },
                                new SheetColumn() { Width = Length.FromString("4rem") },
                                new SheetColumn() { MinWidth = Length.FromString("20rem") },
                                new SheetColumn("Auto"), new SheetColumn("Auto"),
                                new SheetColumnGroup() {
                                    Columns = { new SheetColumn("Auto") },
                                    Bindings = b => b.SetBinding(nameof(SheetColumnGroup.ItemsSource), new Bind("RepData.DtCross"))
                                },
                                new SheetColumn("Auto+G"),
                                new SheetColumnGroup() {
                                    Columns = { new SheetColumn("Auto") },
                                    Bindings = b => b.SetBinding(nameof(SheetColumnGroup.ItemsSource), new Bind("RepData.CtCross"))
                                },
                                new SheetColumn("Auto+R"),
                                new SheetColumn("Auto"), new SheetColumn("Auto")
                            ],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Cells = [
                                                Text(String.Empty, rowSpan: 2),
                                                Text(String.Join(" / ", _grouping.Grouping.Select(g => g.LocalizeLabel())), colSpan: 2, rowSpan: 2),
                                                Text("@[TrialBalance.Start]", colSpan: 2),
                                                Spanned("@[AccountTurnover.Debit]", "RepData.$DtCrossSpan"),
                                                Spanned("@[AccountTurnover.Credit]", "RepData.$CtCrossSpan"),
                                                Text("@[TrialBalance.End]", colSpan: 2)
                                            ]
                                        },
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Cells = [
                                                Text("@[Debit]"), Text("@[Credit]"),
                                                Cross("RepData.DtCross", new SheetCell() {
                                                    Align = TextAlign.Center,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("Key"))
                                                }),
                                                Text("@[Total]"),
                                                Cross("RepData.CtCross", new SheetCell() {
                                                    Align = TextAlign.Center,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("Key"))
                                                }),
                                                Text("@[Total]"),
                                                Text("@[Debit]"), Text("@[Credit]")
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Total,
                                            Cells = [
                                                Text("@[Total]", colSpan: 3),
                                                ..Numbers("RepData.")
                                            ]
                                        }
                                    ]
                                },
                                new SheetTreeSection() {
                                    Bindings = b => b.SetBinding(nameof(SheetSection.ItemsSource), new Bind("RepData.Items")),
                                    Children = [
                                        new SheetRow() {
                                            Cells = [
                                                new SheetGroupCell(),
                                                new SheetCell() {
                                                    GroupIndent = true,
                                                    ColSpan = 2,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("$groupName"))
                                                },
                                                ..Numbers(String.Empty)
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
