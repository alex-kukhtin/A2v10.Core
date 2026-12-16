// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using A2v10.Infrastructure;
using A2v10.Services;

namespace TestServices;

/* A command under a '$meta' root: written in model.json - the author's, the classic road; not written -
 * synthesized, the layer's. A written name the layer serves is refused when the file is read.
 * A2v10.Metadata/CLAUDE.md, "Two files in one folder".
 */
[TestClass]
public class MetaCommandTests
{
	private sealed class Parts(ModelJson file) : IModelJsonPartProvider
	{
		public Task<ModelJson?> GetModelJsonAsync(IPlatformUrl url)
		{
			file.OnEndInit(url);
			return Task.FromResult<ModelJson?>(file);
		}
	}

	// the layer's names, as A2v10.Metadata answers them (BaseModelBuilder.Serves)
	private sealed class Layer : NullAppRuntimeBuilder, IAppRuntimeBuilder
	{
		public Boolean ServesCommand(String command) =>
			command.Equals("post", StringComparison.OrdinalIgnoreCase) || command.Equals("fill", StringComparison.OrdinalIgnoreCase);
	}

	// a command as a classic file writes it: a type and a procedure, no model of its own
	static ModelJson With(params String[] commands)
	{
		var file = new ModelJson() { Model = IModelBase.MetaModel, Schema = "rec" };
		foreach (var c in commands)
			file.Commands[c] = new ModelJsonCommand() { Type = ModelCommandType.sql, Procedure = $"Act.{c}" };
		return file;
	}

	static readonly PlatformUrl Url = new(UrlKind.Page, "document/act/edit/");

	[TestMethod]
	public async Task A_written_command_runs_its_procedure_on_the_classic_road()
	{
		var reader = new ModelJsonReader(new Parts(With("refill")), new Layer());

		var cmd = await reader.GetCommandAsync(Url, "refill");

		Assert.IsFalse(cmd.HasMetadata);
		Assert.AreEqual("[rec].[Act.refill]", cmd.LoadProcedure());
	}

	[TestMethod]
	public async Task A_command_the_file_does_not_write_goes_to_the_layer()
	{
		var reader = new ModelJsonReader(new Parts(With("refill")), new Layer());

		var cmd = await reader.GetCommandAsync(Url, "post");

		Assert.IsTrue(cmd.HasMetadata);
	}

	[TestMethod]
	[DataRow("post")]
	[DataRow("Fill")]
	public async Task A_written_command_with_a_name_the_layer_serves_is_refused(String name)
	{
		var reader = new ModelJsonReader(new Parts(With("refill", name)), new Layer());

		var ex = await Assert.ThrowsExactlyAsync<ModelJsonException>(() => reader.GetCommandAsync(Url, "refill"));
		Assert.Contains($"command '{name}' is the platform's on a metadata endpoint", ex.Message);
	}

	// a classic root: '$meta' is nowhere, so no name is the layer's
	[TestMethod]
	public async Task A_classic_file_may_name_a_command_post()
	{
		var file = With("post");
		file = new ModelJson() { Model = "Act", Schema = "rec", Commands = file.Commands };
		var reader = new ModelJsonReader(new Parts(file), new Layer());

		var cmd = await reader.GetCommandAsync(Url, "post");

		Assert.IsFalse(cmd.HasMetadata);
	}
}
