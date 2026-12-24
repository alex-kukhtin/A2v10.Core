// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.CommandLine;
using System.Threading.Tasks;

namespace A2v10.Cli;

/*
* https://learn.microsoft.com/en-us/dotnet/standard/commandline/syntax
*/
internal sealed partial class Program
{
    private Task<int> RunAsync(string[] args)
    {
        var root = new RootCommand("LLM-aware. Structured JSON output. No interactivity.");
        root.Options.Add(_hostOption);

        // standard platform commands

        // application commands
        var appCommand = new Command("app")
        {
            Description = "Application level platform commands"
        };
        appCommand.Subcommands.Add(new AppConfigCommand(_services).Build());
        root.Subcommands.Add(appCommand);

        // database commands
        var dbCommand = new Command("db")
        {
            Description = "Database commands"
        };
        dbCommand.Subcommands.Add(new InfoCommand(_services).Build());
        dbCommand.Subcommands.Add(new TablesCommand(_services).Build());
        dbCommand.Subcommands.Add(new ColumnsCommand(_services).Build());
        dbCommand.Subcommands.Add(new ReferencedByCommand(_services).Build());
        root.Subcommands.Add(dbCommand);

        // endpoint commands
        var endpointCommand = new Command("endpoint")
        {
            Description = "Endpoint commands"
        };
        var mdCommands = new  ResolveEndpointCommand(_services).Register(endpointCommand);
        mdCommands.Add(new EndpointListCommand(_services, "model.json",
            "List the endpoints declared by a model.json").Build());
        root.Subcommands.Add(endpointCommand);

        // view commands
        var viewCommand = new Command("view")
        {
            Description = "View commands"
        };
        viewCommand.Subcommands.Add(new ViewValidateCommand(_services).Build());
        root.Subcommands.Add(viewCommand);

        // metadata commands
        var metaCommand = new Command("meta")
        {
            Description = "Metadata-driven platform commands"
        };
        metaCommand.Subcommands.Add(new DeployCommand(_services).Build());
        metaCommand.Subcommands.Add(new MaterializeCommand(_services).Build());
        metaCommand.Subcommands.Add(new ValidateCommand(_services).Build());
        metaCommand.Subcommands.Add(new EndpointListCommand(_services, "metadata.json",
            "List the metadata-driven endpoints - the folders with a metadata.json").Build());
        root.Subcommands.Add(metaCommand);

        // localization commands
        var localizationCommand = new Command("localization")
        {
            Description = "Localization commands"
        };
        localizationCommand.Subcommands.Add(new LocalizationValidateCommand(_services).Build());
        root.Subcommands.Add(localizationCommand);

        return root.Parse(args).InvokeAsync();
    }
}