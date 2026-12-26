// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;
using System.Collections.Generic;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace A2v10.Metadata;

/* What a TABLE is: which baseline it carries (TableDefaultColumns) and what the platform does with
 * its rows. Of the table alone - an endpoint is told apart by its TYPE (ModelBuilderFactory), never
 * by a kind, so a report or an admin screen has no member here: they own no table.
 */
public enum TableKind
{
    // declared by a folder's metadata.json
    Catalog,
    Document,
    Journal,
    Ledger,
    Enum,
    State,
    AccPlan,
    Autonum,
    // a row per user, keyed by the login
    Profile,
    // declared in code: the registry of operation codes (TableMetadataDefaults.OperationsTable)
    Operation,
    // declared in code, deployed by nobody: the logins (TableMetadataDefaults.UsersTable)
    User,
    // a platform table, deployed by the platform script: the writers of journal rows (TableMetadataDefaults.MonikersTable)
    Moniker,
    // satellites of a table above - built beside it, no address of their own
    Details,
    Folders,
    Tags,
    TagEntries,
    AutonumValues
}
public enum ColumnType
{
    // semantic types
    String, // DEFAULT VALUE!!!
    Id,
    /* A key with a meaning outside the database - an account code, written by a file or a person.
     * The same role as Id (the primary key, never updated, [Id!!Id] in the model), a different
     * domain: nvarchar and no sequence. Two types and not a facet on Id: a length turning platformid
     * into nvarchar is a discriminator nobody sees. The role is asked by TableColumn.IsKey.
     */
    NaturalKey,
    /* The key of a login (a2security.Users) - the same role again, a third domain: bigint whatever
     * base the application rests on. The key of the logins' storage (TableMetadataDefaults.UsersTable),
     * which the reference's Id is typed by (ScriptBuilder.RefTsProperties). Not User: that is a
     * reference, and a key that is a reference to itself is the double role an enum's key refuses.
     * Not in the schema: no file writes it.
     */
    UserKey,
    // the key of a moniker (a2app.Monikers): bigint, the same role once more; no file writes it
    MonikerKey,
    Name,
    Memo,
    RowNumber,
    Done,
    Void,
    IsSystem,
    /* The link from a row to the record it is PART of - a details row to its header, a tag entry
     * to the tagged record. Never declared in a file: the platform emits it, names it after the
     * master's Model and finds it back by this type. Belonging is Owner, below.
     */
    Master,
    Parent,
    Folder,
    User,
    RowKind,
    Operation,
    Document,
    /* Journal provenance for a writer that is not the target of the Document column: a reference to
     * its row of a2app.Monikers - one key over every writer, where a Document is the key of one
     * table. Which of the two a writer writes is PostStatements.WriterColumn. Never picked: the post
     * writes it, a link reads it.
     */
    Moniker,
    Row,       // journal provenance: Id of the posted detail row (r.[Id]); null when the post has no 'each'
    RowVersion,
    Color,
    Enum,
    /* A reference to a set of STATES (/state/...). Keyed by a code exactly as an enum is, and a
     * type of its own all the same: the column has to SAY that the record it sits on has a life
     * cycle, instead of making every reader walk RefTable.Storage.Kind to find out - behaviour
     * dispatches on the type here, where everything else in the platform dispatches. One check
     * comes free with it: a state column whose target is not a set of states fails at load.
     */
    State,
    /* A reference to an account of a chart (/accplan/...): keyed by the account code, so spelled as
     * that key and not as platformid - which is why it is a domain of its own and not a Ref. Its own
     * behaviour (the tree picker, 'subtree') is not built yet.
     */
    Account,
    Autonum,
    /* The enterprise the books are kept for: a reference to the author's catalog, picked as a Ref
     * is. A type of its own because the platform reads it - it splits a numbering's counter and
     * gives '{p}' - so it is found by type, at most one per table and none in a collection: a
     * document belongs to one company, and a row to its record.
     */
    Company,
    /* The entity a record BELONGS to: a contract to its agent, a bank account to its owner. A Ref
     * with one behaviour the platform reads - a reference to such a record picks only among those
     * whose owner is the value of the matching field beside it (MetadataExtensions.OwnerLinks).
     * Company is the same behaviour with a fixed target, plus the counter and '{p}'.
     */
    Owner,
    /* The document a document was created FROM. A reference whose target must be a document
     * (DatabaseMetadataProvider.TargetOf); a type of its own because the platform reads it - birth
     * from the basis writes the source's Id into it, and in a header nothing else does, so it is
     * shown as a link and not picked. Not Document: that is a journal's provenance, written by
     * posting - one word for two relations is what Master and Owner were split over.
     */
    BasedOn,
    // the number prefix of a company, '{p}' of a numbering; found by type in the catalog Company points at
    Prefix,
    Direction,  // journal leg sign (+1/-1); vocabulary (In/Out, Dt/Ct) is presentation
    /* A stamp is who + when, written by the platform and never sent by the client. Four types and
     * not two, because nullability is answered by type (DeployNullable): the posting stamp is empty
     * on a draft, the creation and modification stamps never are. WHICH stamp a column is, is its
     * name - every statement writing one names it (Constants.FieldNames), as posting names Done.
     * 'Who' is bigint and not platformid: a login lives in a2security.Users, whatever base the
     * application rests on.
     */
    StampUser,
    StampDate,
    StampUserNull,
    StampDateNull,
    // Semantic Values
    Amount,
    Price,
    Qty,
    Percent,
    Factor,
    // Simple fields
    Ref,
    Date,
    DateTime,
    Money,
    Boolean,
    /* A reference to one blob of a2blob.Blobs: bytes never in the table, only the Id. The type says
     * everything the upload needs - an image, nothing of the endpoint - and the Save checks its token.
     */
    Image,
    //
    Stream,
    // neutral tier - values without business semantics, and the only place an author
    // may refuse behaviour
    Integer,
    // raw - SQL spellings, for when exactly that type is needed. No Bit: it is Boolean spelled
    // by SQL; no Number: Decimal is the number without semantics
    BigInt,
    NChar,
    Decimal,
    Float,
    VarBinary,
    Uniqueidentifier,
    /* platformid with no meaning, for a table the platform builds for itself: the company of a
     * numbering's counter. Not Company - that is a reference, and the counters have no foreign keys,
     * the numbering's own column included. Not Id - that is the key. Not in the schema: no file
     * writes it.
     */
    PlatformId
}

public record RefDescriptor(Int32 Index, TableColumn Column, TableMetadata Table);

public record TableColumn
{
    public TableColumn() { }
    public TableColumn(String name, ColumnType type)
    {
        Name = name;
        Type = type;
    }
    public String Name { get; private set; } = default!;
    public ColumnType Type { get; init; } = default!;
    public String? Target { get; init; } // for refs

    /* A reference points at an ENDPOINT that must resolve to one of our tables: the address
     * comes from the endpoint, the type and column names from its table. Neither is derivable
     * from the other, which is why the resolved link is the container and not the table.
     *
     * IRefTarget and not NormalEndpointMetadata, because a shape can also be served by an
     * endpoint the platform implements itself - see CLAUDE.md, "System endpoints". Every reader
     * asks for exactly the two things the interface carries, so widening it moved no call site.
     */
    [JsonIgnore]
    public IRefTarget? RefTable { get; set; }
    [JsonIgnore]
    public IRefTarget RefTableCheck => RefTable ?? throw new InvalidOperationException($"RefTable for '{Name}' is null");

    [JsonIgnore]
    internal Boolean IsRef => Type is ColumnType.Ref or ColumnType.Master
        or ColumnType.User or ColumnType.Document or ColumnType.Moniker
        or ColumnType.Company or ColumnType.Owner or ColumnType.BasedOn or ColumnType.Operation
        or ColumnType.Enum or ColumnType.State or ColumnType.Account
        or ColumnType.Folder;

    #region Database Fields
    public Int32? Length { get; init; }
    public Int32? Precision { get; init; }
    public Int32? Scale { get; init; }
    /* The key a self link points at, so Parent is spelled as the key of its own table. Set by the
     * platform where the table is in hand (TableDefaultColumns), never in a file.
     */
    [JsonIgnore]
    internal ColumnType KeyType { get; init; } = ColumnType.Id;
    /* No 'Required' here: it is a rule, not a property of the column - see
     * DeclarationMetadata.RuleSet and MetadataExtensions.RequiredFields.
     */
    // OLD -> to RULES
    public Boolean Unique { get; init; }
    /* An SQL expression over the columns of the same row: the column is 'as cast(<expr> as <type>)'
     * (SqlExtensions.SqlAsDefinition). T-SQL as written - nothing here parses it, the deploy is
     * where a wrong one fails. The type is the domain's, so the cast makes the declared type the
     * stored one, and the seed compares one type as for any column.
     * Not a property: that is the form's ('properties', a Vue getter over a column the save writes).
     * The name says the language, so a JS expression is not written here by analogy.
     */
    public String? SqlAs { get; init; }
    #endregion
    // KB, an Image only; checked by the upload, none - no limit, as maxSize of a model.json door
    public Int32? MaxSize { get; init; }
    /* Nothing writes the column - the save, the seed, a posting, a birth - and a declaration naming it
     * as a target is refused at load. Read like any other: a presentation, a filter, a source.
     */
    [JsonIgnore]
    internal Boolean HasSqlAs => SqlAs != null;
    [JsonIgnore]
    internal Boolean IsKey => Type is ColumnType.Id or ColumnType.NaturalKey or ColumnType.UserKey or ColumnType.MonikerKey;
    /* A reference to a SET - a closed list of values declared in a file, which rides with the page
     * whole: there is nothing to browse, and the value travels as its own code. Deliberately not
     * 'keyed by a code': an account and an operation are keyed by one too, and both are fetched by
     * address like any catalog. Asked wherever that difference shows - the search join, the sort,
     * the filter's 'All' row, the type of the parameter - so the sites read one word instead of
     * each comparing types and drifting apart.
     */
    internal Boolean IsSetRef => Type is ColumnType.Enum or ColumnType.State;
    internal Boolean IsOperation => Type == ColumnType.Operation;

    /* The domain has a zero: 'nothing' is a value of it, stored and never NULL. A magnitude has one
     * (0 is not 'unknown', it is none), a flag has one (false is 'no'); a key, a code, a reference,
     * a date, a string have none - their 'nothing' is an absence, and NULL carries it. Asked by
     * meaning, not by what the client sends: the client sends '' and a zero date too.
     * Factor is 0 and not its neutral 1: a rate of 1 in a new document is the author's (initialValues),
     * and DEFAULT 1 would reach only an insert past the platform - the client builds a new row with 0
     * and the merge writes every column.
     * The one road to NOT NULL (DeployDefault), so a statement that names such a column with no source
     * for it - a ledger leg, a seed row - writes the zero: NULL there is refused.
     */
    [JsonIgnore]
    internal Boolean HasZero => Type is ColumnType.Amount or ColumnType.Qty or ColumnType.Price
        or ColumnType.Percent or ColumnType.Factor or ColumnType.Money or ColumnType.Decimal or ColumnType.Float
        or ColumnType.Boolean or ColumnType.IsSystem or ColumnType.Void or ColumnType.Done;

    [JsonIgnore]
    internal Boolean IsStamp => Type is ColumnType.StampUser or ColumnType.StampDate
        or ColumnType.StampUserNull or ColumnType.StampDateNull;

    /* A value that adds up: a sum of rows means something, so storno negates it. Price, Percent,
     * Factor are rates - a reversed row keeps its price. Float, Decimal are numbers with no business
     * meaning, and the platform does not guess one: to be flipped, a column is declared Amount or Qty.
     * See CLAUDE.md, "Storno: what adds up is negated".
     */
    [JsonIgnore]
    internal Boolean IsAdditive => Type is ColumnType.Amount or ColumnType.Qty or ColumnType.Money;

    // who wrote a posting row: filled by the platform from the document, never by a leg or an author
    [JsonIgnore]
    internal Boolean IsProvenance => Type is ColumnType.Document or ColumnType.Moniker
        or ColumnType.Row or ColumnType.Operation or ColumnType.Company;

    [JsonIgnore]
    internal Boolean IsVoid => Type == ColumnType.Void;
    [JsonIgnore]
    internal Boolean IsSearchable => Type == ColumnType.String || Type == ColumnType.Name
        || Type == ColumnType.Memo || Type == ColumnType.Autonum;
    [JsonIgnore]
    internal Boolean IsMemo => Type == ColumnType.Memo;
    /* What the model sees of a record (Mcp/McpProjection) - every column but those that say nothing to it:
     * rv is binary; Void is always 0, a voided record is never shown; Master and RowKind are the same
     * value in every row of a collection, the header's id and the composed collection's kind; a stamp is
     * a bare user id and a time the model never sends and nothing asks it to read - posted or not is Done;
     * an Image is a blob id, which the model can neither read nor write.
     */
    [JsonIgnore]
    internal Boolean IsMcpColumn => !IsStamp && Type is not (ColumnType.RowVersion or ColumnType.Void
        or ColumnType.Master or ColumnType.RowKind or ColumnType.Image);
    [JsonIgnore]
    // a natural key is a code the user reads, not the '#' of a surrogate
    internal String Header => Type == ColumnType.NaturalKey ? "@[Code]" : $"@[{Name}]";
    /* The property the column is under in the model. Its own name, except where the data model reserves
     * the word: 'Parent' is every element's link to its container, so a self link travels as 'ParentElem'.
     */
    [JsonIgnore]
    internal String ModelName => Type == ColumnType.Parent ? Constants.FieldNames.ParentElem : Name;
    // a reference shows its 'Name' property: the resolver fills it from the target's Presentation
    internal String DisplayPath => (IsRef) ? $"{Name}.{Constants.FieldNames.Name}" : ModelName;

    internal void SetName(String name) => Name = name;
}

/* No 'debit'/'credit': a journal has no side of an account, and a ledger names its legs 'dt'/'ct'
 * and refuses 'dir'. As aliases they turned an accounting guess into a silent 'in'.
 */
public enum PostDirection
{
    None,
    In,
    Out
}

/* What a posting iterates: ONE details collection, and which of its kinds.
 *
 * One collection is not a restriction, it is the shape - the generated statement makes a
 * single join and the 'row' overrides resolve against that collection's columns. Spelled as a
 * flat list of row sets it would be expressible to name two, and the ban would have to live in
 * the validator; named this way there is nothing to ban.
 *
 * Both parts are written as they are declared - the key of the collection, the keys of the
 * kinds - and nothing here is composed. The composed name of a row set ('StockRows') belongs
 * to the generated side; putting it in metadata would mean the composition rule lives twice,
 * once in the generator and once in whoever writes the file.
 *
 * Only emptiness is checked, never presence: Kinds defaults to [], so an absent key and an
 * empty one are the same value and no rule can tell them apart. A collection with kinds needs
 * a non-empty list (empty would be the wildcard, and a kind added later would silently join
 * the posting); a collection without kinds needs an empty one.
 */
public sealed record PostEachMetadata
{
    public String Details { get; init; } = default!;
    public List<String> Kinds { get; init; } = [];
}

/* The procedures behind a posting the platform does not write itself. A pair, because a procedure
 * that writes the journals owns the inverse too - and 'unpost' is optional: a procedure that wrote
 * the provenance is undone by the same derived delete as any other posting, and only an inverse
 * that is not a delete (a reversal that keeps the rows) has to be authored.
 */
public sealed record PostSqlMetadata
{
    public String Post { get; init; } = default!;
    // 'unpost' in the file; the camel-case strategy would otherwise ask for 'unPost'
    [JsonProperty("unpost")]
    public String? UnPost { get; init; }
}

/* One leg of a ledger posting: where each column of the leg takes its value. The source is the key
 * of the block, never the look of the value - a literal and a field name are both strings.
 */
public sealed record PostLegMetadata
{
    /* No blocks: this side of the posting does not exist - an opening balance, an off-balance account.
     * Spelled {} and not left out: a forgotten key stays a refusal, and Newtonsoft reads null as left out.
     */
    internal Boolean IsEmpty => Const.Count == 0 && Document.Count == 0 && Row.Count == 0;

    public Dictionary<String, String> Const { get; init; } = [];
    public Dictionary<String, String> Document { get; init; } = [];
    public Dictionary<String, String> Row { get; init; } = [];
}

/* One posting, in one of three spellings: a leg into a journal that the platform maps, a posting
 * into a ledger (two mirrored legs from one declaration, or one leg), or a procedure that posts the whole
 * document. Which key is written decides every other key of the entry, and
 * DeclarationMetadata.CheckPost refuses the combinations that mean nothing.
 */
public sealed record PostMetadata
{
    #region JSON Fields
    public String? Journal { get; init; }
    public String? Ledger { get; init; }
    // one sum for both legs - the balance is structural; the field is of the rows under 'each'
    public String? Sum { get; init; }
    public PostLegMetadata? Dt { get; init; }
    public PostLegMetadata? Ct { get; init; }
    public PostDirection Dir { get; init; }
    public Boolean Storno { get; init; }
    public PostEachMetadata? Each { get; init; }
    public Dictionary<String, String> Document { get; init; } = [];
    public Dictionary<String, String> Row { get; init; } = [];

    public PostSqlMetadata? Sql { get; init; }
    /* What the procedure writes into, named because nothing can read it out of the procedure. The
     * transactions dialog is built from this list, and so is the unpost when it is not declared.
     */
    public List<String> Journals { get; init; } = [];
    #endregion

    [JsonIgnore]
    public TableMetadata? TargetTable { get; set; }
    [JsonIgnore]
    public List<TableMetadata> SqlTargets { get; set; } = [];
    [JsonIgnore]
    public TableMetadata TargetTableCheck => TargetTable ?? throw new InvalidOperationException($"Target table for '{TargetPath}' is null");
    [JsonIgnore]
    public Boolean IsSql => Sql != null;
    [JsonIgnore]
    public Boolean IsLedger => Ledger != null;
    // the path a mapped entry writes to - a journal or a ledger
    [JsonIgnore]
    internal String? TargetPath => Journal ?? Ledger;

    // the journals this posting touches, whoever writes them: what reads the RESULT counts tables
    [JsonIgnore]
    internal IEnumerable<TableMetadata> Targets => IsSql ? SqlTargets : [TargetTableCheck];

    [JsonIgnore]
    public Int16 InOutInt => Dir switch { PostDirection.In => 1, PostDirection.Out => -1, _ => 0 };
}

/* A document that may be created from this one: a command 'create on basis' of this document, and
 * the birth it opens. Declared on the SOURCE, so the command is read off the file of the screen it
 * shows on, as ShowTrans is off 'post'. A list and not a map by path: one source may give two
 * operations of one document, and the order is the menu's.
 *
 * Copying is by name and domain; 'document' holds the deviations only, { field of the target: field
 * of this document }. 'each' names the TARGET's collection and kinds - the rows come from the
 * collection of the same name here.
 */
public sealed record BasedOnMetadata
{
    public String Target { get; init; } = default!;
    // by the name the file and '?Op=' use; written exactly when the target lists operations
    public String? Operation { get; init; }
    public Dictionary<String, String> Document { get; init; } = [];
    public PostEachMetadata? Each { get; init; }

    // phase 4 (DatabaseMetadataProvider.ResolveBasedOnAsync): the document born
    [JsonIgnore]
    public NormalEndpointMetadata? TargetEndpoint { get; set; }
}



public enum InitialSource
{
    Literal,
    Context,
    Profile,
    Policy,
    Sql,
    // a parameter of the url that opens creation; the value is its name, owned by whoever builds the url
    Query
}

/* What the SHAPE has. Printing is deliberately not here: which blanks exist is declared by the
 * endpoint ('printForms'), and one shape shared by several operations cannot answer it - they
 * print different papers. See CLAUDE.md, "Commands".
 */
public enum TableTrait
{
    Audit,
    Hierarchy,
    Folders,
    Tags,
    Attachments,
}

/* The value of a 'kinds' entry, from the shape side - and it is empty on purpose.
 *
 * A kind splits nothing in storage: one table, one set of columns, one table type. What it
 * does split is the model - rows of each kind arrive as their own collection - so the KEYS are
 * shape (the value set of the RowKind column, the CHECK constraint, the composition of the
 * envelope) and the value is behavior. The same text is deserialized into DeclarationMetadata
 * as well, and that is where a kind's rules are read from; here the value is deliberately
 * unreadable, so there is no second place to look for them.
 */
public sealed record TableKindMetadata;

public sealed record TableMetadata
{
    #region Database fields
    // set once, by whoever builds the table: SetDefaults for a folder's file (the folder decides),
    // the factory for a satellite. Never from the file: a key that could set it would be a second
    // discriminator, free to disagree with the first.
    [JsonIgnore]
    public TableKind Kind { get; internal set; }
    public String Schema { get; set; } = default!;
    public String Table { get; set; } = default!;
    public String Model { get; set; } = default!;
    public String Path { get; set; } = default!;
    /* The column a row of this table is SHOWN by wherever it is referenced: a cell of another index,
     * the transactions of a document, a blank. One column and not a template: it is spelled into SQL
     * (resolve, sort, search), where a template would mean formatting values in the server's locale.
     * A composite one is a column the database computes ('sqlAs').
     */
    // empty for a kind no reference points at, as Table is for a kind that has none - see SetDefaults
    [JsonProperty("presentation")]
    internal String Presentation { get; private set; } = default!;

    /* The column a row is CHOSEN by: the selector, the combo of a set, the filter's selector, the text
     * typed to find it. Not the presentation where that cannot be chosen by - a chart is shown by its
     * code and chosen by code and name. Every place knows which of the two it is, so no place decides.
     * Defaults to the presentation.
     */
    [JsonProperty("displayAs")]
    internal String DisplayAs { get; private set; } = default!;

    /* Where a control of choice finds the column on the element. The map carries the presentation as
     * 'Name' and the choice column beside it under its own name - so an element picked in the browse,
     * a row of the target itself, has it already. Null when chosen by what it is shown by: the
     * element's Name, so there is nothing to carry and nothing to write - a control's own default.
     */
    [JsonIgnore]
    internal String? ChoiceProperty => DisplayAs == Presentation ? null : DisplayAs;

    /* The other columns a row is chosen by - an article, a barcode. On the target, beside DisplayAs,
     * because "what am I chosen by" is the target's answer: the places of choice open the target's
     * address and do not know who chooses. Each channel is a column of input of the reference that
     * points here, so the element carries it where the target is chosen (the card's map, the fetch).
     * Checked where DisplayAs is (SetDefaults).
     */
    [JsonProperty("lookup")]
    private Dictionary<String, LookupMatch> _lookup { get; init; } = [];

    [JsonIgnore]
    internal IReadOnlyList<LookupChannel> Lookup { get; private set; } = [];

    internal IEnumerable<TableColumn> LookupColumns => Lookup.Select(l => l.Column);

    [JsonProperty("fields")]
    private Dictionary<String, TableColumn> _fields { get; init; } = [];

    // the authored columns, materialized by Construct
    [JsonIgnore]
    public IReadOnlyList<TableColumn> Columns { get; private set; } = default!;
    public Dictionary<String, TableMetadata> Details { get; private set; } = [];
    public Dictionary<String, TableKindMetadata> Kinds { get; init; } = [];
    /* The rows of a set, as the file writes them: a closed vocabulary declared with the shape, ordered
     * by the order it is written in - 'Kinds' above is the same kind of thing. Read for what a value
     * IS (its role, whether it is void); what the deploy writes is Rows, below.
     */
    public List<SetValueMetadata> Values { get; init; } = [];

    /* The numberings of /autonum, as the file writes them. A key of its own and not 'values': another
     * record shape, and one key shaped by the endpoint kind is two questions under one name.
     *
     * A map and not a list, unlike 'values': there the position IS data (it becomes Order), here
     * nothing but the key means anything - so the key stays outside, as it does in 'fields'. The
     * price is that two identical keys are silently collapsed to the last by the parser, where a
     * list could be checked; that is the trade the format already makes everywhere else.
     */
    [JsonProperty("autonums")]
    private Dictionary<String, AutonumMetadata> _autonums { get; init; } = [];

    // materialized by Construct, the key written into each, as a column takes its Name
    [JsonIgnore]
    public IReadOnlyList<AutonumMetadata> Autonums { get; private set; } = [];
    public List<TableTrait> Traits { get; init; } = [];

    /* The file beside metadata.json that holds the rows the deploy merges into this table. A key
     * of every table, processed per kind: today only a chart of accounts reads it, and the load
     * refuses it anywhere else (AccountRows.Check).
     */
    public String? Seed { get; init; }

    /* The rows a file declares WITH the table, whatever grammar declared them - a set's values, the
     * numberings, a chart's seed, the operation codes - as one thing: the key and the columns the row
     * names. Filled by the load (RegistryRows), before the table is published; read by the
     * fingerprint (Xtra) and by the one merge the deploy writes. Declared and derived never share a
     * field: Values and Autonums stay the file's form, read for their meaning. See CLAUDE.md, "Rows
     * declared with the table".
     */
    [JsonIgnore]
    public IReadOnlyList<SeedRow> Rows { get; internal set; } = [];

    /* The chart a ledger posts against - the target of its Acc and CorrAcc. One chart per ledger: a
     * Plan column would make every foreign key composite. Required on a ledger and refused elsewhere
     * (DatabaseMetadataProvider.CheckLedgerKeys). The key is named for the kind of its target.
     */
    [JsonProperty("accplan")]
    public String? AccPlan { get; init; }

    /* The catalog of currencies a ledger's legs are kept in - the target of its baseline Currency, and
     * what brings Currency and CurSum into the baseline at all. No default. Refused anywhere but on a
     * ledger (DatabaseMetadataProvider.CheckLedgerKeys), required where the chart has an IsCurrency
     * account (CheckLedgerColumns).
     */
    [JsonProperty("currency")]
    public String? Currency { get; init; }

    // for sql
    [JsonIgnore]
    public String TypeName => $"T{Model}";
    [JsonIgnore]
    public String RefTypeName => $"TR{Model}";
    [JsonIgnore]
    public String CollectionName => Model.Plural();

    // a collection inside a row: its master is a collection too
    [JsonIgnore]
    internal Boolean IsNested { get; private set; }

    /* What ties a row to the rows inside it while neither is stored: a new row has no Id, and the rows
     * inside it need one. Columns of the table type alone, filled by the save (DataTableBuilder) and
     * never by the client; the names are the core's, reserved in every model (FieldInfo.ReservedWords).
     */
    [JsonIgnore]
    internal IEnumerable<String> LinkColumns
    {
        get
        {
            if (Kind == TableKind.Details && Details.Count > 0)
                yield return Constants.FieldNames.Guid;
            if (IsNested)
                yield return Constants.FieldNames.ParentGuid;
        }
    }

    /* The key this collection was declared under in Details. Not the same thing as
     * CollectionName: that one is derived from Model, this one is what the author wrote, and
     * the envelope has always used the written key.
     */
    [JsonIgnore]
    public String DetailsKey { get; private set; } = String.Empty;

    /* The name of the link back to the header, and it is the MASTER'S Model - so a waybill's rows
     * carry [Waybill], not one word repeated in every details table in the database. One rule for
     * every link column then: it is named for what it points at, the way refs already are.
     *
     * Held rather than derived because the column is emitted from the hanging table alone
     * (DetailsDefaultColumns, TagsEntriesDefaultColumns), which does not know its master; this is
     * set where the master IS in hand, beside Table, which is built from the same Model. Everything
     * else asks here, and the places that used to spell the name literally now find the column the
     * way the platform finds every other one - by its type.
     *
     * Two setters, one per satellite kind (SetDetailDefaults, CreateTagEntriesTable), and nothing
     * else may write it: a table that hangs under nobody has no master field, and an empty string
     * is that answer rather than a name nobody chose.
     */
    [JsonIgnore]
    public String MasterField { get; internal set; } = String.Empty;

    /* Both names of one kind, and neither part is a constant.
     *
     * The collection is kind + the declared key ('Stock' + 'Rows'), the row type is 'T' + kind
     * + the singular model ('T' + 'Stock' + 'Row'). A second collection declared as 'Links'
     * with model 'Link' therefore gives StockLinks/TStockLink from the very same rule - which
     * is the whole reason the parts are read off the declaration instead of being spelled out.
     */
    public String KindCollectionName(String kind) => $"{kind}{DetailsKey}";
    public String KindTypeName(String kind) => $"T{kind}{Model}";

    /* A row set is addressed by its PARTS - the collection key and the kind key, both written
     * exactly as they were declared. The composed name ('StockRows') is the generated side and
     * never appears in metadata: written there, the composition rule would live twice, once in
     * the generator and once in whoever writes the file, with nothing to keep them equal.
     *
     * The form's (scope, kind) and post's (details, kinds) ask the same question, so they ask
     * it here.
     */
    internal TableMetadata FindDetails(String details)
    {
        if (Details.TryGetValue(details, out var d))
            return d;
        throw new InvalidOperationException(ComposedRowSetHint(details)
            ?? $"Details '{details}' not found in {Path}. Available: {String.Join(", ", Details.Keys)}");
    }

    /* The one wrong spelling that is not a typo, and therefore the only one worth its own
     * message: the name the generated side calls a row set by. It is built from the two parts
     * that ARE written, so a reader who has met it in the model, in a tab or in a table type will
     * try it here - and 'Available: Rows' answers a question they did not ask, twice, because
     * their name looks nothing like a misspelling of it.
     *
     * Only kinded collections can produce the confusion: without kinds the composed name and the
     * declared key are the same string, so there is nothing to tell apart.
     */
    private String? ComposedRowSetHint(String name)
    {
        foreach (var (key, detail) in Details)
            foreach (var kind in detail.Kinds.Keys)
                if (detail.KindCollectionName(kind) == name)
                    return $"'{name}' is the name of the generated side (model property, tab value, "
                        + $"table type) and is never written in metadata. Name its parts instead: "
                        + $"scope '{key}', kind '{kind}'.";
        return null;
    }

    /* Only emptiness is examined, never presence - an absent key and an empty list are one
     * value (see PostEachMetadata). Both directions throw, and the first one is the load
     * bearing half: a kind added later must not join an existing posting or an existing tab
     * without any file changing.
     */
    internal void CheckKinds(IReadOnlyList<String> named)
    {
        if (Kinds.Count > 0 && named.Count == 0)
            throw new InvalidOperationException(
                $"'{DetailsKey}' declares kinds ({String.Join(", ", Kinds.Keys)}); name the ones meant - 'all of them' has no spelling");
        if (Kinds.Count == 0 && named.Count > 0)
            throw new InvalidOperationException(
                $"'{DetailsKey}' declares no kinds, but [{String.Join(", ", named)}] were named");
        foreach (var k in named)
            if (!Kinds.ContainsKey(k))
                throw new InvalidOperationException(
                    $"'{DetailsKey}': kind '{k}' not declared. Available: {String.Join(", ", Kinds.Keys)}");
    }

    // the name the row set has on the generated side - model property, tab state value, TVP
    internal String RowSetName(String? kind) => kind == null ? DetailsKey : KindCollectionName(kind);

    /* Every row set of this collection, with the names the generated side calls it by. A
     * collection without kinds is one row set, not a special case - which is what lets the
     * emitting code above be written once instead of branching on Kinds.Count everywhere.
     */
    internal IEnumerable<(String? Kind, String Collection, String Type)> RowSets() =>
        Kinds.Count == 0
            ? [(null, DetailsKey, TypeName)]
            : Kinds.Keys.Select(k => ((String?)k, KindCollectionName(k), KindTypeName(k)));


    [JsonIgnore]
    public Boolean HasTags => Traits.Contains(TableTrait.Tags);
    public Boolean HasFolders => Traits.Contains(TableTrait.Folders);
    // the stamps come with the kind (TableDefaultColumns), so the table answers by its columns
    [JsonIgnore]
    internal Boolean HasStamps => this.AllColumns(c => c.IsStamp).Any();

    #endregion

    // Service variables
    [JsonIgnore]
    public String SqlSchema => Schema.ToSqlSchema();
    [JsonIgnore]
    public String SqlTableName => $"{SqlSchema}.[{Table}]";
    /* What a reference to this table is resolved from - a document's carries its address
     * (SqlDbGenerator.CreateRefViewsScript), a login's its display name (a2v10_metadata.sql)
     */
    [JsonIgnore]
    internal String RefSourceName => Kind switch
    {
        TableKind.Document => $"{SqlSchema}.[{Table}$Ref]",
        TableKind.User => TableMetadataDefaults.UsersRefSourceName,
        _ => SqlTableName
    };
    /* Indexes the PLATFORM needs, not indexes an application wants: code-only, no file key. An
     * index is safe to hold here in a way a primary key was not - nothing else in the platform
     * reads one, so this cannot become a knob that only the DDL honours. What it does buy is a
     * uniqueness the generated SQL can then lean on.
     *
     * Declared where the table is built, plus one per writer key of a posting table: unpost deletes by
     * it, and deleting the writer or its moniker checks the foreign key by it - without one both scan a
     * journal of millions of rows, and a repost after a load is thousands of them in a row.
     */
    private readonly List<TableIndex> _indexes = [];
    [JsonIgnore]
    public IReadOnlyList<TableIndex> Indexes
    {
        get => [.. _indexes, .. WriterColumns.Select(c => new TableIndex(false, [c.Name]))];
        init => _indexes = [.. value];
    }

    /* The keys a posting row is written by - one per row (CliDatabaseCreator.CreateChecks), which one per writer
     * (PostStatements.WriterColumn). Two keys of two spaces, so two columns of a report and never one map.
     */
    [JsonIgnore]
    internal IReadOnlyList<TableColumn> WriterColumns =>
        [.. this.AllColumns().Where(c => c.Type is ColumnType.Document or ColumnType.Moniker)];

    [JsonIgnore]
    public String SqlSequenceName => $"{SqlSchema}.[SQ_{Table}]";
    /* The type the rows of this table arrive in, named by the PATH in the model and not by the
     * model alone: a type name is global to its schema, while a collection's model is a word
     * inside its master's model. Every document writes "model": "Row" - that is the natural word -
     * so the unqualified name gave every one of them doc.[Row.Meta.TableType]: the deploy emits
     * drop + create per collection, the last shape wins, and the saves of the others hand a
     * DataTable of another shape to a type that no longer describes it. The table itself never
     * collided, because SetDetailDefaults prefixes it with the name of its master.
     *
     * Written rather than derived, for the reason MasterField is: the hanging table does not know
     * its master, and the one place that does is the factory below - so nothing has to be held
     * for a reader that only composes a name.
     */
    [JsonIgnore]
    internal String SqlTableTypeName { get; private set; } = default!;
    [JsonIgnore]
    public String? FileHash { get; set; }

    /* The baseline, materialized by Construct. Built once and not per call: a column is an object the
     * load writes into (RefTable), and a fresh one per call would lose it.
     */
    [JsonIgnore]
    internal IReadOnlyList<TableColumn> DefaultColumns { get; private set; } = default!;

    /* Every input of the baseline (Kind, Traits, MasterField) is set before the call, and so are
     * the two the type name is composed of. The master's path of models is a PARAMETER and not a member:
     * it is an input of one name and nothing else reads it, so a caller that has the master hands
     * it over instead of every table carrying a field for it. Null is the answer of everything
     * whose model already stands alone in its schema: a shape addressed by a folder, and the two
     * satellites built in code (tag entries, autonum counters), whose model is composed from the
     * master's at the factory.
     */
    internal void Construct(String? masterPath = null)
    {
        DefaultColumns = [.. this.CreateDefaultColumns()];
        Columns = [.. _fields.Select(kp => { kp.Value.SetName(kp.Key); return kp.Value; })];
        Autonums = [.. _autonums.Select(kp => kp.Value with { Id = kp.Key })];
        var path = masterPath == null ? Model : $"{masterPath}.{Model}";
        SqlTableTypeName = $"{SqlSchema}.[{path}.Meta.TableType]";
    }

    // the primary key: always named Id (CreateTable), found by its role like every other column
    [JsonIgnore]
    internal TableColumn KeyColumn => this.AllColumns().First(c => c.IsKey);

    /* What a list sorts by: any column but a set's, and the header offers no sort on it. Both candidates
     * lie about what the column shows: 'Order' is the order the set was declared in, 'Name' is a
     * localization key, and the cell displays the translation of that key - so neither is the alphabet
     * the reader sees. Read by the index and by the tool that refuses a name the index would drop.
     */
    [JsonIgnore]
    internal IEnumerable<TableColumn> SortColumns => this.AllColumns().Where(c => !c.IsSetRef);

    internal TableColumn? SortColumn(String? name) =>
        SortColumns.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    internal String RowKindField => this.AllColumns().FirstOrDefault(c => c.Type == ColumnType.RowKind)?.Name
        ?? throw new InvalidOperationException($"The table {SqlTableName} does not have a RowKind column");

    [JsonIgnore]
    internal Boolean IsCatalog => Kind == TableKind.Catalog;
    [JsonIgnore]
    internal Boolean IsDocument => Kind == TableKind.Document;
    [JsonIgnore]
    internal Boolean IsMoniker => Kind == TableKind.Moniker;
    [JsonIgnore]
    internal Boolean IsJournal => Kind == TableKind.Journal;
    [JsonIgnore]
    internal Boolean IsLedger => Kind == TableKind.Ledger;
    /* Rows the post writes and the unpost deletes, and nothing else: no save sends them, so they have no
     * table type, and their card only shows.
     */
    [JsonIgnore]
    internal Boolean IsWrittenByPost => IsJournal || IsLedger;
    /* A set: rows declared in the file, deployed with the table, no screen of its own, reached only
     * through the columns pointing at it. Asked by everything that walks values, so that a kind
     * added to the family is added here and not to a comparison in five generators.
     */
    [JsonIgnore]
    internal Boolean IsSet => Kind is TableKind.Enum or TableKind.State;
    [JsonIgnore]
    internal Boolean IsState => Kind == TableKind.State;
    [JsonIgnore]
    internal Boolean IsTags => Kind == TableKind.Tags;
    [JsonIgnore]
    internal Boolean IsTagEntries => Kind == TableKind.TagEntries;
    [JsonIgnore]
    internal Boolean HasPeriod => IsDocument || IsJournal || IsLedger;

    /* The colour a ROW draws in. A property of the row and not of the reference to it, so it is
     * asked of the shape and never of the kind: a state carries one because its baseline does, a
     * catalog because the author declared the column, and both paint the same badge wherever the
     * row is shown. That is why nothing has to be declared on the referring side - the colour
     * travels with every resolve (SqlBuilder.RefFields) and with every candidate list.
     *
     * Two such columns are not an answer: which of them is the row's colour would be a guess, so
     * none is, and each then draws as an ordinary column of its own. Said here rather than at the
     * three readers, so they cannot drift on what 'has a colour' means.
     */
    [JsonIgnore]
    internal TableColumn? ColorColumn
    {
        get
        {
            var colors = this.AllColumns(c => c.Type == ColumnType.Color).Take(2).ToList();
            return colors.Count == 1 ? colors[0] : null;
        }
    }

    /* The columns a reference to this table carries beside its key and name: one list for the SQL
     * that sends them (SqlBuilder.RefFields) and the type that promises them (ScriptBuilder
     * .RefTsProperties), so a column sent is a column typed. The choice column, the colour, a
     * state's role - and a set's own fields: a set has no screen and is read only through the
     * columns pointing at it, so what its author declared is read off the reference
     * (row.VatRate.Rate) or nowhere. Not a set's references: the map sends the column and resolves
     * nothing behind it, and the type would promise an element where a key arrives. A moniker's link -
     * where its writer opens and with what Id. A document's Done and address are not columns of the
     * table (RefSourceName) and are spelled apart.
     */
    [JsonIgnore]
    internal IEnumerable<TableColumn> RefColumns
    {
        get
        {
            TableColumn?[] platform = [
                ChoiceProperty is { } choice ? this.AllColumns().First(c => c.Name == choice) : null,
                ColorColumn,
                IsState ? DefaultColumns.First(c => c.Name == Constants.FieldNames.Role) : null];
            var own = IsSet ? Columns.Where(c => !c.IsRef)
                : IsMoniker ? DefaultColumns.Where(c => TableMetadataDefaults.MonikerLinkMembers.Contains(c.Name))
                : [];
            return platform.OfType<TableColumn>().Concat(own).DistinctBy(c => c.Name);
        }
    }

    /* The table is named after the Model of the record and after the TABLE of a collection: the model of
     * a row is 'Row' in every document, so 'RowParts' of two documents of one schema would be one table.
     * 'modelPath' is the models from the record down to the master, the stem of the type name.
     */
    private void SetDetailDefaults(TableMetadata master, String key, TableMetadata root, String modelPath)
    {
        IsNested = master.Kind == TableKind.Details;
        // the data would carry them; a strip of tabs inside a row is a screen nobody designed
        if (IsNested && Kinds.Count > 0)
            throw new InvalidOperationException(
                $"{root.Path}: details '{key}' inside '{master.DetailsKey}' declares kinds ({String.Join(", ", Kinds.Keys)}). Kinds split a collection of the record, not one inside a row");
        Schema = master.Schema;
        Kind = TableKind.Details;
        DetailsKey = key;
        MasterField = master.Model;
        Table = $"{(IsNested ? master.Table : master.Model)}{key}";
        Construct(modelPath);
        // the cascade from the master finds the rows by it, on every row a save deletes
        if (IsNested)
            _indexes.Add(new TableIndex(false, [MasterField]));
        foreach (var d in Details)
            d.Value.SetDetailDefaults(this, d.Key, root, $"{modelPath}.{Model}");
    }

    /* Every collection under this table at any depth, a master before what hangs under it. The path is the
     * declared keys ('Rows.Parts'): a key alone is no address, two collections may each hold 'Parts'.
     */
    internal IEnumerable<DetailsNode> AllDetails(String prefix = "") =>
        Details.SelectMany(d => d.Value.AllDetails($"{prefix}{d.Key}.").Prepend(new DetailsNode($"{prefix}{d.Key}", d.Value, this)));

    /* Where the rows at 'path' look for a value they do not hold: their own table, the row they are inside
     * of, and so on out to the record - nearest first. The path is AllDetails'; none is the record alone.
     */
    internal IReadOnlyList<TableMetadata> ScopesAt(String? path)
    {
        List<TableMetadata> scopes = [this];
        foreach (var key in path?.Split('.') ?? [])
            scopes.Insert(0, scopes[0].Details[key]);
        return scopes;
    }

    /* The folders of a catalog: declared by the owner's trait and served by the owner's actions, so
     * the owner's address is theirs too. Shown by Name - Folder is a reference, and the map resolves
     * it by the presentation like any other.
     */
    internal void SetFolderDefaults(TableMetadata owner)
    {
        Kind = TableKind.Folders;
        Schema = owner.Schema;
        Model = $"{owner.Model}Folder";
        Table = $"{owner.Model}$Folders";
        Path = owner.Path;
        Construct();
        Presentation = Constants.FieldNames.Name;
        DisplayAs = Constants.FieldNames.Name;
    }
    internal void SetDefaults(TableKind kind, String schema, String table) => SetDefaults(kind, schema, schema, table);

    /* 'schema' is the kind the folder is of, 'folder' where the file lies - one word unless an
     * alias (app.json) puts a kind's endpoints into a folder of another name. Everything below is
     * defaulted from the kind; only Path is the folder's.
     */
    internal void SetDefaults(TableKind kind, String schema, String folder, String table)
    {
        Kind = kind;
        // the file that declares this table; spelled like EndpointMetadata.Path, because a
        // moniker's ObjectType is this value and has to be comparable to an address
        Path = String.IsNullOrEmpty(table) ? $"/{folder}" : $"/{folder}/{table}";
        /* One registry at one address, so all three are defaults nobody needs to write; written,
         * they win. The rows land where documents do - a namespace of its own is the address, not
         * their home. The price is this 'if': the method now knows one namespace by name, and the
         * next registry adds a branch here rather than following a rule.
         */
        if (schema == Constants.SchemaNames.Autonum)
        {
            if (String.IsNullOrEmpty(Schema))
                Schema = Constants.SchemaNames.Document;
            if (String.IsNullOrEmpty(Model))
                Model = TableMetadataDefaults.AutonumModel;
            if (String.IsNullOrEmpty(Table))
                Table = TableMetadataDefaults.AutonumTable;
        }
        /* A set of states is named after the ENTITY whose states they are - /state/order - and its
         * model may not be that entity's word. Model is the stem of five names, and one of them is
         * the collection the candidates arrive in: they arrive in the root of the model of the very
         * page that shows the record, where 'Orders' is already the records themselves. Two arrays
         * under one name, two TROrder in one .d.ts, '@[Order.packed]' over the document's own keys -
         * all silent, and all unavoidable, because a set of states is always named after something
         * that has a screen. An enum escapes it by being named after a concept ('vatrate'), not
         * after an owner.
         *
         * So the default is composed, not the folder alone. Not a guess of the kind refused for
         * table names: nothing is inflected, and 'order' + 'State' is reproducible in the head. A
         * written 'model' still wins - this only makes the readable address safe by default.
         */
        // not defaults: the readers spell the table (TableMetadataDefaults.ProfileSqlTable), so the file names none
        if (schema == Constants.SchemaNames.Profile)
        {
            // the page /_profile binds the account beside the slots, so the model is fixed as the table is
            if (!String.IsNullOrEmpty(Table) || !String.IsNullOrEmpty(Schema) || !String.IsNullOrEmpty(Model))
                throw new InvalidOperationException(
                    $"{Path}: the profile's table is the platform's, {TableMetadataDefaults.ProfileSqlTable} - 'table', 'schema' and 'model' are not written");
            Model = TableMetadataDefaults.ProfileModel;
            Table = TableMetadataDefaults.ProfileTable;
        }
        if (schema == Constants.SchemaNames.State && String.IsNullOrEmpty(Model))
            Model = $"{table.KebabToPascal()}State";
        if (String.IsNullOrEmpty(Schema))
            Schema = schema;
        /* No default for Table. Pluralising the folder name looks like a convention but is a
         * guess: English plurals are irregular, and the name has to be reproduced exactly
         * wherever it surfaces later - migrations, deploy, ejected SQL, legacy mapping - where
         * a near miss creates a second table instead of failing. DatabaseMetadataProvider
         * requires it to be declared, so an empty Table here belongs to a kind that has none.
         */
        /* Kebab, not just capitalized: the folder is an address segment and may be written
         * 'vat-rates', while Model is the stem of a TYPE name (TVatRates, TRVatRates) and of the
         * collection. A dash survives every quoted place it lands in and fails in the unquoted
         * ones - a generated class name among them - which is a break far from its cause.
         * The file in the kind's folder (document/metadata.json) has no folder of its own: its
         * folder is the kind's. Empty, the name travelled into the DDL as a column '[]'.
         */
        if (String.IsNullOrEmpty(Model))
            Model = (String.IsNullOrEmpty(table) ? folder : table).KebabToPascal();
        Construct();

        /* Only the kinds a reference points at are shown by anything; a journal or the numbering
         * registry is nobody's target, so 'presentation' written there is refused rather than left a
         * key with no effect. Not written: each kind answers for itself - an account is shown by its
         * code and chosen by code and name (DisplayName), a document by its number, the rest by Name. A natural key is not a code the user reads
         * by itself: an enum's key is written by the file and read by nobody. Written: it must be a
         * column, because downstream it is an identifier inside SQL.
         */
        TableColumn? column(ColumnType type) => this.AllColumns().FirstOrDefault(c => c.Type == type);

        void present(TableColumn? byDefault, TableColumn? chosenBy = null)
        {
            if (String.IsNullOrEmpty(Presentation))
                Presentation = byDefault?.Name
                    ?? throw new InvalidOperationException(
                        $"{Path}: nothing to be shown by - declare 'presentation', or add a Name or autonum column");
            else if (!this.AllColumns().Any(c => c.Name == Presentation))
                throw new InvalidOperationException($"{Path}: presentation '{Presentation}' is not a column of this table");

            if (String.IsNullOrEmpty(DisplayAs))
                DisplayAs = chosenBy?.Name ?? Presentation;
            else if (!this.AllColumns().Any(c => c.Name == DisplayAs))
                throw new InvalidOperationException($"{Path}: displayAs '{DisplayAs}' is not a column of this table");
            // 'Name' of the element is the presentation (ChoiceProperty), so a choice column called so has no place of its own
            if (DisplayAs == Constants.FieldNames.Name && Presentation != Constants.FieldNames.Name)
                throw new InvalidOperationException(
                    $"{Path}: displayAs is [Name] and presentation [{Presentation}] - a reference carries the presentation as its Name, so the two would be one property. Choose by a column of another name");

            Lookup = [.. _lookup.Select(kp => channel(kp.Key, kp.Value))];
        }

        LookupChannel channel(String name, LookupMatch match)
        {
            var head = $"{Path}: lookup '{name}'";
            var column = this.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"{head} is not a column of this table");
            if (column.IsRef)
                throw new InvalidOperationException($"{head} is a reference. A channel is typed into; a reference is picked by its own target's channels");
            if (name == DisplayAs)
                throw new InvalidOperationException($"{head} is displayAs, which is a channel always. Remove it from 'lookup'");
            // the element carries the presentation as its Name, so a channel called so has no property of its own
            if (name == Constants.FieldNames.Name && Presentation != Constants.FieldNames.Name)
                throw new InvalidOperationException(
                    $"{head}: presentation is [{Presentation}], and a reference carries it as its Name - the two would be one property");
            if (match == LookupMatch.Equal && !column.Unique)
                throw new InvalidOperationException(
                    $"{head} is 'equal' on a column without 'unique'. An exact match must find one record or none - declare the field unique, or make the channel 'contains'");
            return new LookupChannel(column, match);
        }

        switch (Kind)
        {
            case TableKind.Catalog:
            case TableKind.Enum:
            case TableKind.State:
            case TableKind.Operation:
            case TableKind.User:
                present(column(ColumnType.Name));
                break;
            // the label the post wrote, tokens and all
            case TableKind.Moniker:
                present(this.AllColumns().First(c => c.Name == Constants.FieldNames.DisplayName));
                break;
            case TableKind.Document:
                present(column(ColumnType.Name) ?? column(ColumnType.Autonum));
                break;
            case TableKind.AccPlan:
                present(column(ColumnType.NaturalKey), this.AllColumns().FirstOrDefault(c => c.Name == Constants.FieldNames.DisplayName));
                break;
            default:
                if (!String.IsNullOrEmpty(Presentation))
                    throw new InvalidOperationException($"{Path}: 'presentation' on a {Kind} - nothing references it, so nothing is shown by it");
                if (!String.IsNullOrEmpty(DisplayAs))
                    throw new InvalidOperationException($"{Path}: 'displayAs' on a {Kind} - nothing references it, so nothing is chosen by it");
                if (_lookup.Count > 0)
                    throw new InvalidOperationException($"{Path}: 'lookup' on a {Kind} - nothing references it, so nothing is chosen by it");
                break;
        }

        foreach (var d in Details)
            d.Value.SetDetailDefaults(this, d.Key, this, Model);
    }
}

// a collection in the tree of 'details': where it is declared, its shape, the table it is a part of
internal readonly record struct DetailsNode(String Path, TableMetadata Table, TableMetadata Master)
{
    /* The parameter the rows of a nested collection arrive in: composed by the path, since a key alone
     * repeats ('Parts' of the rows and 'Parts' of the packages), and by '$', which no author's name holds.
     */
    internal String NestedParam => $"@{SqlPath}";

    // where the merge of this collection leaves the Id each sent row got, for the merge of what is inside it
    internal String IdMap => $"@$Map${SqlPath}";

    private String SqlPath => Path.Replace('.', '$');
}

/* One index. The name is not written: it is composed from the table and the columns, so two
 * declarations of the same index are the same object and a renamed column cannot leave a name
 * behind that says something else.
 */
public sealed record TableIndex(Boolean Unique, String[] Columns)
{
    internal String Name(TableMetadata table) =>
        $"{(Unique ? "UX" : "IX")}_{table.Table}_{String.Join('_', Columns)}";
}

/* One row of the operation registry: the code (see MetadataExtensions.DocumentOperations), the
 * document it belongs to and its place in that document's list. The last three are a projection of
 * the files, kept by the deploy, so SQL finds a document's operations by equality and in order
 * instead of spelling the list out in every statement.
 *
 * The document twice, by name and by address, because they differ under an alias: 'invoice' is
 * /sale/invoice, and nothing rewrites /document/invoice to it (KindFolders). The name is what a
 * document compares its own rows by; the address is where a reference to one of them opens.
 */
public record OperationMetadata(String Id, String Document, String Path, Int32 Order);

/* One value of a set. Only 'id' is required: 'name' defaults to the localization key
 * '@[{Model}.{Id}]' (the key must carry the set's name, or two 'Complete' in two sets collapse
 * into one translation), and 'order' is not written at all - it is the position in the list, the
 * same rule the tabs of 'kinds' follow.
 *
 * 'void' is a withdrawn value: it stays in the records that already carry it and leaves the list
 * of candidates.
 *
 * 'role' belongs to a set of STATES and is refused on an enum (SetRows.Check); 'color' fills the
 * column Color, which a state has in its baseline and an enum when the author declares one. Both are
 * written in the file exactly as they will be stored, because nothing translates them on the way:
 * 'role' lands in the column and in a generated predicate, so it is spelled as the member of
 * StateRole; 'color' goes straight into a CSS class, so it is lower case. One is a name of the
 * platform and the other a name of the stylesheet - hence the two registers in one row.
 *
 * 'origin' is the name of the value in the system it was carried over from ("НДС20"), written by
 * the model that migrates and read from the file by the loader that moves the data, outside the
 * platform. It is the same key a table, a column and a collection carry, and nothing here reads it:
 * it has no column. It is a member only so that the parser does not take it for a cell - which also
 * makes it the value's key and no author's, so a set's 'fields' cannot declare it (SetRows.Check).
 *
 * Every other key is a cell of the author's 'fields', spelled as the column ("Rate": 0.2), and goes
 * to the one reading of a cell (RowCells) - a key that is no column fails the load instead of being
 * dropped by the parser.
 */
public record SetValueMetadata(String Id, String? Name, String? Memo, Boolean Void,
    String? Color, StateRole? Role, String? Origin)
{
    [JsonExtensionData]
    public Dictionary<String, JToken> Cells { get; init; } = [];
}

/* One row declared with a table (TableMetadata.Rows): the key, and the columns the row names with
 * their values as text. An author column the row does not name is absent from Values, not null - the
 * merge leaves it untouched; a baseline column it does not name gets its empty (EmptyLiteral).
 */
public sealed record SeedRow(String Id, IReadOnlyDictionary<String, String?> Values)
{
    /* The columns a Split account is laid out by. The file writes an array, the column keeps it
     * joined by ',' (DatabaseMetadataProvider.AccountRow) - the platform splits its own text, no
     * author ever writes the string.
     */
    public IReadOnlyList<String> SplitBy =>
        Values.GetValueOrDefault(Constants.FieldNames.SplitBy) is String s ? s.Split(',') : [];

    // the file writes a JSON boolean (AccountRows.Row), which a cell keeps as Boolean.ToString()
    public Boolean IsCurrency =>
        Values.GetValueOrDefault(Constants.FieldNames.IsCurrency) == Boolean.TrueString;
}

/* The section of the reports an account belongs to. Stored by NAME, as AutonumPeriod is.
 * OffBalance is a value here and not a flag: an off-balance account is neither an asset nor a
 * liability, so the two axes coincide.
 */
public enum AccountType
{
    Asset,
    Liability,
    Equity,
    Income,
    Expense,
    OffBalance
}

/* The side the balance of an account is shown on. Not derived from AccountType: accumulated
 * depreciation is an Asset with a Credit balance.
 *
 * Both and Split are two answers, not one: Both is a single balance whose sign picks the side (441,
 * profit or loss), Split is a debit and a credit balance at once, one per object of the analytics
 * (361: what customers owe, and what they paid ahead). Netted, a Split account hides both behind
 * their difference - receivables and payables wrong in the balance sheet. Which analytics it is
 * split by is SplitBy, beside it in the seed row.
 */
public enum NormalBalance
{
    Debit,
    Credit,
    Both,
    Split
}

/* What a value of a set of states IS to the cycle - the whole reason the kind exists beside an
 * enum, together with the colour. Stored by name, as AccountType is.
 *
 * The cardinalities are unequal, and that is the content: exactly one Initial (a new record has to
 * start somewhere definite) and exactly one Success, any number of InProgress and of Failure.
 * Success is MEASURED, so it is one - 'did it get there' becomes a single comparison instead of a
 * test for membership, and the conversion of the whole set falls out with nothing declared.
 * Failure is CLASSIFIED, so there are many - 'customer refused', 'no budget', 'duplicate' are
 * reasons, not outcomes. The price is named: a cycle with two different good endings must pick one
 * Success and tell the rest apart by a field of its own.
 *
 * 'InProgress' and not 'Processing': the other three are a word each, and the -ing one read as
 * 'something is processing this record right now' - a job, not a phase of the cycle. Two words
 * joined are already the shape of a member here (AccountType.OffBalance).
 *
 * Nothing needs to be declared beside it. Terminality is Success/Failure; 'the open ones' is
 * Initial/InProgress, generated as a predicate over the values - a 'Closed' column would be a
 * second Done. Where a new record starts is Initial, so an endpoint declaring an initial value for
 * a state column is a second spelling of the same fact and is refused.
 */
public enum StateRole
{
    Initial,
    InProgress,
    Success,
    Failure
}

/* What the counter restarts on. Default None, because only that half is silent: a yearly reset
 * under a pattern with no year reissues last year's numbers; never restarting only grows.
 */
public enum AutonumPeriod
{
    None,
    Year,
    Quarter,
    Month
}

/* One numbering: the key an endpoint's 'autonum' names, the pattern its numbers are built from,
 * the span its counter restarts on. 'Name' defaults to '@[{Model}.{Id}]', as a set value's does.
 * No 'void' - nobody picks a numbering at run time, a file names it - and the price is that a key
 * deleted from the file leaves a row nothing marks as dead; its counter has to outlive the key
 * anyway. Renaming one costs more than it looks: the counters stay under the old key and the
 * numbering silently restarts from one. Every other key is a cell of the author's 'fields', as in a
 * set's value (SetValueMetadata).
 */
public record AutonumMetadata
{
    // from the key of the map, the way TableColumn takes its Name
    public String Id { get; init; } = default!;
    public String? Name { get; init; }
    public String Pattern { get; init; } = default!;
    public AutonumPeriod Period { get; init; }
    [JsonExtensionData]
    public Dictionary<String, JToken> Cells { get; init; } = [];
}

