// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal class AccountEntriesReportPage(ReportMetadata report, String label, ReportGrouping grouping, TableMetadata surface)
    : ReportPage(report, label, grouping)
{
    /* The entries of one account: a row per leg - the date, the document as a link to it, the operation,
     * the corresponding account, the debit or the credit sum; the turnover in the total row above them.
     * The document and the operation are found by type: their names are the author's. The document spans
     * two columns, so that the parameters above, a label over two columns, begin their values inside it.
     */
    public override UIElement CreatePage()
    {
        // Document, Moniker or both, one cell: a row is written by one of them
        var writers = LedgerReportBuilder.WriterColumns(surface);
        var operation = surface.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Operation);

        static SheetCell Sum(String path) => new()
        {
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path))
        };

        static SheetCell Text(String content, Int32 colSpan = 1) => new()
        {
            Content = content,
            ColSpan = colSpan
        };

        static SheetCell Bound(String path, TextAlign align, String? tip = null) => new()
        {
            Align = align,
            Wrap = WrapMode.NoWrap,
            Bindings = b =>
            {
                b.SetBinding(nameof(SheetCell.Content), new Bind(path));
                if (tip != null)
                    b.SetBinding(nameof(SheetCell.Tip), new Bind(tip));
            }
        };

        var corrAcc = Constants.FieldNames.CorrAcc;
        // date, document (two columns), the operation where the ledger has one, corresponding account
        var named = operation == null ? 4 : 5;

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
                            Columns = [.. $"Fit,Fit,Auto{(operation == null ? "" : ",Auto")},Fit,Auto+A,Auto+A".Split(',').Select(c => new SheetColumn(c))],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Text($"@[{Constants.FieldNames.Date}]"),
                                                Text(writers[0].Header, colSpan: 2),
                                                ..(operation == null ? Array.Empty<SheetCell>() : [Text("@[Operation]")]),
                                                Text($"@[{corrAcc}]"),
                                                Text("@[Debit]"), Text("@[Credit]")
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Total,
                                            Align = TextAlign.Right,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                new SheetCell() { Align = TextAlign.Left, ColSpan = named, Content = "@[Total]" },
                                                Sum("RepData.DtSum"), Sum("RepData.CtSum")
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
                                                new SheetCell() {
                                                    Align = TextAlign.Center,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content),
                                                        new Bind(Constants.FieldNames.Date) { DataType = DataType.Date })
                                                },
                                                new SheetCell() {
                                                    Align = TextAlign.Left,
                                                    ColSpan = 2,
                                                    Content = XamlBuilder.WriterHyperlinks(writers)
                                                },
                                                ..(operation == null ? Array.Empty<SheetCell>()
                                                    : [Bound($"{operation.Name}.{Constants.FieldNames.Name}", TextAlign.Left)]),
                                                Bound($"{corrAcc}.{Constants.FieldNames.Id}", TextAlign.Center, $"{corrAcc}.{Constants.FieldNames.Name}"),
                                                Sum("DtSum"), Sum("CtSum")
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
