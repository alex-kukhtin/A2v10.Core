// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;

namespace A2v10.Metadata;

/* Every screen of an endpoint as text, built as EndpointMaterializer builds it, with no database.
 * Two readers: the screen stage of validate builds it and drops it (what threw is the finding), the
 * localization check reads its keys. One builder, so the screen validated is the screen whose keys
 * are checked.
 */
internal static class ScreenTexts
{
    /* The view of every form (the renderer's, IPageRenderer.PageTexts), the template and the .d.ts
     * map. No renderer registered is a refusal, never an empty list: an unbuilt view must not read
     * as one with nothing to check.
     *
     * The set is the BAKED FORMS and not a list of actions: a shape nothing renders (a set, a
     * numbering) has none, and "there is nothing to build" is not a finding. Same reason the
     * template of 'browse' is skipped: it shares the index one, and the materializer refuses to
     * write a second copy of it.
     */
    internal static IReadOnlyList<String> Of(IServiceProvider serviceProvider, NormalEndpointMetadata endpoint, AppPlatformId platformId)
    {
        var texts = new List<String>(IPageRenderer.Of(serviceProvider, endpoint.Path).PageTexts(endpoint));
        foreach (var action in endpoint.Forms.Keys)
        {
            if (action == Constants.FormNames.Browse)
                continue;
            var descriptor = new BuilderDescriptor()
            {
                Endpoint = endpoint,
                PlatformUrl = endpoint.PlatformUrl(action),
                PlatformId = platformId,
                // TS only - no batch to gate
                UseGrants = false,
            };
            var ts = new ScriptBuilder(descriptor, isTs: true);
            if (action == Constants.FormNames.Index)
            {
                texts.Add(ts.CreateIndexTemplate().Result);
                texts.Add(ts.CreateIndexMapTS().Result);
            }
            else
            {
                texts.Add(ts.CreateEditTemplate().Result);
                texts.Add(ts.CreateEditMapTS().Result);
            }
        }
        return texts;
    }

    /* A report's screen, which is three refusals in a row: the type names a builder and a page, the
     * builder over a ledger demands a ledger, and the picks - filters, groups, data - resolve against
     * the surface column by column. Then the template and the page are built.
     *
     * Built with NO parameters, which is the first open: a report is drawn before it is run, so
     * the defaults of its own declaration are what a page has to survive.
     */
    internal static IReadOnlyList<String> Of(IServiceProvider serviceProvider, ReportEndpointMetadata endpoint, AppPlatformId platformId) =>
    [
        BaseReportBuilder.Create(serviceProvider, endpoint, platformId, useGrants: false).CreateTemplate(),
        .. IPageRenderer.Of(serviceProvider, endpoint.Path).PageTexts(endpoint)
    ];
}
