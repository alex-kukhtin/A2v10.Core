// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace A2v10.Metadata;

internal partial class ScriptBuilder
{
    internal Task<String> CreateEditMapTS()
    {
        var detailsDecl = String.Empty;

        // the record's references and its rows': both are resolved into this one model
        var refDecl = String.Join("\n", RefTargets(withDetails: true).Select(t => RefTsInterface(t, card: true))) + BlobTsInterface();

        // the arrays an element holds: the record's, or a row's of what is inside it
        static IEnumerable<String> detailsFields(TableMetadata master) =>
            master.Details.Values.SelectMany(t => t.RowSets())
                .Select(rs => $"    readonly {rs.Collection}: {rs.Type}Array;");

        /* A property lands on the ELEMENT, always - it is a member of the record, and a kind that
         * computes differently from its neighbour declares different members, which is the whole
         * reason the types are separate. A property over a column is already declared there, with
         * its real type; repeating it would be a duplicate member, not a second fact. A '$' name is
         * 'any': the TS type is read off the SQL type of a column (ToTsType), and it has none.
         */
        static IEnumerable<String> propertyMembers(IReadOnlyDictionary<String, PropertyMetadata> properties)
        {
            foreach (var (key, p) in properties.Where(kp => PropertyMetadata.IsOwnName(kp.Key)))
                yield return $"\t{(p.Set == null ? "readonly " : "")}{key}: any;";
        }

        // a member of the ARRAY lands on the array's type - 'any', as a '$' name of the element is
        static IEnumerable<String> arrayMembers(IReadOnlyDictionary<String, ArrayPropertyMetadata> properties)
        {
            foreach (var key in properties.Keys)
                yield return $"\treadonly {key}: any;";
        }

        /* The way from a row inside a row to the row that holds it, '$parent.$parent': the platform's own
         * types say IElement there, which has no field to read. One type under every kind of the holder.
         */
        static String parentOfRow(DetailsNode node, String type) =>
            node.Table.IsNested ? $"\n    readonly $parent: {type}Array;" : String.Empty;
        static String parentOfRows(DetailsNode node) =>
            node.Table.IsNested ? $"\n    readonly $parent: {String.Join(" | ", node.Master.RowSets().Select(rs => rs.Type))};" : String.Empty;

        /* The one artifact that is genuinely a join: a row's TYPE is its columns, which only the
         * shape knows, plus what was declared for that row set, which only the declaration knows.
         * One lookup, by the collection key, and it cannot miss - the baked declaration has a
         * node for every collection the shape has.
         *
         * '$root' is this page's root on every element of it: a rule reads the record through it
         * ('this.$root.Document.Operation', DeclarationBake.WithOperationRules), and IElement's own
         * says IRoot, which has no record.
         */
        var detailElems = Table.AllDetails()
            .SelectMany(x => Endpoint.Declaration.DetailsAt(x.Path).RowSets.Select(rs => $$"""
        export interface {{rs.Type}} extends IArrayElement {
            readonly $root: TRoot;{{parentOfRow(x, rs.Type)}}
        {{String.Join("\n", TsProperties(x.Table, card: false).Concat(propertyMembers(rs.Properties)).Concat(detailsFields(x.Table)))}}
        }

        export interface {{rs.Type}}Array extends IElementArray<{{rs.Type}}> {{{parentOfRows(x)}}
        {{String.Join("\n", arrayMembers(rs.ArrayProperties))}}
        }

        """));

        IEnumerable<String> elemProperties()
        {
            foreach (var p in TsProperties(Table, card: true))
                yield return p;
            foreach (var p in propertyMembers(Endpoint.Declaration.Properties))
                yield return p;
            var detFields = detailsFields(Table).ToList();
            if (detFields.Count == 0)
                yield break;
            yield return "\t// Details";
            foreach (var df in detFields)
                yield return df;
        }

        if (detailElems.Any())
            detailsDecl = $"\n{String.Join("\n", detailElems)}\n";

        var templ = $$"""

        {{refDecl}}{{detailsDecl}}
        export interface {{Table.TypeName}} extends IElement {
            readonly $root: TRoot;
        {{String.Join("\n", elemProperties())}}
        }

        export interface TRoot extends IRoot {
            readonly {{Table.Model}}: {{Table.TypeName}};
        }
        """;
        return Task.FromResult<String>(templ);
    }
}
