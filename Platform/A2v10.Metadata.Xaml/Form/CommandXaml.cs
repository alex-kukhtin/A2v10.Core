// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using A2v10.Xaml;
using MenuItem = A2v10.Xaml.MenuItem;

namespace A2v10.Metadata;

/* Which screen a toolbar is being built for. Passed in, never looked up: a command whose rendering
 * depends on where it sits would otherwise have to reach for the current action, which is not in
 * its signature - and a button that draws differently depending on who called it is the hardest
 * kind of drift to see. Two call sites, both of which know the answer statically.
 *
 * NOT a second EntityCommandType: printing from a card and from a grid is one act with two argument
 * sources, and the entity's command namespace answers what it can DO. See CLAUDE.md, "Commands".
 */
internal enum CommandScope
{
    Record,
    Grid,
    // a tree has no CollectionView to read through (CreateIndexPageXaml) - it is its collection
    Tree
}

internal partial class XamlBuilder
{
    /* The standard bar of a screen: derived, never declared - which commands exist is answered by
     * the kind, 'post', 'printForms' and traits, and no form takes one away. The form's 'toolbar'
     * slot adds its own in ONE place, between the entity's commands and the chrome tail, behind a
     * separator of its own. Where that place is belongs to the template, so the author has no
     * alignment token to write. See CLAUDE.md, "Commands".
     */
    Toolbar StandardToolbar(IReadOnlyList<CommandBarItem> entity, FormElement slot,
        IEnumerable<UIElementBase> chrome, CommandScope scope)
    {
        IEnumerable<CommandBarItem> own = slot.Commands.Count == 0 || entity.Count == 0
            ? slot.Commands
            : [CommandBarItem.Separator, .. slot.Commands];
        return new Toolbar(_xamlServiceProvider)
        {
            Children = [.. entity.Concat(own).Select(c => ToolbarControl(c, scope)), .. chrome]
        };
    }

    // the tail of a grid screen: reload, and the search pushed to the right edge
    IEnumerable<UIElementBase> GridChrome() =>
        [new Separator(), FormButtons.Reload, new ToolbarAligner(), SearchControl()];

    /* Print exists when the endpoint declares a blank to print, and it carries its own leading
     * separator so that it leaves without doubling the next one - the posting group is the same
     * shape. ONE command on both bars: printing is one act, and that the card hands it the record
     * while the grid hands it the selected row is a property of the screen - see CommandScope.
     */
    List<CommandBarItem> PrintCommand() =>
        Declaration.PrintForms.Count > 0
            ? [CommandBarItem.Separator, EntityCommandType.Print]
            : [];

    // what may be created from the document: the same shape as print, and on the same two bars
    List<CommandBarItem> BasedOnCommand() =>
        Declaration.BasedOn.Count > 0
            ? [CommandBarItem.Separator, EntityCommandType.BasedOn]
            : [];

    // the card's alone: a fill saves the record first and reads it again, which a grid row does not have
    List<CommandBarItem> FillCommand() =>
        Declaration.Fill.Count > 0
            ? [CommandBarItem.Separator, EntityCommandType.Fill]
            : [];

    Toolbar IndexToolbar(FormElement slot) => Table.Kind switch
    {
        /* no Show: the owner's page it opens is not built yet (Constants.Actions.Show). When it returns,
         * add it to RowOpenCommand too: the double click opens Show where the endpoint declares 'show'.
         */
        TableKind.Catalog => StandardToolbar(
            [EntityCommandType.Create, EntityCommandType.Edit, EntityCommandType.Delete],
            slot, GridChrome(), CommandScope.Grid),
        TableKind.Document => StandardToolbar(
            [EntityCommandType.Create, EntityCommandType.Edit, EntityCommandType.Delete, .. PrintCommand(), .. BasedOnCommand()],
            slot, GridChrome(), CommandScope.Grid),
        TableKind.Journal or TableKind.Ledger => StandardToolbar([EntityCommandType.Edit], slot, GridChrome(), CommandScope.Grid),
        TableKind.AccPlan => TreeToolbar(slot),
        _ => throw new InvalidOperationException($"No standard commands for {Table.Schema}")
    };

    // the picker of an account is the tree the index shows, so the bar is the index's too
    Toolbar BrowseToolbar(FormElement slot) => Table.Kind switch
    {
        TableKind.AccPlan => TreeToolbar(slot),
        _ => StandardToolbar([EntityCommandType.Create, EntityCommandType.Edit, EntityCommandType.Delete],
            slot, GridChrome(), CommandScope.Grid)
    };

    // the rows are the file's: nothing to create or delete, the card opens read-only; the tree is read whole, so no search
    Toolbar TreeToolbar(FormElement slot) =>
        StandardToolbar([EntityCommandType.Edit], slot, [new Separator(), FormButtons.Reload], CommandScope.Tree);

    /* Where a command takes its record: the card's own, or the selected one of what the screen
     * shows - through the view for a grid, the collection itself for a tree. Not the collection for
     * both: in a folder the grid reads the node's elements (XamlCollectionView), not the collection.
     */
    String CommandSource(CommandScope scope) => scope switch
    {
        CommandScope.Record => Table.Model,
        CommandScope.Grid => "Parent.ItemsSource",
        CommandScope.Tree => Table.CollectionName,
        _ => throw new InvalidOperationException($"Invalid enum {scope}")
    };

    Toolbar EditToolbar(FormElement slot)
    {
        IEnumerable<CommandBarItem> entity()
        {
            yield return EntityCommandType.SaveAndClose;
            yield return EntityCommandType.Save;
            foreach (var p in PrintCommand())
                yield return p;
            foreach (var b in BasedOnCommand())
                yield return b;
            foreach (var f in FillCommand())
                yield return f;
            /* The whole posting group or none of it - including its leading separator, which
             * otherwise doubles up with the next one. A document whose endpoint declares no 'post'
             * has no Post, no UnPost and nothing to show in the transactions dialog.
             */
            if (Declaration.Posts().Any())
            {
                yield return CommandBarItem.Separator;
                yield return EntityCommandType.Post;
                yield return EntityCommandType.UnPost;
                yield return EntityCommandType.ShowTrans;
            }
        }
        IEnumerable<CommandBarItem> chrome()
        {
            yield return CommandBarItem.Separator;
            if (Table.Traits.Contains(TableTrait.Attachments))
            {
                yield return EntityCommandType.Attachments;
                yield return CommandBarItem.Separator;
            }
            yield return EntityCommandType.Reload;
        }
        return StandardToolbar([.. entity()], slot,
            chrome().Select(c => ToolbarControl(c, CommandScope.Record)), CommandScope.Record);
    }

    UIElementBase ToolbarControl(CommandBarItem cmd, CommandScope scope)
    {
        return cmd.Kind switch
        {
            CommandBarItemKind.Separator => new Separator(),
            CommandBarItemKind.Command => CommandBarControl(cmd.Command!.Value, scope),
            _ => throw new InvalidOperationException($"Invalid enum {cmd.Kind}")
        };
    }

    SearchBox SearchControl() => new()
    {
        TabIndex = 1,
        Placeholder = "@[Search]",
        Bindings = b => b.SetBinding(nameof(SearchBox.Value), new Bind("Parent.Filter.Fragment"))
    };

    UIElementBase CommandBarControl(EntityCommandType cmd, CommandScope scope)
    {
        var elemOrDoc = Table.IsDocument ? "Document" : "Element";

        return cmd switch
        {
            EntityCommandType.Reload => FormButtons.Reload,
            EntityCommandType.Search => SearchControl(),
            EntityCommandType.Save => FormButtons.Save,
            EntityCommandType.SaveAndClose => FormButtons.SaveAndClose,
            EntityCommandType.Edit => ButtonEditSelected(scope),
            EntityCommandType.Create => ButtonCreate(scope),
            EntityCommandType.Delete => new Button() 
            { 
                Icon = Icon.Clear,
                Bindings = b =>
                {
                    var cmd = new BindCmd()
                    {
                        Command = CommandType.DbRemoveSelected,
                        Confirm = new Confirm() { Message = $"@[Confirm.Delete.{elemOrDoc}]" }
                    };
                    cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
                    b.SetBinding(nameof(Button.Command), cmd);
                }
            },
            EntityCommandType.Show => new Button()
            {
                Icon = Icon.ArrowOpen,
                Content = "@[Show]",
                Bindings = b =>
                {
                    var cmd = new BindCmd()
                    {
                        Command = CommandType.OpenSelected,
                        Url = $"{Endpoint.Path}/show"
                    };
                    cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
                    b.SetBinding(nameof(Button.Command), cmd);
                }
            },
            EntityCommandType.Print => ButtonPrint(scope),
            EntityCommandType.BasedOn => ButtonBasedOn(scope),
            EntityCommandType.Fill => ButtonFill(),
            /* The attachments of this record under the table's address: one area for every address over
             * the table, so a second window on the same rows shows the same files. A new record has no
             * owner yet - the dialog opens on the saved one
             */
            EntityCommandType.Attachments => new Button()
            {
                Icon = Icon.Attach,
                Render = RenderMode.Show,
                Bindings = b =>
                {
                    var cmd = new BindCmd()
                    {
                        Command = CommandType.Dialog,
                        Action = DialogAction.Show,
                        Url = AttachmentEndpointMetadata.IndexUrl(Table.Path),
                        SaveRequired = true
                    };
                    cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
                    b.SetBinding(nameof(Button.Command), cmd);
                }
            },
            EntityCommandType.Copy => new Button() { Icon = Icon.Copy },
            EntityCommandType.Post => new Button() 
                { 
                    Icon = Icon.Apply, 
                    Content = "@[Post]",
                    Bindings = b => {
                        var cmd = new BindCmdExec("post")
                        {
                            ValidRequired = true,
                            SaveRequired = true,
                            Confirm = new Confirm() { Message = "@[Confirm.Document.Post]"}
                        };
                        cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind($"{Table.Model}"));
                        b.SetBinding(nameof(Button.Command), cmd);
                        b.SetBinding(nameof(Button.If), new Bind($"!{Table.Model}.Done"));
                    }
                },
            EntityCommandType.UnPost => new Button() 
                { 
                    Icon = Icon.Unapply, 
                    Content = "@[UnPost]",
                    Bindings = b => {
                        b.SetBinding(nameof(Button.If), new Bind($"{Table.Model}.Done"));
                        var cmd = new BindCmdExec("unPost")
                        {
                            Confirm = new Confirm() { Message = "@[Confirm.Document.UnPost]" },
                            CheckReadOnly = false
                        };
                        cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind($"{Table.Model}"));
                        b.SetBinding(nameof(Button.Command), cmd);
                    }
            },
        EntityCommandType.ShowTrans => new Button
            {
                Icon = Icon.Apply,
                Content = "@[Transactions]",
                Render = RenderMode.Show,
                Bindings = b =>
                {
                    b.SetBinding(nameof(Button.If), new Bind($"{Table.Model}.Done"));
                    var cmd = new BindCmd(CommandType.Dialog)
                    {
                        Action = DialogAction.Show,
                        Url = $"{Endpoint.Path}/{Constants.Trans.Action}",
                    };
                    cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind($"{Table.Model}"));
                    b.SetBinding(nameof(Button.Command), cmd);
                }
        },
        _ => throw new InvalidOperationException($"Invalid CommandType {cmd}")

        };
    }

    /* One fill runs from the button, several are a menu of their titles - as print, but a single entry
     * is not worth a menu of one. Each passes its procedure, which names the entry on the server
     * (DeclarationMetadata.FillOf). Saved first and never validated: the procedure reads the saved
     * record, and what it finds wanting it refuses itself. The question is the platform's and always
     * asked - a fill replaces rows. Hidden on a posted document, which the frame refuses.
     */
    Button ButtonFill()
    {
        BindCmdExec Exec(FillMetadata fill) => new("fill")
        {
            SaveRequired = true,
            Argument = fill.Sql,
            Confirm = new Confirm() { Message = "@[Confirm.Document.Fill]" }
        };
        void hide(XamlElement b) => b.SetBinding(nameof(Button.If), new Bind($"!{Table.Model}.Done"));

        if (Declaration.Fill is [var one])
            return new Button()
            {
                Content = "@[Fill]",
                Bindings = b =>
                {
                    b.SetBinding(nameof(Button.Command), Exec(one));
                    hide(b);
                }
            };
        return new Button()
        {
            Content = "@[Fill]",
            Bindings = hide,
            DropDown = new DropDownMenu()
            {
                Children = [.. Declaration.Fill.Select(f => new MenuItem()
                {
                    Content = f.Title,
                    Bindings = b => b.SetBinding(nameof(MenuItem.Command), Exec(f))
                })]
            }
        };
    }

    /* One item per declared blank. The list is never empty on the standard bar: the button exists
     * there only because there was one to print (PrintCommand), so an empty menu has no spelling
     * rather than being guarded against.
     */
    Button ButtonPrint(CommandScope scope) => new()
    {
        Icon = Icon.Print,
        Content = "@[Print]",
        Render = RenderMode.Show,
        DropDown = new DropDownMenu()
        {
            Children = [.. Declaration.PrintForms.Select(pf => PrintMenuItem(pf, scope))]
        }
    };

    /* '<endpoint>/print/{0}?Form=<name>'. The '{0}' is where the command puts the id, and it has to
     * be written: without it the id is appended to the END of the string, past the '?', and the
     * platform then reads the action out of the wrong segment. A route with a query must say where
     * its id belongs.
     *
     * The name comes from PrintFormMetadata, which is also what the loader resolves '?Form='
     * against, so the address written here and the blank opened there cannot drift.
     *
     * 'Open' takes the record the card is showing; 'OpenSelected' takes the row the grid or tree has. One
     * command either way - the screen is a parameter, not a second name.
     *
     */
    MenuItem PrintMenuItem(PrintFormMetadata form, CommandScope scope) => new()
    {
        Content = form.Title,
        Bindings = b =>
        {
            var cmd = new BindCmd(scope == CommandScope.Record ? CommandType.Open : CommandType.OpenSelected)
            {
                SaveRequired = true,
                Url = $"{Endpoint.Path}/{Constants.Print.Action}/{{0}}?{Constants.Print.FormQuery}={form.Name}",
            };
            cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
            b.SetBinding(nameof(MenuItem.Command), cmd);
        }
    };

    // shown on a posted document too: a basis is usually posted
    Button ButtonBasedOn(CommandScope scope) => new()
    {
        Icon = Icon.File,
        Content = "@[BasedOn]",
        Render = RenderMode.Show,
        DropDown = new DropDownMenu()
        {
            Children = [.. Declaration.BasedOn.Select(b => BasedOnMenuItem(b, scope))]
        }
    };

    /* The birth of the target. The basis travels as its id ('{0}', filled from the argument as print
     * fills it) and its ADDRESS: ids are per table, and with the address the target knows what it
     * copies without reading the row first. The operation, when the entry names one, by '?Op=' - the
     * road a new document already takes. The caption is what is created, as the registry names it.
     */
    MenuItem BasedOnMenuItem(BasedOnMetadata basedOn, CommandScope scope)
    {
        var target = basedOn.TargetEndpoint
            ?? throw new InvalidOperationException($"basedOn: {Endpoint.Path} -> {basedOn.Target} is not resolved");
        var code = basedOn.Operation == null ? target.Name
            : target.Declaration.OperationDeclarations.First(o => o.Name == basedOn.Operation).Id;
        var op = basedOn.Operation == null ? String.Empty : $"{Constants.FieldNames.OperationQuery}={basedOn.Operation}&";
        return new()
        {
            Content = MetadataExtensions.OperationLabel(code),
            Bindings = b =>
            {
                var cmd = new BindCmd(scope == CommandScope.Record ? CommandType.Open : CommandType.OpenSelected)
                {
                    SaveRequired = true,
                    Url = $"{target.Path}/edit/new?{op}{Constants.FieldNames.BasedOnQuery}={{0}}&{Constants.FieldNames.BaseQuery}={Endpoint.Path}"
                };
                cmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
                b.SetBinding(nameof(MenuItem.Command), cmd);
            }
        };
    }

    /* A document listing its operations is created ON one of them: one item per operation, in the
     * order of the list, each opening the card with '?Op=' - the name the file uses, turned into the
     * code by the load (MetadataExtensions.StartOperation). The '{0}' is where 'new' goes, as the id
     * goes into a print url: without it the argument lands past the query.
     */
    Button ButtonCreate(CommandScope scope)
    {
        if (Endpoint.Declaration.OperationDeclarations is { Count: > 0 } operations && Endpoint.EditIsPage)
            return new Button()
            {
                Icon = Icon.Add,
                Content = "@[Create]",
                DropDown = new DropDownMenu()
                {
                    Children = [.. operations.Select(op => new MenuItem()
                    {
                        Content = MetadataExtensions.OperationLabel(op.Id),
                        Bindings = b => b.SetBinding(nameof(MenuItem.Command), new BindCmd()
                        {
                            Command = CommandType.Open,
                            Url = $"{Endpoint.Path}/edit/{{0}}?{Constants.FieldNames.OperationQuery}={op.Name}",
                            Argument = "new"
                        })
                    })]
                }
            };

        var bindCmd = new BindCmd()
        {
            Url = $"{Endpoint.Path}/edit"
        };
        if (Endpoint.EditIsPage)
        {
            bindCmd.Command = CommandType.Open;
            bindCmd.Argument = "new";
        }
        else
        {
            bindCmd.Command = CommandType.Dialog;
            bindCmd.Action = DialogAction.Append;
            bindCmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
            // the dialog's query: the selected folder, which the card starts on (InitialSource.Query)
            if (Table.HasFolders)
                bindCmd.BindImpl.SetBinding(nameof(BindCmd.Data), new Bind($"Root.{ScriptBuilder.CreateArgProperty}"));
        }

        return new Button()
        {
            Icon = Icon.Add,
            Content = "@[Create]",
            Bindings = b => b.SetBinding(nameof(Button.Command), bindCmd)
        };
    }

    BindCmd EditSelectedCommand(CommandScope scope)
    {
        var bindCmd = new BindCmd()
        {
            Url = $"{Endpoint.Path}/edit"
        };
        bindCmd.BindImpl.SetBinding(nameof(BindCmd.Argument), new Bind(CommandSource(scope)));
        if (Endpoint.EditIsPage)
        {
            bindCmd.Command = CommandType.OpenSelected;
        }
        else
        {
            bindCmd.Command = CommandType.Dialog;
            bindCmd.Action = DialogAction.EditSelected;
        }
        return bindCmd;
    }

    Button ButtonEditSelected(CommandScope scope)
    {
        var bindCmd = EditSelectedCommand(scope);
        return new Button()
        {
            Icon = Icon.Edit,
            Tip = "@[Edit]",
            Bindings = b => b.SetBinding(nameof(Button.Command), bindCmd)
        };
    }

    /* What a double click on a row of the index opens: the bar's Edit, the same command and not a copy -
     * page or dialog, and where the row is taken from, are the button's answers. Every index bar has
     * Edit (IndexToolbar, TreeToolbar). Show takes the row here once 'show' is built, and only for an
     * endpoint that declares it: without the key there is no Show to open (Constants.Actions.Show).
     */
    BindCmd RowOpenCommand(CommandScope scope) => EditSelectedCommand(scope);
}
