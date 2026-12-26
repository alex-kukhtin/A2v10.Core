// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;

namespace A2v10.Metadata;

/* What the endpoint's own metadata.json declares, as opposed to the shape it works on. The same
 * text is deserialized twice - once into TableMetadata, once into this - and each type picks up
 * the keys it knows. 'table' is deliberately in both: here it answers 'was it written', there
 * 'what is it'. See CLAUDE.md, "Declarations".
 */

/* The 'rules' block: the key is the KIND of rule and the field names live inside it, so each kind
 * carries its own shape. See CLAUDE.md, "Declarations".
 */
public abstract record RuleSet
{
    public String[] Required { get; init; } = [];
    public Dictionary<String, String> Visible { get; init; } = [];
    public Dictionary<String, InheritMetadata> Inherit { get; init; } = [];

    /* Reference -> the field that holds its owner, as written. For a record where the owner cannot be
     * found - two fields could hold it (Debtor and Creditor, Agent and Consignee) - and for one where
     * the found one is not meant. MetadataExtensions.OwnerLinks; resolved as OwnerDescriptor.
     */
    public Dictionary<String, String> Owner { get; init; } = [];

    /* Role -> path, as written (VatRoles). null - not written, which '{}' is not: a layer that writes
     * the map replaces the one beneath it (Merge).
     */
    public Dictionary<String, String>? Vat { get; init; }

    // the rules of this block itself, the conditions under it aside
    internal Boolean IsWritten => Required.Length > 0 || Visible.Count > 0 || Inherit.Count > 0 || Owner.Count > 0 || Vat != null;
}

/* A member of the model whose value is JS - a Vue computed: a getter, and a setter when what it
 * shows can be typed. Not a rule: the author names it, where 'visible' is named by the platform. The key is a field (the property stands over its column, and the save sends what the
 * getter returns) or a '$' name of its own (no column, the client never sends it - so 'type' says
 * what it is). The type of a field is in 'fields', and one fact is written once.
 */
public sealed record PropertyMetadata
{
    public ColumnType? Type { get; init; }
    public String Get { get; init; } = default!;
    public String? Set { get; init; }

    internal static Boolean IsOwnName(String key) => key.StartsWith('$');
}

/* A member of a collection's ARRAY ('array.properties'): a getter over the rows - '$sum', a list of
 * ids, an object - and never a setter, an array is not typed into. The key is a '$' name, the array
 * has no columns. 'Type' is written as text, a domain or 'any': a reduce returns whatever it builds,
 * which no domain describes.
 */
public sealed record ArrayPropertyMetadata
{
    internal const String AnyType = "any";

    public String Type { get; init; } = default!;
    public String Get { get; init; } = default!;
}

/* The scope of the collection itself, beside the scope of its row: 'this' is the array, and the
 * generated type is '{row type}Array'. A node and not a key, so the array has the same vocabulary as
 * every other scope.
 */
public sealed record ArrayDeclarationMetadata
{
    public Dictionary<String, ArrayPropertyMetadata> Properties { get; init; } = [];
}

public sealed record RuleMetadata : RuleSet
{
    public List<ConditionalRuleMetadata> When { get; init; } = [];

    /* Rules layer kind by kind: mine wins. Lists union, maps override by key. Called on both
     * layering axes - storage under operation (DatabaseMetadataProvider.MergeDeclaration) and
     * collection under row kind (RulesFor) - so it is one implementation. See CLAUDE.md,
     * "Declarations".
     *
     * 'When' is a list and concatenates, storage first: a condition of the storage is said of every
     * document over it, for the same reason its 'required' is.
     *
     * 'Vat' is a map and replaces whole: by key, a kind could not drop a role - a service without
     * Qty and Price would get the collection's back.
     */
    public static RuleMetadata Merge(RuleMetadata own, RuleMetadata storage) => new()
    {
        Required = [.. storage.Required.Union(own.Required)],
        When = [.. storage.When, .. own.When],
        Visible = ByKey(own.Visible, storage.Visible),
        Inherit = ByKey(own.Inherit, storage.Inherit),
        Owner = ByKey(own.Owner, storage.Owner),
        Vat = own.Vat ?? storage.Vat
    };

    // properties layer by the same law, so they take the same implementation
    internal static Dictionary<String, T> ByKey<T>(Dictionary<String, T> own, Dictionary<String, T> storage)
    {
        if (storage.Count == 0)
            return own;
        var merged = new Dictionary<String, T>(storage);
        foreach (var (key, value) in own)
            merged[key] = value;
        return merged;
    }
}

/* What one row kind declares. Rules, properties and the members of its array, nothing else: 'post' is what an operation
 * does and 'table'/'storage' is where data lives - neither is a question a subset of rows can
 * answer. A property can be answered per kind because a kind is its own type.
 */
public sealed record KindDeclarationMetadata
{
    public RuleMetadata Rules { get; init; } = new();
    public Dictionary<String, PropertyMetadata> Properties { get; init; } = [];
    // a kind is its own array too ('StockRows'), so its members can differ from the collection's
    public ArrayDeclarationMetadata Array { get; init; } = new();
}

/* The same kinds under a condition, which scopes rules instead of being a parameter of one ('on
 * credit' adds DueDate and CreditDays).
 *
 * Deliberately NOT derived from RuleMetadata: without a 'When' of its own, nesting has no
 * spelling at all. Depth one is held by the type, not by a rule in the validator.
 */
public sealed record ConditionalRuleMetadata : RuleSet
{
    public String Test { get; init; } = default!;
}

/* One operation of a document as its own file declares it: '<name>.operation.json' beside the
 * document's metadata.json. An operation is what the user switches INSIDE an open document, so it
 * carries only what is re-evaluated on a switch - 'post' and 'rules'. Birth and address (initial
 * values, numbering, fixed fields, forms) belong to the document. See a2v10-md-skill,
 * concepts/operations.
 *
 * 'rules' and 'details' (rules of a collection and of its kinds) become 'when' under a test of the
 * Operation column - one type serves every operation of the document, so the operation in force is
 * a value on the client, not a type (DeclarationBake.WithOperationRules). 'properties' are read so
 * that they can be refused: a property of one operation is that test inside a getter, and nothing
 * writes it. Dropped silently it would be written and never hold.
 */
public sealed record OperationFileMetadata
{
    public List<PostMetadata>? Post { get; init; }
    public RuleMetadata Rules { get; init; } = new();
    public Dictionary<String, PropertyMetadata> Properties { get; init; } = [];
    public Dictionary<String, DeclarationMetadata> Details { get; init; } = [];
}

/* One operation as the rest of the platform needs it. 'Name' is what the file and the url say
 * ('export', ?Op=export); 'Id' is what the registry and every row carry - '<document>.<name>', unique
 * by construction because a document's name is. An endpoint over a document storage that declares
 * no operations is one operation too, implicit, and its Id is the document's name alone - that one
 * has no declaration of its own and never appears here.
 */
public sealed record OperationDeclaration(String Name, String Id, List<PostMetadata> Post,
    RuleMetadata Rules, Dictionary<String, DeclarationMetadata> Details);

public sealed record InitialMetadata(InitialSource Source, String Value);
public sealed record InheritMetadata(String Ref, String Field);

/* One print blank: the file that holds it, and what the menu item calling it is called. A blank is
 * not a kind - it has no window of its own and is opened from inside the endpoint - so it is a flat
 * list here, and the file it names is addressed by path and need not lie anywhere near.
 */
/* One item of the Fill menu: its caption, and the procedure. The procedure takes @Id and @UserId and
 * reads the rest from the saved document; the frame around it is the platform's (SqlBuilder.FillSql).
 */
public sealed record FillMetadata(String? Title, String? Sql);

public sealed record PrintFormMetadata(String Path, String Title, String? Header = null)
{
    /* What '?form=' names, and what the menu item that opens it is built with - so the address the
     * button writes and the one the loader resolves cannot drift. The last segment of the path:
     * 'print/printform1' answers to 'printform1'.
     */
    [JsonIgnore]
    public String Name => Path.Split('/')[^1];
}

/* Two columns and a name. 'Field' and 'Ref' belong to the table the rule is written on and are
 * resolved at load; 'Source' belongs to the table the reference points at, reachable only once the
 * reference graph is linked, so it stays a name - RefMapBuilder.BuildInheritStructure resolves it
 * then. See CLAUDE.md, "Declarations".
 */
public sealed record InheritDescriptor(TableColumn Field, TableColumn Ref, String Source);

/* The field a rule 'owner' names, resolved: in the scope of the reference, or outwards to the header -
 * the order in which an owner is found (MetadataExtensions.OwnerLinks). 'Header' - it is the record's. Which owner column of the
 * target it holds is the far half, matched there by target.
 */
public sealed record OwnerDescriptor(TableColumn Field, Boolean Header);

/* One row set, as everything downstream needs it: the names the generated side calls it by, and
 * the rules in force for it. Built by the bake from the collection and the kind together. A
 * collection without kinds is one row set and not a special case, as TableMetadata.RowSets() has
 * it - the two lists are the same list, one carrying the shape's answer and this one the
 * declaration's.
 *
 * No table here: whoever needs the columns of a row is asking the shape a shape question.
 */
public sealed record RowSetDeclaration(
    String? Kind,
    String Collection,
    String Type,
    RuleMetadata Rules,
    Dictionary<String, PropertyMetadata> Properties,
    Dictionary<String, ArrayPropertyMetadata> ArrayProperties,
    Dictionary<String, InheritDescriptor[]> Inherits,
    Dictionary<String, OwnerDescriptor> Owners,
    VatDescriptor? Vat);

public sealed record DeclarationMetadata
{
    /* Where the shape this endpoint works on comes from - one axis, three spellings, exactly one
     * of them written. 'Table' names my own table; 'Storage' points at a table declared elsewhere,
     * which I write to; 'Surface' points at a shape I only read. None has a default, so 'empty'
     * here means 'not written' and nothing else, and which of the three is legal is decided by the
     * folder - see DatabaseMetadataProvider.CheckShapeSource.
     */
    public String? Table { get; init; }
    public String? Storage { get; init; }
    public String? Surface { get; init; }

    public Dictionary<String, InitialMetadata> InitialValues { get; init; } = [];

    /* The fields this endpoint FIXES, and to what: the rows it is about carry these values, and a
     * new row gets them. One key, two derivations - the WHERE of the index and the fetch
     * (SqlBuilder.FixedPredicate), and a literal initial (Initials). A second endpoint over one table
     * says with this which SUBSET it is a window on; without it, it is the same rows. Per endpoint,
     * never layered from 'storage': which rows an address is about is the address's own act.
     * Values come as JSON writes them (true, 5, "code") and are spelled by the COLUMN - see
     * DeclarationBake.BuildInitials. Only beside 'storage' (CheckShapeSource): an own table has no
     * other endpoint to be a subset against.
     */
    public Dictionary<String, Object> Fixed { get; init; } = [];

    public RuleMetadata Rules { get; init; } = new();

    /* Layered from 'storage' by key, the document's own winning (DatabaseMetadataProvider.MergeDeclaration):
     * a getter on the owner reaches every document over its table, so a getter true of some of them only
     * (a sum of rows, where a payment has none) is written on those. Each document bakes its own template
     * and types from the merged set.
     */
    public Dictionary<String, PropertyMetadata> Properties { get; init; } = [];

    // the members of a collection's array; on the root there is no array, and the bake refuses it
    public ArrayDeclarationMetadata Array { get; init; } = new();
    public List<PostMetadata>? Post { get; init; }
    public String? Autonum { get; init; }

    /* What may be created from this document. The document's and not an operation's: the menu is built
     * once per screen, and in a grid the row it acts on is not known when it is.
     */
    public List<BasedOnMetadata> BasedOn { get; init; } = [];

    /* Role -> verbs, as written; read into EndpointMetadata.Grants. null - not written, which '{}' is not:
     * '{}' is 'no one but the admin', said on purpose.
     */
    public Dictionary<String, String[]>? Grants { get; init; }

    /* The operations of this document, as written: names, in the order the selector shows them, and
     * the first is where a new document starts. Each is a file beside this one; the files are read
     * by the loader into OperationDeclarations. Never layered from 'storage' - the storage is every
     * document and has no operations of its own.
     */
    public List<String> Operations { get; init; } = [];

    // the operations resolved: one per name in 'Operations', each with its file read
    [JsonIgnore]
    public IReadOnlyList<OperationDeclaration> OperationDeclarations { get; init; } = [];

    // rules and inherit declared for the rows of a detail; keys match TableMetadata.Details
    public Dictionary<String, DeclarationMetadata> Details { get; init; } = [];

    /* Rules of one row kind, on a details declaration. Keys match TableMetadata.Kinds: the value
     * set of the discriminator there, the address of a rule block here.
     */
    public Dictionary<String, KindDeclarationMetadata> Kinds { get; init; } = [];

    /* The forms this endpoint shows, as the file writes them - keyed by the action that opens
     * them, and that key set is closed (see DeclarationBake.BuildForms). Per endpoint rather than
     * per shape - see CLAUDE.md, "Forms: whole or nothing".
     */
    public Dictionary<String, FormMetadata> Forms { get; init; } = [];

    /* The print blanks this endpoint offers, in menu order. Per endpoint and NOT layered from
     * storage - see MergeDeclaration.
     *
     * Empty is the whole answer to 'does this print', the way an empty 'post' answers 'does this
     * post'.
     */
    public List<PrintFormMetadata> PrintForms { get; init; } = [];

    /* The fills this document offers, in menu order: each a procedure that fills the record from what
     * it holds - saved first, so the procedure reads it. Per endpoint and NOT layered from storage, as
     * the blanks are. Empty is the whole answer to 'does this fill'. See CLAUDE.md, "Fill".
     */
    public List<FillMetadata> Fill { get; init; } = [];

    /* The fill a request names. By its procedure, which is what makes an entry one (CheckFill): an
     * index would run another fill after the list is reordered under an open card, and a fill replaces
     * rows - a wrong one is a silent loss, an unknown one is refused.
     */
    internal FillMetadata FillOf(String? sql) =>
        Fill.FirstOrDefault(f => String.Equals(f.Sql, sql, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"fill: '{sql}' is not a fill of this document. Declared: {String.Join(", ", Fill.Select(f => $"'{f.Sql}'"))}");

    // before anything resolves: what the file alone answers
    internal static void CheckFill(TableMetadata table, List<FillMetadata> fill)
    {
        if (fill.Count == 0)
            return;
        if (table.Kind != TableKind.Document)
            throw new InvalidOperationException(
                $"fill: declared on a {table.Kind}. A fill acts on the record a document card shows - a document only, today");
        foreach (var f in fill)
        {
            if (String.IsNullOrEmpty(f.Sql))
                throw new InvalidOperationException("fill: an entry declares no 'sql' - the procedure it runs");
            // one runs from the button and its title is shown nowhere; of several, the title is the menu item
            if (fill.Count > 1 && String.IsNullOrEmpty(f.Title))
                throw new InvalidOperationException(
                    $"fill: '{f.Sql}' declares no 'title'. Of {fill.Count} fills each is a menu item, and the title is its caption");
        }
        var twice = fill.GroupBy(f => f.Sql, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (twice != null)
            throw new InvalidOperationException($"fill: '{twice.Key}' is declared twice. An entry is its procedure");
    }

    /* The blank a request names. One place, because the fetch, the template and the page all ask -
     * and two blanks answering to one name is refused rather than won by the first: the URL would
     * then address neither of them in particular.
     */
    internal PrintFormMetadata PrintForm(String name)
    {
        var names = String.Join(", ", PrintForms.Select(f => $"'{f.Name}'"));
        var found = PrintForms
            .Where(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => throw new InvalidOperationException(
                $"print: no print form named '{name}' is declared. Declared: {names}"),
            _ => throw new InvalidOperationException(
                $"print: {found.Count} print forms are named '{name}'")
        };
    }

    /* The journals this endpoint posts to, once each. Two legs into one journal (in/out, storno)
     * are two postings and one journal: everything that reads the RESULT of posting - the unpost
     * delete, the transactions dialog - counts tables, not postings.
     *
     * Empty when nothing is declared, which is the same answer as 'this document does not post':
     * the command bar asks it that way and so does the dialog.
     */
    internal IEnumerable<TableMetadata> PostJournals() =>
        Posts().SelectMany(p => p.Post).SelectMany(p => p.Targets).DistinctBy(j => j.SqlTableName);

    /* Every 'post' this endpoint runs, with the operation it belongs to: the endpoint's own (no
     * operation), or one per operation. Never both - a document with operations writes 'post' in
     * each operation's file and not in its own (DatabaseMetadataProvider.CheckOperations), so exactly
     * one 'post' is in force for any document at the moment it is posted.
     */
    internal IEnumerable<(OperationDeclaration? Operation, List<PostMetadata> Post)> Posts() =>
        OperationDeclarations.Count > 0
            ? OperationDeclarations.Select(o => ((OperationDeclaration?)o, o.Post))
            : Post is { Count: > 0 } post ? [(null, post)] : [];

    /* Which of the two spellings each entry uses, before anything is resolved - the resolve itself
     * differs by kind, so this runs first.
     *
     * A 'sql' entry is the ONLY entry. Half the document posted by the platform and half by a
     * procedure cannot say which wrote a row, and its unpost has no order to undo in; two
     * procedures raise the same question and answer it in the file, where nothing shows it. Two
     * procedures are written as one that calls two, where the order is visible in the code.
     */
    internal void CheckPost(String path)
    {
        foreach (var (operation, post) in Posts())
            CheckPost(operation == null ? path : $"{path} ({operation.Name})", post);
    }

    private static void CheckPost(String path, List<PostMetadata> post)
    {
        if (!post.Any(p => p.IsSql))
        {
            foreach (var p in post)
                CheckMapped(path, p);
            return;
        }

        if (post.Count > 1)
            throw new InvalidOperationException(
                $"post: {path}: 'sql' posts the whole document, so it is the only entry ({post.Count} written)");

        var one = post[0];
        if (String.IsNullOrEmpty(one.Sql!.Post))
            throw new InvalidOperationException($"post: {path}: 'sql' declares no 'post'");
        if (one.Journals.Count == 0)
            throw new InvalidOperationException(
                $"post: {path}: 'sql' declares no 'journals'. Name every journal the procedure writes - the transactions dialog is built from them, and so is the unpost when it is not declared");

        // keys of the other spelling, which a procedure maps itself: silently ignored otherwise
        List<String> mapping = [];
        if (!String.IsNullOrEmpty(one.Journal)) mapping.Add("journal");
        if (one.Dir != PostDirection.None) mapping.Add("dir");
        if (one.Storno) mapping.Add("storno");
        if (one.Each != null) mapping.Add("each");
        if (one.Document.Count > 0) mapping.Add("document");
        if (one.Row.Count > 0) mapping.Add("row");
        if (!String.IsNullOrEmpty(one.Ledger)) mapping.Add("ledger");
        mapping.AddRange(LedgerKeys(one));
        if (mapping.Count > 0)
            throw new InvalidOperationException(
                $"post: {path}: 'sql' does the mapping itself, so {String.Join(", ", mapping.Select(m => $"'{m}'"))} say nothing here");
    }

    private static IEnumerable<String> LedgerKeys(PostMetadata p)
    {
        if (p.Sum != null) yield return "sum";
        if (p.Dt != null) yield return "dt";
        if (p.Ct != null) yield return "ct";
    }

    /* A mapped entry names one target, and the target decides the keys: a journal leg is one row
     * with its direction ('dir', blocks of the entry), a ledger posting is two legs, one possibly empty, with
     * blocks of their own ('sum', 'dt', 'ct'). A key of the other spelling would be silently ignored.
     * 'storno' is both's: it negates what adds up and keeps the side - of the posting, never of one leg,
     * which would leave two debits.
     */
    private static void CheckMapped(String path, PostMetadata p)
    {
        var hasJournal = !String.IsNullOrEmpty(p.Journal);
        if (hasJournal == p.IsLedger)
            throw new InvalidOperationException(hasJournal
                ? $"post: {path}: an entry declares both 'journal' and 'ledger'"
                : $"post: {path}: an entry declares none of 'journal', 'ledger', 'sql'");
        if (p.Journals.Count > 0)
            throw new InvalidOperationException(
                $"post: {path}: 'journals' names what a procedure writes and belongs to 'sql'; a mapped entry writes the one '{(hasJournal ? "journal" : "ledger")}' it names");

        List<String> foreign = [];
        if (hasJournal)
            foreign.AddRange(LedgerKeys(p));
        else
        {
            if (p.Dir != PostDirection.None) foreign.Add("dir");
            if (p.Document.Count > 0) foreign.Add("document");
            if (p.Row.Count > 0) foreign.Add("row");
        }
        if (foreign.Count > 0)
            throw new InvalidOperationException(hasJournal
                ? $"post: {path} -> {p.Journal}: {String.Join(", ", foreign.Select(m => $"'{m}'"))} belong to a ledger posting"
                : $"post: {path} -> {p.Ledger}: {String.Join(", ", foreign.Select(m => $"'{m}'"))} say nothing to a ledger - the legs are 'dt' and 'ct', each with its own 'const', 'document', 'row'");
        if (p.IsLedger && (p.Dt == null || p.Ct == null || String.IsNullOrEmpty(p.Sum)))
            throw new InvalidOperationException(
                $"post: {path} -> {p.Ledger}: a ledger posting declares 'dt', 'ct' and 'sum'");
        if (p.IsLedger && p.Dt!.IsEmpty && p.Ct!.IsEmpty)
            throw new InvalidOperationException(
                $"post: {path} -> {p.Ledger}: both legs are empty, a posting has at least one side");
    }

    /* The rules in force for one row set. A kind that says nothing is not an empty layer to
     * visit - it is the collection's rules unchanged.
     */
    public RuleMetadata RulesFor(String? kind) =>
        kind != null && Kinds.TryGetValue(kind, out var k) ? RuleMetadata.Merge(k.Rules, Rules) : Rules;

    public Dictionary<String, PropertyMetadata> PropertiesFor(String? kind) =>
        kind != null && Kinds.TryGetValue(kind, out var k) ? RuleMetadata.ByKey(k.Properties, Properties) : Properties;

    public Dictionary<String, ArrayPropertyMetadata> ArrayPropertiesFor(String? kind) =>
        kind != null && Kinds.TryGetValue(kind, out var k) ? RuleMetadata.ByKey(k.Array.Properties, Array.Properties) : Array.Properties;

    /* What a new record starts on AS THE FILE SAYS IT: the declared initials plus the fixed fields
     * as literals. Nothing reads InitialValues past the bake - the check of a set's code reads
     * this, and the two SQL readers read MetadataExtensions.AllInitials, which is this plus what
     * only the linked reference graph can answer (the operation, the initial state). Declared and
     * derived never share a field, which is why there are two properties and not one filled twice.
     */
    [JsonIgnore]
    public IReadOnlyDictionary<String, InitialMetadata> Initials { get; init; }
        = new Dictionary<String, InitialMetadata>();

    /* What this node's own rules inherit, keyed by the reference that drives it - one handler per
     * reference, one fetch projection per selector. Read by the ROOT; for a collection the answer
     * is per row set and lives in RowSets.
     */
    [JsonIgnore]
    public Dictionary<String, InheritDescriptor[]> Inherits { get; init; } = [];

    // the rule 'owner' of this node resolved, keyed by the reference; as Inherits, per row set for a collection
    [JsonIgnore]
    public Dictionary<String, OwnerDescriptor> Owners { get; init; } = [];

    /* The row sets of THIS collection - empty on the root, which is a record and has none. Filled
     * by the bake from the shape, so it covers every row set the shape has and not only the ones
     * the file happened to mention.
     */
    [JsonIgnore]
    public IReadOnlyList<RowSetDeclaration> RowSets { get; init; } = [];

    // a collection by its address, 'Rows.Parts' (FormElement.DetailsPath); baked, so every collection of the shape is here
    internal DeclarationMetadata DetailsAt(String path) =>
        path.Split('.').Aggregate(this, (declaration, key) => declaration.Details[key]);

    /* The two ways of pointing elsewhere answer one question, so the loader asks them as one: a
     * path, and the key it was written under. The key travels with the path because every message
     * about it has to name what the author actually wrote.
     */
    [JsonIgnore]
    public String? SharedShape =>
        !String.IsNullOrEmpty(Storage) ? Storage
        : !String.IsNullOrEmpty(Surface) ? Surface
        : null;

    [JsonIgnore]
    public String SharedShapeKey => String.IsNullOrEmpty(Storage) ? "surface" : "storage";

    // my own file declares the shape: nothing to resolve, and it is mine to deploy
    [JsonIgnore]
    public Boolean HasOwnShape => SharedShape is null;
}
