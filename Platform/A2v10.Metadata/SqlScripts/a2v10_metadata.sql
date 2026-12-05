/*
Copyright © 2026 Oleksandr Kukhtin

Last updated : 03 dec 2026
DO NOT FORGET TO BUMP THE VERSION: the last batch stamps N'10.1.8677', and it must equal
<Version> in A2v10.Metadata.csproj - the deploy refuses a database stamped with another one.
*/
------------------------------------------------
set nocount on;

if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'a2meta')
	exec sp_executesql N'create schema a2meta authorization dbo';
go
------------------------------------------------
alter authorization on schema::a2meta to dbo;
go
------------------------------------------------
grant execute on schema ::a2meta to public;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2meta' and TABLE_NAME=N'SysParams')
create table a2meta.SysParams
(
	[name] sysname,
	[value] sysname,
	constraint PK_SysParams primary key ([name])
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2meta' and TABLE_NAME=N'Tables')
create table a2meta.Tables
(
	[schema] sysname,
	[table] sysname,
	[xtra] nvarchar(64), /* fingerprint of everything about this table that is NOT its schema -
	                        today the declared values of an enum. The seed is what the deploy hash
	                        is taken from, so a change here is what makes a changed declaration
	                        reach the database at all. */
	/* The table this one is PART of, and the column here that links back to it. Null for a table
	   that hangs under nobody, which is most of them. */
	[master_schema] nvarchar(128),
	[master_table] nvarchar(128),
	[master_column] nvarchar(128),
	constraint PK_Tables primary key ([schema], [table])
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2meta' and TABLE_NAME = N'Tables' and COLUMN_NAME = N'xtra')
	alter table a2meta.Tables add [xtra] nvarchar(64) null;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2meta' and TABLE_NAME = N'Tables' and COLUMN_NAME = N'master_table')
	alter table a2meta.Tables add [master_schema] nvarchar(128) null,
		[master_table] nvarchar(128) null, [master_column] nvarchar(128) null;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2meta' and TABLE_NAME=N'Columns')
create table a2meta.Columns
(
	[schema] sysname,
	[table] sysname,
	[column] sysname,
	[datatype] sysname,      /* isnull(DOMAIN_NAME, DATA_TYPE) */
	[length] int,            /* CHARACTER_MAXIMUM_LENGTH: in characters, -1 means max */
	[precision] tinyint,     /* NUMERIC_PRECISION */
	[scale] tinyint,         /* NUMERIC_SCALE */
	[nullable] bit,          /* IS_NULLABLE */
	[ref_schema] nvarchar(128), /* foreign key target. Not sysname: sysname is nvarchar(128) NOT NULL */
	[ref_table] nvarchar(128),
	[default] nvarchar(128), /* default value for add column; takes no part in comparison.
	                            The constraint name is not stored - it is always DF_{table}_{column} */
	[sql_as] nvarchar(max), /* the expression of a computed column, as the author wrote it; the
	                             column is added 'as cast(<expr> as <type>)' and never altered */
	constraint PK_Columns primary key ([schema], [table], [column])
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2meta' and TABLE_NAME = N'Columns' and COLUMN_NAME = N'sql_as')
	alter table a2meta.Columns add [sql_as] nvarchar(max) null;
go
------------------------------------------------
create or alter function a2meta.fn_getUtcDate()
returns datetime as
begin
	declare @offset int = datediff(minute, getdate(), getutcdate());
	declare @date datetime = cast(cast(getutcdate() as date) as datetime);
	return dateadd(minute, @offset, @date);
end
go
------------------------------------------------
create or alter procedure a2meta.[GetDbHash]
as
begin
	set nocount on;
	set transaction isolation level read uncommitted;
	select [Hash] = (select [value] from a2meta.SysParams where [name] = N'dbhash'),
		[Version] = (select [value] from a2meta.SysParams where [name] = N'version');
end
go
------------------------------------------------
create or alter procedure a2meta.[SetDbHash]
@Hash sysname
as
begin
	set nocount on;
	set transaction isolation level read committed;

	merge a2meta.SysParams t 
	using (select [name] = 'dbhash', [hash] = @Hash) s
	on t.[name] = s.[name]
	when matched then update set 
		t.[value] = s.[hash]
	when not matched then insert ([name], [value]) 
	values (s.[name], s.[hash]);

end
go
------------------------------------------------
create or alter procedure a2meta.[GetPlatformIdType]
as
begin
	set nocount on;
	set transaction isolation level read uncommitted;
	/* the base the platformid alias rests on. The database is the fact here, not a
	   declaration: it answers with the type the alias was actually created from.
	   No rows means the alias does not exist yet - that is an error, not a default. */
	select [DataType] = DATA_TYPE from INFORMATION_SCHEMA.DOMAINS where DOMAIN_NAME = N'platformid';
end
go
------------------------------------------------
create or alter procedure a2meta.[GetFkReferrers]
@Schema sysname,
@Table sysname
as
begin
	set nocount on;
	set transaction isolation level read uncommitted;

	/* Aliased to the PROPERTY names of TableReferrer: the list loader matches them ordinally, so
	   a lower-case one fills nothing and the row arrives empty instead of failing.
	   left, not inner - a missing Tables row must not DROP the referrer, which would be a
	   permitted delete of something already referenced. */
	select [Schema] = c.[schema], [Table] = c.[table], [Column] = c.[column],
		[MasterSchema] = t.[master_schema], [MasterTable] = t.[master_table],
		[MasterColumn] = t.[master_column]
	from a2meta.Columns c
		left join a2meta.Tables t on t.[schema] = c.[schema] and t.[table] = c.[table]
	where c.ref_schema = @Schema and c.ref_table = @Table and c.datatype = N'platformid'
	/* Tables posting writes: no Void, and a row exists only while its document is posted - the
	   document references the same record itself. Every such kind is listed here (reg with it). */
	and c.[schema] not in (N'jrn', N'led');
end
go
------------------------------------------------
create or alter procedure a2meta.[SyncSchema]
as
begin
	set nocount on;
	set transaction isolation level read committed;
	set xact_abort on;

	/* a2meta.Columns is the DESIRED schema, not the previous one: the seed is the deploy's first
	   batch and its 'not matched by source' arm deletes, so the table IS the declaration.
	   INFORMATION_SCHEMA is the fact, and a row missing there is a column to add. Adding is all: a
	   changed type, a dropped column and the indexes are not its business yet. No transaction:
	   'add column' is additive, so a half-done run is finished by the next one, while one over the
	   whole walk would hold schema locks for the length of the deploy. */

	declare @alters table([schema] sysname, [table] sysname, [phase] int, [stmt] nvarchar(max));

	/* Type rendered from the three facets by the same fork as SqlDbTypeInfo.SqlFullName. Not stored:
	   the seed takes a fact only when SQL must answer it for the whole application - the price is one
	   fork in two languages. Nullable and default are one decision, as in the declaration: a default
	   is the only road to NOT NULL (DeployNullable), so a not-null add carries one. Id and Master
	   carry none and fail loudly on a non-empty table - not filtered out, since silence there is the
	   bug being ended. The join to TABLES is for whoever execs this procedure on its own.
	   A computed column is the same type around the author's expression (SqlAsDefinition), added in
	   a statement of its own after the plain ones: the expression reads columns that may be added in
	   this very run. Only added - a changed expression of an existing column is not applied. */

	insert into @alters([schema], [table], [phase], [stmt])
	select d.[schema], d.[table], d.[phase],
		N'alter table [' + d.[schema] + N'].[' + d.[table] + N'] add ' +
			string_agg(d.[def], N', ') within group (order by d.[column])
	from (
		select c.[schema], c.[table], c.[column],
			[phase] = case when c.[sql_as] is null then 0 else 1 end,
			[def] = cast(N'[' + c.[column] + N'] ' +
				case when c.[sql_as] is not null
					then N'as cast((' + c.[sql_as] + N') as ' + ty.[type] + N')'
					else ty.[type] +
						case when c.[nullable] = 1 then N'' else N' not null' end +
						case when c.[default] is null then N''
							else N' constraint DF_' + c.[table] + N'_' + c.[column] + N' default(' + c.[default] + N')'
						end
				end as nvarchar(max))
		from a2meta.Columns c
			inner join INFORMATION_SCHEMA.TABLES t on t.TABLE_SCHEMA = c.[schema] and t.TABLE_NAME = c.[table]
				and t.TABLE_TYPE = N'BASE TABLE'
			cross apply (select [type] = c.[datatype] +
				case
					when c.[length] = -1 then N'(max)'
					when c.[length] is not null then N'(' + cast(c.[length] as nvarchar(16)) + N')'
					when c.[precision] is not null then
						N'(' + cast(c.[precision] as nvarchar(8)) + N', ' + cast(c.[scale] as nvarchar(8)) + N')'
					else N''
				end) ty
		where not exists(select * from INFORMATION_SCHEMA.COLUMNS ic
			where ic.TABLE_SCHEMA = c.[schema] and ic.TABLE_NAME = c.[table] and ic.COLUMN_NAME = c.[column])
	) d
	group by d.[schema], d.[table], d.[phase];

	-- printed and not returned: the deploy runs this through ExecuteNonQuery, which drops a result set
	declare @stmt nvarchar(max);
	declare #crs cursor local fast_forward read_only for
		select [stmt] from @alters order by [phase], [schema], [table];
	open #crs;
	fetch next from #crs into @stmt;
	while @@fetch_status = 0
	begin
		print @stmt;
		exec sp_executesql @stmt;
		fetch next from #crs into @stmt;
	end
	close #crs;
	deallocate #crs;
end
go
------------------------------------------------
/* What a reference to a login resolves from (TableMetadataDefaults.UsersRefSourceName): the key and a
   display name, every row - blocked, dismissed and the system user 0 too, or an old record opens with
   an empty reference. Here and not in a2security: that schema is not ours to widen. */
create or alter view a2meta.[Users$Ref]
as
	select [Id], [Name] = isnull(PersonName, UserName) from a2security.Users;
go
------------------------------------------------
/* What a reference to a moniker resolves from (TableMetadataDefaults.MonikersRefSourceName): what a
   document's $Ref answers - a name, Done, an address, an icon - and the Id the address opens (ObjectId). Done and the icon are constants: a moniker
   is seen through the rows of a posting, and only a posted writer has them. a2app.Monikers comes with the
   platform script (a2v10_app_simple.sql). */
create or alter view a2meta.[Monikers$Ref]
as
	select [Id], [Name] = DisplayName, [ObjectId], [Done] = cast(1 as bit), [$Url] = ObjectUrl, [$Icon] = N'success-outline-green'
	from a2app.Monikers;
go
------------------------------------------------
/* Which script this is. The metadata deploy runs the procedures above and refuses a database whose
   a2meta came from another version (SqlDbGenerator.EnsurePlatformVersionAsync). The literal is the
   package's <Version>, exactly. Last, so a run that failed halfway does not claim the version. */
merge a2meta.SysParams t
using (select [name] = N'version', [value] = N'10.1.8677') s
on t.[name] = s.[name]
when matched then update set t.[value] = s.[value]
when not matched then insert ([name], [value]) values (s.[name], s.[value]);
go
