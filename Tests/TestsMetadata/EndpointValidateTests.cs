// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using A2v10.Infrastructure;
using A2v10.Metadata;

namespace A2v10.Metadata.Tests;

/* The beam itself. What each stage checks is checked by the stages' own tests (the bake, the
 * generated XAML, the print SQL); what is pinned here is the only law the validator owns - the
 * chain stops at the first throw, the map lists the stages THIS endpoint has whether they ran or
 * not, and a finding comes back as a RESULT instead of an exception.
 *
 * The last one is the whole point of the shape: an escaping exception means "the tool could not
 * run", and a validator that let its own stage's throw out would destroy that distinction.
 */
public class EndpointValidateTests
{
    static Task<EndpointValidation> ValidateAsync(String endpoint, ILocalizer? localizer = null) =>
        new EndpointValidator(
            TestHost.GetService<DatabaseMetadataProvider>(),
            TestHost.GetService<IAppCodeProvider>(),
            TestHost.Services,
            localizer ?? TestHost.GetService<ILocalizer>()).ValidateAsync(endpoint);

    static Dictionary<String, String> Checks(String declaration, String schema, String screen, String print, String localization) =>
        new() { ["declaration"] = declaration, ["schema"] = schema, ["screen"] = screen, ["print"] = print, ["localization"] = localization };

    // a document with two blanks: all three stages have something to build, none of them vacuous
    [Fact]
    public async Task An_endpoint_that_assembles_reports_every_stage_passed()
    {
        var result = await ValidateAsync("/document/waybillin");

        Assert.Null(result.Error);
        Assert.Equal(Checks("passed", "passed", "passed", "passed", "passed"), result.Checks);
    }

    /* Two keys and not three: which stages exist follows the endpoint's TYPE, and a report has no
     * blank of its own to resolve. A 'print' key here - with any status - would be the map claiming
     * a stage that cannot exist.
     */
    [Fact]
    public async Task A_report_is_checked_by_its_own_stages()
    {
        var result = await ValidateAsync("/report/stockturnover");

        Assert.Null(result.Error);
        Assert.Equal(new Dictionary<String, String>()
        {
            ["declaration"] = "passed",
            ["schema"] = "passed",
            ["screen"] = "passed"
        }, result.Checks);
    }

    /* A finding at a stage past the load: the report's page is built for its declared picks, and a
     * filter naming a column the surface does not have is refused while the page is assembled -
     * reported as a result, with the stage that produced it named by the single 'failed'.
     */
    [Fact]
    public async Task A_stage_that_throws_is_a_finding_and_not_an_exception()
    {
        var result = await ValidateAsync("/report/badfilter");

        Assert.Equal(new Dictionary<String, String>()
        {
            ["declaration"] = "passed",
            ["schema"] = "passed",
            ["screen"] = "failed"
        }, result.Checks);
        Assert.False(String.IsNullOrEmpty(result.Error));
    }

    /* 'unknown' and not a missing key: a stage that was requested and never reached has to read on
     * the spot, or its absence is read as consent. The fixture is an 'edit' form with no 'is' - the
     * load has no opinion on it, the schema refuses it, and 'screen' and 'print' never run.
     */
    [Fact]
    public async Task A_stage_that_throws_stops_the_chain_and_leaves_the_rest_unknown()
    {
        var result = await ValidateAsync("/catalog/noformkind");

        Assert.Equal(Checks("passed", "failed", "unknown", "unknown", "unknown"), result.Checks);
        Assert.Contains("forms.edit: 'is' is required here", result.Error);
    }

    /* One key, and the rest are not 'unknown' but ABSENT: the load is what says which stages an
     * address has, so a load that failed established nothing to be unknown about. Listing three
     * would be the map of a data endpoint printed over something that was never shown to be one.
     */
    [Fact]
    public async Task A_load_that_fails_names_no_further_stages()
    {
        var result = await ValidateAsync("/catalog/nosuch");

        Assert.Equal(new Dictionary<String, String>() { ["declaration"] = "failed" }, result.Checks);
        Assert.False(String.IsNullOrEmpty(result.Error));
    }

    /* The keys spelled from the model against the dictionary, compared as the localizer compares -
     * ordinally. catalog/linkowner writes no model, so the folder gives 'Linkowner'; a dictionary
     * written as 'LinkOwner' leaves the title showing the key.
     */
    [Fact]
    public async Task A_model_the_dictionary_spells_in_another_case_is_a_finding()
    {
        var result = await ValidateAsync("/catalog/linkowner",
            new DictionaryLocalizer("@LinkOwner", "@LinkOwners", "@LinkOwner.Browse"));

        Assert.Equal("failed", result.Checks["localization"]);
        Assert.Contains("'Linkowner'", result.Error);
        Assert.Contains("'LinkOwner'", result.Error);
    }

    // the model before a dot - a set's 'All', a value's key - is read as the whole key is
    [Fact]
    public async Task A_model_spelled_otherwise_before_a_dot_is_a_finding()
    {
        var result = await ValidateAsync("/catalog/linkowner", new DictionaryLocalizer("@LinkOwner.All"));

        Assert.Equal("failed", result.Checks["localization"]);
        Assert.Contains("the dictionary has 'LinkOwner'", result.Error);
    }

    /* Refused is only the name spelled one way nowhere and another way somewhere. Untranslated is
     * not a finding - the dictionary simply lacks the endpoint - and a second spelling beside the
     * one the keys read takes nothing away from the screen.
     */
    [Theory]
    [InlineData]
    [InlineData("@Linkowner", "@Linkowners")]
    [InlineData("@Linkowner", "@Linkowners", "@LinkOwner")]
    // a folder after 'Documents.' is lower case by rule and is not the model
    [InlineData("@Documents.linkowner", "@Reports.linkowner")]
    public async Task Untranslated_or_spelled_as_read_passes(params String[] keys)
    {
        var result = await ValidateAsync("/catalog/linkowner", new DictionaryLocalizer(keys));

        Assert.Null(result.Error);
        Assert.Equal("passed", result.Checks["localization"]);
    }

    private sealed class DictionaryLocalizer(params String[] keys) : ILocalizer
    {
        public IDictionary<String, String> Dictionary { get; } = keys.ToDictionary(k => k, k => k);
        public String? this[String? index] => index;
        public String? Localize(String? locale, String? content, Boolean replaceNewLine = true) => content;
        public String? Localize(String? content) => content;
    }
}
