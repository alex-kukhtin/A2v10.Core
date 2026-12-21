// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;
using System.IO;
using System.Reflection;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;
using A2v10.Platform.Web.Controllers;

namespace TestServices;

/* '_file' lays the parameters by itself, not by ModelJsonBase.CreateParameters, and the law is the same:
 * the user is laid last, the query overrides none of UserId, TenantId, CompanyId.
 */
[TestClass]
[TestCategory("Parameters")]
public class FileParametersTests
{
	// answers a member by its name, null for the rest; public and not sealed: DispatchProxy derives from it
	public class Stub : DispatchProxy
	{
		private Func<String, Object?[], Object?> _answer = (_, _) => null;

		protected override Object? Invoke(MethodInfo? targetMethod, Object?[]? args) => _answer(targetMethod!.Name, args ?? []);

		public static T Of<T>(Func<String, Object?[], Object?>? answer = null) where T : class
		{
			var proxy = Create<T, Stub>();
			if (answer != null)
				((Stub)(Object)proxy)._answer = answer;
			return proxy;
		}
	}

	private const String Query = "?UserId=99&TenantId=2&CompanyId=3&Fragment=abc&export=1&token=t";

	// the controller over a data service that only keeps the parameters it was given
	private static (FileController Controller, ExpandoObject Params) Create()
	{
		var prms = new ExpandoObject();
		var blob = Stub.Of<IBlobInfo>((name, _) => name switch
		{
			"get_Stream" => new Byte[] { 1 },
			"get_Mime" => "image/png",
			"get_Name" => "a.png",
			"get_CheckToken" => false,
			_ => throw new NotSupportedException(name)
		});
		var data = Stub.Of<IDataService>((name, args) =>
		{
			((Action<ExpandoObject>)args[2]!)(prms);
			return name switch
			{
				nameof(IDataService.LoadBlobAsync) => Task.FromResult<IBlobInfo?>(blob),
				nameof(IDataService.SaveBlobAsync) => Task.FromResult(new ExpandoObject()),
				_ => throw new NotSupportedException(name)
			};
		});
		var host = Stub.Of<IApplicationHost>((name, _) => name is "get_IsMultiTenant" or "get_IsMultiCompany");

		var http = new DefaultHttpContext();
		http.Request.QueryString = new QueryString(Query);
		var controller = new FileController(host, Stub.Of<ILocalizer>(), new TestUser([]), Stub.Of<IProfiler>(),
			data, Stub.Of<ITokenProvider>(), Stub.Of<IAppCodeProvider>())
		{
			ControllerContext = new ControllerContext() { HttpContext = http }
		};
		return (controller, prms);
	}

	private static void CheckLayers(ExpandoObject prms)
	{
		var d = (IDictionary<String, Object?>)prms;
		Assert.AreEqual(1L, d["UserId"]);
		// TestUser has neither: the user's null is an answer too, not a gap for the query
		Assert.IsNull(d["TenantId"]);
		Assert.IsNull(d["CompanyId"]);
		Assert.AreEqual("abc", d["Fragment"]);
		Assert.IsFalse(d.ContainsKey("export") || d.ContainsKey("token"));
	}

	[TestMethod]
	public async Task The_query_of_a_load_does_not_override_the_user()
	{
		var (controller, prms) = Create();

		await controller.DefaultGet("catalog/agent/photo/1");

		CheckLayers(prms);
	}

	[TestMethod]
	public async Task The_query_of_an_upload_does_not_override_the_user()
	{
		var (controller, prms) = Create();
		var file = new FormFile(new MemoryStream([1]), 0, 1, "file", "a.png") { Headers = new HeaderDictionary(), ContentType = "image/png" };
		controller.Request.Form = new FormCollection(new() { ["Key"] = "Photo" }, new FormFileCollection() { file });

		await controller.DefaultPost("catalog/agent/photo/1");

		CheckLayers(prms);
		Assert.AreEqual("Photo", prms.Get<String>("Key"));
	}
}
