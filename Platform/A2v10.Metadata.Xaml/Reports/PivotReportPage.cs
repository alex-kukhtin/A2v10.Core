// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

/* The tree of the groups picked, a column per value of the key across (the cross of a row, the same keys on every
 * row - the reader gives each node all of them), and the edge column. Across time a stock's edge is the balance at
 * the other end of the period, so its side and its header follow the number picked (PivotReportBuilder's template:
 * $EdgeFirst, $EdgeLabel); across a dimension it is the total on the right.
 */
internal class PivotReportPage(ReportMetadata report, String label, ReportGrouping grouping) : ReportPage(report, label, grouping)
{
    const String Cells = "Cells";

    public override UIElement CreatePage()
    {
        var time = _grouping.Cols!.Time != null;

        static SheetCell Sum(String path, String? visible = null) => new()
        {
            Align = TextAlign.Right,
            Bindings = b =>
            {
                b.SetBinding(nameof(SheetCell.Content), new BindSum(path));
                if (visible != null)
                    b.SetBinding(nameof(SheetCell.If), new Bind(visible));
            }
        };

        static SheetCell Text(String content, Int32? colSpan = null, Int32? rowSpan = null) => new()
        {
            Content = content,
            ColSpan = colSpan,
            RowSpan = rowSpan
        };

        static SheetCellGroup Cross(String source, SheetCell cell) => new()
        {
            Cells = { cell },
            Bindings = b => b.SetBinding(nameof(SheetCellGroup.ItemsSource), new Bind(source))
        };

        // the cells of a node and its edge, the total row's under RepData.
        ISheetCell[] Numbers(String prefix) => time
            ? [Sum($"{prefix}Edge", $"{prefix}$EdgeFirst"), Cross($"{prefix}{Cells}", Sum("Value")), Sum($"{prefix}Edge", $"!{prefix}$EdgeFirst")]
            : [Cross($"{prefix}{Cells}", Sum("Value")), Sum($"{prefix}Edge")];

        SheetCell EdgeHeader(String visible) => new()
        {
            RowSpan = 2,
            Bindings = b =>
            {
                b.SetBinding(nameof(SheetCell.Content), new Bind("RepData.$EdgeLabel"));
                b.SetBinding(nameof(SheetCell.If), new Bind(visible));
            }
        };

        ISheetCell[] headerCells = [
            Text(String.Empty, rowSpan: 2),
            Text(String.Join(" / ", _grouping.Grouping.Select(g => g.LocalizeLabel())), colSpan: 2, rowSpan: 2),
            .. time ? [EdgeHeader("RepData.$EdgeFirst")] : Array.Empty<ISheetCell>(),
            new SheetCell() {
                Align = TextAlign.Center,
                Bindings = b => {
                    b.SetBinding(nameof(SheetCell.Content), new Bind("Root.$CellLabel"));
                    b.SetBinding(nameof(SheetCell.ColSpan), new Bind($"RepData.${Cells}Span"));
                }
            },
            time ? EdgeHeader("!RepData.$EdgeFirst") : Text("@[Total]", rowSpan: 2)
        ];

        SheetColumn Edge(String? visible) => new("Auto+G")
        {
            Bindings = visible == null ? null : b => b.SetBinding(nameof(SheetColumn.If), new Bind(visible))
        };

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
                                new SheetColumn() { Width = Length.FromString("16px") },
                                new SheetColumn() { Width = Length.FromString("4rem") },
                                new SheetColumn() { MinWidth = Length.FromString("20rem") },
                                .. time ? [Edge("RepData.$EdgeFirst")] : Array.Empty<SheetColumn>(),
                                new SheetColumnGroup() {
                                    Columns = { new SheetColumn("Auto") },
                                    Bindings = b => b.SetBinding(nameof(SheetColumnGroup.ItemsSource), new Bind($"RepData.{Cells}"))
                                },
                                Edge(time ? "!RepData.$EdgeFirst" : null)
                            ],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() { Style = RowStyle.Header, Cells = [.. headerCells] },
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Cells = [
                                                Cross($"RepData.{Cells}", new SheetCell() {
                                                    Align = TextAlign.Center,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("Name"))
                                                })
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Total,
                                            Cells = [Text("@[Total]", colSpan: 3), .. Numbers("RepData.")]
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
                                                .. Numbers(String.Empty)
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

    /* The tab of the measures: one measure, then one number of a cell, each a radio bound to the echo
     * (Filter.Data, Filter.Cell) - the template sends them as they stand.
     */
    protected override UIElement CreateDataPane()
    {
        static Radio Pick(String label, String value, String path) => new()
        {
            Label = label,
            CheckedValue = value,
            Bindings = b => b.SetBinding(nameof(Radio.Value), new Bind(path))
        };
        // one measure is no choice: it stands in the header of the cells, and a lone radio asks nothing
        var measures = _grouping.TypedReportItems(ReportItemKind.Data).ToList();
        // the spacing of an item of the grouping tab's List (.a2-list-item: 8px 8px 8px 6px and a 4px border), so the tabs line up
        return new StackPanel()
        {
            Gap = GapSize.FromString("16px"),
            Padding = Thickness.FromString("8px,8px,8px,10px"),
            Children = [
                .. measures.Count < 2 ? [] : measures.Select(d => (UIElementBase) Pick(d.LocalizeLabel(), d.Column, $"Filter.{BaseReportBuilder.DataChoice}"))
                    .Prepend(new Header() { Content = "@[Pivot.Data]", Size = ControlSize.Small }),
                new Header() { Content = "@[Pivot.Cell]", Size = ControlSize.Small },
                .. Enum.GetValues<PivotCell>().Select(c => Pick(PivotReportBuilder.CellLabel(c), ReportMetadata.CellName(c), $"Filter.{ReportGrouping.CellChoice}"))
            ]
        };
    }
}
