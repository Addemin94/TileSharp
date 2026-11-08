using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;

namespace TileSharp.Plugins;

/// <summary>Version of the plugin API. A plugin's manifest must ask for the same major version.</summary>
public static class PluginApi
{
	public const int Version = 1;
}

/// <summary>
/// A TileSharp plugin. The editor creates one instance per plugin assembly (public, parameterless
/// constructor) and calls <see cref="Register"/> once, at startup or when a project with plugins opens.
/// </summary>
public interface IPlugin
{
	void Register(PluginRegistry registry);
}

/// <summary>Everything a plugin can add to the editor. Registrations are tagged with the plugin's id.</summary>
public sealed class PluginRegistry(string owner)
{
	public string PluginId => owner;

	// core: work without the editor UI (exports, the command line, tests)
	public void AddLayerType(LayerType type) => Registry.AddLayerType(owner, type);
	public void AddExporter(IExporter exporter) => Registry.AddExporter(owner, exporter);
	public void AddImporter(IMapImporter importer) => Registry.AddImporter(owner, importer);
	public void AddTemplate(IProjectTemplate template) => Registry.AddTemplate(owner, template);

	// editor
	public void AddTool(MapTool tool) => EditorRegistry.AddTool(owner, tool);
	public void AddToolGroup(ToolGroup group) => EditorRegistry.AddToolGroup(owner, group);
	public void AddCommand(PluginCommand command) => EditorRegistry.AddCommand(owner, command);
	public void AddToolWindow(ToolWindow window) => EditorRegistry.AddToolWindow(owner, window);
}

// =====================================================================================================
// Contexts
// =====================================================================================================

/// <summary>The editor as plugins see it: the project, the open map, the palette, undo and messages.</summary>
public class EditorContext(MainViewModel main)
{
	public MainViewModel Main => main;
	public ProjectSession? Session => main.Session;
	public Project? Project => main.Session?.Project;
	public MapTabViewModel? Tab => main.ActiveTab;
	public MapEditor? Editor => main.ActiveTab?.Editor;
	public MapDocument? Map => main.ActiveTab?.Map;
	public Layer? ActiveLayer => main.ActiveTab?.ActiveLayer;
	public MapObject? SelectedObject => main.ActiveTab?.SelectedObject;
	/// <summary>Every selected object.</summary>
	public IReadOnlyList<MapObject> SelectedObjects => main.ActiveTab?.SelectedObjects ?? [];
	public PaletteViewModel Palette => main.Palette;

	/// <summary>The shared brush size ([ and ] change it).</summary>
	public int BrushSize
	{
		get => main.BrushSize;
		set => main.BrushSize = value;
	}

	/// <summary>Shows a message in the status bar.</summary>
	public void Status(string message) => main.Status = message;

	/// <summary>Runs a command through the active map's undo history.</summary>
	public void Execute(IEditCommand command) => main.ActiveTab?.Execute(command);

	/// <summary>Records a command whose effect is already applied (e.g. a finished brush stroke).</summary>
	public void Record(IEditCommand command) => main.ActiveTab?.Editor.Record(command);

	/// <summary>Asks the user for a line of text; null when cancelled.</summary>
	public Task<string?> AskText(string title, string label, string initial = "") => main.AskText(title, label, initial);

	/// <summary>Picks an image from the project; null when cancelled.</summary>
	public Task<string?> PickImage(string title) => main.PickAssetAsync(title);

	/// <summary>Switches tool (by id), e.g. after picking.</summary>
	public void SetTool(string id) => main.SetToolCommand.Execute(id);

	/// <summary>Animation clock (ms) for previews.</summary>
	public long AnimationTime => main.AnimationTime;

	/// <summary>A terrain layer's set (null when it's missing).</summary>
	public TerrainSet? TerrainSetOf(TerrainLayer layer) => main.Session?.Project.TerrainSet(layer.TerrainSetId);

	/// <summary>Refuses (with a message) to edit hidden or locked layers.</summary>
	public bool CanEdit(Layer? layer)
	{
		if (layer == null)
			return false;
		if (layer is GroupLayer)
		{
			Status($"{layer.Name} is a group: pick one of its layers to draw on");
			return false;
		}
		if (layer.IsLocked)
		{
			Status(layer.Locked ? $"{layer.Name} is locked" : $"{layer.Name} is in a locked group");
			return false;
		}
		if (!layer.IsShown)
		{
			Status(layer.Visible ? $"{layer.Name} is in a hidden group" : $"{layer.Name} is hidden");
			return false;
		}
		return true;
	}
}

/// <summary>The map view as a tool sees it: pointer position, camera and drawing helpers.</summary>
public sealed class ToolContext(MainViewModel main, Controls.MapCanvas canvas) : EditorContext(main)
{
	internal Controls.MapCanvas Canvas => canvas;

	/// <summary>
	/// Pointer position in map pixels (beyond the map on wrapping axes; use Map.WrapPosition to wrap), where the current
	/// layer has it: a layer drawn off its place (offset, parallax) is edited where you see it.
	/// </summary>
	public Point MouseWorld => canvas.MouseWorld;
	public bool MouseInside => canvas.MouseInside;
	public KeyModifiers Modifiers => canvas.Modifiers;
	public double Zoom => canvas.Zoom;
	public Point WorldToScreen(Point world) => canvas.WorldToScreen(world + canvas.ToolShift);
	public Point ScreenToWorld(Point screen) => canvas.ScreenToWorld(screen) - canvas.ToolShift;

	/// <summary>
	/// Rounds to whole pixels or to the snap setting's cell fraction (<see cref="SnapSettings"/>); Ctrl does the other one
	/// (half cells while snapping is off). <paramref name="grid"/> true forces half cells, false whole pixels.
	/// </summary>
	public (float x, float y) Snap(Point world, bool? grid = null)
	{
		int division = SnapSettings.Division;
		bool ctrl = Modifiers.HasFlag(KeyModifiers.Control);
		int snapTo = grid switch
		{
			true => 2,
			false => 0,
			_ => division == 0 ? ctrl ? 2 : 0 : ctrl ? 0 : division,
		};
		if (snapTo > 0 && Map is { } d)
		{
			double step = d.TileSize / (double)snapTo;
			return ((float)(Math.Round(world.X / step) * step), (float)(Math.Round(world.Y / step) * step));
		}
		return ((float)Math.Round(world.X), (float)Math.Round(world.Y));
	}

	/// <summary>The cell under the pointer.</summary>
	public (int x, int y) Cell => Map is { } d ? TileEditing.CellAt(d, MouseWorld.X, MouseWorld.Y) : (0, 0);

	/// <summary>Draws a highlighted outline around cells (screen space).</summary>
	public void OutlineCells(DrawingContext dc, int cx, int cy, int w = 1, int h = 1)
	{
		if (Map is not { } d)
			return;
		var tl = WorldToScreen(new Point(cx * d.TileSize, cy * d.TileSize));
		var r = new Rect(tl, new Size(w * d.TileSize * Zoom, h * d.TileSize * Zoom));
		dc.DrawRectangle(null, ToolPens.Shadow, r);
		dc.DrawRectangle(null, ToolPens.Cursor, r);
	}

	/// <summary>Redraws the map (chunks you edited must be invalidated through the editor).</summary>
	public void Redraw() => canvas.InvalidateVisual();
}

public static class ToolPens
{
	public static readonly IPen Cursor = new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.25);
	public static readonly IPen Shadow = new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 3);
}

/// <summary>Pointer input for a tool.</summary>
public readonly record struct ToolInput(Point World, Point Screen, bool Left, bool Right, KeyModifiers Modifiers)
{
	public bool Shift => Modifiers.HasFlag(KeyModifiers.Shift);
	public bool Alt => Modifiers.HasFlag(KeyModifiers.Alt);
	public bool Ctrl => Modifiers.HasFlag(KeyModifiers.Control);
}

// =====================================================================================================
// Tools
// =====================================================================================================

/// <summary>
/// A map tool: what happens when you press, drag and release on the map, what is drawn under the
/// pointer, and the options in the floating options bar. The built-in tools are implemented this way.
/// One instance serves every map; keep per-drag state in fields and clear it in <see cref="Cancel"/>.
/// The middle mouse button and Space+drag always pan, so tools only see the left and right buttons.
/// </summary>
public abstract class MapTool
{
	/// <summary>Stable id ("Brush", "mygame.door-tool"...).</summary>
	public abstract string Id { get; }
	public abstract string DisplayName { get; }
	/// <summary>16x16 line icon: path data or a built-in icon name such as "I.Brush".</summary>
	public virtual string Icon => "I.Select";
	/// <summary>
	/// The mode the tool belongs to; the palette shows one mode's tools at a time. Built-in modes are
	/// <see cref="ToolGroups.Draw"/>, <see cref="ToolGroups.Sprites"/>, <see cref="ToolGroups.Shapes"/> and
	/// <see cref="ToolGroups.Structures"/>. Your own id makes a new mode (register a <see cref="ToolGroup"/> to give it a title and icon).
	/// </summary>
	public virtual string Group => "plugins";
	/// <summary>Single-key shortcut (no modifiers), or null.</summary>
	public virtual Key? Shortcut => null;
	/// <summary>Whether the tool can work on a layer; picking it on another layer jumps to the first suitable layer.</summary>
	public virtual bool WorksOn(Layer? layer) => true;
	/// <summary>Whether the right button is handed to the tool (otherwise it pans).</summary>
	public virtual bool UsesRightButton => false;

	public virtual string Hint(EditorContext ctx) => "";
	public virtual IEnumerable<Setting> Options(EditorContext ctx) => [];

	public virtual void Press(ToolContext ctx, ToolInput input)
	{
	}

	public virtual void Move(ToolContext ctx, ToolInput input)
	{
	}

	public virtual void Release(ToolContext ctx, ToolInput input)
	{
	}

	/// <summary>
	/// A key pressed while this is the active tool, before the editor's own shortcuts. Return true when it was
	/// used, e.g. Enter to finish a polygon, Backspace to take back a point, Escape to cancel.
	/// </summary>
	public virtual bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers) => false;

	/// <summary>The interaction is abandoned (tab switch, tool change...).</summary>
	public virtual void Cancel(ToolContext ctx)
	{
	}

	/// <summary>Draws in map pixels (the camera transform is applied), above the map.</summary>
	public virtual void RenderWorld(ToolContext ctx, DrawingContext dc)
	{
	}

	/// <summary>Draws in screen pixels, above everything (cursor outlines, labels).</summary>
	public virtual void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
	}
}

// =====================================================================================================
// Commands and tool windows
// =====================================================================================================

/// <summary>A menu action. Appears in the main menu under <see cref="Menu"/> (default "Tools").</summary>
public sealed class PluginCommand
{
	public required string Id { get; init; }
	public required string Title { get; init; }
	public string Menu { get; init; } = "Tools";
	/// <summary>Shown next to the title, e.g. "Ctrl+Shift+G" (the shortcut also works).</summary>
	public string? Gesture { get; init; }
	public required Func<EditorContext, Task> Run { get; init; }
	public Func<EditorContext, bool>? CanRun { get; init; }
}

/// <summary>A tool window on the right-hand stripe, e.g. a minimap or an inspector for your game's data.</summary>
public sealed class ToolWindow
{
	public required string Id { get; init; }
	public required string Title { get; init; }
	/// <summary>16x16 line icon: path data or a built-in icon name.</summary>
	public string Icon { get; init; } = "I.Sliders";
	/// <summary>Creates the content once, when the window is first shown.</summary>
	public required Func<EditorContext, Control> CreateContent { get; init; }
}

/// <summary>A mode in the tool palette: its tools are shown together, one mode at a time.</summary>
public sealed class ToolGroup
{
	public required string Id { get; init; }
	public required string Title { get; init; }
	/// <summary>16x16 line icon: path data or a built-in icon name.</summary>
	public string Icon { get; init; } = "I.Select";
	/// <summary>One line on what the mode is for (tooltip).</summary>
	public string Description { get; init; } = "";
	/// <summary>Position in the mode switcher; the built-in modes use 0 to 30.</summary>
	public int Order { get; init; } = 100;
}

/// <summary>Ids of the built-in tool modes.</summary>
public static class ToolGroups
{
	public const string Draw = "draw";
	public const string Sprites = "sprites";
	public const string Shapes = "shapes";
	public const string Structures = "structures";
}

/// <summary>Editor-side extension lists (the core's are in <see cref="Registry"/>).</summary>
public static class EditorRegistry
{
	sealed record Entry<T>(string Owner, T Item);

	static readonly List<Entry<MapTool>> _tools = new();
	static readonly List<Entry<PluginCommand>> _commands = new();
	static readonly List<Entry<ToolWindow>> _windows = new();
	static readonly List<Entry<ToolGroup>> _groups = new();

	static EditorRegistry() => BuiltInTools.Register();

	public static event Action? Changed;

	public static IReadOnlyList<MapTool> Tools => _tools.Select(e => e.Item).ToList();
	public static IReadOnlyList<PluginCommand> Commands => _commands.Select(e => e.Item).ToList();
	public static IReadOnlyList<ToolWindow> ToolWindows => _windows.Select(e => e.Item).ToList();

	public static MapTool? Tool(string id) => _tools.FirstOrDefault(e => e.Item.Id == id)?.Item;

	/// <summary>
	/// The modes that have tools, in order. A group id that no one registered gets a mode named after it,
	/// with its first tool's icon.
	/// </summary>
	public static IReadOnlyList<ToolGroup> ToolGroups
	{
		get
		{
			var list = new List<ToolGroup>();
			foreach (var id in _tools.Select(e => e.Item.Group).Distinct())
				list.Add(_groups.FirstOrDefault(g => g.Item.Id == id)?.Item ?? new ToolGroup
				{
					Id = id,
					Title = id.Length > 0 ? char.ToUpperInvariant(id[0]) + id[1..] : "Tools",
					Icon = _tools.First(e => e.Item.Group == id).Item.Icon,
					Order = 1000,
				});
			return list.OrderBy(g => g.Order).ToList();
		}
	}

	public static IReadOnlyList<MapTool> ToolsIn(string group) => _tools.Select(e => e.Item).Where(t => t.Group == group).ToList();

	public static void AddTool(string owner, MapTool tool) => Add(_tools, owner, tool, tool.Id, t => t.Id);
	public static void AddCommand(string owner, PluginCommand command) => Add(_commands, owner, command, command.Id, c => c.Id);
	public static void AddToolWindow(string owner, ToolWindow window) => Add(_windows, owner, window, window.Id, w => w.Id);
	public static void AddToolGroup(string owner, ToolGroup group) => Add(_groups, owner, group, group.Id, g => g.Id);

	static void Add<T>(List<Entry<T>> list, string owner, T item, string id, Func<T, string> idOf)
	{
		if (list.Any(e => idOf(e.Item) == id))
			throw new InvalidOperationException($"Something with the id '{id}' is already registered");
		list.Add(new Entry<T>(owner, item));
		Changed?.Invoke();
	}

	public static void RemoveOwner(string owner)
	{
		_tools.RemoveAll(e => e.Owner == owner);
		_commands.RemoveAll(e => e.Owner == owner);
		_windows.RemoveAll(e => e.Owner == owner);
		_groups.RemoveAll(e => e.Owner == owner);
		Changed?.Invoke();
	}
}

/// <summary>Turns an icon string (built-in name or path data) into a geometry.</summary>
public static class Icons
{
	public static Geometry? Resolve(string? icon)
	{
		if (string.IsNullOrWhiteSpace(icon))
			return null;
		if (Application.Current?.TryGetResource(icon, null, out var res) == true && res is Geometry g)
			return g;
		try
		{
			return Geometry.Parse(icon);
		}
		catch (Exception)
		{
			return null;
		}
	}
}
