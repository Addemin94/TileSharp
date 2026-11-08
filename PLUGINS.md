# Writing TileSharp plugins

Everything in TileSharp's editor can be extended by plugins. The built-in features go through the same extension points: the five layer types, the map tools, the exporters and the project templates. A plugin can do anything they do.

| Extension point | What it adds | API |
|---|---|---|
| Layer types | New kinds of layers: saving, rendering, export, resize/wrap handling, inspector settings | `LayerType` |
| Map tools | Buttons in the tool palette: input, keys, previews, options bar | `MapTool` |
| Tool modes | A mode of your own in the palette's mode switcher | `ToolGroup` |
| Exporters | Outputs for export profiles | `IExporter` |
| Importers | *Import Map…* for other formats | `IMapImporter` |
| Project templates | Cards in *New Project* | `IProjectTemplate` |
| Commands | Entries in the main menu's **Tools** submenu, with optional shortcuts | `PluginCommand` |
| Tool windows | Panels on the right-hand stripe (any Avalonia control) | `ToolWindow` |

The built-in Structures feature (`TileSharp.Core/Structures`, `TileSharp/Structures`) is registered through these same APIs and makes a fuller real-world example. [`samples/CollisionPlugin`](samples/CollisionPlugin) uses every extension point in about 400 lines: a collision layer, a collision brush, CSV export and import, an *Arena* template, two commands and a *Map Stats* window. The test suite builds it and loads it the way the editor does.

## A plugin in five minutes

1. **Create a class library** that references TileSharp, but doesn't copy it. The editor provides those assemblies at run time:

   ```xml
   <Project Sdk="Microsoft.NET.Sdk">
     <PropertyGroup>
       <TargetFramework>net10.0</TargetFramework>
       <EnableDynamicLoading>true</EnableDynamicLoading>
     </PropertyGroup>
     <ItemGroup>
       <ProjectReference Include="path/to/TileSharp.Core/TileSharp.Core.csproj" Private="false" ExcludeAssets="runtime" />
       <ProjectReference Include="path/to/TileSharp/TileSharp.csproj" Private="false" ExcludeAssets="runtime" />
     </ItemGroup>
     <ItemGroup>
       <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
     </ItemGroup>
   </Project>
   ```

   A plugin that only adds exporters, importers, templates or layer types needs just `TileSharp.Core`, apart from the `IPlugin` entry point in `TileSharp`.

2. **Add a manifest**, `plugin.json`:

   ```json
   { "id": "acme.godot", "name": "Godot export", "version": "1.0.0", "author": "Acme",
     "description": "Exports maps as Godot scenes.", "assembly": "Acme.Godot.dll", "api": 1 }
   ```

   `api` is the plugin API version this plugin was written for. The editor refuses plugins built for another version.

3. **Implement `IPlugin`**: a public class with a parameterless constructor. The editor calls `Register` once:

   ```csharp
   public sealed class GodotPlugin : IPlugin
   {
       public void Register(PluginRegistry registry)
       {
           registry.AddExporter(new GodotSceneExporter());
           registry.AddCommand(new PluginCommand
           {
               Id = "acme.godot.open-folder",
               Title = "Show Godot Export Folder",
               Run = ctx => { ctx.Status("…"); return Task.CompletedTask; },
           });
       }
   }
   ```

4. **Install it.** Copy the build output folder (`plugin.json`, your DLL and any of your own dependencies) into the plugins folder. *Project Settings › Plugins › Open plugins folder* shows where that is (`~/.config/TileSharp/plugins` on Linux). Restart TileSharp.

Use ids with your own prefix (`acme.…`). Registering an id twice fails, and a plugin that throws while registering is unloaded again. Either way the error appears on the Plugins page.

## Where plugins come from

- **Installed plugins:** sub-folders of the user plugins folder, plus any folders listed in the `TILESHARP_PLUGINS` environment variable. They load at startup.
- **Project plugins:** a project's own `plugins/` folder. This is handy for game-specific exporters that live in the game's repository. They load when the project opens, but only after the user agrees to trust that project; the answer is remembered.
- **Disabled plugins:** turned off on the Plugins page, and take effect at the next start.
- **Browser:** the web version can't load plugins. It still has all the built-in features.

Each plugin gets its own `AssemblyLoadContext`. The editor's own assemblies are shared, so types match: TileSharp, Avalonia and CommunityToolkit.

## The extension points

### Layer types

A layer type is a `Layer` subclass for the data, plus a `LayerType` that knows how to handle it:

```csharp
public sealed class CollisionLayer : Layer
{
    public override string TypeName => "sample.collision";   // stored in .tsmap files
    public bool[] Solid { get; set; } = [];
}

public sealed class CollisionLayerType : LayerType
{
    public override string Id => "sample.collision";
    public override string DisplayName => "Collision layer";
    public override string Icon => "M2.5,2.5 H13.5 V13.5 H2.5 Z";   // 16x16 path data, or a built-in name like "I.Tiles"
    public override Type LayerClass => typeof(CollisionLayer);

    public override Layer? Create(MapDocument map, Project project, out string? error) { … }
    public override void Write(Utf8JsonWriter w, Layer layer) { … }     // your fields; name/visible/opacity… are handled
    public override Layer Read(JsonElement e, MapDocument map) { … }
    public override void Render(Layer layer, LayerRenderContext ctx) { … }
}
```

Optional overrides:

| Override | Use it for |
|---|---|
| `WriteExport` | Your fields in the JSON export |
| `AfterResize`, `BeforeWrapChange` | Grid data following map resizes and wrap changes |
| `SaveState`, `RestoreState` | Undo of resizes and wrap changes |
| `AssetPaths` | Images to preload |
| `Settings` | Fields in the layer's Properties section; changes are undoable automatically |
| `Describe` | The line under the layer's name |
| `Clone` | Duplicating a layer; defaults to a save/load round trip |
| `RenderOverview` | The one-pixel-per-cell picture shown when zoomed far out on big maps, and in previews. Use `ctx.Plot` and the cached `ctx.Average(image, rect)` colours |

Rendering details:

- `Render` draws into `ctx.Target`, whose top-left corner is world pixel `(ctx.WorldX, ctx.WorldY)`.
- It runs in parallel for different parts of the map, so only read the map there.
- Use `ctx.Map.TryCellIndex` to respect wrapping.
- Call `ctx.Animated(key, frame)` when you draw an animation frame. The editor then redraws when the frame changes.

**Missing plugins don't lose data.** When a map contains a layer whose type isn't installed, it is kept as an `UnknownLayer`. It isn't drawn, but it is saved back byte for byte.

### Map tools

```csharp
public sealed class CollisionBrush : MapTool
{
    public override string Id => "sample.collision-brush";
    public override string DisplayName => "Collision brush";
    public override string Icon => "…";
    public override string Group => "collision";                 // the mode it's in (see below)
    public override Key? Shortcut => Key.K;
    public override bool UsesRightButton => true;                // otherwise right-drag pans
    public override bool WorksOn(Layer? layer) => layer is CollisionLayer;

    public override IEnumerable<Setting> Options(EditorContext ctx) => [ /* options bar */ ];
    public override void Press(ToolContext ctx, ToolInput input) { … }
    public override void Move(ToolContext ctx, ToolInput input) { … }
    public override void Release(ToolContext ctx, ToolInput input) { … }
    public override void Cancel(ToolContext ctx) { … }
    public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers mods) { … }   // true = handled
    public override void RenderWorld(ToolContext ctx, DrawingContext dc) { … }    // map pixels
    public override void RenderOverlay(ToolContext ctx, DrawingContext dc) { … }  // screen pixels
}
```

**Modes.** The palette shows one mode's tools at a time. `Group` puts your tool in a built-in mode (`ToolGroups.Draw`, `Sprites`, `Shapes`, `Structures`) or in your own. Register a `ToolGroup` to give your mode a title, icon, tooltip and position; otherwise it's named after its id:

```csharp
registry.AddToolGroup(new ToolGroup { Id = "collision", Title = "Collision", Icon = "…", Description = "Paint which cells are solid" });
```

Single-key shortcuts look in the active mode first, so different modes can reuse the same key.

**What `ToolContext` gives you:**

- the map, project, palette, active layer and selection
- `MouseWorld`, `Cell`, `Zoom`, and `WorldToScreen` / `ScreenToWorld`
- `Snap`, `CanEdit` (refuses locked or hidden layers), `Status`
- `Execute` / `Record` for undo
- `OutlineCells` for cursor previews

**Behaviour to know about:**

- Picking a tool or mode while the active layer doesn't suit it jumps to a layer that does.
- `KeyDown` gets keys before the editor's shortcuts, e.g. Enter to finish a multi-click shape or Esc to cancel a drag.
- `Cancel` is also called between clicks when the user switches tool or map, so drop half-finished work there.
- Selecting a layer the current tool can't work on switches to the first tool that can.
- A tool that throws is cancelled, and the error appears in the status bar.

**Undo and redrawing:**

- Record your edits as an `IEditCommand`. A stroke should be one command.
- Implement `IDirtyCells` so only the changed cells are redrawn. Commands without it redraw the whole map.
- While dragging, call `ctx.Editor.InvalidateRect(...)` to see changes live.
- `ActionCommand` and `CompositeCommand` cover simple cases.

### Exporters

```csharp
public sealed class CollisionCsvExporter : IExporter
{
    public string Id => "sample.collision-csv";
    public string DisplayName => "Collision (CSV)";
    public string Description => "solid cells as CSV";
    public string DefaultPath => "export/{map}_collision.csv";
    public IEnumerable<ExporterOption> Options => [new("solid", "Solid", SettingKind.Text, "1")];

    public IEnumerable<ExportFile> Export(ExportContext ctx) =>
        [new ExportFile(ctx.Path, Encoding.UTF8.GetBytes(…))];
}
```

**What `ExportContext` gives you:**

- the map, project and images
- the export step, and its path with `{map}` and `{name}` filled in
- `RenderMap(includeObjects)`, cached across steps
- `Option(key)` for your options, which appear as fields under the step in *Export profiles*

An export step whose exporter isn't installed stays in the profile. Running it says which plugin is missing.

### Importers, templates, commands and tool windows

- **`IMapImporter`:** declare `Extensions` and return a `MapDocument` from `Import`. `ctx.Project` can gain tilesets or terrain sets, and `ctx.AddFile` writes extra files such as images.
- **`IProjectTemplate`:** `Create(name)` returns the project and every file to write, including `tilesharp.project`.
- **`PluginCommand`:**
  - `Run` gets an `EditorContext`.
  - It can `AskText(...)` or `PickImage(...)`, `Execute` undoable commands, and set the `Status`.
  - `CanRun` greys the command out, and `Gesture` (e.g. `"Ctrl+Shift+K"`) makes it a shortcut.
- **`ToolWindow`:** `CreateContent` returns any Avalonia `Control`. It's created once, the first time the window opens. Subscribe to `ctx.Main.Redraw` or `ctx.Main.PropertyChanged` to follow the open map.

### Project data

Plugins can keep project-wide data in `tilesharp.project`:

* Store it in `project.PluginData[yourId]`, as a JSON string.
* Call `ctx.Session.MarkChanged()` when it changes, so it's saved with the project and open maps redraw.
* The data is kept as-is when your plugin isn't installed.

The built-in Structures feature keeps its library this way.

### Settings

`Setting` is a small, UI-neutral description of an editable value. The editor uses it for:

- tool options
- layer type settings
- exporter options

Kinds:

| Kind | Shown as |
|---|---|
| `Text` | text field |
| `Int` | a slider when `Min` < `Max` |
| `Float` | number field |
| `Bool` | checkbox |
| `Color` | `#rrggbb[aa]` field with a swatch |
| `Choice` | dropdown |
| `Image` | project image picker |
| `Label` | read-only text |
| `Button` | button |

Helpers: `Setting.Slider(...)`, `Setting.Toggle(icon, tooltip, get, set)` (a `Bool` with an `Icon` shows as an icon toggle), `Setting.Text(...)` and `Setting.Button(...)`. Set `Refreshes = true` when changing a value changes which other options there are; the editor then asks for the options again.

## Compatibility

`PluginApi.Version` (currently **1**) changes only when the API breaks, and the editor refuses plugins written for another version. Within a version, new members are added only with default implementations, so existing plugins keep working.
