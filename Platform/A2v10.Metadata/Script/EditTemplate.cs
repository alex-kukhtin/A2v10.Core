// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace A2v10.Metadata;

internal partial class ScriptBuilder
{
    internal Task<String> CreateEditTemplate()
    {
        return Table.Kind switch
        {
            TableKind.Document => CreateDocumentTemplate(),
            _ => CreateGenericEditTemplate()
        };
    }

    /* One property per strip of the form this template serves, opening on the strip's first tab -
     * read off the FORM and not off the collections, because that is where strips exist. Driven
     * from the shape it declared a property for every collection: one too few for a form with two
     * strips over one collection, and one too many for every collection no strip shows.
     */
    private IEnumerable<String> TabStateProperties()
    {
        foreach (var strip in Endpoint.Form(Constants.FormNames.Edit).TabStrips())
            yield return $$"""'{{Table.TypeName}}.{{strip.TabState}}': {type: String, value: '{{strip.Elements[0].TabValue}}'}""";
    }

    /* The query a picker sends - to its browse as the url's, to its fetch as arguments: every owner
     * of the target by the name it has THERE, valued from the field here (MetadataExtensions.OwnerLinks).
     * The id and not the element: the fetch reads its arguments as JSON, where an element would
     * arrive whole. An empty one is no filter on both roads - the url drops it, the fetch skips it.
     */
    private IEnumerable<String> OwnerProperties()
    {
        String query(IReadOnlyList<OwnerLink> links, IReadOnlyList<TableMetadata> scopes, TableColumn reference, String type)
        {
            // a row's parent is the array it is in, and the array's - the row that holds it
            String at(Int32 level) => level == 0 ? "this"
                : level == scopes.Count - 1 ? $"this.$root.{Table.Model}"
                : $"this{String.Concat(Enumerable.Repeat(".$parent.$parent", level))}";
            var owners = links.Select(l => $"{l.Owner.Name}: {at(l.Level)}.{l.Field.ModelName}.$id");
            return $$"""'{{type}}.{{reference.OwnersName()}}'({{Self(type)}}) { return { {{String.Join(", ", owners)}} }; }""";
        }

        foreach (var column in Table.AllColumns())
            if (column.OwnerLinks([Table], Endpoint.Declaration.Owners) is { Count: > 0 } links)
                yield return query(links, [Table], column, Table.TypeName);

        // a property of the TYPE, and a kind is its own type - with its own rule 'owner'
        foreach (var node in Table.AllDetails())
        {
            var scopes = Table.ScopesAt(node.Path);
            foreach (var rs in Endpoint.Declaration.DetailsAt(node.Path).RowSets)
                foreach (var column in node.Table.AllColumns())
                    if (column.OwnerLinks(scopes, rs.Owners) is { Count: > 0 } links)
                        yield return query(links, scopes, column, rs.Type);
        }
    }

    /* A declared property lands on the TYPE, and a kind is its own type - which is why the types had
     * to be split before a property could differ per kind at all. 'Sum' computed in one kind and
     * entered in another is not two expressions, it is a getter here and data there, and one type
     * cannot be both. With a setter it is Vue's { get, set }.
     */
    private IEnumerable<String> DeclaredProperties()
    {
        String property(String type, String key, PropertyMetadata p) => p.Set == null
            ? $$"""'{{type}}.{{key}}'({{Self(type)}}) { return {{p.Get}}; }"""
            : $$"""'{{type}}.{{key}}': { get({{Self(type)}}) { return {{p.Get}}; }, set({{Self(type)}}{{(IsTs ? ", " : "")}}value{{Ann("any")}}) { {{p.Set}}; } }""";

        foreach (var (key, p) in Endpoint.Declaration.Properties)
            yield return property(Table.TypeName, key, p);
        foreach (var rs in RowSets)
        {
            foreach (var (key, p) in rs.Properties)
                yield return property(rs.Type, key, p);
            // a member of the ARRAY lands on the array's type, and an array is not typed into
            foreach (var (key, p) in rs.ArrayProperties)
                yield return $$"""'{{rs.Type}}Array.{{key}}'({{Self($"{rs.Type}Array")}}) { return {{p.Get}}; }""";
        }
    }

    /* 'required' of one scope, field by field. Unconditional, it is the platform's shorthand; only
     * under conditions, it is one rule whose 'when' holds if any of them does - 'required' unions, so
     * two conditions on one field are one requirement, and two rules would report it twice. The test
     * is the author's text with 'this' as the record, which is how the platform calls 'when'.
     */
    private Dictionary<String, String> RequiredRules(RuleMetadata rules, String type)
    {
        var result = rules.Required.ToDictionary(f => f, _ => "`@[Error.Required]`");
        var conditional = rules.When
            .SelectMany(w => w.Required.Select(f => (Field: f, w.Test)))
            .Where(x => !result.ContainsKey(x.Field))
            .GroupBy(x => x.Field);
        foreach (var g in conditional)
        {
            var test = g.Count() == 1 ? g.First().Test : String.Join(" || ", g.Select(x => $"({x.Test})"));
            result[g.Key] = $$$"""{valid: 'notBlank', msg: `@[Error.Required]`, when({{{Self(type)}}}) { return {{{test}}}; }}""";
        }
        return result;
    }

    private Task<String> CreateGenericEditTemplate()
    {
        IEnumerable<String> properties()
        {
            foreach (var state in TabStateProperties())
                yield return state;
            foreach (var p in DeclaredProperties())
                yield return p;
            foreach (var owners in OwnerProperties())
                yield return owners;
        }

        IEnumerable<String> events()
        {
            if (Table.HasTags)
                yield return """'g.tags.saved': tagsSaved""";
            foreach (var e in RuleEvents().Concat(LookupEvents()))
                yield return e;
        }

        IEnumerable<String> validators()
        {
            var required = RequiredRules(Endpoint.Declaration.Rules, Table.TypeName);
            foreach (var col in Table.AllColumns(c => c.Unique || required.ContainsKey(c.Name)))
            {
                if (col.Unique && required.TryGetValue(col.Name, out var both))
                    yield return $$"""
                '{{Table.Model}}.{{col.Name}}': [
                    {{both}},
                    {valid: {{col.Name.ToLowerInvariant()}}Duplicate, async: true, msg: `@[Error.Duplicate]`}]
                """;
                else if (required.TryGetValue(col.Name, out var rule))
                    yield return $"'{Table.Model}.{col.Name}': {rule}";
                else if (col.Unique)
                    yield return $$"""'{{Table.Model}}.{{col.Name}}': {valid: {{col.Name.ToLowerInvariant()}}Duplicate, async: true, msg: `@[Error.{{Table.CollectionName}}.Duplicate.{{col.Name}}]`}""";
            }

            foreach (var (path, rs) in RowPaths())
                foreach (var (f, rule) in RequiredRules(rs.Rules, rs.Type))
                    yield return $"'{path}.{f}': {rule}";
        }

        IEnumerable<String> functions()
        {
            foreach (var c in Table.Columns.Where(c => c.Unique))
            {
                yield return $$"""
                function {{c.Name.ToLowerInvariant()}}Duplicate(el, val) {
                    if (!val) return true;
                    return el.$vm.$asyncValid('{{c.Name}}.Unique', {Id: el.Id, Value: val});
                }
                """;
            }

            if (Table.HasTags)
            {
                var tags = Constants.FieldNames.Tags;
                yield return $$"""
                function tagsSaved(root) {
                	if (root.Params.For !== '{{Table.Model}}') return;
                	let tags = root.{{tags}};
                	this.Tags.$copy(tags);
                	this.{{Table.Model}}.{{tags}}.forEach(lt => {
                		let nt = tags.find(t => t.Id == lt.Id);
                		if (nt) lt.$merge(nt);
                	});
                }
                """;
            }

            foreach (var f in RuleFunctions())
                yield return f;
        }

        const String jsDivider = ",\n\t\t";

        var templ = $$"""
        {{Imports(TemplateTypes(), "./edit")}}{{RuleRequires()}}{{TemplateDecl}} {
            properties: {
                {{String.Join(jsDivider, properties())}}
            },
            validators: {
                {{String.Join(jsDivider, validators())}}
            },
            events: {
                {{String.Join(jsDivider, events())}}
            }
        };

        {{TemplateExport}}

        {{String.Join('\n', functions())}}
        """;
        return Task.FromResult<String>(templ);
    }

    private Task<String> CreateDocumentTemplate()
    {
        IEnumerable<String> properties()
        {
            foreach (var state in TabStateProperties())
                yield return state;
            foreach (var p in DeclaredProperties())
                yield return p;
            foreach (var owners in OwnerProperties())
                yield return owners;
        }

        IEnumerable<String> validators()
        {
            foreach (var (f, rule) in RequiredRules(Endpoint.Declaration.Rules, Table.TypeName))
                yield return $"'{Table.Model}.{f}': {rule}";

            // required lands on the PATH, and each row set has its own
            foreach (var (path, rs) in RowPaths())
                foreach (var (f, rule) in RequiredRules(rs.Rules, rs.Type))
                    yield return $"'{path}.{f}': {rule}";
        }

        const String jsDivider = ",\n\t\t";

        var endpoint = Endpoint.Path;
        /* fill: the bar saved the record first (XamlBuilder.ButtonFill) and passes the entry's procedure;
         * the procedure wrote rows the card shows, so the card is read again. 'this' is a parameter in TS only
         */
        var fillArgs = String.Join(", ", new[] { Self("TRoot"), $"sql{Ann("string")}" }.Where(a => a.Length > 0));
        var templ = $$"""
        {{Imports(TemplateTypes(), "./edit")}}{{RuleRequires()}}{{TemplateDecl}} {
            options: {
                globalSaveEvent: 'g.document.saved'
            },
            properties: {
                {{String.Join(jsDivider, properties())}}
            },
            validators: {
                {{String.Join(jsDivider, validators())}}
            },
            events: {
                {{String.Join(jsDivider, RuleEvents().Concat(LookupEvents()))}}
            },
            commands: {
                post,
                unPost,
                fill
            }
        };

        {{TemplateExport}}

        async function post({{Self("TRoot")}}) {
            const ctrl{{Ann("IController")}} = this.$ctrl;
            await ctrl.$invoke('post', {Id: this.{{Table.Model}}.Id}, '{{endpoint}}');
        	this.{{Table.Model}}.Done = true;
            ctrl.$emitGlobal('g.document.posted', this);
            ctrl.$requery();
        }

        async function unPost({{Self("TRoot")}}) {
            const ctrl{{Ann("IController")}} = this.$ctrl;
            await ctrl.$invoke('unpost', {Id: this.{{Table.Model}}.Id}, '{{endpoint}}');
        	this.{{Table.Model}}.Done = false;
            ctrl.$emitGlobal('g.document.posted', this);
            ctrl.$requery();
        }

        async function fill({{fillArgs}}) {
            const ctrl{{Ann("IController")}} = this.$ctrl;
            await ctrl.$invoke('fill', {Id: this.{{Table.Model}}.Id, Sql: sql}, '{{endpoint}}');
            ctrl.$requery();
        }

        {{String.Join('\n', RuleFunctions())}}
        """;
        return Task.FromResult<String>(templ);
    }
}
