using System;

namespace A2v10.Cli;

/* Refusal - the host is there and cannot be read: two candidates and no --host, a second project, a file that
 * does not parse. Kept, not thrown at startup: a command that never asks for the host still runs,
 * and one that does reads what is wrong instead of "not found" or a guess.
 */
internal record HostRoot(String? Source, String CdPath, String? Refusal = null)
{
    public String Host => Refusal != null ? throw new InvalidOperationException(Refusal)
        : Source ?? throw new InvalidOperationException($"Root host not found. Expected a WebApp or WebApiHost folder in {CdPath} containing appsettings.json.");
}
