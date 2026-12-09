/*
Copyright © 2008-2026 Oleksandr Kukhtin

Last updated : 09 dec 2026
module version : 8679
*/
------------------------------------------------
-- the type of the application's keys is the application's: declared by _sql/platformid.sql, first in full.sql
if type_id(N'dbo.platformid') is null
	throw 60000, N'dbo.platformid is not declared. Add _sql/platformid.sql (the main module) to the host sql.json, first, before the platform scripts: "if type_id(N''dbo.platformid'') is null create type dbo.platformid from bigint;" - bigint, int or uniqueidentifier, the same as "platformid" in app.json. Never changed afterwards.', 1;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'a2sys')
	exec sp_executesql N'create schema a2sys authorization dbo';
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'a2security')
	exec sp_executesql N'create schema a2security authorization dbo';
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'a2ui')
	exec sp_executesql N'create schema a2ui authorization dbo';
go

------------------------------------------------
alter authorization on schema::a2sys to dbo;
alter authorization on schema::a2security to dbo;
alter authorization on schema::a2ui to dbo;
go

------------------------------------------------
grant execute on schema ::a2sys to public;
grant execute on schema ::a2security to public;
grant execute on schema ::a2ui to public;
go

------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2sys' and TABLE_NAME=N'SysParams')
create table a2sys.SysParams
(
	[Name] sysname not null constraint PK_SysParams primary key,
	StringValue nvarchar(255) null,
	IntValue int null,
	DateValue datetime null,
	GuidValue uniqueidentifier null
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.SEQUENCES where SEQUENCE_SCHEMA=N'a2security' and SEQUENCE_NAME=N'SQ_Users')
	create sequence a2security.SQ_Users as bigint start with 100 increment by 1;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'Users')
create table a2security.Users
(
	Id	bigint not null
		constraint PK_Users primary key
		constraint DF_Users_PK default(next value for a2security.SQ_Users),
	UserName nvarchar(255) not null constraint UNQ_Users_UserName unique,
	DomainUser nvarchar(255) null,
	Void bit not null constraint DF_Users_Void default(0),
	SecurityStamp nvarchar(max) not null,
	PasswordHash nvarchar(max) null,
	/*for .net core compatibility*/
	SecurityStamp2 nvarchar(max) null,
	PasswordHash2 nvarchar(max) null,
	TwoFactorEnabled bit not null constraint DF_Users_TwoFactorEnabled default(0),
	AuthenticatorKey nvarchar(64) null,
	Email nvarchar(255) null,
	EmailConfirmed bit not null constraint DF_Users_EmailConfirmed default(0),
	PhoneNumber nvarchar(255) null,
	PhoneNumberConfirmed bit not null constraint DF_Users_PhoneNumberConfirmed default(0),
	LockoutEnabled	bit	not null constraint DF_Users_LockoutEnabled default(1),
	LockoutEndDateUtc datetimeoffset null,
	AccessFailedCount int not null constraint DF_Users_AccessFailedCount default(0),
	[Locale] nvarchar(32) not null constraint DF_Users_Locale2 default(N'appconfig'),
	PersonName nvarchar(255) null,
	LastLoginDate datetime null, /*UTC*/
	LastLoginHost nvarchar(255) null,
	Memo nvarchar(255) null,
	ChangePasswordEnabled bit not null constraint DF_Users_ChangePasswordEnabled default(1),
	RegisterHost nvarchar(255) null,
	SetPassword bit,
	IsApiUser bit constraint DF_UsersIsApiUser default(0),
	IsExternalLogin bit constraint DF_UsersIsExternalLogin default(0),
	IsBlocked bit constraint DF_UsersIsBlocked default(0),
	Theme nchar(1) constraint DF_UsersTheme default(N'A'),
	UtcDateCreated datetime not null constraint DF_Users_UtcDateCreated default(getutcdate())
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2security' and TABLE_NAME = N'Users' and COLUMN_NAME = N'IsBlocked')
	alter table a2security.Users add IsBlocked bit constraint DF_UsersIsBlocked default(0);
go
-----------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2security' and TABLE_NAME = N'Users' and COLUMN_NAME = N'Theme')
	alter table a2security.Users add Theme nchar(1) constraint DF_UsersTheme default(N'A') with values;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.COLUMNS where TABLE_SCHEMA = N'a2security' and TABLE_NAME = N'Users' and COLUMN_NAME = N'AuthenticatorKey')
	alter table a2security.Users add AuthenticatorKey nvarchar(64) null;
go
------------------------------------------------
-- Locale: a language the user chose, or 'appconfig' - none, Globalization:Locale answers (UserLocales.AppConfig).
-- An older database defaults to 'uk-UA'; the rows it wrote stay, a choice and a default can no longer be told apart
if exists(select * from sys.default_constraints where [name] = N'DF_Users_Locale2' and parent_object_id = object_id(N'a2security.Users') and [definition] <> N'(N''appconfig'')')
begin
	alter table a2security.Users drop constraint DF_Users_Locale2;
	alter table a2security.Users add constraint DF_Users_Locale2 default(N'appconfig') for [Locale];
end
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'ApiUserLogins')
create table a2security.ApiUserLogins
(
	[User] bigint not null
		constraint FK_ApiUserLogins_User_Users foreign key references a2security.Users(Id),
	[Mode] nvarchar(16) not null, -- ApiKey, OAuth2, JWT
	[ClientId] nvarchar(255),
	[ClientSecret] nvarchar(255),
	[ApiKey] nvarchar(1023),
	[AllowIP] nvarchar(1024),
	Memo nvarchar(255),
	RedirectUrl nvarchar(255),
	[UtcDateModified] datetime not null constraint DF_ApiUserLogins_DateModified default(getutcdate()),
	constraint PK_ApiUserLogins primary key clustered ([User], Mode) with (fillfactor = 70),

);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'ExternalUserLogins')
create table a2security.ExternalUserLogins
(
	[User] bigint not null
		constraint FK_ExternalUserLogins_User_Users foreign key references a2security.Users(Id),
	[LoginProvider] nvarchar(255) not null,
	[ProviderKey] nvarchar(max) not null,
	[UtcDateModified] datetime not null constraint DF_ExternalUserLogins_DateModified default(getutcdate()),
	constraint PK_ExternalUserLogins primary key clustered ([User], LoginProvider) with (fillfactor = 70),
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'DeletedUsers')
create table a2security.DeletedUsers
(
	Id	bigint not null
		constraint PK_DeletedUsers primary key
		constraint FK_DeletedUsers_DeletedByUser_Users foreign key references a2security.Users(Id),
	UserName nvarchar(255) not null,
	DomainUser nvarchar(255) null,
	Email nvarchar(255) null,
	PhoneNumber nvarchar(255) null,
	DeletedByUser bigint not null,
	UtcDateDeleted datetime not null constraint DF_Users_UtcDateDeleted default(getutcdate())
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'RefreshTokens')
create table a2security.RefreshTokens
(
	UserId bigint not null
		constraint FK_RefreshTokens_UserId_Users foreign key references a2security.Users(Id),
	[Provider] nvarchar(64) not null,
	[Token] nvarchar(255) not null,
	Expires datetime not null,
	constraint PK_RefreshTokens primary key (UserId, [Provider], Token) with (fillfactor = 70)
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where [TABLE_SCHEMA] = N'a2security' and TABLE_NAME = N'KeyVaults')
create table a2security.[KeyVaults]
(
	[Key] nvarchar(255) not null
		constraint PK_KeyVaults primary key,	
	[Value] nvarchar(max),
	[Expired] datetime null
)
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where [TABLE_SCHEMA] = N'a2security' and TABLE_NAME = N'Roles')
create table a2security.[Roles]
(
	[Id] nvarchar(64) not null
		constraint PK_Roles primary key,	
	Void bit not null constraint DF_Roles_Void default(0),
	[Name] nvarchar(255),
	[Memo] nvarchar(255)
)
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'UserRoles')
create table a2security.UserRoles
(
	UserId bigint not null
		constraint FK_UserRoles_UserId_Users foreign key references a2security.Users(Id),
	[Role] nvarchar(64) not null
		constraint FK_UserRoles_Role_Roles foreign key references a2security.Roles(Id),
	constraint PK_UserRoles primary key (UserId, [Role])
);
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2security' and TABLE_NAME=N'Grants')
create table a2security.Grants
(
	[Endpoint] nvarchar(128) not null,
	[Role] nvarchar(64) not null
		constraint FK_Grants_Role_Roles foreign key references a2security.Roles(Id),
	CanView bit not null constraint DF_Grants_CanView default(0),
	CanCreate bit not null constraint DF_Grants_CanCreate default(0),
	CanEdit bit not null constraint DF_Grants_CanEdit default(0),
	CanDelete bit not null constraint DF_Grants_CanDelete default(0),
	CanPost bit not null constraint DF_Grants_CanPost default(0),
	CanUnpost bit not null constraint DF_Grants_CanUnpost default(0),
	CanFlag64 bit not null constraint DF_Grants_CanFlag64 default(0),
	CanFlag128 bit not null constraint DF_Grants_CanFlag128 default(0),
	CanFlag256 bit not null constraint DF_Grants_CanFlag256 default(0),
	constraint PK_Grants primary key ([Endpoint], [Role])
);
go
------------------------------------------------
create or alter view a2security.ViewUsers
as
	select Id, UserName, DomainUser, PasswordHash, SecurityStamp, Email, PhoneNumber,
		LockoutEnabled, AccessFailedCount, LockoutEndDateUtc, TwoFactorEnabled, [Locale],
		PersonName, Memo, Void, LastLoginDate, LastLoginHost, EmailConfirmed,
		PhoneNumberConfirmed, RegisterHost, ChangePasswordEnabled,
		SecurityStamp2, PasswordHash2, SetPassword, IsBlocked, AuthenticatorKey, Theme,
		[Roles] = (
			select string_agg(ur.[Role], N',') within group (order by ur.[Role])
			from a2security.UserRoles ur
				inner join a2security.Roles r on ur.[Role] = r.Id
			where ur.UserId = u.Id and r.Void = 0)
	from a2security.Users u
	where Void = 0 and Id <> 0;
go
------------------------------------------------
if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'a2ui' and TABLE_NAME=N'Menu')
create table a2ui.Menu
(
	Id uniqueidentifier not null
		constraint PK_Menu primary key,
	Parent uniqueidentifier
		constraint FK_Menu_Parent_Menu foreign key references a2ui.Menu(Id),
	[Name] nvarchar(255),
	[Url] nvarchar(255),
	CreateName nvarchar(255),
	CreateUrl nvarchar(255),
	Icon nvarchar(255),
	[Order] int not null constraint DF_Menu_Order default(0),
	[ClassName] nvarchar(255) null,
	[IsDevelopment] bit constraint DF_Menu_IsDevelopment default(0)
);
go
