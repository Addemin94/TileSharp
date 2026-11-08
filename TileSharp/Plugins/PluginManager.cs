using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using TileSharp.Core.Plugins;

namespace TileSharp.Plugins;

public enum PluginSource { BuiltIn, User, Project }

/// <summary>A plugin the editor knows about, loaded or not.</summary>
public sealed class PluginInfo
{
	public required string Id { get; init; }
	public required string Name { get; init; }
	public string Version { get; init; } = "";
	public string Author { get; init; } = "";
	public string Description { get; init; } = "";
	public PluginSource Source { get; init; }
	/// <summary>Folder holding plugin.json (null for the built-ins).</summary>
	public string? Folder { get; init; }
	public bool Loaded { get; internal set; }
	public bool Disabled { get; internal set; }
	public string? Error { get; internal set; }

	public string SourceText => Source switch
	{
		PluginSource.BuiltIn => "built in",
		PluginSource.User => "installed",
		_ => "from this project",
	};

	public string State => Error != null ? $"failed: {Error}" : Disabled ? "disabled (restart to apply changes)" : Loaded ? "loaded" : "not loaded";
}

/// <summary>
/// Finds and loads plugins (desktop only). A plugin is a folder with a plugin.json manifest:
/// <code>
/// { "id": "acme.godot", "name": "Godot export", "version": "1.0.0", "author": "...",
///   "description": "...", "assembly": "Acme.Godot.dll", "api": 1 }
/// </code>
/// next to its assembly, which contains one or more public <see cref="IPlugin"/> classes.
/// Plugins come from the user's plugins folder (and TILESHARP_PLUGINS) at startup, and from a
/// project's plugins/ folder when the project is opened and trusted.
/// Each plugin gets its own load context; TileSharp, Avalonia and other editor assemblies are shared.
/// </summary>
public static class PluginManager
{
	static readonly List<PluginInfo> _plugins =
	[
		new() { Id = Registry.BuiltIn, Name = "TileSharp", Description = "Built-in layer types, tools, exporters and templates.", Source = PluginSource.BuiltIn, Loaded = true },
	];

	public static IReadOnlyList<PluginInfo> Plugins => _plugins;

	/// <summary>Raised when the plugin list changed.</summary>
	public static event Action? Changed;

	public static bool CanLoadPlugins => !OperatingSystem.IsBrowser();

	/// <summary>%APPDATA%/TileSharp (or ~/.config/TileSharp); TILESHARP_CONFIG overrides it.</summary>
	public static string? ConfigFolder
	{
		get
		{
			if (OperatingSystem.IsBrowser())
				return null;
			if (Environment.GetEnvironmentVariable("TILESHARP_CONFIG") is { Length: > 0 } custom)
				return custom;
			var dir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
			return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "TileSharp");
		}
	}

	/// <summary>Where users drop plugin folders.</summary>
	public static string? UserPluginFolder => ConfigFolder is { } c ? Path.Combine(c, "plugins") : null;

	/// <summary>Loads the user's plugins (and any listed in TILESHARP_PLUGINS). Call once at startup.</summary>
	public static void LoadUserPlugins()
	{
		if (!CanLoadPlugins)
			return;
		if (UserPluginFolder is { } folder)
		{
			Directory.CreateDirectory(folder);
			LoadFolder(folder, PluginSource.User);
		}
		foreach (var extra in (Environment.GetEnvironmentVariable("TILESHARP_PLUGINS") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
			LoadFolder(extra, PluginSource.User);
	}

	/// <summary>Loads every plugin in a folder (the folder itself, or each sub-folder with a plugin.json).</summary>
	public static List<PluginInfo> LoadFolder(string folder, PluginSource source)
	{
		var loaded = new List<PluginInfo>();
		if (!Directory.Exists(folder))
			return loaded;
		if (File.Exists(Path.Combine(folder, "plugin.json")))
			loaded.Add(LoadPlugin(folder, source));
		else
			foreach (var dir in Directory.GetDirectories(folder).OrderBy(d => d))
				if (File.Exists(Path.Combine(dir, "plugin.json")))
					loaded.Add(LoadPlugin(dir, source));
		return loaded;
	}

	/// <summary>Does a folder contain plugins (used to ask before loading a project's plugins)?</summary>
	public static bool HasPlugins(string folder) =>
		Directory.Exists(folder) && (File.Exists(Path.Combine(folder, "plugin.json"))
		                             || Directory.GetDirectories(folder).Any(d => File.Exists(Path.Combine(d, "plugin.json"))));

	[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Plugins are only loaded on desktop, which isn't trimmed.")]
	[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Plugins are only loaded on desktop, which isn't trimmed.")]
	public static PluginInfo LoadPlugin(string folder, PluginSource source)
	{
		PluginInfo info;
		string? assemblyName = null;
		int api = PluginApi.Version;
		try
		{
			using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "plugin.json")));
			var r = doc.RootElement;
			string Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
			info = new PluginInfo
			{
				Id = Str("id") is { Length: > 0 } id ? id : Path.GetFileName(folder),
				Name = Str("name") is { Length: > 0 } n ? n : Path.GetFileName(folder),
				Version = Str("version"),
				Author = Str("author"),
				Description = Str("description"),
				Source = source,
				Folder = folder,
			};
			assemblyName = Str("assembly");
			if (r.TryGetProperty("api", out var a) && a.ValueKind == JsonValueKind.Number)
				api = a.GetInt32();
		}
		catch (Exception ex)
		{
			info = new PluginInfo { Id = Path.GetFileName(folder), Name = Path.GetFileName(folder), Source = source, Folder = folder, Error = $"bad plugin.json: {ex.Message}" };
			return Add(info);
		}

		// the same plugin twice (e.g. installed and in the project): keep the first
		if (_plugins.FirstOrDefault(p => p.Id == info.Id && p.Loaded) is { } existing)
			return existing;
		_plugins.RemoveAll(p => p.Id == info.Id);
		Add(info);

		if (AppSettings.Load().DisabledPlugins.Contains(info.Id))
		{
			info.Disabled = true;
			Changed?.Invoke();
			return info;
		}
		if (api != PluginApi.Version)
		{
			info.Error = $"needs plugin API {api}, this TileSharp has {PluginApi.Version}";
			return info;
		}
		try
		{
			var dll = Path.Combine(folder, string.IsNullOrEmpty(assemblyName) ? info.Id + ".dll" : assemblyName);
			var context = new PluginLoadContext(dll);
			var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(dll));
			var types = assembly.GetTypes().Where(t => typeof(IPlugin).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }).ToList();
			if (types.Count == 0)
				throw new InvalidOperationException($"{Path.GetFileName(dll)} has no public IPlugin class");
			var registry = new PluginRegistry(info.Id);
			foreach (var type in types)
				((IPlugin)Activator.CreateInstance(type)!).Register(registry);
			info.Loaded = true;
		}
		catch (Exception ex)
		{
			// leave nothing half-registered behind
			Registry.RemoveOwner(info.Id);
			EditorRegistry.RemoveOwner(info.Id);
			info.Error = (ex as ReflectionTypeLoadException)?.LoaderExceptions.FirstOrDefault()?.Message ?? ex.Message;
		}
		Changed?.Invoke();
		return info;
	}

	/// <summary>Removes the registrations of a project's plugins (when another project opens).</summary>
	public static void UnloadProjectPlugins()
	{
		foreach (var p in _plugins.Where(p => p.Source == PluginSource.Project).ToList())
		{
			Registry.RemoveOwner(p.Id);
			EditorRegistry.RemoveOwner(p.Id);
			_plugins.Remove(p);
		}
		Changed?.Invoke();
	}

	/// <summary>Enables or disables a plugin for the next start.</summary>
	public static void SetEnabled(PluginInfo plugin, bool enabled)
	{
		var settings = AppSettings.Load();
		if (enabled)
			settings.DisabledPlugins.Remove(plugin.Id);
		else if (!settings.DisabledPlugins.Contains(plugin.Id))
			settings.DisabledPlugins.Add(plugin.Id);
		settings.Save();
		plugin.Disabled = !enabled;
		Changed?.Invoke();
	}

	static PluginInfo Add(PluginInfo info)
	{
		_plugins.Add(info);
		Changed?.Invoke();
		return info;
	}

	/// <summary>Plugin assemblies get their own context; anything the editor already loaded is shared, so types match.</summary>
	sealed class PluginLoadContext(string mainAssembly) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(mainAssembly))
	{
		readonly AssemblyDependencyResolver _resolver = new(Path.GetFullPath(mainAssembly));

		protected override Assembly? Load(AssemblyName name)
		{
			if (Default.Assemblies.Any(a => a.GetName().Name == name.Name))
				return null;
			return _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
		}

		protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
			_resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
	}
}

/// <summary>Editor-wide settings (desktop): disabled plugins and projects whose plugins are trusted.</summary>
public sealed class AppSettings
{
	public List<string> DisabledPlugins { get; } = new();
	public List<string> TrustedProjects { get; } = new();
	/// <summary>Widths of resizable panels, by name.</summary>
	public Dictionary<string, double> PanelSizes { get; } = new();

	static string? FilePath => PluginManager.ConfigFolder is { } c ? Path.Combine(c, "settings.json") : null;

	public static AppSettings Load()
	{
		var s = new AppSettings();
		try
		{
			if (FilePath is { } p && File.Exists(p))
			{
				using var doc = JsonDocument.Parse(File.ReadAllBytes(p));
				if (doc.RootElement.TryGetProperty("disabledPlugins", out var d))
					s.DisabledPlugins.AddRange(d.EnumerateArray().Select(e => e.GetString()).OfType<string>());
				if (doc.RootElement.TryGetProperty("trustedProjects", out var t))
					s.TrustedProjects.AddRange(t.EnumerateArray().Select(e => e.GetString()).OfType<string>());
				if (doc.RootElement.TryGetProperty("panelSizes", out var sizes) && sizes.ValueKind == JsonValueKind.Object)
					foreach (var size in sizes.EnumerateObject())
						if (size.Value.ValueKind == JsonValueKind.Number)
							s.PanelSizes[size.Name] = size.Value.GetDouble();
			}
		}
		catch (Exception)
		{
			// broken settings: start fresh
		}
		return s;
	}

	public void Save()
	{
		if (FilePath is not { } p)
			return;
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(p)!);
			using var ms = new MemoryStream();
			using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
			{
				w.WriteStartObject();
				w.WriteStartArray("disabledPlugins");
				foreach (var d in DisabledPlugins)
					w.WriteStringValue(d);
				w.WriteEndArray();
				w.WriteStartArray("trustedProjects");
				foreach (var t in TrustedProjects)
					w.WriteStringValue(t);
				w.WriteEndArray();
				w.WriteStartObject("panelSizes");
				foreach (var (key, width) in PanelSizes.OrderBy(kv => kv.Key))
					w.WriteNumber(key, Math.Round(width));
				w.WriteEndObject();
				w.WriteEndObject();
			}
			File.WriteAllBytes(p, ms.ToArray());
		}
		catch (Exception)
		{
		}
	}
}
