// Copyright © 2021-2024 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Options;

using A2v10.Infrastructure;

namespace A2v10.Platform.Web;

class LocaleMapItem
{
	public ConcurrentDictionary<String, String> Map { get; } = new();

	public LocaleMapItem(Action<ConcurrentDictionary<String, String>> action)
	{
		action(Map);
	}
}

internal record LocalePath(String Path, Boolean IsHostFile);

public class WebLocalizerDictionary(IWebHostFilesProvider hostFilesProvider, IAppCodeProvider appCodeProvider, IOptions<AppOptions> appOptions) : ILocalizerDictionary
{
	private readonly ConcurrentDictionary<String, LocaleMapItem> _maps = new();

	FileSystemWatcher? _watcher_system = null;
	List<FileSystemWatcher>? _watchers_app = null;



	private readonly IAppCodeProvider _appCodeProvider = appCodeProvider;
	private readonly IWebHostFilesProvider _hostFilesProvider = hostFilesProvider;
	private readonly Boolean _watch = appOptions.Value.Environment.Watch;

    IEnumerable<String> ReadLines(String path)
	{
		using var stream = _appCodeProvider.FileStreamRO(path);
		if (stream == null)
			yield break;
		using var rdr = new StreamReader(stream);
		while (!rdr.EndOfStream)
		{
			var s = rdr.ReadLine();
			if (s == null) continue;
			yield return s;
		}
	}

	public IDictionary<String, String> GetLocalizerDictionary(String locale)
	{
		var localMap = GetCurrentMap(locale, (map) =>
		{
			foreach (var localePath in GetLocalizerFilePath(locale))
			{
				foreach (var line in
					localePath.IsHostFile ? File.ReadLines(localePath.Path) : ReadLines(localePath.Path))
				{
					if (String.IsNullOrEmpty(line) || line.StartsWith(';'))
						continue;
					Int32 pos = line.IndexOf('=');
					if (pos != -1)
					{
						var key = line[..pos].Trim();
						var val = line[(pos + 1)..].Trim();
						map.AddOrUpdate(key, val, (k, oldVal) => val);
					}
					else
						throw new InvalidDataException($"Invalid dictionary string '{line}'");
				}
			}
		});

		return localMap.Map;
	}

	/* The last write wins (GetLocalizerDictionary), so the order IS the precedence: every file of the
	 * platform first, then every file of the application - an application's key overrides the
	 * platform's whatever its file is named. Within each, the language before the culture ('uk' before
	 * 'uk-UA'): the more specific is read last.
	 */
	IEnumerable<LocalePath> GetLocalizerFilePath(String locale)
	{
		const String LocalizationPath = "_localization";

		var dirPath = _hostFilesProvider.MapHostingPath("localization");
		var appPathes = _appCodeProvider.EnumerateWatchedDirs(LocalizationPath, "*.txt");

		if (!Directory.Exists(dirPath)) // FILE SYSTEM
			dirPath = null;

		if (dirPath == null && !appPathes.Any())
			yield break;

		CreateWatchers(dirPath, appPathes);

		// 'uk-UA' is read as 'uk', then as itself
		String[] names = locale.Length > 2 ? [locale[..2], locale] : [locale];

		if (dirPath != null)
			foreach (var name in names)
				foreach (var s in Directory.EnumerateFiles(dirPath, $"*.{name}.txt"))
					yield return new LocalePath(s, true);

		foreach (var name in names)
			foreach (var s in _appCodeProvider.EnumerateAllFiles(LocalizationPath, $"*.{name}.txt").OrderBy(f => f))
				yield return new LocalePath(s, false);
	}

	LocaleMapItem GetCurrentMap(String locale, Action<ConcurrentDictionary<String, String>> action)
	{
		return _maps.GetOrAdd(locale, (key) => new LocaleMapItem(action));
	}

	void CreateWatchers(String? dirPath, IEnumerable<String> appPathes)
	{
		if (!_watch)
			return;
		if (!String.IsNullOrEmpty(dirPath))
		{
			// FileName can be in 8.3 format!
			_watcher_system = new FileSystemWatcher(dirPath, "*.*")
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes
			};
			_watcher_system.Changed += Watcher_Changed;
			_watcher_system.Created += Watcher_Changed;
			_watcher_system.Deleted += Watcher_Changed;
			_watcher_system.EnableRaisingEvents = true;
		}

		foreach (var appPath in appPathes)
		{
			// FileName can be in 8.3 format!
			var watcher = new FileSystemWatcher(appPath, "*.*")
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes
			};
			watcher.Changed += Watcher_Changed;
			watcher.Created += Watcher_Changed;
			watcher.Deleted += Watcher_Changed;
			watcher.EnableRaisingEvents = true;
			_watchers_app ??= [];
            _watchers_app.Add(watcher);
        }
	}

	private void Watcher_Changed(Object sender, FileSystemEventArgs e)
	{
		_maps.Clear();
	}
}
