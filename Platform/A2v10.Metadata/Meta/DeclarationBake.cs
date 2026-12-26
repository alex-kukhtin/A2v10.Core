// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace A2v10.Metadata;

/* The pass that pairs a declaration with the shape it speaks about, run once while the endpoint is
 * built - before publication, reporting by throwing. See CLAUDE.md, "Declarations".
 *
 * A pass rather than a method of DeclarationMetadata because it walks TWO types at once and its
 * checkers are shared by both levels of that walk; FormMetadata.Bake is an instance method for the
 * mirror reason, its walk never leaves its own type family. Readers that descend the same levels
 * the pass fills live here too - AllInherits is the one.
 */
internal static class DeclarationBake
{
    /* Checked here, where the table is at hand: a misspelled name would otherwise produce no
     * validator at all, which is exactly the failure a missing validator cannot be told apart from.
     * Default columns count as fields - 'Name' and 'Date' are part of the record, they are only not
     * spelled in 'fields'.
     */
    private static void CheckNames(TableMetadata table, String[] names, String what)
    {
        foreach (var name in names)
            if (!table.AllColumns().Any(c => c.Name == name))
                throw new InvalidOperationException($"{what}: field '{name}' not found in {table.SqlTableName}");
    }

    /* The one place a name is turned into a column, and the only place that needs the table for it.
     * What arrives is already layered - by MergeDeclaration and RulesFor - so there is no second
     * source to merge with here. Private on purpose: a second caller would be a second moment at
     * which 'what is in force' could be decided.
     */
    private static Dictionary<String, InheritDescriptor[]> BuildInherits(TableMetadata table, RuleMetadata rules)
    {
        var declared = rules.Inherit;
        if (declared.Count == 0)
            return [];

        // Default columns count, as in CheckNames: 'Memo' and 'Folder' are the record's too
        var columns = table.AllColumns().ToList();

        static TableColumn Find(TableMetadata t, IReadOnlyList<TableColumn> cols, String name, String what) =>
            cols.FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"inherit: {what} '{name}' not found in {t.SqlTableName}");

        IEnumerable<InheritDescriptor> Resolve()
        {
            foreach (var kp in declared)
            {
                var field = Find(table, columns, kp.Key, "field");
                if (field.HasSqlAs)
                    throw new InvalidOperationException(
                        $"inherit: field '{field.Name}' has 'sqlAs' - its value is the database's, a snapshot has nowhere to land");
                var refColumn = Find(table, columns, kp.Value.Ref, "ref");
                if (!refColumn.IsRef)
                    throw new InvalidOperationException($"inherit: ref '{refColumn.Name}' is not a reference");
                yield return new InheritDescriptor(field, refColumn, kp.Value.Field);
            }
        }

        return Resolve().GroupBy(d => d.Ref.Name).ToDictionary(g => g.Key, g => g.ToArray());
    }

    /* The rule 'owner' of one scope, names turned into columns - the near half. The key is a reference
     * of this scope, as every rule's key is; the value is found where an owner is found, here and then
     * outwards to the header, so a contract in a row names the debtor of the document. Whether the target has an
     * owner the field can hold is the far half, asked where the links are (MetadataExtensions.OwnerLinks).
     */
    private static Dictionary<String, OwnerDescriptor> BuildOwners(IReadOnlyList<TableMetadata> scopes, RuleMetadata rules)
    {
        var table = scopes[0];
        Dictionary<String, OwnerDescriptor> owners = [];
        foreach (var (name, holder) in rules.Owner)
        {
            var reference = table.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"owner: field '{name}' not found in {table.SqlTableName}");
            if (!reference.IsRef)
                throw new InvalidOperationException($"owner: '{name}' is not a reference - only a reference picks among the records of an owner");
            var head = $"owner: '{name}' -> '{holder}'";
            if (holder == name)
                throw new InvalidOperationException($"{head}: a reference is not its own owner");
            var (field, holds) = scopes.Select(s => (Field: s.AllColumns().FirstOrDefault(c => c.Name == holder), Scope: s))
                .FirstOrDefault(x => x.Field != null);
            if (field == null)
                throw new InvalidOperationException(
                    $"{head}: field '{holder}' not found in {String.Join(" nor in ", scopes.Select(s => s.SqlTableName))}");
            if (!field.IsRef)
                throw new InvalidOperationException($"{head}: '{holder}' is not a reference, and an owner is a record");
            owners[name] = new OwnerDescriptor(field, scopes.Count > 1 && ReferenceEquals(holds, scopes[^1]));
        }
        return owners;
    }

    /* The 'vat' map of one row set, resolved. A path is '[$root.<Model>.]Field[.Field]': the prefix
     * moves to the root, the second name reads through a reference - one hop, as 'inherit' does - and
     * stays a name until phase 4 (VatOperand). An output is a field of the row itself: the rule writes
     * its row, never another record. The root is passed down because only a collection has rules of
     * this kind, and its paths reach the header.
     */
    private static VatDescriptor? BuildVat(TableMetadata table, TableMetadata root, RuleMetadata rules)
    {
        if (rules.Vat is not { } declared)
            return null;

        static String List(IEnumerable<String> names) => String.Join(", ", names);

        var unknown = declared.Keys.Where(k => !VatRoles.All.Any(r => r.Name == k)).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException(
                $"vat: [{List(unknown)}] declared, and the roles are: {List(VatRoles.All.Select(r => r.Name))}");
        var missing = VatRoles.All.Where(r => r.IsRequired && !declared.ContainsKey(r.Name)).Select(r => r.Name).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"vat: [{List(missing)}] not named. Required: {List(VatRoles.All.Where(r => r.IsRequired).Select(r => r.Name))}");
        if (declared.ContainsKey(VatRoles.Qty) != declared.ContainsKey(VatRoles.Price))
            throw new InvalidOperationException(
                $"vat: '{VatRoles.Qty}' and '{VatRoles.Price}' are named together or not at all - the amount is their product, and a row without them types its '{VatRoles.Sum}'");

        const String rootPrefix = "$root.";

        VatOperand Resolve(VatRole role, String path)
        {
            var head = $"vat: '{role.Name}' -> '{path}'";
            var isRoot = path.StartsWith(rootPrefix, StringComparison.Ordinal);
            var names = (isRoot ? path[rootPrefix.Length..] : path).Split('.');
            var scope = table;
            if (isRoot)
            {
                if (names[0] != root.Model)
                    throw new InvalidOperationException($"{head}: the root is '{root.Model}' - '$root.{root.Model}.<field>'");
                scope = root;
                names = names[1..];
            }
            if (names.Length is 0 or > 2 || names.Any(String.IsNullOrEmpty))
                throw new InvalidOperationException(
                    $"{head}: a path is a field, or a reference and a field of its target, with '$root.{root.Model}.' before it for the header");
            if (role.IsOutput && (isRoot || names.Length > 1))
                throw new InvalidOperationException($"{head}: the rule writes '{role.Name}', so it names a field of the row itself");

            var column = scope.AllColumns().FirstOrDefault(c => c.Name == names[0])
                ?? throw new InvalidOperationException($"{head}: field '{names[0]}' not found in {scope.SqlTableName}");
            if (names.Length == 2)
                return column.IsRef
                    ? new VatOperand(column, isRoot, names[1])
                    : throw new InvalidOperationException($"{head}: '{column.Name}' is not a reference, so '{names[1]}' is read through nothing");

            if (column.Type != role.Domain)
                throw new InvalidOperationException($"{head}: '{role.Name}' is '{role.Domain}', and '{column.Name}' is '{column.Type}'");
            if (role.IsOutput && column.HasSqlAs)
                throw new InvalidOperationException(
                    $"{head}: '{column.Name}' has 'sqlAs' - its value is the database's, what the rule writes has nowhere to land");
            if (role.IsOutput && rules.Inherit.ContainsKey(column.Name))
                throw new InvalidOperationException(
                    $"{head}: '{column.Name}' is also in 'inherit'. The rule writes it; inherited, the value is the record's - one field, one source of value");
            return new VatOperand(column, isRoot, null);
        }

        return new VatDescriptor(declared.ToDictionary(kp => kp.Key, kp => Resolve(VatRoles.Of(kp.Key), kp.Value)));
    }

    /* A field the rule names is not a property: an input under a getter emits no '.change', so the rows
     * are never recomputed; an output under one has two sources of value. Asked by the scope that holds
     * the properties - the row set for its own fields, the root for the '$root' ones.
     */
    private static void CheckVatNotProperty(VatDescriptor vat, Dictionary<String, PropertyMetadata> properties, Boolean root)
    {
        foreach (var (role, operand) in vat.Roles)
            if (operand.IsRoot == root && properties.ContainsKey(operand.Column.Name))
                throw new InvalidOperationException(VatRoles.Of(role).IsOutput
                    ? $"properties: '{operand.Column.Name}' is written by 'vat' as '{role}' - one field, one source of value"
                    : $"properties: '{operand.Column.Name}' is read by 'vat' as '{role}', and a getter emits no '.change' - the rows would never be recomputed");
    }

    /* What a '$' name may be: a value the form shows, so the type says format and control and nothing
     * else. Listed, not refused one by one - the norm says it this way, and a type nobody thought of
     * passes a list of refusals. Out by the same rule: a reference or an image (drawn through its map,
     * and nothing loads one for a name with no column), a type the platform finds a column by (its
     * meaning is the column), the raw tier (a SQL spelling chooses storage, and there is none).
     */
    private static readonly ColumnType[] _propertyTypes = [ColumnType.String, ColumnType.Memo,
        ColumnType.Amount, ColumnType.Price, ColumnType.Qty, ColumnType.Percent, ColumnType.Factor, ColumnType.Money,
        ColumnType.Date, ColumnType.DateTime, ColumnType.Boolean, ColumnType.Integer, ColumnType.Color];

    private static String Camel(ColumnType type) => Char.ToLowerInvariant(type.ToString()[0]) + type.ToString()[1..];

    /* A property over a field stands in for its column, so the field must be one, and its type is
     * the one in 'fields'. A '$' name has no column to take a type from, and the form takes format
     * and control from the type, so it is written here - one of _propertyTypes.
     *
     * 'inherit' on the same field is refused: inherited, the value is the record's snapshot; under a
     * property it is the getter's. One field, one source of value.
     */
    private static void CheckProperties(TableMetadata table, Dictionary<String, PropertyMetadata> properties, RuleMetadata rules)
    {
        foreach (var (key, p) in properties)
        {
            if (String.IsNullOrEmpty(p.Get))
                throw new InvalidOperationException($"properties: '{key}' declares no 'get'");
            if (PropertyMetadata.IsOwnName(key))
            {
                if (p.Type is not { } type)
                    throw new InvalidOperationException(
                        $"properties: '{key}' has no column, so 'type' says what it is - the form takes its format and control from it");
                if (!_propertyTypes.Contains(type))
                    throw new InvalidOperationException(
                        $"properties: '{key}' is of type '{Camel(type)}'. A '$' name holds a value the form shows - one of {String.Join(", ", _propertyTypes.Select(t => $"'{Camel(t)}'"))}");
                continue;
            }
            if (!table.AllColumns().Any(c => c.Name == key))
                throw new InvalidOperationException(
                    $"properties: field '{key}' not found in {table.SqlTableName}. A name of its own, with no column, starts with '$'");
            if (p.Type != null)
                throw new InvalidOperationException(
                    $"properties: '{key}' declares 'type'. It is a field, and its type is the one in 'fields'");
            if (rules.Inherit.ContainsKey(key))
                throw new InvalidOperationException(
                    $"properties: '{key}' is also in 'inherit'. Inherited, the value is the record's; under a property it is the getter's - one field, one source of value");
        }
    }

    /* A member of the array has no column, so every key is a '$' name. 'type' is required and is a
     * domain or 'any': a reduce returns whatever it builds - a sum, a list of ids, an object.
     */
    private static void CheckArrayProperties(Dictionary<String, ArrayPropertyMetadata> properties)
    {
        foreach (var (key, p) in properties)
        {
            if (!PropertyMetadata.IsOwnName(key))
                throw new InvalidOperationException(
                    $"array: '{key}' - an array has no columns, so a member of it is a name of its own and starts with '$'");
            if (String.IsNullOrEmpty(p.Get))
                throw new InvalidOperationException($"array: '{key}' declares no 'get'");
            if (String.IsNullOrEmpty(p.Type))
                throw new InvalidOperationException(
                    $"array: '{key}' declares no 'type'. A domain, or '{ArrayPropertyMetadata.AnyType}' for whatever the getter builds");
            if (p.Type != ArrayPropertyMetadata.AnyType && !Enum.GetNames<ColumnType>().Contains(p.Type, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"array: '{key}' is of type '{p.Type}', which is neither a domain nor '{ArrayPropertyMetadata.AnyType}'");
        }
    }

    /* A condition holds the same rules as the block it stands in, and they are checked the same way.
     * 'inherit' under one is refused rather than dropped: no generator writes it, and it also lands
     * in the SQL of a birth, where a client test cannot run.
     */
    private static void CheckWhen(TableMetadata table, RuleMetadata rules)
    {
        foreach (var w in rules.When)
        {
            if (String.IsNullOrWhiteSpace(w.Test))
                throw new InvalidOperationException("when: an entry declares no 'test'");
            CheckNames(table, w.Required, $"when '{w.Test}': required");
            if (w.Inherit.Count > 0)
                throw new InvalidOperationException(
                    $"when '{w.Test}': declares 'inherit'. An inherit under a condition is not generated yet; declare it unconditionally.");
            // the save check is SQL over what was sent, and a client test does not run there
            if (w.Owner.Count > 0)
                throw new InvalidOperationException(
                    $"when '{w.Test}': declares 'owner'. Whose record a reference holds is checked on save, where no condition runs; declare it unconditionally.");
            if (w.Vat != null)
                throw new InvalidOperationException(
                    $"when '{w.Test}': declares 'vat'. A vat under a condition is not generated; declare it unconditionally - a document without VAT fixes the field its 'IsVat' names ('fixed').");
        }
    }

    /* Hidden, a field the rule requires always cannot be filled. Structural, by names: an expression is
     * not read, so a 'required' under 'when' beside a 'visible' passes - both may hold the same test.
     * Asked of the merged rules: the storage's 'required' and the document's 'visible' are one pair.
     */
    private static void CheckVisibleRequired(RuleMetadata rules, String where)
    {
        var hidden = rules.Visible.Keys.Where(rules.Required.Contains).ToList();
        if (hidden.Count > 0)
            throw new InvalidOperationException(
                $"visible: [{String.Join(", ", hidden)}]{where} are required unconditionally, and a hidden required field cannot be filled. Put the 'required' under 'when', or drop the 'visible'.");
    }

    /* The rules an operation declares are 'when' under a test of the operation column: one type
     * serves every operation of the document, so the operation in force is a value the client holds.
     * The test is derived, never written - the code is the platform's - and it reads the column
     * through $root, so one spelling serves the header and the rows. A 'when' of the operation's own
     * holds under both tests.
     *
     * The column is there for certain: a document listing operations without it is refused before
     * the bake (DatabaseMetadataProvider.CheckOperationColumn).
     */
    private static DeclarationMetadata WithOperationRules(this DeclarationMetadata declaration, TableMetadata table)
    {
        if (declaration.OperationDeclarations.Count == 0)
            return declaration;
        var column = table.AllColumns().First(c => c.IsOperation);

        static RuleMetadata Under(RuleMetadata into, RuleMetadata rules, String test)
        {
            IEnumerable<ConditionalRuleMetadata> conditional()
            {
                if (rules.IsWritten)
                    yield return new()
                    {
                        Test = test,
                        Required = rules.Required,
                        Visible = rules.Visible,
                        Inherit = rules.Inherit,
                        Owner = rules.Owner,
                        Vat = rules.Vat
                    };
                foreach (var w in rules.When)
                    yield return w with { Test = $"({test}) && ({w.Test})" };
            }
            return into with { When = [.. into.When, .. conditional()] };
        }

        static DeclarationMetadata Collection(DeclarationMetadata into, DeclarationMetadata rules, String test)
        {
            var kinds = new Dictionary<String, KindDeclarationMetadata>(into.Kinds);
            foreach (var (name, kind) in rules.Kinds)
            {
                var target = kinds.GetValueOrDefault(name) ?? new();
                kinds[name] = target with { Rules = Under(target.Rules, kind.Rules, test) };
            }
            return into with
            {
                Rules = Under(into.Rules, rules.Rules, test),
                Kinds = kinds,
                Details = Collections(into.Details, rules.Details, test)
            };
        }

        static Dictionary<String, DeclarationMetadata> Collections(Dictionary<String, DeclarationMetadata> into,
            Dictionary<String, DeclarationMetadata> rules, String test)
        {
            var details = new Dictionary<String, DeclarationMetadata>(into);
            foreach (var (name, collection) in rules)
                details[name] = Collection(details.GetValueOrDefault(name) ?? new(), collection, test);
            return details;
        }

        var result = declaration;
        foreach (var operation in declaration.OperationDeclarations)
        {
            var test = $"this.$root.{table.Model}.{column.Name}.Id === '{operation.Id}'";
            result = result with
            {
                Rules = Under(result.Rules, operation.Rules, test),
                Details = Collections(result.Details, operation.Details, test)
            };
        }
        return result;
    }

    /* Names the file wrote that the shape has no counterpart for. Silently skipping them is what
     * made a typo in a collection or kind key produce an endpoint that simply generated less.
     */
    private static void NoLeftovers(TableMetadata table, IEnumerable<String> declared,
        IEnumerable<String> shape, String what)
    {
        var extra = declared.Except(shape).ToList();
        if (extra.Count == 0)
            return;
        var available = String.Join(", ", shape);
        throw new InvalidOperationException(
            $"{what}: [{String.Join(", ", extra)}] declared for {table.SqlTableName}, which has no such {what}. "
            + (available.Length == 0 ? $"It declares no {what} at all." : $"Available: {available}"));
    }

    /* A filter a column contributes travels in the index query under its own name, beside the keys the
     * index reads for itself - one flat query, so the two cannot be told apart there. Ignoring case: the
     * index looks a filter up in lower case too.
     */
    private static void CheckFilterNames(TableMetadata table, DeclarationMetadata declaration)
    {
        foreach (var f in table.Filters(declaration).Where(f => f.Column != null))
            if (Constants.QueryNames.All.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"field '{f.Column!.Name}' of {table.SqlTableName}: its filter '{f.Name}' is a key the index query reserves ({String.Join(", ", Constants.QueryNames.All)}). Rename the field.");
    }

    /* The root of the walk, phase 1 of the load. It can run this early only because nothing here
     * reaches outside its own table - see InheritDescriptor: there is no way to put a new
     * declaration into a record everyone already points at. What needs the reference graph is
     * phase 3 (BuildForms) or later, into a slot of the endpoint.
     */
    internal static DeclarationMetadata Bake(this DeclarationMetadata declaration, TableMetadata table)
    {
        declaration = declaration.WithOperationRules(table);
        CheckNames(table, declaration.Rules.Required, "required");
        CheckWhen(table, declaration.Rules);
        CheckVisibleRequired(declaration.Rules, "");
        if (declaration.Rules.Vat != null)
            throw new InvalidOperationException(
                $"vat: declared on {table.SqlTableName}, which is a record. VAT is computed per row - declare it under 'details', a field of the header as '$root.{table.Model}.<field>'.");
        if (declaration.Array.Properties.Count > 0)
            throw new InvalidOperationException(
                $"array: declared on {table.SqlTableName}, which is a record. An array is a collection's, under 'details'.");
        CheckProperties(table, declaration.Properties, declaration.Rules);
        NoLeftovers(table, declaration.Kinds.Keys, [], "kinds");
        CheckFilterNames(table, declaration);
        DeclarationMetadata.CheckFill(table, declaration.Fill);
        var baked = declaration.BakeNode([table]);
        foreach (var rowSet in baked.AllRowSets())
            if (rowSet.Vat is { } vat)
                CheckVatNotProperty(vat, declaration.Properties, root: true);
        return baked with { Initials = BuildInitials(declaration, table) };
    }

    /* A fixed value as SQL will spell it, by the column and never by the look of the text - the
     * same rule a literal initial follows (SqlExtensions.SqlLiteral). JSON hands over a Boolean, a
     * number or a string; a reference key is refused there, as it is for a literal initial.
     */
    internal static String FixedText(Object value) => value switch
    {
        Boolean b => b ? "1" : "0",
        null => throw new InvalidOperationException("fixed: a value is null"),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
    };

    // what a value is checked for against the column it starts - a record's field and a report's filter alike
    internal static void CheckInitial(String name, InitialMetadata initial, TableColumn column, String where)
    {
        // unasked, a literal the column cannot hold passed the bake and broke every new record at its load
        if (initial.Source == InitialSource.Literal)
            try
            {
                column.SqlLiteral(initial.Value);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException($"{where}: '{name}' - {ex.Message}", ex);
            }
        if (initial.Source == InitialSource.Context && !Constants.ContextValues.All.Contains(initial.Value))
            throw new InvalidOperationException(
                $"{where}: '{name}' - '{initial.Value}' is not a value of the context. Known: {String.Join(", ", Constants.ContextValues.All)}");
        /* A login is not a person: a manager is the application's catalog, and its key is no login's.
         * Taken silently, the key of the login would land in a reference to another table.
         */
        if (initial is { Source: InitialSource.Context, Value: Constants.ContextValues.CurrentUser } && column.Type != ColumnType.User)
            throw new InvalidOperationException(
                $"{where}: '{name}' is '{column.Type}', and 'currentUser' is a login - it starts a 'user' column only. The person linked to the login is 'source: \"sql\"' over the column of that catalog, '... where [User] = @UserId'.");
    }

    /* The initials of a new record: what the file declared, and the fixed fields on top as literals.
     * Checked here, where the table is at hand: a fixed field must be a column, its value must be
     * spellable for that column, and a field cannot be both fixed and given an initial - two
     * answers to what a new row starts on.
     */
    private static IReadOnlyDictionary<String, InitialMetadata> BuildInitials(DeclarationMetadata declaration, TableMetadata table)
    {
        var initials = new Dictionary<String, InitialMetadata>(declaration.InitialValues);

        /* Asked here and not where literal initials are checked against the codes, because there
         * the two keys have already been merged into one map and the message would name the key
         * the author did not write. The type is enough to ask it this early: whether a column is a
         * state is on the column, and only the CODE it starts on lives in the far half.
         */
        foreach (var (name, initial) in declaration.InitialValues)
        {
            // a name the shape has not: unrefused, it failed at the first 'edit/new', and 'context' never even there
            var column = table.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"initialValues: field '{name}' not found in {table.SqlTableName}");
            if (column.Type == ColumnType.State)
                throw new InvalidOperationException(
                    $"initialValues: '{name}' is a state column. Where a new record starts is the SET's own answer - its value with role '{StateRole.Initial}' - and a second spelling of one fact is free to disagree with it.");
            if (column.HasSqlAs)
                throw new InvalidOperationException(
                    $"initialValues: '{name}' has 'sqlAs' - its value is the database's, a new record does not start on one.");
            CheckInitial(name, initial, column, "initialValues");
        }

        foreach (var (name, value) in declaration.Fixed)
        {
            var column = table.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"fixed: field '{name}' not found in {table.SqlTableName}");
            if (column.Type == ColumnType.State)
                throw new InvalidOperationException(
                    $"fixed: '{name}' is a state column. A fixed field IS the initial of a new record, and a state's initial is the set's - its value with role '{StateRole.Initial}'. An address about some of the states is a filter, not a fixed field.");
            if (column.HasSqlAs)
                throw new InvalidOperationException(
                    $"fixed: '{name}' has 'sqlAs'. A fixed field IS the initial of a new record, and nothing writes one the database computes.");
            var text = FixedText(value);
            column.SqlLiteral(text); // throws for a column no literal can address
            if (initials.ContainsKey(name))
                throw new InvalidOperationException(
                    $"fixed: '{name}' is also in 'initialValues'. A fixed field IS the initial of a new record; keep one.");
            initials[name] = new InitialMetadata(InitialSource.Literal, text);
        }
        return initials;
    }

    /* Which shapes have forms at all - a table is deployed whether or not anything renders it, and
     * the template knows the standard command bar of the rendered kinds only.
     *
     * Asked of the TABLE: an endpoint has a type and no kind, and the registry of operations is a
     * table of this kind served by an endpoint of its own.
     */
    internal static Boolean HasForms(this TableMetadata table) =>
        table.Kind is TableKind.Catalog or TableKind.Document
            or TableKind.Journal or TableKind.Operation or TableKind.AccPlan or TableKind.Ledger;

    /* Every form of the endpoint - declared or default, resolved against the shape either way, and
     * total: for a shape that renders, all three keys are present. See CLAUDE.md, "Forms: whole or
     * nothing". Phase 3 (NormalEndpointMetadata.BakeForms), over the BAKED declaration: a row's form
     * reads what the rules of its row set write.
     */
    internal static IReadOnlyDictionary<String, FormMetadata> BuildForms(this DeclarationMetadata declaration,
        TableMetadata table, AppPlatformId platformId)
    {
        String[] names = [Constants.FormNames.Index, Constants.FormNames.Browse, Constants.FormNames.Edit];
        NoLeftovers(table, declaration.Forms.Keys, names, "forms");

        if (!table.HasForms())
            return new Dictionary<String, FormMetadata>();

        // the edit dialog has no bar - its commands are the buttons at its foot - so a slot there never renders
        if (declaration.Forms.GetValueOrDefault(Constants.FormNames.Edit) is { Is: FormKind.Dialog, Toolbar.Commands.Count: > 0 })
            throw new InvalidOperationException(
                $"form '{Constants.FormNames.Edit}': 'toolbar' declared on a dialog, which has no command bar.");

        // which form, on the way out: three are built in one breath, and nothing deeper knows which
        FormMetadata Build(String name, Func<TableMetadata, FormMetadata> createDefault,
            Func<TableMetadata, List<MemberDescriptor>> candidates, RowCandidates rows)
        {
            try
            {
                return (declaration.Forms.GetValueOrDefault(name) ?? createDefault(table))
                    .Bake(table, candidates(table), [.. table.Filters(declaration)], rows);
            }
            // the author's refusals only; a fault of the platform passes as it is, not as this form's
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException($"form '{name}': {ex.Message}", ex);
            }
        }

        static List<MemberDescriptor> plainRows(String path, TableMetadata rows, String? kind) => rows.RowMembers();

        List<MemberDescriptor> editRows(String path, TableMetadata rows, String? kind)
        {
            var collection = declaration.DetailsAt(path);
            return rows.RowMembers()
                .WithChannels()
                .WithProperties(collection.PropertiesFor(kind))
                .WithVat(collection.RowSets.First(rs => rs.Kind == kind).Vat);
        }

        /* The one place that says which form sees what: the index forms show columns, the edit form
         * shows columns plus whatever a trait contributes, plus the declared properties - the edit
         * template is the one that carries them. See CLAUDE.md, "Members".
         */
        var forms = new Dictionary<String, FormMetadata>()
        {
            { Constants.FormNames.Index,
                Build(Constants.FormNames.Index, t => DefaultFormBuilder.CreateIndexForm(t, declaration, platformId),
                    MemberMetadata.IndexMembers, plainRows) },
            { Constants.FormNames.Browse,
                Build(Constants.FormNames.Browse, t => DefaultFormBuilder.CreateBrowseForm(t, declaration, platformId),
                    MemberMetadata.IndexMembers, plainRows) },
            { Constants.FormNames.Edit,
                Build(Constants.FormNames.Edit, t => DefaultFormBuilder.CreateEditForm(t, switchesOperation: declaration.Operations.Count > 0),
                    t => t.EditMembers().WithChannels().WithProperties(declaration.Properties), editRows) }
        };
        CheckRequiredPlaced(declaration, forms[Constants.FormNames.Edit]);
        return forms;
    }

    /* A required field the edit form has no place for: the record is refused for it, and the user has
     * nowhere to type it. Asked of the baked form - the shown one, own or the storage's - against every
     * rule in force: the record's and the storage's, each operation's (folded into 'when' by now), each
     * row set's. A row field has its place on a tab of its row set, one of a collection inside a row on
     * its 'rows' - per tab: the same collection stands under each kind; a node with no fields carries the
     * whole row. No exception for a field a mechanism fills: neither 'inherit' from an empty source nor
     * an 'initialValues' from an empty slot guarantees a value, and a hidden field cannot be corrected.
     */
    private static void CheckRequiredPlaced(DeclarationMetadata declaration, FormMetadata form)
    {
        HashSet<String> header = [];
        // the row set by its path in the model, 'StockRows.Parts' -> the fields placed for it; null - the whole row
        Dictionary<String, HashSet<String>?> rows = [];

        void Walk(FormElement el, String prefix)
        {
            if (el.RowSet != null)
            {
                var rowSet = $"{prefix}{el.RowSet}";
                var names = el.Members.Select(m => m.Name);
                if (el.Fields.Count == 0)
                    rows[rowSet] = null;
                else if (rows.TryGetValue(rowSet, out var placed))
                    placed?.UnionWith(names);
                else
                    rows[rowSet] = [.. names];
                prefix = $"{rowSet}.";
            }
            else
                header.UnionWith(el.Members.Select(m => m.Name));
            foreach (var child in el.Elements)
                Walk(child, prefix);
        }
        foreach (var el in form.Body.Append(form.Taskpad))
            Walk(el, String.Empty);

        static IEnumerable<String> Required(RuleMetadata rules) =>
            rules.Required.Concat(rules.When.SelectMany(w => w.Required)).Distinct();

        List<String> missing = [.. Required(declaration.Rules).Where(name => !header.Contains(name))];
        /* Only a row set the form shows: one it does not gets no row from it, and a rule over rows that
         * never come has nothing to require - a payment over the shared table has no goods.
         */
        void CheckRows(DeclarationMetadata owner, String prefix)
        {
            foreach (var details in owner.Details.Values)
                foreach (var rowSet in details.RowSets)
                {
                    var path = $"{prefix}{rowSet.Collection}";
                    if (rows.TryGetValue(path, out var placed) && placed != null)
                        missing.AddRange(Required(rowSet.Rules).Where(name => !placed.Contains(name)).Select(name => $"{path}.{name}"));
                    CheckRows(details, $"{path}.");
                }
        }
        CheckRows(declaration, String.Empty);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"form '{Constants.FormNames.Edit}': required [{String.Join(", ", missing)}] - not on the form, so the record is refused for a field the user cannot fill. "
                + "Place each on the form (a row field where the form shows its row set), or drop it from 'required'.");
    }

    // 'scopes' - the node's own table and what it is inside of, out to the record (TableMetadata.ScopesAt)
    private static DeclarationMetadata BakeNode(this DeclarationMetadata declaration, IReadOnlyList<TableMetadata> scopes)
    {
        var table = scopes[0];
        NoLeftovers(table, declaration.Details.Keys, table.Details.Keys, "details");
        return declaration with
        {
            Inherits = BuildInherits(table, declaration.Rules),
            Owners = BuildOwners(scopes, declaration.Rules),
            Details = table.Details.ToDictionary(
                kp => kp.Key,
                kp => (declaration.Details.GetValueOrDefault(kp.Key) ?? new()).BakeCollection([kp.Value, .. scopes]))
        };
    }

    private static DeclarationMetadata BakeCollection(this DeclarationMetadata declaration, IReadOnlyList<TableMetadata> scopes)
    {
        var (table, root) = (scopes[0], scopes[^1]);
        // symmetric to 'array' on the root: 'details' holds the very same record type, so a key it
        // has no answer for would deserialize and then vanish
        if (declaration.Forms.Count > 0)
            throw new InvalidOperationException(
                $"forms: declared on '{table.DetailsKey}', which is a collection. A form belongs to the "
                + "endpoint that shows it and reaches the rows through 'scope'.");
        if (declaration.Fill.Count > 0)
            throw new InvalidOperationException(
                $"fill: declared on '{table.DetailsKey}', which is a collection. A fill acts on the record, and is declared beside its fields.");
        if (declaration.InitialValues.Count > 0)
            throw new InvalidOperationException(
                $"initialValues: declared on '{table.DetailsKey}', which is a collection. A new row is made on the client, "
                + "and the load of a record has no row to carry starting values to.");
        NoLeftovers(table, declaration.Kinds.Keys, table.Kinds.Keys, "kinds");
        return declaration.BakeNode(scopes) with
        {
            RowSets = [.. table.RowSets().Select(rs =>
            {
                var rules = declaration.RulesFor(rs.Kind);
                var properties = declaration.PropertiesFor(rs.Kind);
                var arrayProperties = declaration.ArrayPropertiesFor(rs.Kind);
                CheckNames(table, rules.Required, "required");
                CheckWhen(table, rules);
                CheckVisibleRequired(rules, $" of {rs.Collection}");
                CheckProperties(table, properties, rules);
                CheckArrayProperties(arrayProperties);
                // the generated functions walk a collection of the record (RuleScript)
                if (rules.Vat != null && table.MasterField != root.Model)
                    throw new InvalidOperationException(
                        $"vat: declared on '{rs.Collection}' inside '{table.MasterField}'. VAT is computed on the rows of the record itself, not on a collection inside a row");
                var vat = BuildVat(table, root, rules);
                if (vat != null)
                    CheckVatNotProperty(vat, properties, root: false);
                return new RowSetDeclaration(rs.Kind, rs.Collection, rs.Type, rules, properties,
                    arrayProperties, BuildInherits(table, rules), BuildOwners(scopes, rules), vat);
            })]
        };
    }

    // every row set of an endpoint, nested collections included - the levels the pass fills
    internal static IEnumerable<RowSetDeclaration> AllRowSets(this DeclarationMetadata declaration) =>
        declaration.RowSets.Concat(declaration.Details.Values.SelectMany(d => d.AllRowSets()));

    /* Every inherit of an endpoint, root and rows alike. The consumer is the ref-map closure -
     * which columns a picked object has to carry - and there the union over kinds is what is
     * wanted, because the slot has to exist in the type of whichever kind declared it. A kind that
     * declared nothing contributes the collection's; the duplicates are the caller's to fold.
     */
    internal static IEnumerable<InheritDescriptor> AllInherits(this DeclarationMetadata declaration)
    {
        foreach (var d in declaration.Inherits.Values.SelectMany(x => x))
            yield return d;
        foreach (var rowSet in declaration.RowSets)
            foreach (var d in rowSet.Inherits.Values.SelectMany(x => x))
                yield return d;
        foreach (var detail in declaration.Details.Values)
            foreach (var d in detail.AllInherits())
                yield return d;
    }
}
