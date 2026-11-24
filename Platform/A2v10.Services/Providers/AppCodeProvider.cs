// Copyright © 2015-2026 Oleksandr Kukhtin. All rights reserved.

using System.IO;
using System.Reflection;

using Microsoft.Extensions.Options;

using A2v10.Module.Infrastructure;

namespace A2v10.Services;

public class AppCodeProvider : IAppCodeProvider
{
	private readonly IServiceProvider _serviceProvider;
    private readonly Dictionary<String, IAppCodeProviderImpl> _providers = new(StringComparer.InvariantCultureIgnoreCase);
	private readonly String _appId;

	private const String DEFAULT_PROVIDER = "_";
	public AppCodeProvider(IServiceProvider serviceProvider, IOptions<AppOptions> appOptions)
	{
		_serviceProvider = serviceProvider;
		var opts = appOptions.Value ?? throw new ArgumentNullException(nameof(appOptions));
		if (opts.Modules == null || opts.Modules.Count == 0)
			_providers.Add(DEFAULT_PROVIDER, CreateProvider(opts.Path));
		else
		{
			foreach (var (k, v) in opts.Modules)
			{
				var key = k.ToLowerInvariant();
				if (v.Default)
					key = DEFAULT_PROVIDER;
                _providers.Add(key, CreateProvider(v.RealPath ?? throw new InvalidOperationException("Path is null")));
			}
		}
		_appId = opts.AppId;
	}

    IAppCodeProviderImpl CreateProvider(String path)
	{
		if (path == ModuleInfo.NoFilesPath)
			return new InternalNullCodeProvider();
		else if (ClrHelpers.IsClrPath(path))
			return new InternalAppCodeProviderClr(CreateContainer(path));
		else
			return new InternalAppCodeProviderFile(path);
	}

	IAppContainer CreateContainer(String path)
	{
		var assembly = ClrHelpers.ParseClrType(path);
		var container = Activator.CreateInstance(assembly.assembly, assembly.type, false, BindingFlags.Default, null, 
				[], null, null)?.Unwrap();
		if (container is IAppContainer appContainer)
			return appContainer;
		else
			throw new ArgumentException("Invalid application container");

	}
	IAppCodeProviderImpl GetProvider(String path)
	{
		if (!path.StartsWith('$'))
			return _providers[DEFAULT_PROVIDER];
		var fx = path.IndexOf('/');
		if (fx == -1)
            throw new InvalidOperationException($"Invalid path '{path}'");
        var key = path[1..fx];
		if (_providers.TryGetValue(key, out var proivder))
			return proivder;
		throw new InvalidOperationException($"Module '{key}' not found");
	}

	public String MakePath(String path, String fileName)
	{
		if (fileName.StartsWith("/$main/"))
		{
			fileName = fileName[7..];
			path = String.Empty;
		}
		var relative = Path.GetRelativePath(".", Path.Combine(path, fileName)).NormalizeSlash();
		if (path.StartsWith('$') && !relative.StartsWith('$'))
		{
			int fpos = relative.IndexOf('/');
			relative = relative[(fpos + 1)..];
		}
		return relative;
	}

	public Boolean IsFileExists(String path)
	{
		return GetProvider(path).IsFileExists(path);
	}

	public Stream? FileStreamRO(String path, Boolean primaryOnly = false)
	{
		if (primaryOnly)
			return GetProvider(DEFAULT_PROVIDER).FileStreamRO(path);
		return GetProvider(path).FileStreamRO(path);
	}

	public IEnumerable<Stream> EnumerateFileStreamsRO(String path)
	{
		foreach (var p in _providers)
        {
            var stream = p.Value.FileStreamRO(path);
            if (stream != null)
                yield return stream;
        }
    }

    public Stream FileStreamResource(String path, Boolean primaryOnly = false)
    {
        if (primaryOnly)
            return GetProvider(DEFAULT_PROVIDER).FileStreamResource(path);
        return GetProvider(path).FileStreamResource(path);
    }

    public IEnumerable<String> EnumerateAllFilesRecursive(String path, String searchPattern)
    {
        foreach (var (k, v) in _providers)
        {
            foreach (var file in v.EnumerateFilesRecursive(path, searchPattern))
            {
                if (k != DEFAULT_PROVIDER)
                    yield return $"${k}/{file}";
                else
                    yield return file;
            }
        }
    }

    public IEnumerable<String> EnumerateAllFiles(String path, String searchPattern)
	{
		foreach (var (k, v) in _providers)
		{
			foreach (var file in v.EnumerateFiles(path, searchPattern))
			{
				if (k != DEFAULT_PROVIDER)
					yield return $"${k}/{file}";
				else
					yield return file;
			}
		}
	}
	public IEnumerable<String> EnumerateWatchedDirs(String path, String searchPattern)
	{
		foreach (var (_, v) in _providers)
		{
			if (!v.IsFileSystem)
				continue;
			var files = v.EnumerateFiles(path, searchPattern);
			var en = files.GetEnumerator();
			if (en.MoveNext())
			{
				var f = v.NormalizePath(en.Current);
				yield return Path.GetDirectoryName(f) ?? String.Empty;
			}
		}
	}

	public Boolean HasLicensedModules => _providers.Values.Any(p => p.IsLicensed);

	public IEnumerable<Guid> LicensedModules => _providers.Values.Where(p => p.IsLicensed)
		.Select(p => p.ModuleId ?? throw new InvalidOperationException("ModuleId is null"));

	public String AppId => _appId;

	public String? ModuleVersion => _providers[DEFAULT_PROVIDER].ModuleVersion;

    public String GetMainModuleFullPath(String path, String fileName)
    {
		var pathToGet = MakePath(path, fileName);
		var provider = GetProvider(path);
		if (!provider.IsFileSystem)
			return String.Empty;
		return provider.NormalizePath(pathToGet);
    }
}


