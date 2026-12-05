// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal class AccountCardReportPage(ReportMetadata report, String label, ReportGrouping grouping, TableMetadata surface)
    : ReportPage(report, label, grouping)
{
    /* The card of one account, read top down: the opening balance, a row per document and side - the date,
     * the document as a link, the operation, the debit or the credit sum, the balance after it - then the
     * turnover and the closing balance. The turnover pair and the balance pair are columns of their own, so
     * the opening and the closing balance stand under the rows' balance. The document spans two columns, so
     * that the parameters above, a label over two columns, begin their values inside it.
     *
     * The same four columns in currency follow when the report has one (AccountCardReportBuilder.InCurrency),
     * shown while a currency is picked - empty without one.
     */
    public override UIElement CreatePage()
    {
        // Document, Moniker or both, one cell: a row is written by one of them
        var writers = LedgerReportBuilder.WriterColumns(surface);
        var operation = surface.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Operation);
        var inCurrency = AccountCardReportBuilder.InCurrency(_report, surface);
        const String cur = "Cur";

        static SheetCell Sum(String path) => new()
        {
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path))
        };

        static SheetCell Text(String content, Int32 colSpan = 1) => new()
        {
            Content = content,
            ColSpan = colSpan
        };

        // the currency's columns, while one is picked
        static void Picked(XamlElement elem, String property) =>
            elem.SetBinding(property, new Bind($"Root.Filter.{Constants.FieldNames.Currency}.{Constants.FieldNames.Id}"));

        // a pair for the sum and, in currency, the same pair beside it
        IEnumerable<ISheetCell> Both(Func<String, IEnumerable<SheetCell>> cells)
        {
            foreach (var cell in cells(String.Empty))
                yield return cell;
            if (!inCurrency)
                yield break;
            var group = new SheetCellGroup();
            foreach (var cell in cells(cur))
                group.Cells.Add(cell);
            Picked(group, nameof(SheetCellGroup.If));
            yield return group;
        }

        // date, document (two columns), the operation where the ledger has one
        var named = operation == null ? 3 : 4;

        /* A total row: its label over the named columns, its pair under the turnover or under the balance.
         * A balance's label spans the turnover too; the currency's balance pair has its turnover to skip.
         */
        SheetRow Total(String text, String number, Boolean turnover) => new()
        {
            Style = RowStyle.Total,
            Align = TextAlign.Right,
            Wrap = WrapMode.NoWrap,
            Cells = [
                new SheetCell() { Align = TextAlign.Left, ColSpan = turnover ? named : named + 2, Content = text },
                ..Both(p => turnover ? [Sum($"RepData.{p}Dt{number}"), Sum($"RepData.{p}Ct{number}"), Text(String.Empty, 2)]
                    : p.Length == 0 ? [Sum($"RepData.Dt{number}"), Sum($"RepData.Ct{number}")]
                    : [Text(String.Empty, 2), Sum($"RepData.{p}Dt{number}"), Sum($"RepData.{p}Ct{number}")])
            ]
        };

        // as in the trial balance: the balance grey, the turnover white
        const String pairs = "Auto,Auto,Auto+A,Auto+A";
        List<SheetColumn> columns = [.. $"Fit,Fit,Auto{(operation == null ? "" : ",Auto")},{pairs}".Split(',').Select(c => new SheetColumn(c))];
        if (inCurrency)
            foreach (var def in pairs.Split(','))
            {
                var column = new SheetColumn(def);
                Picked(column, nameof(SheetColumn.If));
                columns.Add(column);
            }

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
                            Columns = [.. columns],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Text(String.Empty, named),
                                                Text("@[TrialBalance.Turnover]", 2), Text("@[AccountCard.Balance]", 2),
                                                ..Both(p => p.Length == 0 ? []
                                                    : [Text("@[AccountCard.CurTurnover]", 2), Text("@[AccountCard.CurBalance]", 2)])
                                            ]
                                        },
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Text($"@[{Constants.FieldNames.Date}]"),
                                                Text(writers[0].Header, colSpan: 2),
                                                ..(operation == null ? Array.Empty<SheetCell>() : [Text("@[Operation]")]),
                                                ..Both(_ => [Text("@[Debit]"), Text("@[Credit]"), Text("@[Debit]"), Text("@[Credit]")])
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        Total("@[TrialBalance.Start]", "Start", turnover: false)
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
                                                ..(operation == null ? Array.Empty<SheetCell>() : [new SheetCell() {
                                                    Align = TextAlign.Left,
                                                    Wrap = WrapMode.NoWrap,
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content),
                                                        new Bind($"{operation.Name}.{Constants.FieldNames.Name}"))
                                                }]),
                                                ..Both(p => [Sum($"{p}DtSum"), Sum($"{p}CtSum"), Sum($"{p}DtBalance"), Sum($"{p}CtBalance")])
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        Total("@[TrialBalance.Turnover]", "Sum", turnover: true),
                                        Total("@[TrialBalance.End]", "End", turnover: false)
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
