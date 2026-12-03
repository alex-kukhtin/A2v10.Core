// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal class AccountSchemaReportPage(ReportMetadata report, String label, ReportGrouping grouping) : ReportPage(report, label, grouping)
{
    /* The layout of the hand-written account schema: the account's opening balance, turnover and closing
     * balance, a debit/credit pair each, in three total rows; below them a row per corresponding account
     * with its debit and credit turnover.
     */
    public override UIElement CreatePage()
    {
        static SheetCell Sum(String path) => new()
        {
            Bindings = b => b.SetBinding(nameof(SheetCell.Content), new BindSum(path))
        };

        static SheetCell Text(String content, Int32 colSpan = 1) => new()
        {
            Content = content,
            ColSpan = colSpan
        };

        // the balance has no entries in the period: only the turnover opens them, for the account alone
        SheetRow Total(String label, String number, Boolean turnover = false) => new()
        {
            Style = RowStyle.Total,
            Align = TextAlign.Right,
            Wrap = WrapMode.NoWrap,
            Cells = [
                new SheetCell() { Align = TextAlign.Left, ColSpan = 3, Content = label },
                turnover ? TurnoverCell($"RepData.Dt{number}", "RepData") : Sum($"RepData.Dt{number}"),
                turnover ? TurnoverCell($"RepData.Ct{number}", "RepData") : Sum($"RepData.Ct{number}")
            ]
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
                            Columns = [.. "Fit,Fit,Auto,Auto+A,Auto+A".Split(',').Select(c => new SheetColumn(c))],
                            Header = [..CreateSheetHeader()],
                            Sections = [
                                new SheetSection() {
                                    Children = [
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Wrap = WrapMode.NoWrap,
                                            Cells = [
                                                Text("@[CorrAcc]", colSpan: 3),
                                                Text("@[TrialBalance.Turnover]", colSpan: 2)
                                            ]
                                        },
                                        new SheetRow() {
                                            Style = RowStyle.Header,
                                            Cells = [
                                                Text("@[Code]"), Text("@[Name]", colSpan: 2),
                                                Text("@[Debit]"), Text("@[Credit]")
                                            ]
                                        }
                                    ]
                                },
                                new SheetSection() {
                                    Children = [
                                        Total("@[TrialBalance.Start]", "Start"),
                                        Total("@[TrialBalance.Turnover]", "Sum", turnover: true),
                                        Total("@[TrialBalance.End]", "End")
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
                                                    Bindings = b => b.SetBinding(nameof(SheetCell.Content), new Bind("Id"))
                                                },
                                                new SheetCell() {
                                                    ColSpan = 2,
                                                    Align = TextAlign.Left,
                                                    Wrap = WrapMode.Wrap,
                                                    MinWidth = Length.FromString("20rem"),
                                                    Bindings = b => {
                                                        b.SetBinding(nameof(SheetCell.Content), new Bind("Name"));
                                                        b.SetBinding(nameof(SheetCell.Tip), new Bind("Name"));
                                                    }
                                                },
                                                TurnoverCell("DtSum", String.Empty), TurnoverCell("CtSum", String.Empty)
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
