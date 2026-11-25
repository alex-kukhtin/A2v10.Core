# A2v10.Core

[![NuGet](https://img.shields.io/nuget/v/A2v10.Platform.svg?label=A2v10.Platform)](https://www.nuget.org/packages/A2v10.Platform)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010-512BD4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

A .NET platform for business web applications: data goes from a SQL Server procedure to a reactive Vue page and back, without hand-written mapping code in between.

## What it is

**A data-binding engine.** An endpoint names a stored procedure. The recordsets it returns are assembled into one hierarchical model by naming conventions: header, rows, references, lookups. The model is serialized into a self-contained Vue component, and the page binds to it. Save posts the changed model back to SQL Server as a table-valued parameter.

An endpoint is a folder:

| File | What it holds |
|---|---|
| `model.json` | the procedure, the view, commands, rights |
| `*.vxaml` / `*.html` | the page: XAML markup or plain HTML |
| `template.ts` | properties, validators, events of the client model |
| `*.sql` | the procedures the endpoint calls |

**A metadata layer on top.** Instead of writing the procedures and pages by hand, declare the table in `metadata.json`: a catalog, a document, a journal, a register. The platform derives the SQL, the pages and the database schema from that declaration, at run time or as generated sources.

**Built to be written with an LLM.** The platform absorbs the boilerplate decisions, so an application is mostly the domain itself. `a2 meta validate` checks an endpoint in milliseconds, which gives a model a fast, authoritative loop to correct itself against. Skills for Claude Code ship as a plugin: [a2v10/llm](https://github.com/a2v10/llm). An application can expose its own entities to an AI assistant through the built-in MCP server.

## Quick start

Install the CLI:

```
dotnet tool install -g A2v10.CLI
```

Wire the platform into an ASP.NET Core host:

```csharp
public void ConfigureServices(IServiceCollection services)
{
    // metadata-driven endpoints only: before UsePlatform
    services.UseAppMetadata()
        .UseAppMetadataXaml();

    services.UsePlatform(Configuration);
}

public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
{
    app.ConfigurePlatform(env, Configuration);
}
```

The fastest way to build an application is to install the [skills plugin](https://github.com/a2v10/llm#install) and describe what you need in Claude Code.

## Packages

All packages target .NET 8, 9 and 10.

| Package | Purpose |
|---|---|
| **Core** | |
| [A2v10.Platform](https://www.nuget.org/packages/A2v10.Platform) | the platform host: `UsePlatform` / `ConfigurePlatform` |
| [A2v10.Platform.Web](https://www.nuget.org/packages/A2v10.Platform.Web) | controllers, shell, page rendering |
| [A2v10.Services](https://www.nuget.org/packages/A2v10.Services) | endpoints: load, save, invoke, export |
| [A2v10.Infrastructure](https://www.nuget.org/packages/A2v10.Infrastructure) | abstractions every package builds on |
| [A2v10.App.Assets2026](https://www.nuget.org/packages/A2v10.App.Assets2026) | application assets: JSON schemas, TypeScript definitions |
| **Views** | |
| [A2v10.ViewEngine.Xaml](https://www.nuget.org/packages/A2v10.ViewEngine.Xaml) | pages in XAML |
| [A2v10.ViewEngine.Html](https://www.nuget.org/packages/A2v10.ViewEngine.Html) | pages in plain HTML |
| **Metadata** | |
| [A2v10.Metadata](https://www.nuget.org/packages/A2v10.Metadata) | `metadata.json` endpoints: SQL, pages, database schema |
| [A2v10.Metadata.Xaml](https://www.nuget.org/packages/A2v10.Metadata.Xaml) | metadata pages drawn by the XAML view engine |
| [A2v10.CLI](https://www.nuget.org/packages/A2v10.CLI) | the `a2` tool: validate, generate, deploy |
| **Identity** | |
| [A2v10.Identity.Core](https://www.nuget.org/packages/A2v10.Identity.Core) | users and sign-in over ASP.NET Core Identity |
| [A2v10.Identity.UI](https://www.nuget.org/packages/A2v10.Identity.UI) | sign-in, registration, password pages |
| [A2v10.Identity.Jwt](https://www.nuget.org/packages/A2v10.Identity.Jwt) | JWT bearer tokens |
| [A2v10.Identity.ApiKey](https://www.nuget.org/packages/A2v10.Identity.ApiKey) | API key authentication |
| **Reports** | |
| [A2v10.ReportEngine.Pdf](https://www.nuget.org/packages/A2v10.ReportEngine.Pdf) | print forms to PDF (QuestPDF) |
| [A2v10.ReportEngine.Excel](https://www.nuget.org/packages/A2v10.ReportEngine.Excel) | reports from Excel templates |
| [A2v10.Xaml.Report](https://www.nuget.org/packages/A2v10.Xaml.Report) | the XAML markup of print forms |
| [A2v10.ReportEngine.Script](https://www.nuget.org/packages/A2v10.ReportEngine.Script) | JavaScript expressions in reports (Jint) |
| **Files** | |
| [A2v10.BlobStorage.Azure](https://www.nuget.org/packages/A2v10.BlobStorage.Azure) | files in Azure Blob Storage |
| [A2v10.BlobStorage.FileSystem](https://www.nuget.org/packages/A2v10.BlobStorage.FileSystem) | files on disk |
| **Background and messaging** | |
| [A2v10.Scheduling](https://www.nuget.org/packages/A2v10.Scheduling) | scheduled jobs and a command queue (Quartz) |
| [A2v10.Scheduling.Commands](https://www.nuget.org/packages/A2v10.Scheduling.Commands) | ready-made background commands |
| [A2v10.MailClient](https://www.nuget.org/packages/A2v10.MailClient) | sending mail (MailKit) |
| **AI** | |
| [A2v10.Mcp](https://www.nuget.org/packages/A2v10.Mcp) | an MCP server with its own OAuth authorization server |

## Related repositories

| Repository | What it holds |
|---|---|
| [A2v10.Data.Core](https://github.com/alex-kukhtin/A2v10.Data.Core) | the data layer: the model built from a procedure's recordsets |
| [A2v10.System.Xaml](https://github.com/alex-kukhtin/A2v10.System.Xaml) | the XAML reader behind the view and report engines |
| [A2v10.Vue3.Core](https://github.com/alex-kukhtin/A2v10.Vue3.Core) | the client on Vue 3 |
| [a2v10/llm](https://github.com/a2v10/llm) | skills for Claude Code |

## Building from source

```
dotnet build A2v10.Core.sln
dotnet test A2v10.Core.sln
```

Design decisions live next to the code in `CLAUDE.md` files, starting from the [root one](CLAUDE.md).

## License

[MIT](LICENSE) © Oleksandr Kukhtin
