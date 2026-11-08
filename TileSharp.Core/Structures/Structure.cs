using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Structures;

/// <summary>
/// A reusable piece of map: tiles, plus optional terrain (a lake, a dirt clearing...) painted on cell corners
/// like a terrain layer. Tile cells use the tile-layer encoding: 0 is empty, otherwise
/// (index into <see cref="Tilesets"/> + 1) &lt;&lt; 20 | tile id, with flip bits 31 (X) and 30 (Y).
/// Terrain corners are (Width + 1) x (Height + 1): 0 = none, n = terrain n - 1 of <see cref="TerrainSetId"/>.
/// The terrain is drawn first and the tiles on top, so a pond can have a jetty.
/// </summary>
public sealed class Structure
{
	public string Id { get; set; } = "";
	public string Name { get; set; } = "Structure";
	public int Width { get; private set; } = 1;
	public int Height { get; private set; } = 1;
	/// <summary>Project tileset ids the cells refer to by position.</summary>
	public List<string> Tilesets { get; } = new();
	public uint[] Cells { get; private set; } = [0];
	/// <summary>Terrain set of the corner grid (null: no terrain).</summary>
	public string? TerrainSetId { get; set; }
	public byte[] Corners { get; private set; } = new byte[4];

	public byte Corner(int x, int y) => x >= 0 && y >= 0 && x <= Width && y <= Height ? Corners[y * (Width + 1) + x] : (byte)0;

	public void SetCorner(int x, int y, byte value)
	{
		if (x >= 0 && y >= 0 && x <= Width && y <= Height)
			Corners[y * (Width + 1) + x] = value;
	}

	public bool HasTerrain => TerrainSetId != null && Corners.Any(c => c != 0);

	public uint this[int x, int y]
	{
		get => Cells[y * Width + x];
		set => Cells[y * Width + x] = value;
	}

	public int TileCount => Cells.Count(c => c != 0);

	/// <summary>Changes the size, keeping the top-left part (tiles and terrain).</summary>
	public void Resize(int width, int height)
	{
		width = Math.Clamp(width, 1, 256);
		height = Math.Clamp(height, 1, 256);
		var cells = new uint[width * height];
		for (int y = 0; y < Math.Min(height, Height); y++)
			for (int x = 0; x < Math.Min(width, Width); x++)
				cells[y * width + x] = this[x, y];
		var corners = new byte[(width + 1) * (height + 1)];
		for (int y = 0; y <= Math.Min(height, Height); y++)
			for (int x = 0; x <= Math.Min(width, Width); x++)
				corners[y * (width + 1) + x] = Corner(x, y);
		Width = width;
		Height = height;
		Cells = cells;
		Corners = corners;
	}

	/// <summary>A cell pointing at a project tileset tile (the tileset is added to <see cref="Tilesets"/> when needed).</summary>
	public uint MakeCell(string tilesetId, int tileId, bool flipX = false, bool flipY = false, bool flipD = false)
	{
		int i = Tilesets.IndexOf(tilesetId);
		if (i < 0)
		{
			Tilesets.Add(tilesetId);
			i = Tilesets.Count - 1;
		}
		return TileLayer.Make(i, tileId, flipX, flipY, flipD);
	}

	/// <summary>The project tileset a cell uses (null for empty cells).</summary>
	public string? TilesetOf(uint cell)
	{
		int i = TileLayer.SetOf(cell);
		return cell != 0 && i >= 0 && i < Tilesets.Count ? Tilesets[i] : null;
	}

	public Structure Clone(string id, string name)
	{
		var s = new Structure { Id = id, Name = name };
		s.Tilesets.AddRange(Tilesets);
		s.Width = Width;
		s.Height = Height;
		s.Cells = (uint[])Cells.Clone();
		s.TerrainSetId = TerrainSetId;
		s.Corners = (byte[])Corners.Clone();
		return s;
	}

	/// <summary>Takes over another structure's content (used by undo).</summary>
	public void CopyFrom(Structure other)
	{
		Name = other.Name;
		Width = other.Width;
		Height = other.Height;
		Tilesets.Clear();
		Tilesets.AddRange(other.Tilesets);
		Cells = (uint[])other.Cells.Clone();
		TerrainSetId = other.TerrainSetId;
		Corners = (byte[])other.Corners.Clone();
	}

	internal void Write(Utf8JsonWriter w)
	{
		w.WriteStartObject();
		w.WriteString("id", Id);
		w.WriteString("name", Name);
		w.WriteNumber("width", Width);
		w.WriteNumber("height", Height);
		w.WriteStartArray("tilesets");
		foreach (var t in Tilesets)
			w.WriteStringValue(t);
		w.WriteEndArray();
		var bytes = new byte[Cells.Length * 4];
		for (int i = 0; i < Cells.Length; i++)
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), Cells[i]);
		w.WriteString("cells", Convert.ToBase64String(bytes));
		if (TerrainSetId != null)
		{
			w.WriteString("terrainSet", TerrainSetId);
			w.WriteString("corners", Convert.ToBase64String(Corners));
		}
		w.WriteEndObject();
	}

	internal static Structure Read(JsonElement e)
	{
		var s = new Structure
		{
			Id = e.GetProperty("id").GetString() ?? "",
			Name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "Structure" : "Structure",
		};
		foreach (var t in e.GetProperty("tilesets").EnumerateArray())
			s.Tilesets.Add(t.GetString() ?? "");
		int w = e.GetProperty("width").GetInt32(), h = e.GetProperty("height").GetInt32();
		s.Resize(w, h);
		var bytes = Convert.FromBase64String(e.GetProperty("cells").GetString() ?? "");
		for (int i = 0; i < Math.Min(s.Cells.Length, bytes.Length / 4); i++)
			s.Cells[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
		if (e.TryGetProperty("terrainSet", out var set) && set.GetString() is { } setId)
		{
			s.TerrainSetId = setId;
			var corners = e.TryGetProperty("corners", out var c) ? Convert.FromBase64String(c.GetString() ?? "") : [];
			Array.Copy(corners, s.Corners, Math.Min(corners.Length, s.Corners.Length));
		}
		return s;
	}
}

/// <summary>
/// The project's structures, stored in tilesharp.project under the plugin's id. There is one library
/// per project; edits are saved with the project and re-render every map that places them.
/// </summary>
public sealed class StructureLibrary
{
	public const string DataKey = "tilesharp.structures";

	static readonly ConditionalWeakTable<Project, StructureLibrary> Libraries = new();

	readonly Project _project;

	StructureLibrary(Project project)
	{
		_project = project;
		if (project.PluginData.TryGetValue(DataKey, out var json))
		{
			try
			{
				using var doc = JsonDocument.Parse(json);
				foreach (var e in doc.RootElement.GetProperty("structures").EnumerateArray())
					Structures.Add(Structure.Read(e));
			}
			catch (Exception)
			{
				// unreadable data: start empty (the raw data stays until the next save)
			}
		}
	}

	public static StructureLibrary For(Project project) => Libraries.GetValue(project, p => new StructureLibrary(p));

	public List<Structure> Structures { get; } = new();

	/// <summary>Raised after structures were added, removed or edited.</summary>
	public event Action? Changed;

	public Structure? Find(string? id) => id == null ? null : Structures.FirstOrDefault(s => s.Id == id);

	public string NewId(string name) => Project.MakeId(name, Structures.Select(s => s.Id));

	/// <summary>Writes the library into the project (the editor saves it with the project) and notifies listeners.</summary>
	public void Save()
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms))
		{
			w.WriteStartObject();
			w.WriteNumber("version", 1);
			w.WriteStartArray("structures");
			foreach (var s in Structures)
				s.Write(w);
			w.WriteEndArray();
			w.WriteEndObject();
		}
		_project.PluginData[DataKey] = System.Text.Encoding.UTF8.GetString(ms.ToArray());
		Changed?.Invoke();
	}
}

/// <summary>Draws structure tiles (shared by the layer, the previews and the bake command).</summary>
public static class StructureDrawing
{
	/// <summary>
	/// Draws a structure with its top-left cell at pixel (x, y) of <paramref name="dst"/>. Tiles bigger than a cell
	/// hang up and to the right, as in tile layers. Animated tiles show the frame for <paramref name="time"/>.
	/// </summary>
	/// <param name="worldX">World pixel of <paramref name="dst"/>'s top-left: terrain textures are sampled in world space, so they line up with the map's terrain.</param>
	/// <param name="periodX">Texture period (the map's pixel width on wrapping maps), or 0.</param>
	public static void Draw(Image32 dst, Structure s, Project project, IMapAssets assets, int cellSize, int x, int y,
		long time = 0, Action<object, int>? animated = null, int worldX = 0, int worldY = 0, int periodX = 0, int periodY = 0)
	{
		// terrain first (blending out to nothing at its edges), tiles on top
		if (s.TerrainSetId != null && project.TerrainSet(s.TerrainSetId) is { Terrains.Count: > 0 } terrains)
		{
			int cx0 = Math.Max(0, (int)Math.Floor(-x / (double)cellSize)), cy0 = Math.Max(0, (int)Math.Floor(-y / (double)cellSize));
			int cx1 = Math.Min(s.Width - 1, (int)Math.Floor((dst.Width - 1 - x) / (double)cellSize));
			int cy1 = Math.Min(s.Height - 1, (int)Math.Floor((dst.Height - 1 - y) / (double)cellSize));
			if (cx0 <= cx1 && cy0 <= cy1)
				TerrainPainter.Paint(dst, worldX, worldY, terrains, assets, cellSize, cx0, cy0, cx1, cy1,
					s.Corner, (_, _) => true, (cx, cy) => (cx, cy), worldX + x, worldY + y, periodX, periodY, time, animated);
		}

		for (int cy = 0; cy < s.Height; cy++)
			for (int cx = 0; cx < s.Width; cx++)
			{
				uint cell = s[cx, cy];
				if (s.TilesetOf(cell) is not { } tsId || project.Tileset(tsId) is not { } set
				    || set.Source(TileLayer.TileOf(cell), assets, time, animated) is not { } src || assets.Image(src.Image) is not { } img)
					continue;
				dst.DrawRegion(img, src.X, src.Y, src.Width, src.Height,
					x + cx * cellSize, y + (cy + 1) * cellSize - src.Height,
					(cell & TileLayer.FlipX) != 0, (cell & TileLayer.FlipY) != 0, (cell & TileLayer.FlipD) != 0);
			}
	}

	/// <summary>The structure as a picture (for thumbnails), at the tilesets' own resolution.</summary>
	public static Image32 Picture(Structure s, Project project, IMapAssets assets, int defaultCell = 16)
	{
		int cell = s.Tilesets.Select(project.Tileset).OfType<Tileset>().Select(t => t.TileWidth).DefaultIfEmpty(defaultCell).Max();
		var img = new Image32(Math.Max(1, s.Width * cell), Math.Max(1, s.Height * cell));
		Draw(img, s, project, assets, cell, 0, 0);
		return img;
	}
}
