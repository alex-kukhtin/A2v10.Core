-- the author's SQL: what LocalizationValidateTests reads in a file nothing generates
insert into a2ui.Menu(Id, [Name]) values (1, N'@[Menu.Fixture]');
-- composed from a value and a date: neither is a key
select [Name] = N'@[Doc.' + d.Code + N']', [Date] = N'@[Date:2026-12-01]' from doc.Documents d;
