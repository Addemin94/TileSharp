using System.Globalization;
using System.Text;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Export;

/// <summary>
/// A Godot 4 scene (<c>.tscn</c>): a TileMapLayer per tile layer with a TileSet resource for the tilesets, a Sprite2D for
/// each terrain and image layer (baked to a PNG), and the objects as nodes (sprites as Sprite2D, text as Label, shapes as
/// Marker2D) with their class, size and properties as metadata. Groups become Node2D with their offset and tint.
/// Paths are <c>res://</c> paths of the TileSharp project, so keep it inside (or as) the Godot project.
/// </summary>
public static class GodotExport
{
	static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

	static string Str(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

	/// <summary>A node name Godot accepts, unique among its siblings.</summary>
	static string NodeName(string name, HashSet<string> taken)
	{
		var clean = new string(name.Select(c => c is '.' or ':' or '@' or '/' or '"' or '%' ? '_' : c).ToArray()).Trim();
		if (clean.Length == 0)
			clean = "Node";
		var n = clean;
		for (int i = 2; !taken.Add(n); i++)
			n = $"{clean}{i}";
		return n;
	}

	public static IEnumerable<ExportFile> Write(string path, MapDocument map, Project project, IMapAssets mapAssets, MapRenderer renderer)
	{
		var assets = ProjectAssets.For(mapAssets, project);
		var dir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
		var stem = System.IO.Path.GetFileNameWithoutExtension(path);
		var files = new List<ExportFile>();
		var ext = new List<(string type, string path)>();
		int Ext(string type, string p)
		{
			int i = ext.FindIndex(e => e.path == p);
			if (i < 0)
			{
				ext.Add((type, p));
				i = ext.Count - 1;
			}
			return i + 1;
		}

		// ---- the tileset resource: an atlas source per grid tileset the tile layers use
		var grid = map.LayersOf<TileLayer>().SelectMany(l => l.Tilesets).Distinct()
			.Select(project.Tileset).OfType<Tileset>().Where(s => !s.IsCollection && assets.Image(s.Image) != null).ToList();
		var sourceOf = grid.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
		(int x, int y) Atlas(Tileset s, int tile)
		{
			var (px, py) = s.TilePosition(tile, assets.Image(s.Image)!.Width);
			return ((px - s.Margin) / (s.TileWidth + s.Spacing), (py - s.Margin) / (s.TileHeight + s.Spacing));
		}
		string? tilesetPath = null;
		if (grid.Count > 0)
		{
			var used = grid.ToDictionary(s => s.Id, _ => new SortedSet<(int, int)>());
			foreach (var l in map.LayersOf<TileLayer>())
				foreach (var c in l.Cells)
					if (c != 0 && TileLayer.SetOf(c) is var si && si < l.Tilesets.Count && used.TryGetValue(l.Tilesets[si], out var set))
						set.Add(Atlas(project.Tileset(l.Tilesets[si])!, TileLayer.TileOf(c)));
			var res = new StringBuilder();
			res.Append($"[gd_resource type=\"TileSet\" load_steps={grid.Count * 2 + 1} format=3]\n\n");
			for (int i = 0; i < grid.Count; i++)
				res.Append($"[ext_resource type=\"Texture2D\" path=\"res://{grid[i].Image}\" id=\"{i + 1}\"]\n");
			for (int i = 0; i < grid.Count; i++)
			{
				var s = grid[i];
				res.Append($"\n[sub_resource type=\"TileSetAtlasSource\" id=\"Atlas{i}\"]\ntexture = ExtResource(\"{i + 1}\")\n");
				res.Append($"texture_region_size = Vector2i({s.TileWidth}, {s.TileHeight})\n");
				if (s.Margin != 0)
					res.Append($"margins = Vector2i({s.Margin}, {s.Margin})\n");
				if (s.Spacing != 0)
					res.Append($"separation = Vector2i({s.Spacing}, {s.Spacing})\n");
				foreach (var (ax, ay) in used[s.Id])
					res.Append($"{ax}:{ay}/0 = 0\n");
			}
			res.Append($"\n[resource]\ntile_size = Vector2i({map.TileSize}, {map.TileSize})\n");
			for (int i = 0; i < grid.Count; i++)
				res.Append($"sources/{i} = SubResource(\"Atlas{i}\")\n");
			tilesetPath = $"{dir}{stem}_tileset.tres";
			files.Add(new ExportFile(tilesetPath, Encoding.UTF8.GetBytes(res.ToString())));
		}

		// ---- the scene's nodes, bottom layer first (Godot draws later siblings on top)
		var nodes = new StringBuilder();
		var taken = new Dictionary<string, HashSet<string>>();
		string Node(string name, string type, string parent)
		{
			var key = parent;
			if (!taken.TryGetValue(key, out var set))
				taken[key] = set = new HashSet<string>();
			var n = NodeName(name, set);
			nodes.Append($"\n[node name={Str(n)} type=\"{type}\" parent={Str(parent)}]\n");
			return parent == "." ? n : $"{parent}/{n}";
		}
		void Look(Layer l)
		{
			if (!l.Visible)
				nodes.Append("visible = false\n");
			if (l.OffsetX != 0 || l.OffsetY != 0)
				nodes.Append($"position = Vector2({l.OffsetX}, {l.OffsetY})\n");
			var tint = l.Tint ?? new Rgba(255, 255, 255);
			if (l.Opacity < 1 || l.Tint != null)
				nodes.Append($"modulate = Color({F(tint.R / 255.0)}, {F(tint.G / 255.0)}, {F(tint.B / 255.0)}, {F(tint.A / 255.0 * l.Opacity)})\n");
			Meta(l.Properties);
		}
		void Meta(PropertyBag props)
		{
			foreach (var p in project.Effective(props, null))
				nodes.Append($"metadata/{p.Name.Replace(' ', '_')} = {Value(p)}\n");
		}
		var gids = Exporter.GlobalTilesets(map, project, assets);

		void Layers(GroupLayer? parentLayer, string parent)
		{
			foreach (var layer in map.ChildrenOf(parentLayer))
				switch (layer)
				{
					case GroupLayer g:
					{
						var n = Node(g.Name, "Node2D", parent);
						Look(g);
						Layers(g, n);
						break;
					}
					case TileLayer tl when tilesetPath != null:
					{
						Node(tl.Name, "TileMapLayer", parent);
						Look(tl);
						nodes.Append($"tile_set = ExtResource(\"{Ext("TileSet", "res://" + tilesetPath)}\")\n");
						var data = new List<byte> { 0, 0 }; // format 0
						void Short(int v) => data.AddRange(BitConverter.GetBytes((short)v));
						for (int y = 0; y < map.Height; y++)
							for (int x = 0; x < map.Width; x++)
							{
								uint c = tl.Cells[y * map.Width + x];
								if (c == 0 || TileLayer.SetOf(c) is var si && si >= tl.Tilesets.Count || !sourceOf.TryGetValue(tl.Tilesets[TileLayer.SetOf(c)], out var source))
									continue;
								var (ax, ay) = Atlas(project.Tileset(tl.Tilesets[TileLayer.SetOf(c)])!, TileLayer.TileOf(c));
								// flips ride on the alternative tile id, as Godot 4 keeps them
								int alt = ((c & TileLayer.FlipX) != 0 ? 4096 : 0) | ((c & TileLayer.FlipY) != 0 ? 8192 : 0) | ((c & TileLayer.FlipD) != 0 ? 16384 : 0);
								Short(x);
								Short(y);
								Short(source);
								Short(ax);
								Short(ay);
								Short(alt);
							}
						nodes.Append($"tile_map_data = PackedByteArray({string.Join(", ", data)})\n");
						break;
					}
					case ObjectLayer ol:
					{
						var n = Node(ol.Name, "Node2D", parent);
						Look(ol);
						if (ol.DrawOrder == DrawOrder.YSort)
							nodes.Append("y_sort_enabled = true\n");
						foreach (var o in ol.Objects)
							Object(o, n);
						break;
					}
					default:
					{
						// terrain, image and plugin layers: drawn into a picture of their own
						var png = $"{dir}{stem}.{Project.MakeId(layer.Name, [])}.png";
						files.Add(new ExportFile(png, Png.Encode(renderer.RenderMap(new RenderOptions { Layers = l => ReferenceEquals(l, layer), Plain = true }))));
						Node(layer.Name, "Sprite2D", parent);
						Look(layer);
						nodes.Append($"texture = ExtResource(\"{Ext("Texture2D", "res://" + png)}\")\ncentered = false\n");
						break;
					}
				}
		}

		void Object(MapObject o, string parent)
		{
			string name = o.Name.Length > 0 ? o.Name : $"{o.Kind}{o.Id}";
			var props = project.Effective(o.Properties, o.Class);
			void Common()
			{
				nodes.Append($"position = Vector2({F(o.X)}, {F(o.Y)})\n");
				if (o.Rotation != 0 && o.CanRotate)
					nodes.Append($"rotation = {F(o.Rotation * Math.PI / 180)}\n");
				nodes.Append($"metadata/id = {o.Id}\n");
				if (o.Class.Length > 0)
					nodes.Append($"metadata/class = {Str(o.Class)}\n");
				foreach (var p in props)
					nodes.Append($"metadata/{p.Name.Replace(' ', '_')} = {Value(p)}\n");
			}
			if (MapRenderer.ImageSource(o, project, assets, 0) is { } src)
			{
				Node(name, "Sprite2D", parent);
				Common();
				nodes.Append($"texture = ExtResource(\"{Ext("Texture2D", "res://" + src.image)}\")\ncentered = false\n");
				// it stands on its bottom middle, as in the editor
				double sx = src.size.w / Math.Max(1, src.src.w), sy = src.size.h / Math.Max(1, src.src.h);
				nodes.Append($"offset = Vector2({F(-src.src.w / 2.0)}, {F(-src.src.h)})\n");
				if (Math.Abs(sx - 1) > 1e-6 || Math.Abs(sy - 1) > 1e-6)
					nodes.Append($"scale = Vector2({F(sx)}, {F(sy)})\n");
				if (src.src.x != 0 || src.src.y != 0 || assets.Image(src.image) is { } img && (img.Width != src.src.w || img.Height != src.src.h))
					nodes.Append($"region_enabled = true\nregion_rect = Rect2({src.src.x}, {src.src.y}, {src.src.w}, {src.src.h})\n");
				if (o.Flip)
					nodes.Append("flip_h = true\n");
				return;
			}
			if (o.Kind == ObjectKind.Text)
			{
				Node(name, "Label", parent);
				Common();
				nodes.Append($"offset_right = {F(o.Width)}\noffset_bottom = {F(o.Height)}\ntext = {Str(o.Text)}\n");
				nodes.Append($"theme_override_font_sizes/font_size = {o.FontSize}\n");
				nodes.Append($"theme_override_colors/font_color = Color({F(o.TextColor.R / 255.0)}, {F(o.TextColor.G / 255.0)}, {F(o.TextColor.B / 255.0)}, {F(o.TextColor.A / 255.0)})\n");
				return;
			}
			// shapes: a marker where they are, their shape as metadata for your scripts
			Node(name, "Marker2D", parent);
			Common();
			nodes.Append($"metadata/kind = {Str(o.Kind.ToString().ToLowerInvariant())}\n");
			switch (o.Kind)
			{
				case ObjectKind.Circle:
					nodes.Append($"metadata/radius = {F(o.Radius)}\n");
					break;
				case ObjectKind.Rect or ObjectKind.Ellipse:
					nodes.Append($"metadata/size = Vector2({F(o.Width)}, {F(o.Height)})\n");
					break;
				case ObjectKind.Polygon or ObjectKind.Polyline:
					nodes.Append($"metadata/points = PackedVector2Array({string.Join(", ", o.Points.Select(p => $"{F(p.X)}, {F(p.Y)}"))})\n");
					break;
			}
		}

		Layers(null, ".");
		var scene = new StringBuilder();
		scene.Append($"[gd_scene load_steps={ext.Count + 1} format=3]\n\n");
		for (int i = 0; i < ext.Count; i++)
			scene.Append($"[ext_resource type=\"{ext[i].type}\" path=\"{ext[i].path}\" id=\"{i + 1}\"]\n");
		scene.Append($"\n[node name={Str(NodeName(map.Name, []))} type=\"Node2D\"]\n");
		scene.Append($"metadata/map_id = {Str(map.Id)}\nmetadata/size = Vector2i({map.Width}, {map.Height})\nmetadata/cell_size = {map.TileSize}\n");
		foreach (var p in map.Properties)
			scene.Append($"metadata/{p.Name.Replace(' ', '_')} = {Value(p)}\n");
		scene.Append(nodes);
		files.Insert(0, new ExportFile(path, Encoding.UTF8.GetBytes(scene.ToString())));
		return files;
	}

	/// <summary>A property as a Godot value: numbers, bools, colours, strings (classes as dictionaries).</summary>
	static string Value(Property p)
	{
		var inv = CultureInfo.InvariantCulture;
		switch (p.Type)
		{
			case PropertyType.Int or PropertyType.Object when long.TryParse(p.Value, NumberStyles.Integer, inv, out var i):
				return i.ToString(inv);
			case PropertyType.Float when double.TryParse(p.Value, NumberStyles.Float, inv, out var f):
				return F(f);
			case PropertyType.Bool:
				return p.Value == "true" ? "true" : "false";
			case PropertyType.Color:
			{
				var c = Rgba.Parse(p.Value);
				return $"Color({F(c.R / 255.0)}, {F(c.G / 255.0)}, {F(c.B / 255.0)}, {F(c.A / 255.0)})";
			}
			case PropertyType.Class:
				return "{" + string.Join(", ", p.Members.Select(m => $"{Str(m.Name)}: {Value(m)}")) + "}";
			case PropertyType.Enum when p.Value.Contains(','):
				return "[" + string.Join(", ", p.Value.Split(',').Select(Str)) + "]";
			default:
				return Str(p.Value);
		}
	}
}

internal sealed class GodotExporter : IExporter
{
	public string Id => "godot";
	public string DisplayName => "Godot scene (.tscn)";
	public string Description => "a Godot 4 scene: TileMapLayers, a TileSet, sprites and markers";
	public string DefaultPath => "export/godot/{map}.tscn";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => GodotExport.Write(ctx.Path, ctx.Map, ctx.Project, ctx.Assets, ctx.Renderer);
}
