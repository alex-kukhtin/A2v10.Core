// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace A2v10.Platform.Web;

/* CSRF from a same-site origin (a sibling subdomain), which SameSite=Lax lets through with the cookie:
 * a custom header makes a cross-origin fetch preflighted, and there is no CORS to pass it; a <form>
 * cannot set one at all. Both clients send it on every request (doRequest, upload), so the check is
 * all the server lacked. The body is read whatever its Content-Type, so the type is no guard.
 */
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class XhrOnlyAttribute : Attribute, IResourceFilter
{
	public void OnResourceExecuting(ResourceExecutingContext context)
	{
		if (context.HttpContext.Request.Headers.XRequestedWith != "XMLHttpRequest")
			context.Result = new StatusCodeResult(StatusCodes.Status400BadRequest);
	}

	public void OnResourceExecuted(ResourceExecutedContext context)
	{
	}
}
