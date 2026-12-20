// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using A2v10.Infrastructure;

namespace A2v10.Metadata;

// a row of a2security.Grants without its endpoint: the endpoint is whoever holds the list
public sealed record EndpointGrant(String Role, PermissionFlag Flags);

/* 'grants' of an endpoint's metadata.json - "grants": { "Accountant": ["view", "edit"] } - as the rows
 * the deploy writes (SqlDbGenerator.CreateGrantsScript). An unknown verb fails because it has no bit to
 * land on.
 *
 * A role is one of the dictionary - app.json 'roles' and the predefined ones - spelled exactly. The key
 * of a2security.Grants to a2security.Roles is no check: under a case-insensitive collation 'accountant'
 * passes it and the gate, and every comparison in code (the MCP index, the menu) is ordinal - one grant,
 * two answers.
 */
internal static class EndpointGrants
{
    /* By value: CanPost is CanApply and CanUnpost is CanUnapply, one bit under two names, so the bit
     * is never found by its name.
     */
    private static readonly Dictionary<String, PermissionFlag> _verbs = new(StringComparer.Ordinal)
    {
        ["view"] = PermissionFlag.CanView,
        ["create"] = PermissionFlag.CanCreate,
        ["edit"] = PermissionFlag.CanEdit,
        ["delete"] = PermissionFlag.CanDelete,
        ["post"] = PermissionFlag.CanPost,
        ["unpost"] = PermissionFlag.CanUnpost
    };

    // null - the key is not written, which "grants": {} is not
    internal static IReadOnlyList<EndpointGrant>? From(String fileName, Dictionary<String, String[]>? grants, IReadOnlyList<AppRole>? roles) =>
        grants?.Select(kv => new EndpointGrant(Role(fileName, kv.Key, roles), kv.Value.Aggregate(default(PermissionFlag), (flags, verb) => flags | Verb(fileName, kv.Key, verb)))).ToList();

    private static String Role(String fileName, String role, IReadOnlyList<AppRole>? roles)
    {
        // the gate passes Admin everywhere, so a row for it is a grant that grants nothing and reads as a limit
        if (String.Equals(role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"{fileName}: 'grants' names '{role}'. Admin passes every endpoint without a grant; remove the line");
        String[] known = [.. (roles ?? []).Select(r => r.Id), AppRoles.Everyone];
        if (!known.Contains(role, StringComparer.Ordinal))
            throw new InvalidOperationException(
                $"{fileName}: 'grants' names '{role}', which is not a role - app.json 'roles' declares {(roles is { Count: > 0 } ? String.Join(", ", roles.Select(r => $"'{r.Id}'")) : "none")}, and '{AppRoles.Everyone}' is every user. Spelled exactly");
        return role;
    }

    private static PermissionFlag Verb(String fileName, String role, String verb) =>
        _verbs.TryGetValue(verb, out var flag)
            ? flag
            : throw new InvalidOperationException(
                $"{fileName}: 'grants' gives '{role}' the verb '{verb}'. The verbs are {String.Join(", ", _verbs.Keys.Select(k => $"'{k}'"))}, lower case");
}
