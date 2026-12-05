// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

// what a name in 'fields' resolves to - see CLAUDE.md, "Members"
public enum MemberKind
{
    Column,
    Tags,
    // a '$' name of the declaration's 'properties': a value the client holds, with no column
    Property,
    // '<Ref>.<channel>': a column of input of a reference, by a lookup channel of its target
    Channel
}

/* A column a rule writes and the user types into only while a flag holds - the VAT of a row, by
 * hand under Manual. No flag: never typed, shown only.
 */
public sealed record WrittenByRule(VatOperand? TypedUnder);

/* One member of the record a form node may show. 'Column' for the kind a column contributes and
 * for no other, so a consumer that only ever draws columns says ColumnCheck and is done. A property
 * over a column rides on the column's member: the control is still the column's, and the property
 * only says whether it can be typed into. So does a rule that writes it.
 */
public sealed record MemberDescriptor(MemberKind Kind, String Name, TableColumn? Column = null, PropertyMetadata? Property = null,
    WrittenByRule? Rule = null, LookupChannel? Channel = null)
{
    internal TableColumn ColumnCheck => Column
        ?? throw new InvalidOperationException($"Member '{Name}' ({Kind}) has no column");

    internal LookupChannel ChannelCheck => Channel
        ?? throw new InvalidOperationException($"Member '{Name}' ({Kind}) is no channel");

    // a channel is the reference's column, typed as the target's
    internal ColumnType Type => Channel?.Column.Type ?? Column?.Type ?? Property?.Type
        ?? throw new InvalidOperationException($"Member '{Name}' ({Kind}) has no type");

    internal String ModelName => Channel is { } ch ? $"{ColumnCheck.ModelName}.{ch.Column.Name}" : Column?.ModelName ?? Name;

    internal String Header => Channel?.Column.Header ?? Column?.Header ?? $"@[{Name.TrimStart('$')}]";

    // what was typed into it would not be kept: a getter without a setter, a column the database computes, one a rule always writes
    internal Boolean IsShownOnly => Property is { Set: null } || Column?.HasSqlAs == true || Rule is { TypedUnder: null };

    internal static MemberDescriptor Of(TableColumn column) =>
        new(MemberKind.Column, column.Name, column);
}

internal static class MemberMetadata
{
    /* The candidates for one form, and the only place that says which form sees what. A predicate
     * on TableColumn cannot express a member that is not a column, which is why these are lists
     * and not filters - see CLAUDE.md, "Members".
     */
    public static List<MemberDescriptor> IndexMembers(this TableMetadata table) =>
        [.. table.AllColumns(TableColumnPredicates.IsIndexColumn).Select(MemberDescriptor.Of)];

    public static List<MemberDescriptor> EditMembers(this TableMetadata table)
    {
        List<MemberDescriptor> members =
            [.. table.AllColumns(TableColumnPredicates.IsEditColumn).Select(MemberDescriptor.Of)];
        if (table.HasTags)
            members.Add(new MemberDescriptor(MemberKind.Tags, Constants.FieldNames.Tags));
        return members;
    }

    // the rows of a collection: columns and nothing else, the discriminator excluded
    public static List<MemberDescriptor> RowMembers(this TableMetadata table) =>
        [.. table.AllColumns(c => c.Type != ColumnType.RowKind).Select(MemberDescriptor.Of)];

    /* The declared properties added to the candidates of a form. Only the edit form is handed them:
     * the edit template is where properties are generated, and a list or a picker has none.
     */
    public static List<MemberDescriptor> WithProperties(this List<MemberDescriptor> members,
        IReadOnlyDictionary<String, PropertyMetadata> properties)
    {
        if (properties.Count == 0)
            return members;
        return [
            .. members.Select(m => properties.TryGetValue(m.Name, out var p) ? m with { Property = p } : m),
            .. properties.Where(kp => PropertyMetadata.IsOwnName(kp.Key))
                .Select(kp => new MemberDescriptor(MemberKind.Property, kp.Key, Property: kp.Value))
        ];
    }

    /* The channels of the references among the members, each right after its reference: an edit
     * form is where a target is chosen, so it may name '<Ref>.<channel>' (TableMetadata.Lookup).
     * Nowhere else - a list shows a reference, and a channel there is a column nobody sends.
     */
    public static List<MemberDescriptor> WithChannels(this List<MemberDescriptor> members) =>
        [.. members.SelectMany(m => m.Channels().Prepend(m))];

    internal static IEnumerable<MemberDescriptor> Channels(this MemberDescriptor member) =>
        member is { Kind: MemberKind.Column, Column: { IsRef: true, RefTable: { } target } column } && column.Type != ColumnType.Master
            ? target.Storage.Lookup.Select(l => new MemberDescriptor(MemberKind.Channel, ChannelName(column, l), column, Channel: l))
            : [];

    internal static String ChannelName(TableColumn reference, LookupChannel channel) => $"{reference.Name}.{channel.Column.Name}";

    /* The VAT of a row is the rule's: typed only under Manual (concepts/vat). Sum and Total stay as
     * they are - typing them is how a sum is entered, the rule takes it from there.
     */
    public static List<MemberDescriptor> WithVat(this List<MemberDescriptor> members, VatDescriptor? vat)
    {
        if (vat == null)
            return members;
        var column = vat.Roles[VatRoles.Vat].Column;
        var rule = new WrittenByRule(vat.Roles.GetValueOrDefault(VatRoles.Manual));
        return [.. members.Select(m => m.Column?.Name == column.Name ? m with { Rule = rule } : m)];
    }

    /* A journal's rows seen from the document that posted them: its index columns minus the ones
     * the document FIXES - its key (Document or Moniker), the date, the operation. Every row of the dialog shares one document, one date, one operation, so
     * those columns carry no information here and the Document one would render as a link back to
     * the page you are standing on.
     *
     * By ColumnType, not by the post mapping. 'Filled from the header' is not the same question:
     * a journal's Agent comes from the header too, is equally constant for this document, and is
     * exactly what the dialog is read for.
     */
    public static List<MemberDescriptor> TransMembers(this TableMetadata journal)
    {
        static Boolean FixedByDocument(TableColumn col) =>
            col.Type is ColumnType.Document or ColumnType.Moniker
                or ColumnType.Date or ColumnType.Operation;

        return [.. journal.AllColumns(c => TableColumnPredicates.IsIndexColumn(c) && !FixedByDocument(c))
            .Select(MemberDescriptor.Of)];
    }
}
