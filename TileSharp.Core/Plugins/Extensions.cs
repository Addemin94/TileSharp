using System.Text.Json;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Plugins;

// =====================================================================================================
// Settings: a small, UI-agnostic way for plugins to describe editable values. The editor turns them
// into fields (inspector sections, tool options, exporter options) and routes changes through undo
// where that makes sense.
// =====================================================================================================

public enum SettingKind
{
	Text,
	Int,
	Float,
	Bool,
	/// <summary>"#rrggbb" or "#rrggbbaa".</summary>
	Color,
	/// <summary>One of <see cref="Setting.Choices"/>.</summary>
	Choice,
	/// <summary>A project-relative image path (the editor offers an image picker).</summary>
	Image,
	/// <summary>Read-only text.</summary>
	Label,
	/// <summary>A button; <see cref="Setting.Set"/> is called with null when it is clicked.</summary>
	Button,
}

/// <summary>An editable value a plugin exposes. Values are passed as their natural type (string, int, double, bool).</summary>
public sealed record Setting(string Label, SettingKind Kind, Func<object?> Get, Action<object?> Set)
{
	public IReadOnlyList<string>? Choices { get; init; }
	public string? Tooltip { get; init; }
	public double Min { get; init; }
	public double Max { get; init; } = 100;
	/// <summary>A 16x16 icon (path data or a built-in icon name) for buttons. A Bool with an icon shows as a toggle button.</summary>
	public string? Icon { get; init; }
	/// <summary>Changing it changes which other options there are (the editor asks for them again).</summary>
	public bool Refreshes { get; init; }

	public static Setting Text(string text) => new("", SettingKind.Label, () => text, _ => { });
	public static Setting Button(string label, Action click, string? icon = null, string? tooltip = null) =>
		new(label, SettingKind.Button, () => null, _ => click()) { Icon = icon, Tooltip = tooltip };
	/// <summary>An on/off toggle button with an icon.</summary>
	public static Setting Toggle(string icon, string tooltip, Func<bool> get, Action<bool> set, bool refreshes = false) =>
		new("", SettingKind.Bool, () => get(), v => set(v is true)) { Icon = icon, Tooltip = tooltip, Refreshes = refreshes };
	/// <summary>A whole-number slider.</summary>
	public static Setting Slider(string label, int min, int max, Func<int> get, Action<int> set, string? tooltip = null) =>
		new(label, SettingKind.Int, () => get(), v => set(Convert.ToInt32(v))) { Min = min, Max = max, Tooltip = tooltip };
}

// =====================================================================================================
// Layer types
// =====================================================================================================

/// <summary>What a layer type needs to render a part of the map.</summary>
public sealed class LayerRenderContext
{
	public required MapDocument Map { get; init; }
	public required Project Project { get; init; }
	public required IMapAssets Assets { get; init; }
	/// <summary>Draw into this image; its top-left is world pixel (<see cref="WorldX"/>, <see cref="WorldY"/>).</summary>
	public required Image32 Target { get; init; }
	public required int WorldX { get; init; }
	public required int WorldY { get; init; }
	public required RenderOptions Options { get; init; }
	internal MapRenderer Renderer { get; init; } = null!;

	/// <summary>Report an animation you drew (any object identifying it, and the frame shown) so the editor knows when to redraw.</summary>
	public void Animated(object key, int frame) => Options.Animated?.Invoke(key, frame);
}

/// <summary>
/// What a layer type sees while drawing the overview: one pixel per cell, for maps seen from far away
/// (the editor zoomed out on a big map, previews). Cell (<see cref="CellX"/>, <see cref="CellY"/>) is the
/// target's top-left pixel; <see cref="Plot"/> wraps, clips and applies the layer's opacity.
/// </summary>
public sealed class OverviewContext
{
	public required MapDocument Map { get; init; }
	public required Project Project { get; init; }
	public required IMapAssets Assets { get; init; }
	public required Image32 Target { get; init; }
	public required int CellX { get; init; }
	public required int CellY { get; init; }
	public float Opacity { get; init; } = 1;
	/// <summary>The layer's tint (with its groups'), applied by <see cref="Plot"/>.</summary>
	public Rgba? Tint { get; init; }
	internal MapRenderer Renderer { get; init; } = null!;

	/// <summary>The cells to draw (inclusive), in map cell coordinates.</summary>
	public (int x0, int y0, int x1, int y1) Cells => (CellX, CellY, CellX + Target.Width - 1, CellY + Target.Height - 1);

	/// <summary>Blends a colour over a cell given in map coordinates (any copy on wrapping axes).</summary>
	public void Plot(int cx, int cy, Rgba c)
	{
		var map = Map;
		if (map.WrapX)
			cx = CellX + Image32.Mod(cx - CellX, map.Width);
		if (map.WrapY)
			cy = CellY + Image32.Mod(cy - CellY, map.Height);
		int x = cx - CellX, y = cy - CellY;
		if (x < 0 || y < 0 || x >= Target.Width || y >= Target.Height)
			return;
		if (Tint is { } t)
			c = new Rgba((byte)(c.R * t.R / 255), (byte)(c.G * t.G / 255), (byte)(c.B * t.B / 255), (byte)(c.A * t.A / 255));
		byte a = (byte)(c.A * Opacity);
		if (a > 0)
			Target.BlendAt((y * Target.Width + x) * 4, c.R, c.G, c.B, a);
	}

	/// <summary>The average colour of part of an image (cached), alpha being the share of it that's covered.</summary>
	public Rgba Average(string imagePath, int x, int y, int w, int h) => Renderer.Average(imagePath, x, y, w, h);
}

/// <summary>What a layer type sees while writing the generic JSON export.</summary>
public sealed class LayerExportContext
{
	public required MapDocument Map { get; init; }
	public required Project Project { get; init; }
	public required IMapAssets Assets { get; init; }
	internal Exporter.GidTable Gids { get; init; } = null!;
}

/// <summary>
/// A kind of layer: how it is created, saved, rendered and exported, and how it follows map resizes
/// and wrap changes. The four built-in layer types are implemented this way too.
/// Register with <c>registry.AddLayerType(...)</c>. Layers in a map file are matched by <see cref="Id"/>;
/// when no layer type is installed for an id, the layer is kept as an <see cref="UnknownLayer"/> and
/// written back unchanged.
/// </summary>
public abstract class LayerType
{
	/// <summary>Stable id stored in map files ("terrain", "tiles", "mygame.collision"...). Prefix plugin ids to avoid clashes.</summary>
	public abstract string Id { get; }
	public abstract string DisplayName { get; }
	/// <summary>16x16 line icon: SVG-style path data, or a built-in icon name such as "I.Tiles".</summary>
	public virtual string Icon => "I.Layers";
	/// <summary>The .NET type of layers this type creates.</summary>
	public abstract Type LayerClass { get; }
	/// <summary>Shown in the Add Layer menu.</summary>
	public virtual bool CanCreate => true;

	/// <summary>A new, empty layer for this map; null with an explanation in <paramref name="error"/> when it can't be made now.</summary>
	public abstract Layer? Create(MapDocument map, Project project, out string? error);

	/// <summary>Writes the type-specific fields (the common ones: type, name, visible... are already written).</summary>
	public abstract void Write(Utf8JsonWriter w, Layer layer);

	/// <summary>Reads a layer written by <see cref="Write"/> (common fields are applied afterwards).</summary>
	public abstract Layer Read(JsonElement e, MapDocument map);

	/// <summary>
	/// The layer type moves its pictures by the layer's offset itself (<see cref="Layer.TotalOffset"/>); otherwise the
	/// renderer draws the whole layer that far off its place.
	/// </summary>
	public virtual bool DrawsOffset => false;

	/// <summary>Draws the layer into a part of the map (see <see cref="LayerRenderContext"/>).</summary>
	public virtual void Render(Layer layer, LayerRenderContext ctx)
	{
	}

	/// <summary>Writes the type-specific fields of the layer into the generic JSON export.</summary>
	public virtual void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
	}

	/// <summary>A deep copy (default: a save/load round trip).</summary>
	public virtual Layer Clone(Layer layer, MapDocument map)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms))
		{
			w.WriteStartObject();
			Write(w, layer);
			w.WriteEndObject();
		}
		using var doc = JsonDocument.Parse(ms.ToArray());
		var copy = Read(doc.RootElement, map);
		copy.Name = layer.Name;
		copy.Visible = layer.Visible;
		copy.Locked = layer.Locked;
		copy.Opacity = layer.Opacity;
		copy.Properties = layer.Properties.Clone();
		copy.Parent = layer.Parent;
		copy.OffsetX = layer.OffsetX;
		copy.OffsetY = layer.OffsetY;
		copy.ParallaxX = layer.ParallaxX;
		copy.ParallaxY = layer.ParallaxY;
		copy.Tint = layer.Tint;
		return copy;
	}

	/// <summary>Called before the map's wrap flags change (the old flags still apply), so grid data can be resampled.</summary>
	public virtual void BeforeWrapChange(Layer layer, MapDocument map, bool wrapX, bool wrapY)
	{
	}

	/// <summary>Called after the map was resized; content moves by (offsetX, offsetY) cells.</summary>
	public virtual void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
	}

	/// <summary>Snapshot of whatever resizes and wrap changes alter, for undo (null: nothing to restore).</summary>
	public virtual object? SaveState(Layer layer) => null;

	public virtual void RestoreState(Layer layer, object state)
	{
	}

	/// <summary>Images the layer uses (loaded before rendering and exporting).</summary>
	public virtual IEnumerable<string> AssetPaths(Layer layer, Project project) => [];

	/// <summary>
	/// Draws the layer at one pixel per cell, for the zoomed-out view of big maps and for previews. Use
	/// <see cref="OverviewContext.Plot"/> and the cached <see cref="OverviewContext.Average"/> colours. Optional:
	/// layers that don't draw an overview just don't show when zoomed far out.
	/// </summary>
	public virtual void RenderOverview(Layer layer, OverviewContext ctx)
	{
	}

	/// <summary>Extra settings shown in the layer's Properties section (changes are undoable).</summary>
	public virtual IEnumerable<Setting> Settings(Layer layer, Project project) => [];

	/// <summary>Label under the layer's name in the Layers window.</summary>
	public virtual string Describe(Layer layer, Project project) => DisplayName;
}

/// <summary>A layer of a type no installed plugin provides. Kept verbatim so saving doesn't lose it.</summary>
public sealed class UnknownLayer(string typeName, string rawJson) : Layer
{
	public override string TypeName => typeName;
	public string RawJson => rawJson;
}

// =====================================================================================================
// Exporters, importers, templates
// =====================================================================================================

/// <summary>What an exporter gets: the map, project, images, the export step and its resolved path.</summary>
public sealed class ExportContext
{
	public required MapDocument Map { get; init; }
	public required Project Project { get; init; }
	public required IMapAssets Assets { get; init; }
	public required ExportStep Step { get; init; }
	/// <summary>The step's path with {map} and {name} filled in (project-relative).</summary>
	public required string Path { get; init; }
	public required MapRenderer Renderer { get; init; }
	internal Func<bool, Image32> RenderCached { get; init; } = null!;

	/// <summary>The whole map rendered (frame 0 of animations), cached across steps.</summary>
	public Image32 RenderMap(bool includeObjects) => RenderCached(includeObjects);

	/// <summary>A plugin option of the step (see <see cref="IExporter.Options"/>), or its default.</summary>
	public string Option(string key, string fallback = "") => Step.Options.TryGetValue(key, out var v) ? v : fallback;
}

/// <summary>An option shown for an export step that uses a plugin exporter (stored as text in the step).</summary>
public sealed record ExporterOption(string Key, string Label, SettingKind Kind, string Default)
{
	public IReadOnlyList<string>? Choices { get; init; }
}

/// <summary>An output kind for export profiles ("image", "json", "godot-scene"...).</summary>
public interface IExporter
{
	/// <summary>Stable id stored in export profiles.</summary>
	string Id { get; }
	string DisplayName { get; }
	string Description { get; }
	/// <summary>Suggested path for a new step, e.g. "export/{map}.png".</summary>
	string DefaultPath { get; }
	IEnumerable<ExporterOption> Options => [];
	IEnumerable<ExportFile> Export(ExportContext ctx);
}

/// <summary>What an importer can do besides returning a map: add files and project settings.</summary>
public sealed class ImportContext
{
	public required Project Project { get; init; }
	/// <summary>Where maps are stored in the project.</summary>
	public required string MapsFolder { get; init; }
	public List<ExportFile> Files { get; } = new();

	/// <summary>Writes a file into the project along with the imported map (e.g. a tileset image).</summary>
	public void AddFile(string path, byte[] data) => Files.Add(new ExportFile(path, data));

	/// <summary>
	/// Reads a file next to the imported one (a path relative to it, as the file refers to it): external tilesets,
	/// images. Null when files can't be reached (the browser) or it isn't there.
	/// </summary>
	public Func<string, byte[]?>? ReadFile { get; init; }

	/// <summary>Things the import left out or changed, for the status bar.</summary>
	public List<string> Warnings { get; } = new();
}

/// <summary>Turns another format into a TileSharp map (File › Import Map…).</summary>
public interface IMapImporter
{
	string Id { get; }
	string DisplayName { get; }
	/// <summary>File extensions without dots, e.g. ["tmj", "json"].</summary>
	IReadOnlyList<string> Extensions { get; }
	MapDocument Import(byte[] data, string fileName, ImportContext ctx);
}

/// <summary>A starting point offered by New Project.</summary>
public interface IProjectTemplate
{
	string Id { get; }
	string DisplayName { get; }
	string Description { get; }
	/// <summary>16x16 line icon: path data or a built-in icon name.</summary>
	string Icon => "I.File";
	/// <summary>Sort order in the New Project dialog (built-ins use 0 and 10).</summary>
	int Order => 100;
	/// <summary>The project and every file to write (including tilesharp.project), with project-relative paths.</summary>
	(Project project, List<ExportFile> files) Create(string projectName);
}

// =====================================================================================================
// Registry
// =====================================================================================================

/// <summary>
/// Everything the core knows how to do that plugins can add to: layer types, exporters, importers and
/// project templates. The built-ins are registered here too, under the owner "builtin".
/// </summary>
public static class Registry
{
	public const string BuiltIn = "builtin";

	sealed record Entry<T>(string Owner, T Item);

	static readonly List<Entry<LayerType>> _layerTypes = new();
	static readonly List<Entry<IExporter>> _exporters = new();
	static readonly List<Entry<IMapImporter>> _importers = new();
	static readonly List<Entry<IProjectTemplate>> _templates = new();
	static readonly object Gate = new();

	static Registry()
	{
		BuiltIns.Register();
	}

	public static IReadOnlyList<LayerType> LayerTypes => Snapshot(_layerTypes);
	public static IReadOnlyList<IExporter> Exporters => Snapshot(_exporters);
	public static IReadOnlyList<IMapImporter> Importers => Snapshot(_importers);
	public static IReadOnlyList<IProjectTemplate> Templates => Snapshot(_templates).OrderBy(t => t.Order).ToList();

	/// <summary>Raised after plugins added or removed something.</summary>
	public static event Action? Changed;

	static IReadOnlyList<T> Snapshot<T>(List<Entry<T>> list)
	{
		lock (Gate)
			return list.Select(e => e.Item).ToList();
	}

	public static LayerType? LayerType(string id)
	{
		lock (Gate)
			return _layerTypes.FirstOrDefault(e => e.Item.Id == id)?.Item;
	}

	/// <summary>The layer type of a layer (unknown layers get a type that keeps them verbatim).</summary>
	public static LayerType For(Layer layer) => layer is UnknownLayer ? UnknownLayerType.Instance : LayerType(layer.TypeName) ?? UnknownLayerType.Instance;

	public static IExporter? Exporter(string id)
	{
		lock (Gate)
			return _exporters.FirstOrDefault(e => e.Item.Id == id)?.Item;
	}

	public static IProjectTemplate? Template(string id)
	{
		lock (Gate)
			return _templates.FirstOrDefault(e => e.Item.Id == id)?.Item;
	}

	public static void AddLayerType(string owner, LayerType type) => Add(_layerTypes, owner, type, type.Id, t => t.Id);
	public static void AddExporter(string owner, IExporter exporter) => Add(_exporters, owner, exporter, exporter.Id, e => e.Id);
	public static void AddImporter(string owner, IMapImporter importer) => Add(_importers, owner, importer, importer.Id, i => i.Id);
	public static void AddTemplate(string owner, IProjectTemplate template) => Add(_templates, owner, template, template.Id, t => t.Id);

	static void Add<T>(List<Entry<T>> list, string owner, T item, string id, Func<T, string> idOf)
	{
		lock (Gate)
		{
			if (list.Any(e => idOf(e.Item) == id))
				throw new InvalidOperationException($"Something with the id '{id}' is already registered");
			list.Add(new Entry<T>(owner, item));
		}
		Changed?.Invoke();
	}

	/// <summary>Removes everything a plugin registered.</summary>
	public static void RemoveOwner(string owner)
	{
		lock (Gate)
		{
			_layerTypes.RemoveAll(e => e.Owner == owner);
			_exporters.RemoveAll(e => e.Owner == owner);
			_importers.RemoveAll(e => e.Owner == owner);
			_templates.RemoveAll(e => e.Owner == owner);
		}
		Changed?.Invoke();
	}
}

/// <summary>Keeps layers whose plugin isn't installed: written back exactly as read, never drawn.</summary>
internal sealed class UnknownLayerType : LayerType
{
	public static readonly UnknownLayerType Instance = new();
	public override string Id => "";
	public override string DisplayName => "Unknown layer";
	public override string Icon => "I.File";
	public override Type LayerClass => typeof(UnknownLayer);
	public override bool CanCreate => false;
	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = "Unknown layers can't be created";
		return null;
	}
	public override void Write(Utf8JsonWriter w, Layer layer) => throw new NotSupportedException("Written verbatim by MapFile");
	public override Layer Read(JsonElement e, MapDocument map) => new UnknownLayer(e.GetProperty("type").GetString() ?? "", e.GetRawText());
	public override Layer Clone(Layer layer, MapDocument map) => new UnknownLayer(layer.TypeName, ((UnknownLayer)layer).RawJson) { Name = layer.Name };
	public override string Describe(Layer layer, Project project) => $"needs a plugin for '{layer.TypeName}'";
}
