// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal partial class XamlBuilder
{
    internal Container CreateEditXaml(FormMetadata meta)
    {
        return meta.Is switch
        {
            FormKind.Dialog => CreateEditDialogXaml(meta),
            FormKind.Page => CreateDocumentPageXaml(meta),
            _ => throw new NotSupportedException($"FormKind {meta.Is} is not supported")
        };
    }

    // a row the post wrote is shown, never saved (TableMetadata.IsWrittenByPost): its card only closes
    Button[] EditDialogButtons() => Table.IsWrittenByPost
        ? [
            new Button()
            {
                Content = "@[Close]",
                Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmd(nameof(CommandType.Close)))
            }
        ]
        : [
            new Button()
            {
                Content = "@[SaveAndClose]",
                Style = ButtonStyle.Primary,
                Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmd(nameof(CommandType.SaveAndClose)))
            },
            new Button()
            {
                Content = "@[Cancel]",
                Bindings = b => b.SetBinding(nameof(Button.Command), new BindCmd(nameof(CommandType.Close)))
            }
        ];

    internal Dialog CreateEditDialogXaml(FormMetadata meta)
    {
        return new Dialog()
        {
            Overflow = true,
            Bindings = b => b.SetBinding(nameof(Dialog.Title), RecordTitle()),
            Buttons = [.. EditDialogButtons()],
            Children = [
                new Grid(_xamlServiceProvider)
                {
                    Children = [..meta.Body.Select(ElementToControl)]
                }
            ]
        };
    }
}
