# TileSharp

A map editor for 2D games, written in C# with [Avalonia](https://avaloniaui.net/) 11.3. The same code runs as a **desktop app** (Linux, Windows, macOS) and as a **web app** (WebAssembly).

**Try it in your browser: <https://addemin94.github.io/TileSharp/>** (Chrome or Edge for opening folders). A Linux AppImage of each release is on the [releases page](https://github.com/Addemin94/TileSharp/releases).

* Terrain that blends between neighbouring cells
* Tile layers that you stamp from tilesets
* Objects: sprites, tiles, points, circles, rectangles, ellipses, polygons, paths and text, turned, aligned and copied between maps
* Layer groups, offsets, parallax and tints
* Custom properties on maps, layers, objects and tiles: text, numbers, colours, files, links to objects, enums and classes
* Object templates: place copies, change the template, and every copy follows
* Maps that wrap around on either axis, with seamless editing across the edge
* Export profiles that write PNG, JSON or Tiled maps in one click
* A built-in pixel editor for sprites, tilesets and terrain textures. Edits show up live in your maps.
* Animated tiles and animated sprites, made in the pixel editor and playing in the map view
* Plugins for everything: layer types, map tools, exporters, importers, project templates, menu commands and tool windows ([PLUGINS.md](PLUGINS.md))

## Running

```
# desktop; optionally open a project folder and a map straight away
dotnet run --project TileSharp.Desktop -- ~/my-game forest.tsmap

# browser, quick to start (opens a local dev server); .NET runs interpreted, so maps draw at a few frames a second
dotnet run --project TileSharp.Browser

# browser, full speed: compiled ahead of time to WebAssembly (takes a few minutes), then served as plain files
dotnet publish TileSharp.Browser -c Release -o publish/browser
python3 -m http.server 5400 -d publish/browser/wwwroot   # then open http://localhost:5400

# Linux AppImage, self-contained (needs appimagetool): writes publish/TileSharp-x86_64.AppImage
build/appimage.sh

# tests: the core, plus a headless run of the real UI that saves screenshots
TILESHARP_SHOTS=/tmp/tilesharp-shots dotnet test
```

The browser app needs .NET's WebAssembly build tools. Install them once with `sudo dotnet workload install wasm-tools`. Without them the project still compiles, but Skia, the graphics engine, isn't linked in: you'll see a `NativeFileReference ... won't be linked` warning, and the page won't render. In the browser, *Open Folder…* needs the File System Access API, which means Chrome or Edge.

GitHub Actions (`.github/workflows/build.yml`) builds the AppImage and the web app on every push and pull request. Pushes to `main` also publish the web app to GitHub Pages, and a `v*` tag attaches the AppImage to a GitHub release.

## Projects

**New Project…** is on the welcome screen, in the main menu and in the project switcher (Ctrl+Shift+N). It creates a folder named after the project inside the location you pick, and refuses an existing folder that isn't empty. There are three templates:

* **Starter:** a playable-looking sample village with original generated pixel art, free to use:
  * terrain textures and an "Overworld" terrain set (grass, dirt, cobblestone, and animated water)
  * a 16 × 14 village tileset, lit and outlined, laid out in groups:
    * stone, timber-frame and plank walls in upper and lower courses, with lit or dark windows, doors, a shop sign, a banner and a cellar grate
    * four 3 × 3 roof blocks (red tile, slate, thatch, moss), each with a chimney and a dormer
    * floors and paths, stairs, a ladder and bridges
    * fences with a gate, low walls, hedges, a 2 × 2 well
    * flowers, grasses, ferns, mushrooms, lily pads and reeds; furniture and props
    * animated water, waterfall, lava, wall torches, a fountain spout, a flag, swaying flowers and a brazier
    * 3 × 3 set pieces: a fountain basin, a cliff (plus a cave and cliff stairs), a market stall, a dock and a garden
  * a props image library: trees, bushes, rocks, a chest, a sign, barrels and crates, and animated lamps, a campfire and a slime
  * markers with custom properties
  * two export profiles, PNG + JSON and Tiled
* **Showcase:** the starter's village plus two more maps in a world, using every feature, so each one can be looked at in a working project:
  * three maps in the *Overworld* world: the village (wraps both ways), a woodland that wraps east to west on a background colour, and a dungeon, the *Wyrm's Lair*
  * terrains:
    * edge shapes and priorities, and an animated *Lava* texture
    * a *Lake* drawn by a surface: drifting water, shore foam and sparkles
    * dirt over grass baked into a sheet of static tiles
    * a *Dungeon* edge set whose walls join their neighbours
  * tiles and images:
    * tile classes, chances and properties, and collisions of several shapes, including a polygon
    * the props library used as a tileset, tile animations extracted to a library of their own, and two saved stamps
  * data types: the *Direction* and *Element* enums, the *Stats*, *Enemy*, *Treasure* and *Route* classes, and a property of every type
  * object templates (*Slime* and *Chest*) placed on the maps, one of them overriding its template
  * a *Cottage* and a *Pond* structure placed on a structure layer
  * automapping rules (one switched off), already run, and saved generator settings (*Generate Map* opens with them)
  * layers:
    * a tinted group
    * clouds on an image layer with parallax, opacity, offset and tint
    * a locked layer, a hidden layer, and layer properties
  * every object kind: text, ellipse, polygon, path, tile objects (one from the props library, turned and flipped), points, circles and rectangles
  * export profiles covering every format (PNG, thumbnail, JSON, collision with options, Tiled TMJ and TMX, Lua, CSV, Godot)
* **Empty:** just `tilesharp.project` and a terrain set of plain colours, with a PNG + JSON export profile.

Any folder can be a project. TileSharp keeps the shared settings in `tilesharp.project` at the folder's root. That file is created on the first save. It holds:

| | |
|---|---|
| **Tilesets** | An image cut into equal tiles, with optional margin and spacing. Tiles bigger than a cell hang up and to the right, as in Tiled. |
| **Image libraries** | Folders of PNGs, each still or animated. Object layers place them as sprites; tile layers paint them as tiles (see [Image libraries](#image-libraries)). |
| **Export profiles** | Named lists of outputs. See [Exporting](#exporting). |

Some things have files of their own, so they're easy to copy, version and share between projects. TileSharp finds them anywhere in the project folder:

| File | |
|---|---|
| `*.tsterrain` | A [terrain set](#terrain-sets). New ones go in `terrains/`. |
| `*.tssurface` | A [surface](#surfaces): a terrain look built from your own drawn layers. New ones go in `surfaces/`. |
| `*.anim.json` | An animated image's frame size and timing, next to the image: `water.png` has `water.anim.json`. Moving, copying or deleting the image in the Project window takes it along. |

Projects from before these files keep their terrain sets and animations in `tilesharp.project`; they move out with the next save.

All paths are relative to the project folder. Maps are `*.tsmap` files in the maps folder, which defaults to `maps/`. Edit all of this in **Project Settings** (Ctrl+Alt+S). Changes apply to open maps right away.

### Terrain sets

A terrain set is a group of terrains that blend into each other. Terrain layers paint with one set. There are two styles:

* *Texture:* a tileable image or a colour, with an optional rim.
* *Animated:* water, lava, anything that moves. It has shore, shallow and deep bands, glints, and waves that drift across it, seamlessly across cells and wrapping edges. Its body is the deep colour, or a texture; the shallows are the texture tinted towards the shallow colour. (Called *Liquid* before; older files still load.)

Any terrain's texture can be **animated**: frames side by side in the image, each shown for its own duration.

* *Animate* (next to the texture, in the terrain set editor) makes the texture an animation. A strip like 64 × 16 becomes 4 frames of 16 × 16; any other image becomes the first frame. The texture then opens in the pixel editor, where you draw, add and reorder frames in the timeline. Maps play them as you draw.
* *Frame time* sets every frame's duration; set them one by one in the pixel editor.
* *Make Still* goes back to one still image.
* The frames' size and timing are kept in the terrain set file, so a set keeps its animation when it is copied to another project. Every terrain using the image animates the same way.

**Each set is its own file**, `*.tsterrain` (JSON):

* TileSharp finds them anywhere in the project folder. New sets go in `terrains/`.
* Copy a set file into another project and it shows up there. Delete it and it's gone.
* A copied file gets an id of its own, so maps keep using the original.
* Projects from before sets had their own files keep their sets in `tilesharp.project`. They move out to files with the next save.

The Project window lists the sets under **Terrain sets**. Their context menu has New, Rename (moves the file; maps keep using the set), Duplicate and Delete.

**Kinds of set** (the *Kind* field in the terrain set editor's Properties):

| Kind | Painted on | A cell's tile depends on | Tiles per terrain | Good for |
|---|---|---|---|---|
| **Corners** | cell corners | its 4 corners | automatic, or 16 per pair | ground that blends: grass, dirt, sand, water |
| **Edges** | whole cells | which of its 4 sides join the same terrain | 16 | paths, fences, pipes, walls |
| **Blob** | whole cells | all 8 neighbours (a corner counts where both its sides join) | 47 | anything one cell wide or wider: roads, rivers, cliffs |

* In an edge or blob set, the overview shows the selected terrain's patterns as sketches of which neighbours join. Click one, then click its tile in *Tiles from*. Each pick moves on to the next pattern without a tile, so a set fills up click by click.
* **The overview is the layout.** Draw a terrain's tiles in the same order (4 × 4 for edges, 8 × 6 for blob) and drag over the block in *Tiles from*: every pattern gets its tile at once.
* A pattern without a tile shows the blob's tile for the same sides, then the terrain's middle tile (all round), then the terrain's look. Painting works before a single tile is drawn.
* The brush, shapes, fill and picker paint whole cells. Beyond the map's edge counts as joining, so terrain runs off the edge without a border.
* A cell of a terrain that blocks movement blocks the whole cell.
* Switching a set's kind keeps what maps painted: each cell takes the terrain of its top-left corner.

### Surfaces

A surface is a look you build yourself for terrains: your own water, lava, swaying grass, glowing moss. Nothing in it is made for you: it's a stack of layers, and you draw every layer in the pixel editor, still or animated. Terrains in terrain sets are then drawn with it, in each terrain's own edge shape (organic, smooth or blocky). Each surface is its own file (`surfaces/*.tssurface`).

Every layer has:

| | |
|---|---|
| **Image** | Any image; **Draw** makes a blank one (`surfaces/{surface}_{layer}.png`) when the layer has none and opens it in the pixel editor. Animated images (Animation › Make animated) play. Repeated layers open in Seamless mode so they tile. |
| **Where** | A range of distances from the terrain's edge, in pixels: 0 is the edge, inside counts up, outside counts down from -1. *0 to 999* fills the inside; *0 to 2* is a band hugging the edge (foam, a dark rim); *-3 to -1* lies on the land just outside (wet sand, a shore). Within a cell distances reach about half a cell. |
| **Layout** | *Repeated*: tiled like a texture, at world coordinates, seamless across cells and wrapping maps. *Scattered*: copies strewn at random spots (sparkles, bubbles, flowers), each a few frames apart, with a **density**. |
| **Drift** | Repeated layers can move: pixels per second, right and down (your own waves). |
| **Opacity**, **visible** | |

**Add Layer** offers a starting point for each kind of layer: Body (the inside), Edge, Beach (just outside), Moving and Scattered. They only differ in where they start out; everything can be changed. The surface editor shows the surface in a little map (over any terrain of the project, with any edge shape), its layers (top first; reorder, hide, remove) and the terrains using it. The selected layer's settings are in Properties. It has its own undo; save writes its file.

* **New Surface** is in the Project window's + menu and its Surfaces section.
* In the terrain set editor, a terrain's **Surface** picks one (its own look settings then step aside; its edge shape stays), the pencil opens it, and + makes a new surface for the terrain and opens it.
* Set files only store which surface a terrain uses. Deleting a surface sends its terrains back to their own look; its images stay.

### Animated hand-drawn tiles

Static tiles in the terrain set editor animate when their image does. Bake a pair to a 4 × 4 sheet, then in the pixel editor make the sheet animated with a frame size of the whole sheet and add frames: every pattern plays its own frames, so you can draw your water and its shore, moving, tile by tile. Surfaces and hand-drawn tiles mix: patterns with static tiles use them, the rest are drawn with the surface.

### Terrain set editor

To open a set in its own tab, use any of these:

* double-click it in the Project window
* **Edit Terrain Set** at the top of the terrains palette, or double-click a terrain there; the editor opens at that terrain
* **Edit Terrain Set** in the main menu
* Project Settings › Terrain sets

Edits show on open maps right away. The editor has its own undo; save writes the set's file, and closing without saving puts the set back.

* **Terrains**, along the top. The selected terrain is the one being edited. Use + to add a terrain and − to remove the last one; maps store terrains by position, so only the last can go.
* **The tile overview**, like Tiled's terrain sets. It shows the selected terrain *over* another terrain of the set, in all 16 corner patterns, with coloured squares marking the terrain on each corner. Each pattern is **automatic** (drawn from the terrain's look) or **static** (tiles from an image). Pick the other terrain in the *over* box:
  * **Over another terrain:** a static tile replaces the whole cell where exactly those two terrains meet in that pattern.
  * **Over any terrain (pieces):** a static piece replaces only this terrain's part of a cell, over whatever is below it. Pieces need transparency. The full pattern is the terrain's own fill tile.
  * Patterns that have static tiles fall back to automatic while their image is missing.
* **In a map:** a live preview, drawn the way maps draw it, static tiles included.
* **Tiles from:** the tile browser. It lists the project's tileset images, images in `terrains/`, and any image you choose. It cuts them at the set's *tile size*; maps with another cell size scale the tiles.
  * Click a tile to use it for the selected pattern.
  * Ctrl+click, or switch on *Add as variant*, to add another variant. Several variants are picked per cell, the same one every time.
  * Drag over a 4 × 4 block to fill all 14 mixed patterns at once from a sheet in the standard layout.
* **Bake to Image** draws the automatic tiles into a 4 × 4 sheet, `terrains/{set}_{terrain}_{other}.png`, and makes the mixed patterns static tiles from it. Nothing changes on screen.
  * Every pattern appears once in the sheet, and neighbouring tiles fit together, also across the sheet's edges. So the sheet repeats seamlessly, and the pixel editor's Seamless mode works across it.
  * Use the pencil on a static tile in Properties to open its image in the pixel editor. What you draw shows in the editor and on maps as you draw.
* **All Automatic** clears the static tiles of the patterns shown; **Make Automatic** clears just the selected one.

Properties shows the selected pattern (its static tiles, as variants), then the selected terrain, then the set (name, tile size, file). The terrain's settings are:

| | |
|---|---|
| **Look** | Colour and texture, the texture's frames (see above), the rim colour (texture style); deep, shallow, shore and glint colours (animated style). Colours have a picker and a hex field. |
| **Shape** | *Organic*: rounded and broken up by noise (the original look). *Smooth*: clean, rounded transitions. *Blocky*: square quarters, like classic autotiles. |
| **Roughness, Grain** | Organic only. How ragged the edge is, and how big the raggedness is: 1 is per pixel, higher is clumpier. |
| **Spread** | How far the terrain reaches across a cell. Negative is thinner, positive bulges. |
| **Rim width** | Texture style: the width of the rim band. |
| **Shore, Shallows, Glints** | Animated style: the width of the shore band, how far the shallows reach before it gets deep, and how many glints sparkle. 0 turns each off. |
| **Shadow, Darkness** | A soft dark band just outside the edge, for depth. |
| **Reset** | Puts the edge back to the defaults, which give exactly the original look. |
| **Waves** | Animated style: wave strokes drift across it and glints twinkle. Turn it off for a plain body, e.g. lava whose texture does the moving. |
| **Blocks movement** | Counts as solid in the [collision map](#collision). |
| **Drawing order** | Where two terrains meet, the one drawn later covers the other. By default that is the set's order, later over earlier. The arrows move a terrain under or over others; the text says what it draws over and under. |

Only settings that differ from the defaults are written (`edge`, `priority`, `waves`, `frames`, `tiles`), so existing projects and maps look exactly as before.

## Maps and layers

A map has a cell grid (width × height × cell size), wrap flags for each axis, custom properties and a stack of layers. Every layer has a name, visibility, a lock, opacity, an offset, parallax, a tint and custom properties.

| Layer | |
|---|---|
| **Terrain** | Paints with one terrain set. Terrain is stored on cell *corners*, and each cell draws its transitions from its four corners, so any terrains can meet anywhere. Unpainted corners are transparent. |
| **Tiles** | One tile per cell, from any number of tilesets and image libraries, each tile optionally flipped and turned. |
| **Objects** | *Sprites* and *tile objects* (a tile, or a block of tiles, placed freely) are anchored at the bottom centre. *Points*, *circles* (by centre), *rects*, *ellipses* and *text* (by top-left), *polygons* and *paths* (polylines) are named shapes your game can read as spawn points, triggers, collision areas, routes or signs. Every object can have a class, a rotation and custom properties. The layer draws in Y order (lower on screen is in front) or, with *Manual draw order*, in the order you arrange. |
| **Image** | A picture, optionally repeated on X and/or Y. Its offset moves the picture inside the map, so a repeated one still fills it. |
| **Group** | A folder of layers. Its visibility, lock, opacity, offset, parallax and tint apply to everything in it, and groups can hold groups. |

### Groups, offset, parallax and tint

* **Grouping:** the folder button in the Layers panel (or right-click › *Put in a New Group*) puts the selected layer in a new group. *Ungroup* takes the group away and leaves its layers where they are. A new layer added while an open group is selected goes into it, at the top.
* **Moving in and out:** the arrows move a layer one row at a time, as the panel shows it. Moving into an open group enters it; moving past a group's top or bottom leaves it. A folded group is passed in one step. Deleting or duplicating a group takes everything in it along.
* **Folding:** the arrow beside a group folds it. Selecting a layer inside a folded group (on the map, say) unfolds it.
* **Offset** (pixels) draws a layer off its place. Tools work where you see the layer, so painting on an offset layer lands under the pointer.
* **Parallax** is how fast a layer scrolls with the camera: 1 like the map, 0.5 half as fast (far away), 0 not at all (a sky), above 1 faster (close by). With the parallax button in the view controls on, the editor scrolls them as your game would. When the camera is centred on the map's centre, every layer sits where it is.
* **Tint** multiplies a layer's colours: dusk, a cold night, a faded background.
* What's applied is the layer's own value combined with its groups': offsets and parallax add up and multiply, tints and opacities multiply. The row under a layer's name shows when it has an offset, parallax or tint.
* **Highlight current layer** (Ctrl+H, or the button in the view controls) fades every other layer, so you see what you're editing. For a group, everything in it stays bright.

### Worlds

A world lays maps out together: a level's rooms, an overworld's regions. *New World…* (main menu, or right-click *Worlds* in the Project window) makes one with the current map in it.

* The world shows every map as a picture of itself. Drag a map into place: it snaps to its cells, so neighbours line up edge to edge (hold Alt to move it freely). Middle or right drag pans, the wheel zooms, Home fits them all.
* Double-click a map (or *Open*) to edit it. *Add maps* on the right places another map to the right of the others; *Take out* removes one from the world (the map stays in the project).
* Moves are undoable. Each world is its own file, `worlds/*.tsworld`: `{"name", "maps": [{"map": "maps/forest.tsmap", "x": 640, "y": 0}]}` (pixels).
* **Export Tiled world** writes a Tiled `.world` next to the maps' Tiled exports (the export profile's Tiled step), with each map's position and size. Export the maps too (*Export All Maps*) so Tiled and engines that read Tiled worlds find them.

### Wrapping

* **Wrap X** and **Wrap Y** are map settings, so each axis can wrap or not, independently.
* **Wrapping axis:** the map repeats forever in the editor, so painting, filling, stamping and placing work straight across the edge. The seam is drawn as a dashed yellow line.
* **Non-wrapping axis:** the map has a hard edge, drawn as a solid red line.
* **Switching is safe:** it's undoable and keeps the map looking identical at the moment you switch.
* **Seamless view (W)** is display-only: it hides the repeated copies.

## Exporting

Pick a profile in the toolbar and press **Export** (Ctrl+E). *Export All Maps* in the main menu runs the profile on every map. Each output has a path pattern: `{map}` is the map's id, `{name}` its name.

| Output | Writes |
|---|---|
| **Image** | A PNG of all visible layers. Sprites are optional. Wrapping maps tile seamlessly. |
| **Thumbnail** | A small PNG preview; you set the longest side. |
| **Json** | The `tilesharp-export` format, below. |
| **Tiled** | A `.tmj` map. Tile layers stay tile layers (tilesets embedded) and object layers become object groups (sprites become tile objects). Terrain and image layers are baked to PNGs next to it. |
| **Tiled (.tmx)** | The same as the `.tmj` export, as Tiled's XML (for tools and engines that only read TMX). |
| **Lua** | The same again, as the Lua table Tiled's Lua export writes (LÖVE's STI reads it). |
| **CSV grids** | A CSV file per tile or terrain layer, `{map}.{layer}.csv`. Tile layers hold the same gids as the JSON and Tiled exports (0 empty, flip bits on top); terrain layers hold each cell's terrain (1 = the set's first, 0 none; corner sets give each cell its top-left corner). |
| **Godot scene** | A Godot 4 `.tscn`: a `TileMapLayer` per tile layer, with a `TileSet` resource (`{map}_tileset.tres`, one atlas per tileset, flips kept); a `Sprite2D` per terrain and image layer, baked to a PNG; sprites and tile objects as `Sprite2D` standing on their bottom middle, text as `Label`, shapes as `Marker2D` with their kind, size or points as metadata. Classes and properties (class defaults filled in) are metadata too; groups are `Node2D` with their offset and tint. Paths are `res://` paths of the TileSharp project, so keep the project inside (or as) the Godot project. |

The JSON export is meant to be read by your game:

```jsonc
{
  "format": "tilesharp-export", "version": 1, "id": "forest", "name": "Forest",
  "width": 64, "height": 64, "tileSize": 16, "pixelWidth": 1024, "pixelHeight": 1024,
  "wrap": [true, false],
  "properties": { "music": "calm" },                      // typed values: string, number, bool, "#rrggbb", a file path, an object id,
                                                          // an enum's value (several: an array), a class's members (an object)
  "parallaxOrigin": [320, 240],                           // only with parallax layers: the camera centre where they sit unmoved
  "tilesets": [ { "id", "image", "firstGid", "tileWidth", "tileHeight", "margin", "spacing", "columns", "tileCount",
                  "tileInfo": [ { "tile": 12, "class": "Wall", "probability": 0.25, "properties": {} } ] } ],   // only tiles with info
  "layers": [
    { "type": "terrain", "name", "visible", "opacity", "properties",
      "terrainSet": "basic", "terrains": ["Grass", "Dirt"], "cornersWidth", "cornersHeight",
      "corners": [ /* 0 = none, n = terrains[n-1] */ ] },
    { "type": "tiles", ..., "data": [ /* Tiled-style gids; bit 31 = flip X, bit 30 = flip Y, bit 29 = diagonal (turned) */ ] },
    { "type": "objects", ..., "objects": [
        { "id": 3, "name": "start", "kind": "point", "x": 512, "y": 512, "properties": {} },
        { "id": 4, "name": "", "kind": "sprite", "x": 80, "y": 96, "sprite": "art/tree.png", "flip": false },
        { "id": 5, "name": "Camp", "kind": "circle", "x": 300, "y": 200, "radius": 64 },
        { "id": 6, "name": "Wall", "kind": "polygon", "x": 40, "y": 40, "points": [[0, 0], [96, 0], [96, 64]] },   // points relative to x, y
        { "id": 7, "name": "Patrol", "kind": "polyline", "x": 200, "y": 40, "points": [[0, 0], [80, 0]] },
        { "id": 8, "name": "", "kind": "tile", "x": 64, "y": 48, "gid": 12, "tilesWide": 2, "tilesHigh": 1, "rotation": 90 },
        { "id": 9, "name": "Sign", "kind": "text", "x": 10, "y": 10, "width": 80, "height": 20, "text": "Inn", "fontSize": 12,
          "color": "#ffffff", "bold": false, "align": "left", "class": "Label" } ],                // rotation is clockwise degrees
      "drawOrder": "ysort" },                                                                    // or "manual": draw in array order
    { "type": "image", ..., "image", "repeatX", "repeatY" },                    // offsetX/Y move the picture inside the map
    { "type": "group", ..., "layers": [ /* the group's layers, bottom first */ ] }
    // any layer may also have "offsetX", "offsetY", "parallaxX", "parallaxY" and "tintColor" ("#rrggbb" or "#rrggbbaa"): its own
    // values, so add up a group's with its layers' offsets and multiply parallax, tint and opacity, as Tiled does
  ]
}
```

The Tiled export writes the same: groups become group layers, with offsets, parallax (and the map's parallax origin) and tint colours; an object's class becomes its `type`, text objects become Tiled text, and each tile's class, probability and properties go into the tileset's `tiles`.

## Importing from Tiled

*File › Import Map…* reads a Tiled map (`.tmx` or `.tmj`) and *Import Tiled Tileset…* a tileset (`.tsx` or `.tsj`).

* **Tilesets**, embedded or external, become project tilesets. Their images are copied into `art/imported/`. Tile classes, probabilities, properties, animations and collision shapes (boxes, ellipses, polygons) come along. A tileset imported before is used again.
* **Layers**: tile, object, image and group layers, with visibility, lock, opacity, offset, parallax and tint. Flipped and turned tiles stay flipped and turned.
* **Objects** of every kind: rectangles, ellipses (round ones become circles), points, polygons, paths, text, and tile objects (placed where Tiled shows them). Tiles of image-collection tilesets become sprites. Classes, rotation and properties come along, typed (`object`, `file`, `color`…).
* Tile data can be CSV, base64, zlib or gzip (save as one of those if Tiled used zstd). Infinite maps are cut to the area with tiles. Only orthogonal maps are read.
* The status bar says what was left out or changed.

## Using the editor

The window follows the JetBrains New UI layout:

* **Main toolbar**, left to right:
  * the main menu (≡), then back and forward
  * the project and map switchers
  * undo, redo and save
  * the export profile picker and **Export**
  * Project Settings
* **Tool windows** open from the side stripes:
  * Project (Alt+1)
  * Layers (Alt+2)
  * Palette (Alt+3), which shows terrains, a tileset or sprites, depending on the selected layer
  * Properties (Alt+4)
* **Resizing:** drag a side panel's inner edge to make it wider or narrower; double-click the edge for the default width. This works for the left panels, Properties, plugin tool windows and the side panels of the Extract and Generate views. The widths are remembered between runs.
* **Editor tabs**, one per open map, image, Extract or Generate view. A dot marks unsaved changes.
* **The current map:** the map you're working on stays current while another tab is open, so:
  * the Layers panel always shows its layers, with the map's name in the header. From another tab, *Back to …* above them (or clicking a layer, or Alt+M) goes back to the map.
  * the palette shows its terrains, tiles or sprites, except in the pixel editor, which shows its colours.
  * the map switcher in the toolbar names it, and Export exports it from any tab.
* **Getting around:** the arrows beside the main menu (Alt+← and Alt+→) go back and forward through the tabs you've visited, like a browser. Ctrl+Tab and Ctrl+Shift+Tab cycle through the tabs. Closing a tab takes you back to the one you came from.
* **Canvas**, with floating panels:
  * the mode switcher top left (Draw, Sprites, Shapes, Structures, plus plugin modes) with the active tool's options next to it
  * the active mode's tools on the left
  * what the tool does, bottom left
  * view controls bottom right: grid, seamless view, zoom and fit
* **Status bar**: breadcrumbs, cursor position, zoom, wrap state and save state.
* **Search Everywhere** (press Shift twice, or Ctrl+Shift+P): type a few letters of a command, tool, map, world, terrain set, image or layer, and Enter does it. Letters match in order, so `hl` finds *Highlight Current Layer*.
* **History**: the arrow beside Undo and Redo lists every step of the current tab. Click one to go back (or forward) to it; undone steps stay listed, greyed, until you do something new.
* **Minimap** (Ctrl+M, or the view controls): the whole map small in the top-right corner, with the part in view outlined. Click or drag in it to go there.
* **Grid options**: right-click the grid button for a line every N cells, a stronger line every M cells (screens, rooms, chunks) and how strong it shows. Remembered between runs.
* **Files changed by other programs** are picked up while the project is open: an image saved in a paint program redraws everywhere it's used, and an open map without unsaved edits is read again (one with edits keeps them and tells you).

Every edit can be undone, including layer visibility, properties, wrap and resize. A version 1 `.tsmap` is upgraded when you open it:

* its terrains move into a project terrain set
* its background becomes an image layer
* props, landmarks and the start point become objects

### Collision

What blocks movement is set once, on the things maps are made of, and every map's **collision map** follows from them, including generated maps.

* **Collision mode** (the hatched-box button in the Palette or the view controls, or Alt+C) shows what blocks on the map in red and lets the palette edit it:
  * **Tiles:** every tile shows its shapes. Select one or more tiles and pick *None*, *Solid*, *Box*, *Circle*, *Polygon* or *Walk over*. Draw by dragging on the enlarged tile below (a polygon: click its points, then click the first one again, double-click or press Enter); it applies to every selected tile (a whole row of fence pieces at once). *Walk over* makes a tile walkable even over water: bridges, docks.
  * **Several shapes:** hold Shift while drawing (or tick *Add shapes*) and the new shape joins the others: a slope and a post, a table and its legs. Right-click a shape to take it away. Box and Circle on a tile with several shapes only pick what dragging draws.
  * **Sprites:** select one or more (Ctrl+click) and pick *None*, *Box*, *Circle* or *Footprint* (the bottom third: trunks, posts, feet), or draw the shape. Flipped sprites flip their shape.
  * **Terrains:** tick *blocks* for water, lava, chasms.
* Flipped and turned tiles flip and turn their shapes; stretched and turned sprites and tile objects stretch and turn theirs.
* Changes are saved in `tilesharp.project` straight away. Copying, renaming or deleting a sprite keeps its collision with it.
* The starter project comes with collision set: walls and roofs, fences, props, trunks and water block; floors, bridges and the dock don't.

**How it's worked out:** layer by layer from the bottom. Each map cell is split into a grid of sub-cells (2 × 2 in the editor). A sub-cell blocks when its centre is inside something solid, and a tiny shape always blocks at least the sub-cell under it. Walkable tiles clear what's below them.

**Exporting:** add a *Collision (JSON)* step to an export profile (the starter's PNG + JSON profile has one). It writes `{map}_collision.json`:

```jsonc
{ "format": "tilesharp-collision", "version": 1, "map": "village",
  "cellSize": 16, "resolution": 2, "step": 8, "width": 80, "height": 60, "wrap": [true, true],
  "rects":  [[x, y, w, h], ...],          // world pixels: everything that blocks, merged into few rectangles
  "shapes": [{ "kind": "box", "x", "y", "w", "h", "sprite": "art/props/tree.png" },
             { "kind": "circle", "cx", "cy", "r", "sprite": "..." },
             { "kind": "polygon", "points": [[x, y], ...], "sprite": "..." }],   // exact sprite shapes (also in rects)
  "grid":   ["0011...", ...] }            // optional: a row per string, '1' = blocked
```

The step's options set the grid resolution (1, 2, 4 or 8 sub-cells per cell) and whether to include the grid. The Tiled export gets a hidden *Collision* object group with the same rectangles, and each tile's shapes in its tileset, the way Tiled's collision editor keeps them.

### Tools

The tools come in modes, and the palette shows one mode at a time. Click a mode or press 1–4 to switch; picking a mode, or one of its tools, moves to a layer it works on. Tool keys look in the current mode first, so R is a filled rectangle in Draw and a rect shape in Shapes.

| Mode | Tools |
|---|---|
| **Draw** (terrain and tile layers) | **Select** (M), the default: drag to select cells. It never paints, so stray clicks are harmless. Its options switch between a rectangle, the **magic wand** (the joined cells holding the same tile or terrain, also a double-click in rectangle mode) and **same** (every cell like it on the layer). Shift adds to the selection and Ctrl takes away, so any shape can be built up. Del clears the selection, Ctrl+C copies its tiles as the stamp (Ctrl+X cuts), Ctrl+V or the fill button pastes the stamp (or paints the terrain) into it. Esc deselects, and in any other Draw tool Esc comes back here.<br>**Brush** (B) and **Eraser** (E). Shift+click draws a straight line from where the last stroke ended.<br>**Line** (L), **Rectangle** (R), **Ellipse** (O). They paint for real while you drag, so you see exactly what you'll get. Shift snaps lines to 45° and makes boxes square. Options: filled or outline, thickness, erase. Esc cancels.<br>**Fill** (G), **Picker** (I). |
| **Sprites** (object layers) | **Select** (V) selects, moves and turns sprites and tile objects. See [Objects](#objects).<br>**Place** (P) places one sprite per click, or with *Tiles* chosen at the top of the palette, the tiles selected in a tileset as one tile object.<br>**Scatter brush** (S): drag to scatter sprites, evenly spaced and never stacked. Right-drag thins them out again. Options: radius (`[` `]`), amount, spacing, random flip.<br>**Scatter in area** (A): drag a rectangle to fill it, e.g. a forest. Right-drag clears it.<br>**Line of sprites** (L): a row of sprites for fences and avenues, with a preview.<br>**Sprite eraser** (E), optionally limited to the sprites selected in the palette. |
| **Shapes** (object layers) | **Select** (V) selects and moves shapes. Drag circle edges, box corners and polygon points to reshape them.<br>**Point** (T), **Rectangle** (R), **Circle** (C), **Ellipse** (E), **Text** (X): drag out a box, then type in Properties.<br>**Polygon** (P): click points, then click the first point, double-click or press Enter to close.<br>**Path** (L): an open polyline. Double-click, right-click or Enter finishes.<br>Backspace takes back a point, Esc cancels. |
| **Structures** | **Place structure** (U) and **Capture structure**. See [Structures](#structures). |

**Random tiles.** Select several variations in the tileset (grass tufts, cracked stones…) and turn on the dice. The brush, line, rectangle, ellipse and fill then give each cell a random tile from the stamp. Lower the *Density* to scatter them over what's already there.

**Mixing sprites.** Ctrl+click several sprites in the palette. Place, scatter and line pick among them at random.

**Turning tiles.** Z turns the stamp a quarter clockwise, Shift+Z anticlockwise (also the turn button under the palette); X and Y flip it. A turned tile is stored with Tiled's diagonal flag, so it reads the same in Tiled and in the exports.

**Tile properties.** Select a single tile in the palette and Properties shows it: a **class** (e.g. *Wall*, *Water*), a **probability** and custom properties, all exported with the tileset. The probability weighs random painting: a tile at 0.1 turns up a tenth as often as one at 1, so rare flowers stay rare.

**Saved stamps.** The + under the tiles palette saves the current stamp under a name, for every map of the project. Saved stamps show as small pictures under the tileset; click one to paint with it, right-click for *Remove*.

### Objects

The Select tools (V) in the Sprites and Shapes modes work the same way:

* **Selecting:** click an object; Shift+click adds or removes one; drag on empty ground for a box round several; Ctrl+A selects all and Esc nothing.
* **Moving:** drag any selected object to move them all. The arrow keys nudge a pixel (Shift: a cell).
* **Snapping:** the *Snap* option of the object tools puts objects on whole pixels, or on quarter, half or whole cells. Ctrl does the other one (half cells while it's *Pixels*, pixels otherwise). Remembered between runs.
* **Turning:** drag the round handle above the selection (Shift: in 15° steps), or use the turn buttons in Properties. Sprites, tile objects, boxes, ellipses and text turn; collision follows.
* **Resizing:** the square handles resize boxes, ellipses and text, and stretch sprites and tile objects (*Reset size* puts them back).
* **Copy and paste:** Ctrl+C, Ctrl+X, Ctrl+V (at the cursor), Ctrl+D duplicates. Copied objects are plain JSON on the clipboard, so they paste into other maps and projects.
* **Arranging** several objects: Properties has align (left, centre, right, top, middle, bottom), distribute evenly, and with *Manual draw order* raise and lower (PgUp, PgDn; with Shift to the front or back).
* **Editing several at once:** Properties shows what the selected objects share. A change applies to all of them.

### Properties, classes and templates

**Custom properties** go on maps, layers, objects and tiles. Each has a type:

| Type | Holds | Edited with |
|---|---|---|
| string, int, float, bool, color | text, numbers, true/false, a colour | a text box or a check box |
| file | a path in the project (a portrait, a sound) | a text box and a picker |
| object | another object on the map (a door's target, a guard's route), exported as its id | a list of the map's objects |
| *an enum* | one of its values, or any of them for a "several at once" enum (exported as an array) | a drop-down, or toggles |
| *a class* | the class's properties as members (a *Stats* property with hp and speed), exported as an object | the members, indented below |

**Classes and enums** are set up in *Project Settings › Classes & enums*:

* A **class** is a kind of thing in your game (*Enemy*, *Door*, *Chest*), with a colour and properties with default values.
  * An object or a tile of the class shows those properties dimmed, at their defaults. Change one and it's set on that object; the reset button puts the default back.
  * Change a default in the class and every object that didn't set its own follows.
  * Exports write each object's and tile's properties with the class's defaults filled in, so your game needs no class definitions.
  * Shapes of the class are drawn in its colour.
* An **enum** is a list of choices (*North, East, South, West*); tick *Several at once* for flags.
* Renaming a class or enum renames its uses in the project's classes, tiles and templates. Objects keep the class name they have.

**Templates** are objects saved for placing again:

* Select an object and press **Save as template…** in Properties. It becomes the template's first instance.
* Templates show under *Templates* in the object palette. Click one, then click on the map (the *Place template* tool, N) to place a copy.
* Change any instance and press **Update template**. Every other instance follows, in this map and the others, except in what it changed itself. Properties shows what an instance changed. **Reset** drops its changes; **Detach** turns it into a plain object.
* A map that was closed follows when it's opened. Deleting a template turns its instances into plain objects.
* Updating a template is undoable in each open map. In the files, an instance stores `"template"` and the fields it changed (`"overrides"`); exports write instances as plain objects.

Every stroke, scatter or shape is one undo step.

### Automapping

Automapping fills layers from what you painted: a shadow under every wall, a top on every cliff, flowers here and there on grass. *Map › Automapping…* opens the rules in a tab of their own. The palette stays usable beside it, so tiles are picked the usual way.

* **A rule** says *when* (conditions on cells) and *place* (tiles on a layer):
  * **When:** each condition looks at the cell being decided, or one of its 8 neighbours, on a layer (by name). A tile layer's cell *has one of* the tiles picked in the palette, *has none of* them, *is empty* or *has any tile*. A terrain layer's cell *is* or *isn't* a terrain (all four corners, or the cell in an edge or blob set), *is empty* or *has any*. Every condition has to hold.
  * **Place:** the palette's stamp (a single tile or a block) on a tile layer, at the cell or a neighbour. *Use palette's tiles* and *Use palette's stamp* take what's selected in the Tiles palette.
  * **Chance:** below 100% it fires on some of the cells it matches, for scattering. The same cells every run.
* **Run** (or Ctrl+Shift+A anywhere) applies the rules, in the list's order, to the current map. It's one undo step.
* **The layers rules write to are filled afresh every run.** Running again after painting more gives the same result as if the rules had been there all along, and a removed wall takes its shadow with it. Keep those layers for automapping. A map without one gets it, on top.
* Rules belong to the project (`tilesharp.project`), so every map uses them. Layers are found by name.

### Animation

**Animated images** are one PNG with equal frames side by side, each with its own duration, kept in the image's `.anim.json` sidecar. The same image animates wherever it's used: as a sprite, as a tile from an [image library](#image-libraries), or as a terrain texture.

* *New sprite…* with more than one frame makes one directly.
* Any image becomes animated with **Make animated** in the pixel editor's Animation section. You give it a frame size.
* Sprite objects are one frame big on the map, and so are image library tiles.

**Animated grid tiles** work as in Tiled: a tile of a grid tileset cycles through other tiles of the same tileset.

* To make one, focus the tile in the pixel editor and use **Animate tile**. It uses that tile and the ones after it.
* Maps keep using the base tile. Tiles that have an animation show a small ▶ badge.
* **Extract Animated Tiles…** (a tileset's context menu in the Project window) moves them out into images of their own, frames side by side with a sidecar, in the image library *Animated tiles* (`tiles/animated`). Maps that use them switch to the new tiles (undoable in open maps) and look the same; collision shapes come along.

The pixel editor shows a **frame timeline** for all of them:

* Click a frame to edit it. `,` and `.` step to the previous and next frame.
* Each frame's duration (ms) is editable, and one field sets them all.
* You can add, duplicate, delete and reorder frames. Everything is undoable.
* **Onion skin** shows the previous frame faintly under the current one.
* **One frame** view (sprite sheets) hides the rest of the sheet.
* The Properties window plays the animation as you draw.

**Map view:** animations play right away. Use ▶/⏸ in the view controls or Shift+P to play or pause them.

* Animated content is part of the cached chunks, so layer order stays correct.
* Only the visible chunks whose animation reached a new frame are re-rendered.

**Exports:**

* **Image exports** show frame 0.
* **JSON** lists each tileset's `animations` and the map's `spriteSheets`. Image library tilesets are `"kind": "images"`, with each tile's image and, for animated ones, its frame size and durations.
* **Tiled** gets native tile animations, and sprite sheets show their first frame as a sub-rectangle. Image libraries become image-collection tilesets; animated images animate through extra tiles, one per frame.

### Image libraries

An image library is a folder of PNGs (Project Settings › Image libraries). Every image in it is still or animated, and is both a sprite and a tile:

* **Objects:** the Sprites palette places them, as before.
* **Tiles:** a tile layer's palette lists image libraries after the grid tilesets (with an image icon). Pick one and its images show as a list; click one to paint with it. Like Tiled's image collections, an image gets a tile id the first time it's used, and ids never move (the library's `tiles` list in `tilesharp.project`).
* Library tiles block like their sprites (one collision shape per image, set in Collision mode on either palette).
* Bigger images hang up and to the right of their cell, like big grid tiles.

### Making terrains from tiles

The palette's terrain button (on tiles or sprites), or **Make Terrain…** on a sprite in the Project window, makes a terrain from what's selected:

* **Grid tiles** (one, or a block) are saved as a texture in `terrains/textures/`. One animated tile brings its frames along, as an animated image.
* **Image library tiles and sprites** are used as they are; animated ones animate.
* Choose the terrain set, the style (*Texture*, or *Animated* for water-like terrains with the image as their body) and whether to also start a [surface](#surfaces) with the image as its first layer, to add your own layers over it. The colours come from the image. The terrain set editor opens at the new terrain.

### Project window

The Project window lists the project's maps, terrain sets, surfaces, tilesets and every image library, with thumbnails. Click an item to open it. Right-click for more:

| Action | Keys | |
|---|---|---|
| Open | Enter | Maps open in the map editor, images in the pixel editor. |
| Extract Sprites & Textures… | | Images open in the [Extract view](#extract-view). |
| Rename… | F2 | Renaming a map also sets its id, which export paths use. Renaming a tileset renames its image too. |
| Duplicate | Ctrl+D | |
| Cut, Copy, Paste | Ctrl+X / C / V | Paste onto an image library (or one of its images) to copy a sprite there. Cut and paste moves it. |
| Copy Path | | |
| Show in File Manager | | Desktop only. |
| Delete… | Del | Asks first. Sprites say how many map objects use them. Tilesets can be removed with or without their image. |

Right-clicking a section header offers *New…* and *Paste*.

When an image is renamed or moved, everything that points at it follows:

* tilesets and terrain textures in the project
* sprite objects and image layers in every map. Open maps get an undoable change; closed maps are rewritten on disk.

### Generate view

*Generate Map…* (main menu, or the Maps section of the Project window) opens a view that builds a whole map from rules, with a live preview that updates as you change things.

**Looking around the preview:**
* The wheel zooms around the pointer, dragging pans, and double-click or Home fits the map. The zoom buttons, top right, include 1:1.
* Zoomed out it shows the overview, one pixel per cell. Zoomed in it renders the real tiles, structures and sprites for just the visible area, so a world of millions of cells can be explored in detail.
* The cell under the pointer shows bottom right.
* A new seed or rule keeps the view where it is (unless the map's size changed), so you can tweak rules while watching one spot.

* **Map:** name, size, cell size and wrapping. With wrapping on, the terrain repeats seamlessly.
  * Type the size in **cells** or in **px**: 2560 × 1440 px is a screen-sized map of 160 × 90 cells.
  * Maps can be up to 4096 cells a side. A 2560 × 1440-cell world (3.7 million cells) takes a few seconds; the preview shows big maps at one pixel per cell, and a newer change cancels a preview still being made.
* **Terrain:**
  * a terrain set, and a seed (the dice picks another map)
  * a shape: natural, island (water all round) or lake (water in the middle)
  * feature size, detail, roughness and smoothing
  * **bands**, lowest first: how much of the map each terrain covers, e.g. 20 % water, 55 % grass
* **Rules** run top to bottom, and each sees what the earlier ones made:

| Rule | |
|---|---|
| **Structures** | Places structures from the library: how many, on which terrain, how many cells apart. |
| **Roads** | Paints roads with a terrain. They lead to every structure's door, can run across the map (one road, or a crossroads), and go round water and buildings. *Wander* bends them. |
| **Sprites** | Scatters sprites, optionally mixed with a second one. Density, spacing in pixels, and clumping (high values gather them into woods). |
| **Detail tiles** | Sprinkles random tiles from a tileset selection: flowers, grass tufts. |

Every rule has a **where**: anywhere, near or away from roads, structures or water, within a number of cells. Examples: trees away from roads, barrels near houses, reeds near water. Rules can be switched off and reordered. *Add rule › Reset to suggested rules* builds a starting set from what the project has.

**Create map** writes `maps/<name>.tsmap` with Ground, Details, Structures, Props and Markers layers and opens it. The settings and rules are saved in `tilesharp.project`, so the view opens with them next time. The same seed and rules always give the same map.

### Extract view

Cuts sprites, animations, textures and tiles out of a sheet: one of your tilesets, or any image on disk (a downloaded asset pack). Open it from an image's menu in the Project window (*Extract Sprites & Textures…*) or the main menu (*Extract from Project Image…* / *Extract from File…*). Images from outside the project aren't copied in; only what you extract is.

* **Selecting:**
  * Set the grid at the top: cell size (common sizes in the dropdown), offset and gap. A tileset brings its own.
  * Click a cell, or drag over several. Ctrl adds more. Ctrl+click or right-click drops an area.
  * With *each cell* on, a drag selects every cell on its own (frames, a batch of sprites); otherwise it's one area (a 2×2 tree).
  * Grid snapping off: drag free rectangles.
  * **Detect sprites** finds each separate sprite on sheets without a regular grid. Parts a pixel or two apart (a sword's glint) stay together.
  * **All cells** (Ctrl+A) selects every cell with something in it.
  * The selection is undoable. The list on the right shows the areas in order; the arrows reorder frames.
* **Background:** sheets with a solid background (magenta, teal…) are detected and keyed out automatically. Alt+click any colour to make it the transparent one.
* **Make** (right-hand panel, with a live preview):

| | |
|---|---|
| **Sprites** | One PNG per area in an image library (`name_1.png`, `name_2.png`…), or all areas as one sprite. Transparent edges are trimmed. |
| **Animation** | The areas become frames, in order: one sprite sheet with a frame time, previewed playing. Frames of different sizes are bottom-centred. |
| **Texture** | The area as a PNG, shown repeated 3×3 with a note on whether the seams show. Optionally added as a terrain to a terrain set. |
| **Tileset** | The grid cells inside the selection (or the whole sheet) packed into a new tileset image without gaps, empty cells left out, and added to the project. |

The files written are listed under **Extract**, each with a button to open it in the pixel editor. Ctrl+Enter extracts, Esc clears the selection, Home fits the sheet.

### Pixel editor

Open any PNG of the project in its own editor tab:

* click a tileset or a sprite in the Project window
* or use the ✎ buttons in the Palette, or *Edit sprite* on a selected sprite object

*New sprite…* and *New tileset…* in the main menu and the Project window create blank images. A new tileset is added to the project straight away.

**Tools:** pencil, eraser, fill, picker, line, rectangle, ellipse and select/move.

* The left button draws with the primary colour, the right button with the secondary.
* Alt+click picks a colour, and Shift+click continues a pencil line from the last point.
* Colours come from the Colours window: spectrum, hue and alpha sliders, the Endesga 32 palette, and the colours already in the image.

**Tilesets** show their tile grid. Clicking a tile *focuses* it, and focused-tile operations work on just that tile:

* **Seamless (W):** strokes wrap around the focused tile, or around the whole image for sprites and textures, so the result tiles without seams. Terrain textures open with it on.
* **Mirror (N):** draws symmetrically across the tile's centre.
* **Flip, rotate and clear** act on the selection, else on the focused tile, else on the whole image.
* **Copy and paste (Ctrl+C / Ctrl+V)** move tiles around.
* **Size:** *+ Column* and *+ Row* grow a tileset, and you can resize any image's canvas.
* **Preview:** the Properties window shows the focused tile repeated 3 × 3, so seams are easy to spot.

**Live:** every finished stroke shows up straight away in open maps and palettes. Ctrl+S writes the PNG. Closing without saving puts the file's version back.

| Pixel editor keys | Action |
|---|---|
| B E G I | pencil, eraser, fill (Shift: replace that colour everywhere), picker |
| V | pointer, the default: click a tile to select it; it never paints. Esc returns to it (after dropping any selection) |
| L U O M | line, rectangle, ellipse (Shift: square/circle), select / move pixels |
| X, N, W | swap colours, mirror, seamless |
| `,` `.` | previous / next animation frame |
| `[` `]` | brush size |
| Ctrl+C / X / V, Ctrl+A, Del, Esc, Enter | copy, cut, paste, select all, clear, deselect, drop pasted pixels |
| Shift+H, Shift+V, Shift+R | flip horizontally / vertically, rotate the selection, tile or image |

### Shortcuts

| Keys | Action |
|---|---|
| 1 2 3 4 | modes: Draw, Sprites, Shapes, Structures |
| M B E L R O G I | Draw: select (the default), brush, eraser, line, rectangle, ellipse, fill, picker |
| Esc | in a Draw tool: back to Select |
| V P S A L E | Sprites: select, place, scatter, scatter in area, line of sprites, sprite eraser |
| V T R C E X P L | Shapes: select, point, rect, circle, ellipse, text, polygon, path |
| Shift+click | brush and eraser: a line from the last stroke |
| Enter, Backspace, Esc | finish a polygon or path, take back its last point, cancel a drag |
| `[` `]` | brush size (scatter radius in the Sprites mode) |
| Alt+click | pick a terrain, or tiles (drag picks a block of tiles as the stamp) |
| X, Y, Z / Shift+Z | flip the tile stamp, turn it clockwise / anticlockwise |
| Draw Select: Shift+drag, Ctrl+drag, double-click | add to the cell selection, take away from it, magic wand |
| F, Del | flip, delete the selected objects |
| Ctrl+H | highlight the current layer |
| Ctrl+Shift+A | run automapping on the current map |
| Shift+click, Ctrl+A, Esc | objects: add to the selection, select all, select none |
| N | Shapes: place the template picked in the palette |
| Arrows (Shift), PgUp / PgDn (Shift) | objects: nudge a pixel (a cell), raise / lower (to the front / back) |
| Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+D | copy, cut, paste, duplicate the selected objects or cells |
| Ctrl while dragging objects | the other snapping: half cells, or whole pixels when *Snap* is set |
| Shift twice, Ctrl+Shift+P | Search Everywhere |
| Ctrl+M | minimap |
| Wheel / middle or right drag / Space+drag | zoom around the cursor / pan |
| Tileset palette: middle drag, Ctrl+wheel | pan the tileset, zoom it (the plain wheel scrolls) |
| Home | fit the map |
| W, Ctrl+G | seamless view, grid |
| Shift+P | play / pause animations |
| Ctrl+Z, Ctrl+Shift+Z / Ctrl+Y | undo, redo |
| Ctrl+S, Ctrl+Shift+S | save, save all |
| Ctrl+E | export with the selected profile |
| Ctrl+N, Ctrl+Shift+N, Ctrl+O, Ctrl+W | new map, new project, open folder, close tab |
| Alt+← / Alt+→, Ctrl+Tab / Ctrl+Shift+Tab, Alt+M | back / forward through the tabs visited, next / previous tab, back to the current map |
| Ctrl+Alt+S | project settings |

## Structures

**Structures** are reusable pieces of map: houses, bridges, ruins, lakes, rivers. Place them as often as you like. Placements stay linked, so editing a structure updates every copy on every map.

A structure has tiles, terrain, or both. Its terrain is painted on cell corners like a terrain layer and blends into whatever terrain is under it, so a lake drawn once sits seamlessly in grass, dirt or sand.

* **Structures window** (right-hand stripe):
  * the library, with thumbnails, *New empty*, Duplicate and Delete
  * a grid editor with two paint modes. **Tiles:** left paints with the tiles selected in the window's tileset, right erases. **Terrain:** left paints the chosen terrain (with a brush size), right erases.
  * *New structure from selection*, which turns a block of tileset tiles into a structure in one click
* **Capture structure** tool: drag a rectangle over the map. Its terrain and tiles become a new structure. The terrain along the edge counts as the surroundings and is left out, so a captured pond doesn't bring its grass with it.
* **Tools › New Structure from Stamp** (Ctrl+Shift+U): turns the current tile stamp into a structure. That's a selection in the Tiles palette, or tiles Alt+dragged off the map.
* **Structure layers** hold the placements:
  * **Place structure** tool (U): shows a preview under the pointer. Click places, drag moves, right-click removes.
  * Animated tiles keep animating, and wrapping maps work.
* **Tools › Bake Structures into Layers:** copies the placements into plain terrain and tile layers, for games that only read those. The structure layer is hidden afterwards. Undo brings it all back.
* **Storage:** the structures are saved in `tilesharp.project`. The JSON export lists each structure layer's definitions (tiles, terrain set and corners) and placements.

Editing a structure goes through the open map's undo history. Projects made with the earlier Structures plugin open unchanged.

## Plugins

The editor is built from extension points. The built-in layer types, tools, exporters and templates are registered the same way plugins register theirs.

* **Installing:** put a plugin folder (`plugin.json` plus its DLL) in the plugins folder; *Project Settings › Plugins* shows where. A project can also carry its own plugins in a `plugins/` folder, loaded once you trust the project.
* **Writing:** [PLUGINS.md](PLUGINS.md) covers the API. [`samples/CollisionPlugin`](samples/CollisionPlugin) is a complete example using every extension point.
* **Missing plugins:** layers whose plugin isn't installed are kept and saved back unchanged.
* **Browser:** the web version doesn't load plugins.

## Code

| Project | What |
|---|---|
| `TileSharp.Core` | No UI dependencies, and all unit-tested: <ul><li>project and map model, and their file formats: project, maps (with the v1 migration), terrain sets, surfaces, worlds and animation sidecars</li><li>layered renderer</li><li>terrain, tile and object editing, layer groups, templates, automapping and undo (`Editing/`)</li><li>structures (`Structures/`)</li><li>exporters (PNG, JSON, Tiled TMJ/TMX/Lua, CSV, Godot) and the Tiled importer (`Export/`)</li><li>the plugin registry for layer types, exporters, importers and templates (`Plugins/`)</li><li>a pure C# PNG codec (reads every standard PNG: palette, grayscale and 16-bit, interlaced)</li><li>sprite extraction: grids, sprite detection, trimming, strips and tile packing (`Imaging/Extraction.cs`)</li><li>the rule-based map generator (`Generation/`)</li><li>collision maps and their export (`Collisions/`)</li></ul> |
| `TileSharp` | The shared Avalonia UI: <ul><li>Studio theme and icon set (`Themes/`)</li><li>map canvas and tileset view (`Controls/`)</li><li>view models</li><li>workspace file access (desktop file system or browser folder handle)</li></ul> |
| `TileSharp.Desktop` / `TileSharp.Browser` | Desktop and WebAssembly heads. |
| `samples/CollisionPlugin` | A sample plugin: collision layer, brush, CSV export/import, template, commands and a tool window. |
| `TileSharp.Tests` | xUnit tests for the core, plus a headless test that drives the real editor and screenshots it. |

The editor draws the map with the same `MapRenderer` the exporters use, so what you see is exactly what gets exported.

**Big maps:** zoomed far out (when the view would need hundreds of chunks), the canvas shows an **overview** instead: one pixel per cell, in the average colours of the terrains, tiles, structures and sprites. Edits update only the 64 × 64-cell blocks they touch. At most 900 chunks (about 225 MB) stay cached; the ones shown longest ago are dropped first.

**Rendering:**

* The canvas shows the map as 256 px chunks, cached as bitmaps. Each chunk holds every layer, sprites included, in layer order. With parallax layers (and the preview on), each run of layers scrolling alike has chunks of its own, drawn where it has scrolled to.
* An edit marks only the chunks it touches. Each chunk keeps showing its old picture until the new one is ready.
* Chunks re-render in parallel on all cores, within a 12 ms budget per frame, nearest the pointer first. Panning, zooming and painting never block on a full redraw.
* Only a sprite being dragged, plus shapes and selection outlines, are drawn live. Avalonia composites everything on the GPU.
* `TileSharp.Core` is always built with optimizations, even in Debug, because its pixel loops are hot.

## License

TileSharp is under the [MIT License](LICENSE).
