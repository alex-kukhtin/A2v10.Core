// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* The rows of one collection a birth copies: the target's collection, the source's of the same name,
 * and which kind of the target each row lands in - with the source kind it comes from, or null when
 * the source has none and every row goes to the one kind named.
 */
internal sealed record BasedOnRows(TableMetadata Target, TableMetadata Source, IReadOnlyList<(String? Kind, String? SourceKind)> Kinds);

/* What a document born on basis takes from its source, column by column. One law asked twice: at the
 * source's load, which refuses a file that cannot be copied (DatabaseMetadataProvider.ResolveBasedOnAsync),
 * and at birth, which writes the copy (SqlBuilder.BirthPrelude). The target's columns are the list;
 * each takes a column of the source or nothing, and nothing is the target's own start.
 */
internal static class BasedOnMapping
{
    /* The target's side is what the author declared: a baseline column is the new record's own (its
     * key, its date, whether it is posted), and so are the number, the operation and the kind of a row -
     * the platform, the url and 'each' give those. The source's side is what the source HAS: its key,
     * its date, its number are values of the record like any field, so 'document' may name them -
     * the key of the source into a reference to it ('TaxInvoice': 'Id'), where no field of the source
     * holds the source. Matched by name alone, only the author's columns meet: a name met by chance
     * is the author's, a baseline one would be. A name meeting a column of another domain is passed
     * over, not refused: nothing in the file could exclude it, and the card shows the gap.
     */
    internal static TableColumn? SourceOf(TableColumn target, TableMetadata targetTable, TableMetadata sourceTable,
        IReadOnlyDictionary<String, String> overrides)
    {
        // the author's column, by instance: a record's Equals would walk RefTable, which the load writes late
        if (!targetTable.Columns.Any(c => ReferenceEquals(c, target)) || IsIssued(target) || target.HasSqlAs)
            return null;
        if (overrides.TryGetValue(target.Name, out var name))
            return sourceTable.AllColumns().First(c => c.Name == name);
        return sourceTable.Columns.FirstOrDefault(c => c.Name == target.Name && PostStatements.DomainMatch(c, target));
    }

    // a column pointing at the source: the address the source is opened by, not its storage - over /document it is one kind of document
    internal static Boolean TargetsSource(TableColumn column, String sourcePath) =>
        column.Target != null && DatabaseMetadataProvider.ParsePath(column.Target) == DatabaseMetadataProvider.ParsePath(sourcePath);

    // the key of a record is a reference to its address; every other column, by its own domain
    private static Boolean Match(TableColumn source, TableColumn target, String sourcePath) =>
        source.Type == ColumnType.Id
            ? target.Type == ColumnType.Ref && TargetsSource(target, sourcePath)
            : PostStatements.DomainMatch(source, target);

    private static Boolean IsIssued(TableColumn column) =>
        column.Type is ColumnType.Autonum or ColumnType.Operation or ColumnType.RowKind;

    // 'document' names a column on each side, of one domain; an issued one would be dropped by SourceOf without a word
    internal static void CheckDocument(String head, BasedOnMetadata entry, TableMetadata targetTable, TableMetadata sourceTable,
        String sourcePath)
    {
        foreach (var (to, from) in entry.Document)
        {
            var target = targetTable.Columns.FirstOrDefault(c => c.Name == to)
                ?? throw new InvalidOperationException($"{head}: 'document' names [{to}], which {targetTable.Path} does not declare");
            if (IsIssued(target))
                throw new InvalidOperationException($"{head}: 'document' names [{to}], a {target.Type} - it is issued to the new document, never copied");
            if (target.HasSqlAs)
                throw new InvalidOperationException($"{head}: 'document' names [{to}], which has 'sqlAs' - its value is the database's, never copied");
            var source = sourceTable.AllColumns().FirstOrDefault(c => c.Name == from)
                ?? throw new InvalidOperationException($"{head}: 'document' takes [{to}] from [{from}], which {sourceTable.Path} does not have");
            if (source.Type == ColumnType.Id && !Match(source, target, sourcePath))
                throw new InvalidOperationException(
                    $"{head}: 'document' takes [{to}] from [Id] - the key of {sourcePath}, held only by a 'ref' targeting {sourcePath}; [{to}] is {target.Type}{(target.Target != null ? $" targeting '{target.Target}'" : "")}");
            if (!Match(source, target, sourcePath))
                throw new InvalidOperationException(source.Type != target.Type
                    ? $"{head}: 'document' takes [{to}] ({target.Type}) from [{from}] ({source.Type})"
                    : $"{head}: 'document' takes [{to}] (targets '{target.Target}') from [{from}] (targets '{source.Target}')");
        }
    }

    /* 'each' is the target's collection and kinds, as 'post' has it (TableMetadata.CheckKinds); the rows
     * come from the source's collection of the same name. Kinds meet by name, and a source without kinds
     * pours into the one kind named. A source with kinds into a target without - which of its rows go is
     * written nowhere, so it is refused rather than guessed.
     *
     * What is inside a row is not copied, and a row that could have brought it is refused: the new
     * document would open without them and nothing on the card would say so. A collection only one side
     * has is no loss - as a column only one side has.
     */
    internal static BasedOnRows? Rows(String head, BasedOnMetadata entry, TableMetadata targetTable, TableMetadata sourceTable)
    {
        if (entry.Each is not { } each)
            return null;
        var target = targetTable.FindDetails(each.Details);
        target.CheckKinds(each.Kinds);
        if (!sourceTable.Details.TryGetValue(each.Details, out var source))
            throw new InvalidOperationException(
                $"{head}: 'each' names '{each.Details}', and {sourceTable.Path} has no collection of that name to copy from");
        if (target.Details.Keys.FirstOrDefault(source.Details.ContainsKey) is { } inner)
            throw new InvalidOperationException(
                $"{head}: the rows of '{each.Details}' hold '{inner}' in both {sourceTable.Path} and {targetTable.Path}, and a birth copies no rows inside a row - they would be lost. Drop 'each', and the rows are entered by hand");
        if (target.Kinds.Count == 0)
        {
            if (source.Kinds.Count > 0)
                throw new InvalidOperationException(
                    $"{head}: '{each.Details}' of {sourceTable.Path} has kinds and that of {targetTable.Path} has none - which rows go is written nowhere");
            return new(target, source, [(null, null)]);
        }
        if (source.Kinds.Count == 0)
        {
            if (each.Kinds.Count != 1)
                throw new InvalidOperationException(
                    $"{head}: '{each.Details}' of {sourceTable.Path} has no kinds, so its rows go into one kind - name one in 'kinds'");
            return new(target, source, [(each.Kinds[0], null)]);
        }
        if (each.Kinds.FirstOrDefault(k => !source.Kinds.ContainsKey(k)) is { } missing)
            throw new InvalidOperationException(
                $"{head}: kind '{missing}' of '{each.Details}' is not a kind of {sourceTable.Path}. Its kinds: {String.Join(", ", source.Kinds.Keys)}");
        return new(target, source, [.. each.Kinds.Select(k => ((String?)k, (String?)k))]);
    }
}
