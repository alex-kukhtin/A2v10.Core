// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Threading.Tasks;

using A2v10.Data.Core.Extensions;
using A2v10.Data.Core.Extensions.Dynamic;

namespace A2v10.Metadata;

internal partial class SqlBuilder
{
    /* Void is asked of the RECORD, and for a table that is part of another one the record is at the end
     * of the chain of masters: a row of a collection has no Void of its own and never had one.
     */
    internal static String UsedCheck(IEnumerable<TableReferrer> referrers)
    {
        var tables = referrers.GroupBy(x => x.SqlTableName).ToList(); // tables holding a reference to this one
        if (tables.Count == 0)
            return String.Empty;

        static String Exists(IGrouping<String, TableReferrer> table)
        {
            var columnList = String.Join(", ", table.Where(x => x.Level == 0).Select(x => $"r.[{x.Column}]"));
            var joins = String.Empty;
            var record = "r";
            // the steps are the table's, the same for each of its columns
            foreach (var step in table.DistinctBy(x => x.Level).OrderBy(x => x.Level))
            {
                if (step.MasterSqlTableName is not { } master)
                    break;
                var alias = $"m{step.Level}";
                joins += $"{Environment.NewLine}        inner join {master} {alias} on {alias}.[{Constants.FieldNames.Id}] = {record}.[{step.MasterColumn}]";
                record = alias;
            }
            return $"exists (select 1 from {table.Key} r{joins}{Environment.NewLine}"
                + $"        where {record}.[{Constants.FieldNames.Void}] = 0"
                + $" and @Id in ({columnList}))";
        }

        return $"""
            if {String.Join(" or\n", tables.Select(Exists))}
                {SqlExtensions.UserError("Error.Delete.Used")}
            """;
    }

    public async Task DbRemoveAsync(String? propName, ExpandoObject execPrms)
    {
        var refsToMe = await _metadataProvider.GetTableReferrersAsync(DataSource, Table);
        var checkSql = UsedCheck(refsToMe);

        var sqlString = $"""
            set nocount on;
            set transaction isolation level read committed;
            set xact_abort on;
            {GateSql(Gate.Delete)}{RecordCheck("@Id")}
            {checkSql}
            """;
        /* What the save refuses to rewrite, the delete refuses to void: one flag (ReadOnlyFlag) - a posted
         * document, a row the deploy writes. The system account was voided by a direct dbRemove while its
         * save was refused, and only a deploy that moved the hash brought it back. Claimed in the statement
         * that writes Void, as the post claims Done (SqlBuilderPost).
         */
        if (ReadOnlyFlag("a") is { } flag)
            sqlString += $"""

            update a set [Void] = 1{ModifiedStamp()} from {Table.SqlTableName} a where a.[Id] = @Id and {flag} = 0;
            if @@rowcount = 0
                {ReadOnlyError}
            """;
        else
            sqlString += $"""

            update {Table.SqlTableName} set [Void] = 1{ModifiedStamp()} where [Id] = @Id;
            """;
        /* A writer keyed by a moniker takes its row with it. Only an unposted one gets here (Done is the
         * flag above), and the unpost deleted the rows that pointed at it, so nothing holds it.
         */
        if (Table.IsDocument && Endpoint.Declaration.PostJournals().Any(j => PostStatements.WriterColumn(j, Table).Type == ColumnType.Moniker))
            sqlString += $"""

            delete from {TableMetadataDefaults.MonikersSqlTable} where [ObjectType] = {PostStatements.ObjectType(Table)} and [ObjectId] = @Id;
            """;
        await _dbContext.LoadModelSqlAsync(DataSource, sqlString, dbprms =>
        {
            AddDefaultParameters(dbprms);
            // through ToString() first: the id comes out of an ExpandoObject loosely typed
            dbprms.AddTyped("@Id", PlatformId.SqlDbType,
                PlatformId.ParseId(execPrms.Get<Object>("Id")?.ToString()));
        });
    }
}
