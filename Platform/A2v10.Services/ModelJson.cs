// Copyright © 2015-2025 Oleksandr Kukhtin. All rights reserved.

using System.Collections.Frozen;
using System.Reflection;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

using A2v10.Data.Interfaces;

namespace A2v10.Services;

/* The suffixes the platform composes procedure names from. A name the client sends - a lazy
 * property, a removed property, an image key - lands in the same slot of [Model.<name>...], so
 * prop=delete reached [Model.Delete] through the lazy load, past read-only and permissions.
 * The refused set is read off the constants: a suffix added here is refused the day it is written.
 */
internal static class ProcedureSuffix
{
	public const String Load = "Load";
	public const String Index = "Index";
	public const String Copy = "Copy";
	public const String Export = "Export";
	public const String Update = "Update";
	public const String Delete = "Delete";
	public const String Expand = "Expand";
	public const String Report = "Report";

	// the collation of the database ignores case, so 'DELETE' is [Model.Delete] too
	private static readonly FrozenSet<String> _platform = typeof(ProcedureSuffix)
		.GetFields(BindingFlags.Public | BindingFlags.Static)
		.Where(f => f.IsLiteral)
		.Select(f => (String)f.GetRawConstantValue()!)
		.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

	// a name from the client: an identifier, and never a suffix of the platform's
	public static String CheckClientName(String name)
	{
		if (name.Length == 0 || !name.All(c => Char.IsLetterOrDigit(c) || c == '_') || _platform.Contains(name))
			throw new ModelJsonException($"Invalid name '{name}'");
		return name;
	}
}

public class ModelJsonAuto : IModelJsonAuto
{
	public AutoRender Render { get; init; }	
}
public class ModelJsonBase : IModelBase
{
	protected ModelJson? _parent;
	protected ModelJson Parent => _parent ?? throw new ModelJsonException("Parent is null");
	public String? Source { get; init; }
	public String? Schema { get; init; }
	public String? Model { get; init; }
	public ModelJsonAuto? Auto { get; init; }
	IModelJsonAuto? IModelBase.Auto => Auto;
    public Boolean Signal { get; init; }
	public List<String>? Roles { get; init; }
	public Int32 CommandTimeout { get; init; }

    public ExpandoObject? Parameters { get; set; }
	public Dictionary<String, PermissionBits>? Permissions { get; init; }
	internal virtual void SetParent(ModelJson rm)
	{
		_parent = rm;
    }

    public Boolean CheckRoles(IEnumerable<String>? roles) => CheckRoles(CurrentRoles, roles);

	// required null - open to all; otherwise the user holds one of them
	static Boolean CheckRoles(IEnumerable<String>? required, IEnumerable<String>? roles)
	{
		if (required == null)
			return true;
		if (roles == null)
			return false;
		foreach (var r in required)
		{
			if (roles.FirstOrDefault(x => x == r) != null)
				return true;
		}
		return false;
	}
	public String? DataSource => String.IsNullOrEmpty(Source) ? Parent?.Source : Source;
	public String? CurrentModel => String.IsNullOrEmpty(Model) ? Parent.Model : Model;
	public String CurrentSchema => (String.IsNullOrEmpty(Schema) ? Parent.Schema : Schema) ?? "dbo";
	public IEnumerable<String>? CurrentRoles => Roles ?? Parent.Roles;
	public Boolean RequireBase => _parent?.RequireBase ?? false;
	public Boolean HasModel() => Model != String.Empty && !String.IsNullOrEmpty(CurrentModel);

	public virtual String LoadProcedure()
	{
		var cm = CurrentModel;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException("The model is empty (Load))");
		return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Load}]";
	}

    public virtual String ExportProcedure()
    {
        var cm = CurrentModel;
        if (String.IsNullOrEmpty(cm))
            throw new ModelJsonException("The model is empty (Load.Export))");
        return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Load}.{ProcedureSuffix.Export}]";
    }

    public virtual String UpdateProcedure()
    {
        var cm = CurrentModel;
        if (String.IsNullOrEmpty(cm))
            throw new ModelJsonException("The model is empty (Update))");
        return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Update}]";
    }

    public String Path => Parent.LocalPath;
	public String BaseUrl => Parent.BaseUrl;

    public virtual ExpandoObject CreateParameters(IPlatformUrl url, Object? id,  Action<ExpandoObject>? setParams = null, IModelBase.ParametersFlags flags = IModelBase.ParametersFlags.None)
	{
		/* Layers, last wins: what the client sent (the query, then the posted data of an invoke -
		 * PlatformUrl.AppendPosted) → model.json 'parameters' → the url's Id → the user (UserId,
		 * TenantId, CompanyId), set once by the caller's setParams. A declared parameter is a binding
		 * of the address ('Operation', 'Kind', 'Schema'), not a default the url may override.
		 */
		var eo = new ExpandoObject();
		eo.Append(url.Query);
		if (!flags.HasFlag(IModelBase.ParametersFlags.SkipModelJsonParams) && Parameters != null)
			eo.Append(Parameters);
		if (!flags.HasFlag(IModelBase.ParametersFlags.SkipId))
		{
			eo.SetNotNull("Id", url.Id);
			eo.SetNotNull("Id", id);
		}
		setParams?.Invoke(eo);
		return eo;
	}
}

public class ModelJsonMerge : ModelJsonBase, IModelMerge
{
	public ExpandoObject CreateMergeParameters(IDataModel model, ExpandoObject prms)
	{
		if (Parameters == null || Parameters.IsEmpty())
			return prms;
		var result = prms.Clone();
		foreach (var (k, v) in Parameters)
		{
			if (v is String strVal && strVal.StartsWith("{{", StringComparison.Ordinal))
				result.Set(k, model.Root.Resolve(strVal));
			else
				result.Set(k, v);
		}
		return result;
	}
}

public class ModelJsonViewBase : ModelJsonBase
{
	#region JSON
	public Boolean Index { get; set; }

	public Boolean SkipDataStack { get; set; }
	public Boolean Plain { get; set; }
	public Boolean Copy { get; set; }

	public ModelJsonMerge? Merge { get; set; }
	#endregion

	internal override void SetParent(ModelJson rm)
	{
		base.SetParent(rm);
		Merge?.SetParent(rm);
	}
}

public class ModelJsonBlob : ModelJsonViewBase, IModelBlob
{
	public String? Key { get; init; }
	public String? Id => _parent?.Id;
	public String? Suffix { get; init; }
    public String? OutputFileName { get; init; }
    public String? ClrType { get; init; }
	public String? BlobSource { get; init; }
	public String? BlobStorage { get; init; }
	public String? Container { get; init; }
	public String? Locale { get; }
	public Boolean Zip { get; init; }
    public ModelBlobType Type { get; init; }
	public ModelParseType Parse { get; init; }

	public String LoadBlobProcedure()
	{
		var strSuffix = Suffix ?? ProcedureSuffix.Load;
		var strKey = Key != null ? $"{Key}." : String.Empty;
		return $"[{CurrentSchema}].[{CurrentModel}.{strKey}{strSuffix}]";
	}

    public String UpdateBlobProcedure()
    {
        var strSuffix = Suffix ?? ProcedureSuffix.Update;
        var strKey = Key != null ? $"{Key}." : String.Empty;
        return $"[{CurrentSchema}].[{CurrentModel}.{strKey}{strSuffix}]";
    }

	public String DeleteBlobProcedure()
	{
		var strSuffix = ProcedureSuffix.Delete;
		var strKey = Key != null ? $"{Key}." : String.Empty;
		return $"[{CurrentSchema}].[{CurrentModel}.{strKey}{strSuffix}]";
	}
}

// An entry of "blobs": the key names the field <model>.<Key>; the limits are checked by the server.
// ModelJsonBase for the roles and the source of the endpoint, inherited through the parent
public class ModelJsonBlobNew : ModelJsonBase, IModelBlobDoor
{
	public String? Accept { get; init; }
	public Int32? MaxSize { get; init; } // KB
}

public class ModelJsonExport : IModelExport
{
    public String? FileName { get; init; }
    public String? Template { get; init; }
    public ModelJsonExportFormat Format { get; init; }
    public String? Encoding { get; init; }

    public String? GetTemplateExpression()
    {
        return Template?.TemplateExpression();
    }

    public Encoding GetEncoding()
    {
        return Encoding switch
        {
            "1251" => System.Text.Encoding.GetEncoding(1251),
            "866" => System.Text.Encoding.GetEncoding(866),
            "utf8" => System.Text.Encoding.UTF8,
            _ => throw new ModelJsonException($"Invalid encoding value '{Encoding}'. Possible values are 'utf8', '1251', '866'"),
        };
    }
}

public class ModelJsonView : ModelJsonViewBase, IModelView
{
	// explicit
	IModelMerge? IModelView.Merge => Merge;
	IModelView? IModelView.TargetModel => TargetModel;
    IModelExport? IModelView.Export => Export;
	IReadOnlyDictionary<String, IModelBlobDoor> IModelView.BlobDoors =>
		Parent.Blobs.ToDictionary(kv => kv.Key, kv => (IModelBlobDoor)kv.Value, StringComparer.OrdinalIgnoreCase);
	public String? EndpointHandler { get; set; }
    public String? View { get; set; }
	public String? ViewMobile { get; set; }
	public String? Template { get; set; }
	public String? CheckTypes { get; set; }
    public ModelJsonExport? Export { get; set; }

    public virtual Boolean IsDialog => false;
	public Boolean IsIndex => Index;
	public Boolean IsSkipDataStack => SkipDataStack;
	public Boolean IsPlain => Plain;
	public Boolean Indirect { get; init; }
	public String? Target { get; init; }
	public String? TargetId { get; init; }
	public ModelJsonView? TargetModel { get; }

	public List<String>? Scripts { get; init; } 
	public List<String>? Styles { get; init; }

    public String? SqlTextKey()
	{
		var cm = CurrentModel;
		if (cm == null)
			return null;
		// '$' marks a platform value of 'model', as '$meta' does - see IModelBase.MetaModel
		if (cm.StartsWith("$sql:"))
			return cm[5..];
		return null;
	}
	public String GetView(Boolean mobile)
	{
		if (mobile && !String.IsNullOrEmpty(ViewMobile))
			return ViewMobile;
		return View ?? throw new InvalidProgramException("View not defined");
	}

	public String? GetRawView(Boolean mobile)
	{
		if (mobile && !String.IsNullOrEmpty(ViewMobile))
			return ViewMobile;
		return View;
	}

	public IModelView Resolve(IDataModel model)
	{
		if (model == null || model.Root == null)
			return this;
		View = model.Root.Resolve(View);
		ViewMobile = model.Root.Resolve(ViewMobile);
		Template = model.Root.Resolve(Template);
		CheckTypes = model.Root.Resolve(CheckTypes);
		return this;
	}

	public override String LoadProcedure()
	{
		var cm = CurrentModel;
		String action = Index ? ProcedureSuffix.Index : Copy ? ProcedureSuffix.Copy : ProcedureSuffix.Load;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException($"The model is empty ({action})");
		return $"[{CurrentSchema}].[{cm}.{action}]";
	}

    public override String ExportProcedure()
    {
        var cm = CurrentModel;
        String action = Index ? ProcedureSuffix.Index : ProcedureSuffix.Load;
        if (String.IsNullOrEmpty(cm))
            throw new ModelJsonException($"The model is empty ({action})");
        return $"[{CurrentSchema}].[{cm}.{action}.{ProcedureSuffix.Export}]";
    }

    public String DeleteProcedure(String? propName)
	{
		var cm = CurrentModel;
		if (!String.IsNullOrEmpty(propName))
			propName = "." + ProcedureSuffix.CheckClientName(propName);
		return $"[{CurrentSchema}].[{cm}{propName}.{ProcedureSuffix.Delete}]";
	}

	public String ExpandProcedure()
	{
		var cm = CurrentModel;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException("The model is empty (Expand)");
		return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Expand}]";
	}

	public String LoadLazyProcedure(String propName)
	{
		var cm = CurrentModel;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException($"The model is empty (LoadLazy.{propName})");
		return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.CheckClientName(propName)}]";
	}

	public override String UpdateProcedure()
	{
		if (Index)
			throw new ModelJsonException($"Could not update index model '{CurrentModel}'");
		var cm = CurrentModel;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException("The model is empty (Update)");
		return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Update}]";
	}
}

public class ModelJsonDialog : ModelJsonView
{
	public override Boolean IsDialog => true;
}

public enum ModelCommandType
{
	none,
	sql,
	clr,
	javascript,
	xml,
	file,
	callApi,
	sendMessage,
	processDbEvents,
	startProcess,
	resumeProcess,
	script,
	invokeTarget,
	// new
	csharp,
	signal,
	auto
}

public class ModelJsonCommand : ModelJsonBase, IModelCommand
{
	/* On a '$meta' root a command the file writes is the author's and runs on the classic road - its
	 * procedure, its rights; only one the file does not write is synthesized and goes to the layer
	 * (ModelJson.TryGetCommand). '$meta' is inherited for actions, where a written view keeps the layer's
	 * data, and not for commands, where nothing of the layer is left to keep. A written name the layer
	 * serves is refused when the file is read (ModelJson.CheckOwnCommands). A2v10.Metadata/CLAUDE.md,
	 * "Two files in one folder".
	 */
	internal Boolean Synthesized { get; init; }
	Boolean IModelBase.IsMeta => Synthesized;

	public ModelCommandType Type { get; init; }
	public String? Procedure { get; init; }
	public String? File { get; init; }
	public String? ClrType { get; init; }
	public Boolean Async { get; init; }
	public Boolean DebugOnly { get; init; } /*TODO: Implement me*/
	public ExpandoObject? Args { get; init; }
	public override String LoadProcedure()
	{
		if (String.IsNullOrEmpty(Procedure))
			throw new DataServiceException("A procedure must be specified for sql-type command");
		return $"[{CurrentSchema}].[{Procedure}]";
	}

	public IModelInvokeCommand GetCommandHandler(IServiceProvider serviceProvider)
	{
		return ServerCommandRegistry.GetCommand(Type, serviceProvider);
	}
	public String? Target { get; init; }
}

public class ModelJsonReport : ModelJsonBase, IModelReport
{
	public String? Type { get; init; }
	public String? Report { get; init; }
	public String? Procedure { get; init; }
	public String? Name { get; init; }
	public String? Encoding { get; init; }
	public Boolean Validate { get; init; }

	public ExpandoObject? Variables { get; init; }

	public override String LoadProcedure()
	{
		var cm = CurrentModel;
		if (String.IsNullOrEmpty(cm))
			throw new ModelJsonException("The model is empty (Report))");
		return $"[{CurrentSchema}].[{cm}.{ProcedureSuffix.Report}]";
	}

	public IModelReportHandler GetReportHandler(IServiceProvider serviceProvider)
	{
		var provider = serviceProvider.GetRequiredService<IReportEngineProvider>();

		if (((IModelBase)this).IsMeta)
		{
			var rt = serviceProvider.GetService<IAppRuntimeBuilder>();
			if (rt != null && rt.IsMetaSupported)
				return serviceProvider.GetRequiredKeyedService<IModelReportHandler>(":Metadata.Report");
		}

		// default report type is "stimulsoft" (DotNet Framework compatibility);
		return new ServerReport(provider.FindReportEngine(Type ?? "stimulsoft"),
			serviceProvider.GetRequiredService<IDbContext>()
		);
	}

	readonly String[] ExcludeParams = ["Rep", "Base", "Format"];

	public ExpandoObject CreateParameters(ExpandoObject? query, Action<ExpandoObject> setParams)
	{
		ExpandoObject prms = [];
		prms.Append(Parameters);
		prms.Append(query, ExcludeParams);
		setParams?.Invoke(prms);
		return prms;
	}

	public ExpandoObject CreateVariables(ExpandoObject? query, Action<ExpandoObject> setParams)
	{
		ExpandoObject vars = [];
		vars.Append(Variables);
		vars.Append(Parameters);
		vars.Append(query, ExcludeParams);
		setParams?.Invoke(vars);
		return vars;
	}
}

public class ModelJson
{
	private String? _localPath;
	private String? _baseUrl;
	private String? _id;

	internal String? Id => _id;

	#region JSON
	public String? Source { get; init; }
	public String? Schema { get; init; }
    public String? Model { get; init; }
	public List<String>? Roles { get; init; }
	// lives under ?base=: an upload into its blobs links the file to the owner (a2blob.BlobLinks)
	public Boolean RequireBase { get; init; }

	public Dictionary<String, ModelJsonView> Actions { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonDialog> Dialogs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonView> Popups { get; init;  } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonBlob> Files { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonBlobNew> Blobs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonCommand> Commands { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<String, ModelJsonReport> Reports { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	#endregion

	public String LocalPath => _localPath ?? throw new InvalidProgramException("LocalPath is null");

	public String BaseUrl => _baseUrl ?? throw new InvalidProgramException("BaseUrl is null");

	/* A root on the metadata layer answers for everything the file does not write: an action, a
	 * dialog, a command or a report that is not listed is synthesized empty and inherits 'model',
	 * which is what routes it. See A2v10.Metadata/CLAUDE.md, "Two files in one folder".
	 */
	private Boolean IsMeta => Model == IModelBase.MetaModel;

	public ModelJsonView? TryGetAction(String key)
	{
		if (Actions.TryGetValue(key ?? "index", out ModelJsonView? view))
			return view;
        if (IsMeta)
        {
			var empty = new ModelJsonView()
			{
				Index = key == "index"
			};
			empty.SetParent(this);
			return empty;
        }
        return null;
	}

    public ModelJsonCommand? TryGetCommand(String key)
    {
        if (Commands.TryGetValue(key, out ModelJsonCommand? command))
            return command;
        if (IsMeta)
        {
            var empty = new ModelJsonCommand() { Synthesized = true };
            empty.SetParent(this);
            return empty;
        }
        return null;
    }

	// a written command taking a name the layer serves would take over the platform's: the generated template calls $invoke('post')
	internal void CheckOwnCommands(Func<String, Boolean> servedByLayer)
	{
		if (!IsMeta)
			return;
		foreach (var key in Commands.Keys.Where(servedByLayer))
			throw new ModelJsonException(
				$"{_localPath}/model.json: command '{key}' is the platform's on a metadata endpoint. Name yours otherwise; a fill of the document is 'fill' in metadata.json");
	}

	// an empty element under the root: it inherits what the root declares, as a synthesized action does
	public IModelBase GetBase()
	{
		var b = new ModelJsonBase();
		b.SetParent(this);
		return b;
	}

    public ModelJsonView GetAction(String key)
	{
		var view = TryGetAction(key);
		return view ?? throw new ModelJsonException($"Action {key} not found");
	}

	public ModelJsonDialog GetDialog(String key)
	{
		if (Dialogs.TryGetValue(key, out ModelJsonDialog? view))
			return view;
		if (IsMeta)
		{
			var empty = new ModelJsonDialog()
			{
				Index = key.StartsWith("browse")
			};
            empty.SetParent(this);
            return empty;
        }
        throw new ModelJsonException($"Dialog: {key} not found");
	}

	public ModelJsonReport GetReport(String key)
	{
		if (Reports.TryGetValue(key, out ModelJsonReport? report))
			return report;
		if (IsMeta)
		{
			var empty = new ModelJsonReport();
			empty.SetParent(this);
			return empty;
		}
		throw new ModelJsonException($"Report: {key} not found");
	}

	public ModelJsonCommand GetCommand(String key)
    {
		var command = TryGetCommand(key);
        return command ?? throw new ModelJsonException($"Command {key} not found");
	}

	public ModelJsonBlob GetBlob(String key, String? suffix = null)
	{
		var blob = new ModelJsonBlob()
		{
			Schema = this.Schema,
			Source = this.Source,
			Model = this.Model,
			Key = ProcedureSuffix.CheckClientName(key.ToPascalCase()),
			Suffix = suffix
		};
		blob.SetParent(this);
		return blob;
	}

	public ModelJsonBlob GetFile(String key)
	{
		if (!Files.TryGetValue(key, out ModelJsonBlob? file))
			throw new ModelJsonException($"File: {key} not found");
		return file;
	}

	public ModelJsonView GetPopup(String key)
	{
		if (Popups.TryGetValue(key, out ModelJsonView? view))
			return view;
		throw new ModelJsonException($"Popup: {key} not found");
	}

	public void OnEndInit(IPlatformUrl url)
	{
		_localPath = url.LocalPath;
		_baseUrl = url.BaseUrl;
		_id = url.Id;
		foreach (var (_, v) in Actions)
			v.SetParent(this);
		foreach (var (_, v) in Dialogs)
			v.SetParent(this);
		foreach (var (_, v) in Popups)
			v.SetParent(this);
		foreach (var (_, f) in Files)
			f.SetParent(this);
		foreach (var (_, b) in Blobs)
			b.SetParent(this);
		foreach (var (_, c) in Commands)
			c.SetParent(this);
		foreach (var (_, r) in Reports)
			r.SetParent(this);
	}
}

