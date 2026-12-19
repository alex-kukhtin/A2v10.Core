// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;

using A2v10.Xaml;

namespace A2v10.Metadata;

internal partial class XamlBuilder
{
    /* Why the document name and not the operation: the operation is switched on the page, and a
     * title that changed with it would name the switch, not the document. Why the Operation model
     * as the key prefix: operation codes start with the document name, so the dictionary has one
     * family for the document and its operations. Why no header for one implicit operation: its
     * Operation field already shows that key (ControlsXaml), a header would repeat it.
     */
    internal Page CreateDocumentPageXaml(FormMetadata form)
    {
        UIElementBase[] title = Endpoint.Declaration.OperationDeclarations.Count > 0
            ? [new Header() { Content = MetadataExtensions.OperationLabel(Endpoint.Name) }]
            : [];
        var rows = title.Select(_ => "auto")
            .Concat(form.Body.Select(x => x.Is == FormElementKind.Tabs ? "1*" : "auto")).ToList();
        var taskpad = (Taskpad)ElementToControl(form.Taskpad);
        return new Page()
        {
            Bindings = b => b.SetBinding(nameof(Page.Title), RecordTitle()),
            Toolbar = EditToolbar(form.Toolbar),
            Children = [
                new Grid(_xamlServiceProvider)
                {
                    Rows = RowDefinitions.FromString(String.Join(',', rows)),
                    // no row takes the slack: a full-height grid would share it out among the auto rows
                    Height = rows.Contains("1*") ? Length.FromString("100%") : null,
                    Padding = Thickness.FromString("20px"),
                    Children = [.. title, ..form.Body.Select(ElementToControl)]
                }
            ],
            Taskpad = taskpad.Children.Count > 0 ? taskpad : null
        };
    }
}
