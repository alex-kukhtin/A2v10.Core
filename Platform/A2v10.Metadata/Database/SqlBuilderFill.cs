// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Dynamic;
using System.Threading.Tasks;

using A2v10.Infrastructure;
using A2v10.Data.Core.Extensions;

namespace A2v10.Metadata;

/* The frame a fill's procedure runs in - the platform's, as the posting frame is (SqlBuilderPost):
 * the gate, the record check, the transaction, the claim.
 *
 * The claim is an update that changes nothing: 'Done = 0 where Done = 0'. It holds the row as the
 * posting holds it, so a post from another tab waits for this commit and then posts what the fill
 * wrote; a document posted first is refused here - its rows would part from its movements. A deleted
 * one is refused the same way, told apart by which of the two failed the claim.
 *
 * Two ports, @Id and @UserId: the document is saved before the fill (XamlBuilder.ButtonFill), so the
 * procedure reads its dates, its counterparty, its rows from the table. It does not own the
 * transaction - it fails by throwing.
 */
internal partial class SqlBuilder
{
    internal String FillSql(FillMetadata fill) => $"""
        set nocount on;
        set transaction isolation level read committed;
        set xact_abort on;
        {GateSql(Gate.Edit)}{RecordCheck("@Id")}

        begin tran;

        update {Table.SqlTableName} set [{Constants.FieldNames.Done}] = 0
        where [{Constants.FieldNames.Id}] = @Id and [{Constants.FieldNames.Done}] = 0 and [{Constants.FieldNames.Void}] = 0;
        if @@rowcount = 0
        begin
            if exists(select 1 from {Table.SqlTableName} where [{Constants.FieldNames.Id}] = @Id and [{Constants.FieldNames.Void}] = 1)
                {SqlExtensions.UserError("Error.Document.Void")}
            {SqlExtensions.UserError("Error.Document.AlreadyApplied")}
        end;

        exec {fill.Sql} @Id = @Id, @UserId = @UserId;

        commit tran;
        """;

    // the entry is named by its procedure (DeclarationMetadata.FillOf): only a declared one runs
    internal async Task<IInvokeResult> FillDocumentAsync(ExpandoObject? prms)
    {
        var fill = Endpoint.Declaration.FillOf(prms?.Get<String>("Sql"));
        await _dbContext.LoadModelSqlAsync(DataSource, FillSql(fill), dbprms => dbprms
            .AddTyped("@Id", PlatformId.SqlDbType, PlatformId.ParseId(prms?.Get<Object>("Id")?.ToString()))
            .AddBigInt("@UserId", _currentUser.Identity.Id));
        return EmptyInvokeResult.FromString("{}", MimeTypes.Application.Json);
    }
}
