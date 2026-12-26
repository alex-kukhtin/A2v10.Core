// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;

namespace A2v10.Metadata;

public enum EntityCommandType
{
    Create,
    Edit,
    Delete,
    Save,
    SaveAndClose,
    Print,
    BasedOn,
    Copy,
    Show,
    ShowTrans,
    Search,
    Reload,
    Post,
    UnPost,
    Attachments,
    Fill
}

public enum CommandBarItemKind
{
    Command,
    Separator
}

[JsonConverter(typeof(CommandBarItemConverter))]
public readonly struct CommandBarItem
{
    public CommandBarItemKind Kind { get; }
    public EntityCommandType? Command { get; }
    private CommandBarItem(CommandBarItemKind kind, EntityCommandType? command)
    {
        Kind = kind;
        Command = command;
    }

    public static implicit operator CommandBarItem(EntityCommandType command)
        => new(CommandBarItemKind.Command, command);

    public static readonly CommandBarItem Separator = new(CommandBarItemKind.Separator, null);
}

public enum FormElementKind
{
    Group,
    Tabs,
    Tab,
    DataGrid,
    TreeGrid,
    Taskpad,
    Toolbar,
    Pager,
    Filters,
    Rows
}

public enum FlowAxis
{
    Columns, // default
    Rows
}

public enum LabelAt
{
    Top, // default
    Left
}

public sealed record FormElement
{
    public FormElementKind Is { get; init; }

    /* The row set this node is anchored to, written as its parts: 'Scope' is the collection, 'Kind'
     * one of its kinds - required together exactly when the collection declared kinds, see
     * TableMetadata.CheckKinds. 'RowSet' is the composed name they resolve to, the generator's own.
     */
    public String? Scope { get; init; }
    public String? Kind { get; init; }

    [JsonIgnore]
    internal String? RowSet { get; init; }

    /* The collection by its address from the record, 'Rows.Parts' - the spelling of
     * TableMetadata.AllDetails. 'Scope' cannot answer: it is read from where the node stands, and
     * two collections may carry one key inside. Null - the node is about the record.
     */
    [JsonIgnore]
    internal String? DetailsPath { get; init; }

    /* A tab with no scope is a page of the record: it lays out editors as a group does, and 'Name'
     * gives it the two things a row set gives a scoped tab - its caption (@[Name]) and the value its
     * strip switches on. Required exactly there, refused everywhere else (CheckElement).
     */
    public String? Name { get; init; }

    // what its strip switches on: the row set, or the page's name
    internal String? TabValue => RowSet ?? Name;
    public List<FormElement> Elements { get; init; } = [];
    public List<String> Fields { get; init; } = [];

    // references into the endpoint's filter namespace, not fields - see CLAUDE.md, "Filters"
    public List<String> Filters { get; init; } = [];
    public List<CommandBarItem> Commands { get; init; } = [];
    public FlowAxis Axis { get; init; }
    public LabelAt LabelAt { get; init; }

    [JsonIgnore]
    internal List<MemberDescriptor> Members { get; init; } = [];

    [JsonIgnore]
    internal List<FilterDescriptor> BakedFilters { get; init; } = [];

    /* Which state property this tab strip drives - the STRIP's own, not the collection's. A strip
     * is a screen and not a row set: the tabs of one may be the kinds of one collection, several
     * collections, or both at once, and "which tab is open" is a fact about the strip, which the
     * record owns, not about any collection in it - a collection does not know it is being shown,
     * let alone beside whom.
     *
     * Named after the tab it opens on ($$TabRows, $$TabStockRows), which is unique among the strips
     * of one form as long as their first tabs differ, and a strip showing one row set twice is
     * refused below. Named after the collection, it could not tell two of them apart, and that -
     * nothing in the model - is what used to forbid a strip over several collections.
     */
    [JsonIgnore]
    internal String? TabState { get; init; }

    /* Resolves what the file wrote against the shape - names to members, (scope, kind) to a row
     * set. One walk for declared and default forms alike, and it rebuilds rather than fills - see
     * CLAUDE.md, "Declarations".
     */
    /* Every refusal one node of a form can earn, in one place, run on each node while the form is
     * baked. It grows: a rule lands here the day a written form silently did nothing, and the cost
     * of each is one line against an author (or a model) writing into a key nobody reads.
     *
     * Placement first. 'scope' re-roots onto a collection, and only a tab shows one: a group lays out
     * the editors of a record, and its axis and labelAt mean nothing over rows. A tab in turn is drawn
     * only by its strip (XamlBuilder.CreateTabsScope). Refused while baking - otherwise a scoped group
     * is read against the header, and the author gets "field not found" about a field that is right
     * there in the rows.
     */
    internal static void CheckElement(FormElementKind? parent, FormElement el)
    {
        if (!String.IsNullOrEmpty(el.Scope) && el.Is is not (FormElementKind.Tab or FormElementKind.Rows))
            throw new InvalidOperationException(
                $"'{Word(el.Is)}' with scope '{el.Scope}': a collection is shown only by a tab inside tabs, and one inside its rows by 'rows'");
        if (el.Is == FormElementKind.Rows && String.IsNullOrEmpty(el.Scope))
            throw new InvalidOperationException(
                "'rows' with no scope: it shows a collection declared inside the row set it stands in, and 'scope' names which");
        // a kind is one of a collection's: with no scope there is nothing it could be one of
        if (!String.IsNullOrEmpty(el.Kind) && String.IsNullOrEmpty(el.Scope))
            throw new InvalidOperationException(
                $"'{Word(el.Is)}' with kind '{el.Kind}' and no scope: a kind is one of a collection's");
        if (!String.IsNullOrEmpty(el.Name) && el.Is != FormElementKind.Tab)
            throw new InvalidOperationException(
                $"'{Word(el.Is)}' with name '{el.Name}': only a tab of the record is named");
        /* A tab is asked for its identity first: the messages below name it by it. A row set's tab
         * takes caption and value from the row set, a page of the record from 'name' - neither is a
         * tab the strip could switch to or caption; both is two captions for one button.
         */
        if (el.Is == FormElementKind.Tab && String.IsNullOrEmpty(el.Scope) && String.IsNullOrEmpty(el.Name))
            throw new InvalidOperationException(
                "tab: neither 'scope' nor 'name'. A tab shows a row set ('scope') or a page of the record ('name')");
        if (el.Is == FormElementKind.Tab && !String.IsNullOrEmpty(el.Scope) && !String.IsNullOrEmpty(el.Name))
            throw new InvalidOperationException(
                $"tab '{el.Scope}' with name '{el.Name}': the tab of a row set is captioned by its scope and kind");
        if (el.Is == FormElementKind.Tab && parent != FormElementKind.Tabs)
            throw new InvalidOperationException(
                $"tab '{el.Scope ?? el.Name}' outside tabs: a tab is drawn only by its strip");
        if (parent == FormElementKind.Tabs && el.Is != FormElementKind.Tab)
            throw new InvalidOperationException(
                $"'{Word(el.Is)}' inside tabs: a strip shows tabs and nothing else");
        CheckContents(el);
        /* What is inside a row set is its rows' own: 'rows' and nothing else, and 'rows' nowhere
         * else - its scope is read from the row set it stands in. Asked of the node holding them,
         * the one that knows whether it is a row set: a tab is one or a page of the record.
         */
        var ofRows = el.Is == FormElementKind.Rows || el.Is == FormElementKind.Tab && !String.IsNullOrEmpty(el.Scope);
        foreach (var inner in el.Elements)
        {
            if (ofRows && inner.Is != FormElementKind.Rows)
                throw new InvalidOperationException(
                    $"'{Word(inner.Is)}' inside the row set '{el.Scope}': a row shows its 'fields' and, by 'rows', the collections declared inside it");
            if (!ofRows && inner.Is == FormElementKind.Rows)
                throw NotInRowSet(inner);
        }
        if (parent == null && el.Is == FormElementKind.Rows)
            throw NotInRowSet(el);
        foreach (var item in el.Commands)
            if (item.Command is { } command && _notBuilt.TryGetValue(command, out var why))
                throw new InvalidOperationException($"'{Word(el.Is)}': command '{command}' - {why}");
    }

    private static InvalidOperationException NotInRowSet(FormElement rows) =>
        new($"'rows' with scope '{rows.Scope}' outside a row set: it stands in a tab with a scope or in another 'rows'. A collection of the record is shown by a tab");

    /* In the vocabulary, and not built: written, each drew a button that failed on the click or did
     * nothing at all.
     */
    private static readonly Dictionary<EntityCommandType, String> _notBuilt = new()
    {
        [EntityCommandType.Show] = "the page it opens ('show') is not built yet",
        [EntityCommandType.Copy] = "the copy of a record is not built yet",
    };

    // as the file spells it: the message names the key the author wrote, never the C# member
    private static String Word(FormElementKind kind) =>
        Char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    /* What the RENDER of each kind reads - taken from XamlBuilder.ElementToControl and from nowhere
     * else, so this list is a second reading of that switch rather than a rule of its own. A kind
     * absent here is one whose content has not been described yet, and nothing is refused on it.
     *
     * Only the list-valued keys, because only they can be told apart from an absent key. 'axis' and
     * 'labelAt' are enums whose first member is the default, so 'written' and 'not written' are one
     * value - the same reason 'kinds' is examined for emptiness alone (TableMetadata.CheckKinds).
     */
    private static String[]? ContentKeys(FormElement el) => el.Is switch
    {
        FormElementKind.Filters => ["filters"],
        FormElementKind.Taskpad or FormElementKind.Tabs => ["elements"],
        FormElementKind.Toolbar => ["commands"],
        /* What a tab shows is what its scope resolves to (XamlBuilder.CreateTabsScope): rows - the
         * grid of them, with what is inside each; the record - its editors, laid out as a group.
         */
        FormElementKind.Tab or FormElementKind.Rows => ["fields", "elements"],
        FormElementKind.DataGrid or FormElementKind.TreeGrid => ["fields"],
        // its own editors, and the groups under it
        FormElementKind.Group => ["fields", "elements"],
        FormElementKind.Pager => [],
        _ => null
    };

    /* A key written on a node that never reads it is the one failure of this format that leaves no
     * trace at all: the node renders, empty, and the author writes the same thing into the next
     * place. Louder than a wrong value, because a wrong value at least draws something.
     */
    private static void CheckContents(FormElement el)
    {
        var reads = ContentKeys(el);
        if (reads == null)
            return;

        IEnumerable<String> Written()
        {
            if (el.Elements.Count > 0) yield return "elements";
            if (el.Fields.Count > 0) yield return "fields";
            if (el.Filters.Count > 0) yield return "filters";
            if (el.Commands.Count > 0) yield return "commands";
        }

        var unread = Written().Where(k => !reads.Contains(k)).ToList();
        if (unread.Count == 0)
            return;
        throw new InvalidOperationException(
            $"'{Word(el.Is)}' declares {String.Join(", ", unread.Select(k => $"'{k}'"))}, which nothing reads. "
            + (reads.Length == 0
                ? "It shows no content of its own."
                : $"It shows {String.Join(", ", reads.Select(k => $"'{k}'"))} and nothing else."));
    }

    /* 'filters' is the endpoint's namespace (FilterMetadata.Filters), handed down with the members:
     * both are what this form may name, and neither is a question the shape alone can answer. A row
     * set has none - the index filters the records, never the rows inside one.
     *
     * 'rows' gives the candidates of a row set by (address, table, kind): a kind is its own type and may
     * carry properties its neighbour does not, so the shape alone cannot answer that either.
     *
     * A scope is read from the row set the node stands in - 'table' here is already that row set's.
     */
    internal FormElement Bake(TableMetadata table, List<MemberDescriptor> members, IReadOnlyList<FilterDescriptor> filters,
        RowCandidates rows)
    {
        MemberDescriptor FindMember(String key) =>
           members.FirstOrDefault(m => m.Name == key)
                ?? throw new InvalidOperationException($"field '{key}' not found in {table.SqlTableName}");

        // candidates are the namespace, not 'cols' - so a name the form got wrong fails the load
        List<FilterDescriptor> FindFilters()
        {
            if (Filters.Count == 0)
                return [];
            return [.. Filters.Select(key => filters.FirstOrDefault(f => f.Name == key)
                ?? throw new InvalidOperationException(
                    $"filter '{key}' not found in {table.SqlTableName}. Available: "
                    + String.Join(", ", filters.Select(f => f.Name))))];
        }

        var elements = new List<FormElement>(Elements.Count);
        foreach (var el in Elements)
        {
            CheckElement(Is, el);
            if (String.IsNullOrEmpty(el.Scope))
            {
                elements.Add(el.Bake(table, members, filters, rows));
                continue;
            }
            var detailsTable = table.FindDetails(el.Scope);
            IReadOnlyList<String> named = el.Kind == null ? [] : [el.Kind];
            detailsTable.CheckKinds(named);
            var path = DetailsPath == null ? el.Scope : $"{DetailsPath}.{el.Scope}";
            elements.Add((el with { DetailsPath = path, RowSet = detailsTable.RowSetName(el.Kind) })
                .Bake(detailsTable, rows(path, detailsTable, el.Kind), [], rows));
        }
        return this with
        {
            Members = [.. Fields.Select(FindMember)],
            BakedFilters = FindFilters(),
            Elements = elements,
            TabState = Is == FormElementKind.Tabs ? StripState(elements) : null
        };
    }

    /* Asked of the BAKED tabs, because both answers are about what the strip switches on and only
     * the bake resolves (scope, kind) into a row set. Two tabs switching on one value - a row set
     * shown twice, a page named as twice, a page named as a row set beside it - draw a second
     * button onto a case the switch can never reach, the one failure this format leaves no trace
     * of; and an empty strip is a tab bar with nothing to switch, which is what the author meant
     * to fill.
     */
    private static String StripState(List<FormElement> tabs)
    {
        if (tabs.Count == 0)
            throw new InvalidOperationException("tabs: no tab declared. A strip switches between tabs and has none");
        var shown = new HashSet<String>();
        foreach (var tab in tabs)
            if (!shown.Add(tab.TabValue!))
                throw new InvalidOperationException(
                    $"tabs: two tabs of one strip switch on '{tab.TabValue}'. A strip switches, so its tabs are different row sets and pages");
        return $"$$Tab{tabs[0].TabValue}";
    }
}
public enum FormKind
{
    Unknown = 0,
    Page,
    Dialog
}

public sealed record FormMetadata
{    
    public FormKind Is { get; init; }
    public List<FormElement> Body { get; init; } = [];
    public FormElement Toolbar { get; init; } = new() { Is = FormElementKind.Toolbar };
    public FormElement Taskpad { get; init; } = new() { Is = FormElementKind.Taskpad };

    /* Every branch of the form, by one walk. 'members' is what this form may name at all - what an
     * index shows is not what an edit lets you write - so a member the form may not carry reads as
     * a member it cannot find. See CLAUDE.md, "Members".
     */
    /* The strips this form lays out, in the order it lays them out. One walk, because the template
     * declares a state property per strip and the XAML binds one per strip - two readers of a fact
     * that belongs to neither, and the list of collections is not that fact: a form may show a
     * collection without a strip, or several collections in one.
     */
    internal IEnumerable<FormElement> TabStrips()
    {
        static IEnumerable<FormElement> Walk(FormElement el)
        {
            if (el.Is == FormElementKind.Tabs)
                yield return el;
            foreach (var strip in el.Elements.SelectMany(Walk))
                yield return strip;
        }
        return Body.Append(Taskpad).SelectMany(Walk);
    }

    internal FormMetadata Bake(TableMetadata table, List<MemberDescriptor> members, IReadOnlyList<FilterDescriptor> filters,
        RowCandidates rows)
    {
        // the two slots are nodes too: 'fields' written into a toolbar is read by nobody either
        FormElement.CheckElement(null, Toolbar);
        FormElement.CheckElement(null, Taskpad);
        return this with
        {
            Body = [.. Body.Select(el => { FormElement.CheckElement(null, el); return el.Bake(table, members, filters, rows); })],
            Toolbar = Toolbar.Bake(table, members, filters, rows),
            Taskpad = Taskpad.Bake(table, members, filters, rows)
        };
    }
}

// what a form may name inside one row set: (FormElement.DetailsPath, its table, the kind or none)
internal delegate List<MemberDescriptor> RowCandidates(String path, TableMetadata rows, String? kind);

