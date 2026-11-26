// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace A2v10.Cli;

// a platform library as the host references it: a package with its Version attribute, or a project
internal sealed record HostLibrary(Boolean IsProject, String? Version);

/*
* What the host project says about the platform it runs: which A2v10.Platform it pins, and whether
* the application is metadata-driven - it references A2v10.Metadata, the same fact `a2 app config`
* reports as metadataEnabled.
*
* Either spelling of a reference counts. An application built on releases names a package; a
* stand standing beside the repository names the project, precisely so that a change in the layer
* is visible without building one - and a probe that knew only packages called that stand, which
* exists to be driven by this tool, not metadata-driven at all.
*/
internal sealed record HostProject(String ProjectPath, HostLibrary? Platform, HostLibrary? Metadata)
{
    private const String PLATFORM_PACKAGE = "A2v10.Platform";
    private const String METADATA_PACKAGE = "A2v10.Metadata";

    private static readonly Version cliVersion = typeof(HostProject).Assembly.GetName().Version ?? new();

    public Boolean IsMetadataEnabled => Metadata != null;

    // created where it is needed, not in DI - nothing here is worth sharing
    internal static HostProject Create(IServiceProvider services)
    {
        var hostEnvironment = services.GetRequiredService<IHostEnvironment>();
        var hostRoot = services.GetRequiredService<HostRoot>();
        var hostFolder = Path.Combine(hostEnvironment.ContentRootPath, hostRoot.Host);
        // one csproj per host folder by design
        var csproj = Directory.EnumerateFiles(hostFolder, "*.csproj").FirstOrDefault()
            ?? throw new InvalidOperationException($"Host project not found. Expected a .csproj in {hostRoot.Host}.");
        var project = XDocument.Load(csproj);

        HostLibrary? Find(String name)
        {
            var package = project.Descendants("PackageReference")
                .FirstOrDefault(x => x.Attribute("Include")?.Value == name);
            if (package != null)
                return new HostLibrary(false, package.Attribute("Version")?.Value);
            return project.Descendants("ProjectReference")
                .Any(x => Path.GetFileNameWithoutExtension(x.Attribute("Include")?.Value ?? String.Empty) == name)
                ? new HostLibrary(true, null) : null;
        }

        var path = Path.GetRelativePath(hostEnvironment.ContentRootPath, csproj).Replace('\\', '/');
        return new HostProject(path, Find(PLATFORM_PACKAGE), Find(METADATA_PACKAGE));
    }

    // `a2 view validate`: the view is rendered by the engine the CLI carries
    public void EnsureForView() => EnsurePlatformVersion();

    // `a2 meta ...`: a metadata-driven application, checked by the layer the CLI carries
    public void EnsureForMeta()
    {
        if (!IsMetadataEnabled)
            throw new InvalidOperationException(
                $"The application is not metadata-driven: {ProjectPath} has no PackageReference to {METADATA_PACKAGE}. The `meta` commands apply to metadata-driven applications only.");
        EnsurePlatformVersion();
    }

    /* The CLI carries its own copy of the platform - the view engine, the metadata layer - so it
    * answers for the host only being the very version of the host's A2v10.Platform. Equality, both
    * ways: an older CLI checks by older rules and passes what the host then breaks on; a newer one
    * passes what the host does not know. The CLI's own version stands for its copy: the platform
    * is released under one number.
    * The remedy goes up on whichever side is behind, never down: a lowered CLI is raised again by
    * the next platform update. Either remedy is the user's - the tool is one per machine, and the
    * platform rises only on their request - so the refusal names it for the model to pass on.
    * A project reference is not checked: the stand builds the platform from the tree the CLI is
    * built from. A version that is not one exact number (a range, a wildcard, a property, central
    * package management) is refused rather than guessed from obj/.
    */
    private void EnsurePlatformVersion()
    {
        if (Platform == null)
            throw new InvalidOperationException(
                $"{ProjectPath} has no PackageReference to {PLATFORM_PACKAGE}: the version of the a2 CLI has nothing to be compared with.");
        if (Platform.IsProject)
            return;
        var cli = new Version(cliVersion.Major, cliVersion.Minor, cliVersion.Build);
        if (!Version.TryParse(Platform.Version, out var host) || host.Build < 0 || host.Revision >= 0)
            throw new InvalidOperationException(
                $"The version of {PLATFORM_PACKAGE} in {ProjectPath} is not readable: Version=\"{Platform.Version}\". The a2 CLI ({cli}) is compared with it and needs one exact version in the PackageReference's Version attribute.");
        if (host > cli)
            throw new InvalidOperationException(
                $"The a2 CLI is {cli}, the host's {PLATFORM_PACKAGE} is {host}: the CLI is behind. Tell the user; the remedy is `dotnet tool update -g A2v10.CLI --version {host}`.");
        if (host < cli)
            throw new InvalidOperationException(
                $"The host's {PLATFORM_PACKAGE} is {host}, the a2 CLI is {cli}: the application is behind the CLI. Tell the user; the remedy is a platform update (CLI and packages together), not a lower CLI.");
    }
}
