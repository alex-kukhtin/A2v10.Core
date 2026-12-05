/*
Copyright © 2026 Oleksandr Kukhtin

Last updated : 05 dec 2026
module version : 8678
*/
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'a2app')
	exec sp_executesql N'create schema a2app authorization dbo';
go
------------------------------------------------
grant execute on schema ::a2app to public;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SEQUENCES where SEQUENCE_SCHEMA=N'a2app' and SEQUENCE_NAME=N'SQ_Monikers')
	create sequence a2app.SQ_Monikers as bigint start with 1000 increment by 1;
go
------------------------------------------------
/* The writer of a journal row that is not the target of its document column: a row per
(storage path, record), written by the post and kept through a repost, so its Id is stable.
*/
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2app' and TABLE_NAME=N'Monikers')
create table a2app.Monikers
(
	Id bigint not null
		constraint PK_Monikers primary key
		constraint DF_Monikers_PK default(next value for a2app.SQ_Monikers),
	ObjectType nvarchar(255) not null,
	ObjectId platformid not null,
	ObjectUrl nvarchar(255) not null,
	DisplayName nvarchar(255) not null,
	constraint UNQ_Monikers unique (ObjectType, ObjectId)
);
go
