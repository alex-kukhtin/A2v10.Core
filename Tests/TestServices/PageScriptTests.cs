// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Collections.Generic;
using System.Dynamic;
using System.Reflection;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;
using A2v10.Platform.Web;

namespace TestServices;

// the base url ends with the last segment of the request: in the page's script it is a literal, never code
[TestClass]
[TestCategory("PageScript")]
public class PageScriptTests
{
	private const String BaseUrl = "catalog/agent/index/x');alert(1);('\nalert(2)/";

	private sealed class SameLocalizer : ILocalizer
	{
		public String? Localize(String? locale, String? content, Boolean replaceNewLine = true) => content;
		public String? Localize(String? content) => content;
		public String? this[String? index] => index;
		public IDictionary<String, String> Dictionary => new Dictionary<String, String>();
	}

	private sealed class SameHost : IApplicationHost
	{
		public Boolean IsDebugConfiguration => false;
		public Boolean IsMultiTenant => false;
		public Boolean IsMultiCompany => false;
		public String? TenantDataSource => null;
		public String? GetAppSettings(String? source) => source;
		public ExpandoObject GetEnvironmentObject(String key) => throw new NotSupportedException();
	}

	// a page without a template reads no file
	public class NoFiles : DispatchProxy
	{
		protected override Object? Invoke(MethodInfo? targetMethod, Object?[]? args) =>
			throw new NotSupportedException(targetMethod?.Name);
	}

	private static async Task<String> ScriptAsync(Boolean vue3)
	{
		var codeProvider = DispatchProxy.Create<IAppCodeProvider, NoFiles>();
		var user = new TestUser([]);
		IDataScripter scripter = vue3
			? new Vue3DataScripter(new SameHost(), codeProvider, new SameLocalizer(), user)
			: new VueDataScripter(new SameHost(), codeProvider, new SameLocalizer(), user);
		var si = await scripter.GetModelScript(new ModelScriptInfo() { RootId = "el", BaseUrl = BaseUrl });
		return si.Script ?? String.Empty;
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task The_base_url_is_a_string_literal(Boolean vue3)
	{
		var js = await ScriptAsync(vue3);
		Assert.IsFalse(js.Contains("');alert(1)"), js);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task The_source_url_comment_keeps_one_line(Boolean vue3)
	{
		var js = await ScriptAsync(vue3);
		Assert.IsFalse(js.Split('\n').Any(l => l.TrimStart().StartsWith("alert(2)")), js);
	}
}
