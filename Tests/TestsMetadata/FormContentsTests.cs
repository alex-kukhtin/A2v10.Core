// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace A2v10.Metadata.Tests;

/* A key written on a form node that never reads it is refused (FormElement.CheckContents): the node would
 * render, empty of it, and leave no trace.
 */
public class FormContentsTests
{
    // a tab draws the grid of its rows: what a toolbar or the filters would hold goes nowhere
    [Fact]
    public void A_tab_does_not_read_filters_or_commands()
    {
        FormElement.CheckElement(FormElementKind.Tabs, new FormElement() { Is = FormElementKind.Tab, Scope = "Rows", Fields = ["Item"] });

        var ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(FormElementKind.Tabs,
            new FormElement() { Is = FormElementKind.Tab, Scope = "Rows", Fields = ["Item"], Filters = ["Agent"], Commands = [CommandBarItem.Separator] }));
        Assert.Equal("'tab' declares 'filters', 'commands', which nothing reads. It shows 'fields', 'elements' and nothing else.", ex.Message);
    }

    // in the vocabulary and not built: 'Show' opened a page with no template, 'Copy' drew a button with no command
    [Theory]
    [InlineData(EntityCommandType.Show, "the page it opens ('show') is not built yet")]
    [InlineData(EntityCommandType.Copy, "the copy of a record is not built yet")]
    public void A_command_that_is_not_built_is_refused(EntityCommandType command, String why)
    {
        var toolbar = new FormElement() { Is = FormElementKind.Toolbar, Commands = [EntityCommandType.Edit, command] };

        var ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(null, toolbar));
        Assert.Equal($"'toolbar': command '{command}' - {why}", ex.Message);
    }
}
