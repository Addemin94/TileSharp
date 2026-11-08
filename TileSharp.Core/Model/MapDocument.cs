using TileSharp.Core.Imaging;

namespace TileSharp.Core.Model;

public enum ObjectKind
{
	/// <summary>An image from a sprite library, anchored at its bottom centre.</summary>
	Sprite,
	/// <summary>A single position, e.g. a spawn point.</summary>
	Point,
	/// <summary>A centre and a radius, e.g. a trigger area.</summary>
	Circle,
	/// <summary>A top-left corner and a size.</summary>
	Rect,
	/// <summary>A closed outline: <see cref="MapObject.Points"/> relative to the object's position, e.g. a collision area.</summary>
	Polygon,
	/// <summary>An open path through <see cref="MapObject.Points"/> relative to the object's position, e.g. a patrol route.</summary>
	Polyline,
	/// <summary>An ellipse in the box at a top-left corner and a size.</summary>
	Ellipse,
	/// <summary>Text in the box at a top-left corner and a size: signs, notes, dialogue triggers.</summary>
	Text,
	/// <summary>
	/// Tiles of a tileset as one object (a single tile or a block, e.g. a 2 × 3 tree), anchored at its bottom
	/// centre like a sprite and drawn at <see cref="MapObject.Width"/> × <see cref="MapObject.Height"/>.
	/// </summary>
	Tile,
}

/// <summary>Horizontal alignment of a text object's lines.</summary>
public enum TextAlign { Left, Center, Right }

/// <summary>How an object layer's sprites and tiles are stacked.</summary>
public enum DrawOrder
{
	/// <summary>Further down the map is drawn in front (top-down games): the default.</summary>
	YSort,
	/// <summary>The layer's own order: later objects are drawn in front (raise and lower to change it).</summary>
	Manual,
}

public sealed class MapObject
{
	/// <summary>Unique within the map, never reused.</summary>
	public int Id { get; set; }
	public string Name { get; set; } = "";
	public ObjectKind Kind { get; set; } = ObjectKind.Sprite;
	/// <summary>Project-relative image path (Sprite objects).</summary>
	public string? Sprite { get; set; }
	public float X { get; set; }
	public float Y { get; set; }
	public bool Flip { get; set; }
	public float Radius { get; set; } = 32;
	public float Width { get; set; } = 32;
	public float Height { get; set; } = 32;
	/// <summary>
	/// What kind of thing it is for your game ("Enemy", "Door", "Chest"); exported as Tiled's class. Classes defined
	/// in the project give their properties' defaults.
	/// </summary>
	public string Class { get; set; } = "";
	/// <summary>
	/// Clockwise, in degrees, around the object's anchor: the bottom centre of sprites and tiles, the top-left of
	/// rects, ellipses and text, the origin of polygons and paths. Circles and points ignore it.
	/// </summary>
	public float Rotation { get; set; }
	/// <summary>Tile objects: the tileset and the top-left tile of the block, and the block's size in tiles.</summary>
	public string? Tileset { get; set; }
	public int Tile { get; set; }
	public int TilesWide { get; set; } = 1;
	public int TilesHigh { get; set; } = 1;
	/// <summary>Text objects.</summary>
	public string Text { get; set; } = "";
	public int FontSize { get; set; } = 12;
	public Rgba TextColor { get; set; } = new(255, 255, 255);
	public bool Bold { get; set; }
	public TextAlign Align { get; set; } = TextAlign.Left;
	/// <summary>Vertices of a polygon or polyline, relative to (X, Y); the first one is normally (0, 0).</summary>
	public List<System.Numerics.Vector2> Points { get; set; } = [];
	public PropertyBag Properties { get; set; } = new();
	/// <summary>The project template this object is an instance of (null: none).</summary>
	public string? Template { get; set; }
	/// <summary>
	/// An instance's fields that differ from its template ("name", "width", "prop:hp"...): they stay when the template
	/// changes; the rest follow it.
	/// </summary>
	public HashSet<string> Overrides { get; set; } = new();

	public bool HasPoints => Kind is ObjectKind.Polygon or ObjectKind.Polyline;
	/// <summary>Drawn from an image (sprites and tile objects), anchored at the bottom centre.</summary>
	public bool IsImage => Kind is ObjectKind.Sprite or ObjectKind.Tile;
	/// <summary>A box at a top-left corner with a size.</summary>
	public bool IsBox => Kind is ObjectKind.Rect or ObjectKind.Ellipse or ObjectKind.Text;
	public bool CanRotate => Kind is not (ObjectKind.Circle or ObjectKind.Point);

	public MapObject Clone()
	{
		var o = (MapObject)MemberwiseClone();
		o.Properties = Properties.Clone();
		o.Points = [..Points];
		o.Overrides = [..Overrides];
		return o;
	}

	/// <summary>Copies every field from <paramref name="other"/> (used by undo).</summary>
	public void CopyFrom(MapObject other)
	{
		Id = other.Id;
		Name = other.Name;
		Kind = other.Kind;
		Sprite = other.Sprite;
		X = other.X;
		Y = other.Y;
		Flip = other.Flip;
		Radius = other.Radius;
		Width = other.Width;
		Height = other.Height;
		Class = other.Class;
		Rotation = other.Rotation;
		Tileset = other.Tileset;
		Tile = other.Tile;
		TilesWide = other.TilesWide;
		TilesHigh = other.TilesHigh;
		Text = other.Text;
		FontSize = other.FontSize;
		TextColor = other.TextColor;
		Bold = other.Bold;
		Align = other.Align;
		Points = [..other.Points];
		Properties = other.Properties.Clone();
		Template = other.Template;
		Overrides = [..other.Overrides];
	}

	/// <summary>Same state in every field (for undo: did an edit change anything?).</summary>
	public bool SameAs(MapObject b) =>
		Name == b.Name && Kind == b.Kind && Sprite == b.Sprite && X == b.X && Y == b.Y && Flip == b.Flip
		&& Radius == b.Radius && Width == b.Width && Height == b.Height && Class == b.Class && Rotation == b.Rotation
		&& Tileset == b.Tileset && Tile == b.Tile && TilesWide == b.TilesWide && TilesHigh == b.TilesHigh
		&& Text == b.Text && FontSize == b.FontSize && TextColor == b.TextColor && Bold == b.Bold && Align == b.Align
		&& Points.SequenceEqual(b.Points) && Properties.SameAs(b.Properties) && Template == b.Template;

	/// <summary>Display label: the name, else the sprite file name, else the text, the class or the kind.</summary>
	public string Label => Name.Length > 0 ? Name
		: Kind == ObjectKind.Sprite && Sprite != null ? System.IO.Path.GetFileNameWithoutExtension(Sprite)
		: Kind == ObjectKind.Text && Text.Length > 0 ? (Text.Length > 20 ? Text[..20] + "…" : Text)
		: Class.Length > 0 ? Class
		: Kind == ObjectKind.Polyline ? "Path" : Kind.ToString();
}

public abstract class Layer
{
	public string Name { get; set; } = "Layer";
	public bool Visible { get; set; } = true;
	public bool Locked { get; set; }
	public float Opacity { get; set; } = 1f;
	public PropertyBag Properties { get; set; } = new();
	/// <summary>The group this layer is in (null: the map's top level). A group's layers sit right below it in the map's list.</summary>
	public GroupLayer? Parent { get; set; }
	/// <summary>Drawn this many pixels off its place.</summary>
	public int OffsetX { get; set; }
	public int OffsetY { get; set; }
	/// <summary>How fast the layer scrolls with the camera: 1 like the map, below 1 slower (far away), 0 not at all.</summary>
	public float ParallaxX { get; set; } = 1f;
	public float ParallaxY { get; set; } = 1f;
	/// <summary>A colour the layer's pixels are multiplied by (null: none).</summary>
	public Rgba? Tint { get; set; }

	public abstract string TypeName { get; }

	// what applies once the groups the layer is in are taken into account

	/// <summary>Shown: visible itself and in every group it's in.</summary>
	public bool IsShown => Visible && Parent?.IsShown != false;
	/// <summary>Locked itself or by a group it's in.</summary>
	public bool IsLocked => Locked || Parent?.IsLocked == true;
	public float TotalOpacity => Opacity * (Parent?.TotalOpacity ?? 1f);
	public (int x, int y) TotalOffset => Parent is { } p ? (OffsetX + p.TotalOffset.x, OffsetY + p.TotalOffset.y) : (OffsetX, OffsetY);
	public (float x, float y) TotalParallax => Parent is { } p ? (ParallaxX * p.TotalParallax.x, ParallaxY * p.TotalParallax.y) : (ParallaxX, ParallaxY);
	public bool HasParallax => TotalParallax is not (1f, 1f);

	/// <summary>Its tint combined with its groups' (null: none).</summary>
	public Rgba? TotalTint
	{
		get
		{
			var outer = Parent?.TotalTint;
			if (Tint is not { } t)
				return outer;
			if (outer is not { } o)
				return t;
			return new Rgba((byte)(t.R * o.R / 255), (byte)(t.G * o.G / 255), (byte)(t.B * o.B / 255), (byte)(t.A * o.A / 255));
		}
	}

	/// <summary>How many groups deep it is (0: top level).</summary>
	public int Depth => Parent == null ? 0 : Parent.Depth + 1;

	/// <summary>Whether this layer is <paramref name="group"/> or inside it, at any depth.</summary>
	public bool IsIn(Layer group)
	{
		for (Layer? l = this; l != null; l = l.Parent)
			if (l == group)
				return true;
		return false;
	}
}

/// <summary>
/// A folder of layers. Its visibility, lock, opacity, offset, parallax and tint apply to everything in it. In the map's
/// list (bottom first) its layers come right before it, so the group sits on top of them like a folder in the Layers panel.
/// </summary>
public sealed class GroupLayer : Layer
{
	public override string TypeName => "group";
	/// <summary>Folded up in the Layers panel (editor only).</summary>
	public bool Collapsed { get; set; }
}

/// <summary>
/// Terrain stored per cell <em>corner</em> (vertex): every cell derives its transitions from its
/// four corners, so any terrains of the layer's terrain set can meet anywhere.
/// 0 = nothing, n = terrain n - 1 of the set.
/// </summary>
public sealed class TerrainLayer : Layer
{
	public override string TypeName => "terrain";
	public string TerrainSetId { get; set; } = "";
	/// <summary>Row-major Map.CornersW x Map.CornersH.</summary>
	public byte[] Corners { get; set; } = [];
}

/// <summary>
/// Tiles from one or more tilesets, one per cell. A cell is 0 (empty) or
/// (local tileset index + 1) &lt;&lt; 20 | tile id, with bit 31 = flip X, bit 30 = flip Y and bit 29 = flip
/// diagonally (Tiled's flags: a diagonal flip and a horizontal one turn a tile 90° clockwise).
/// </summary>
public sealed class TileLayer : Layer
{
	public const uint FlipX = 0x80000000, FlipY = 0x40000000, FlipD = 0x20000000, Flips = FlipX | FlipY | FlipD;
	const int SetShift = 20;
	const uint IdMask = (1u << SetShift) - 1, SetMask = 0x1FF;

	public override string TypeName => "tiles";
	/// <summary>Project tileset ids this layer uses; cells refer to them by position.</summary>
	public List<string> Tilesets { get; } = new();
	/// <summary>Row-major Map.Width x Map.Height.</summary>
	public uint[] Cells { get; set; } = [];

	public static uint Make(int localTileset, int tileId, bool flipX = false, bool flipY = false, bool flipD = false) =>
		((uint)(localTileset + 1) << SetShift) | ((uint)tileId & IdMask) | (flipX ? FlipX : 0) | (flipY ? FlipY : 0) | (flipD ? FlipD : 0);

	/// <summary>A cell's flip bits.</summary>
	public static uint FlagsOf(uint cell) => cell & Flips;

	// Tiled's tables: the orientation (H << 2 | V << 1 | D) after turning a tile 90° clockwise or anticlockwise
	static readonly byte[] RightTurn = [5, 4, 1, 0, 7, 6, 3, 2], LeftTurn = [3, 2, 7, 6, 1, 0, 5, 4];

	/// <summary>The cell turned a quarter clockwise (or anticlockwise).</summary>
	public static uint Turned(uint cell, bool clockwise)
	{
		if (cell == 0)
			return 0;
		int mask = ((cell & FlipX) != 0 ? 4 : 0) | ((cell & FlipY) != 0 ? 2 : 0) | ((cell & FlipD) != 0 ? 1 : 0);
		mask = (clockwise ? RightTurn : LeftTurn)[mask];
		return (cell & ~Flips) | ((mask & 4) != 0 ? FlipX : 0) | ((mask & 2) != 0 ? FlipY : 0) | ((mask & 1) != 0 ? FlipD : 0);
	}

	/// <summary>Local tileset index of a non-empty cell (-1 for empty).</summary>
	public static int SetOf(uint cell) => (int)((cell >> SetShift) & SetMask) - 1;
	public static int TileOf(uint cell) => (int)(cell & IdMask);

	/// <summary>Local index of a project tileset, adding it to the layer when needed.</summary>
	public int LocalIndex(string tilesetId)
	{
		int i = Tilesets.IndexOf(tilesetId);
		if (i < 0)
		{
			Tilesets.Add(tilesetId);
			i = Tilesets.Count - 1;
		}
		return i;
	}
}

public sealed class ObjectLayer : Layer
{
	public override string TypeName => "objects";
	public List<MapObject> Objects { get; } = new();
	/// <summary>How sprites and tiles stack: by Y (top-down) or in the layer's order.</summary>
	public DrawOrder DrawOrder { get; set; } = DrawOrder.YSort;
}

/// <summary>A picture under or over the map, optionally repeated.</summary>
public sealed class ImageLayer : Layer
{
	public override string TypeName => "image";
	/// <summary>Project-relative image path. The layer's offset moves the picture inside the map.</summary>
	public string? Image { get; set; }
	public bool RepeatX { get; set; }
	public bool RepeatY { get; set; }
}

/// <summary>
/// A map: a grid size, per-axis wrapping, custom properties and a stack of layers (first = bottom).
/// A wrapping axis has Width (or Height) terrain vertices: the vertex past the last one is the first
/// one again, which makes that edge seamless. A non-wrapping axis has one more vertex and a hard edge.
/// </summary>
public sealed class MapDocument
{
	public string Id { get; set; } = "map";
	public string Name { get; set; } = "Untitled";
	public int Width { get; private set; }
	public int Height { get; private set; }
	public int TileSize { get; set; } = 16;
	/// <summary>Left and right edges join seamlessly.</summary>
	public bool WrapX { get; private set; }
	/// <summary>Top and bottom edges join seamlessly.</summary>
	public bool WrapY { get; private set; }
	/// <summary>Editor backdrop colour (not exported as pixels).</summary>
	public Rgba? Background { get; set; }
	public PropertyBag Properties { get; set; } = new();
	public List<Layer> Layers { get; } = new();
	public int NextObjectId { get; set; } = 1;

	public MapDocument(int width, int height, bool wrapX = false, bool wrapY = false)
	{
		if (width <= 0 || height <= 0)
			throw new ArgumentOutOfRangeException(nameof(width), "Map size must be positive");
		Width = width;
		Height = height;
		WrapX = wrapX;
		WrapY = wrapY;
	}

	public int CornersW => WrapX ? Width : Width + 1;
	public int CornersH => WrapY ? Height : Height + 1;
	public int PixelWidth => Width * TileSize;
	public int PixelHeight => Height * TileSize;

	public IEnumerable<T> LayersOf<T>() where T : Layer => Layers.OfType<T>();

	/// <summary>A layer's list range: the layers in it (when it's a group) followed by itself.</summary>
	public (int start, int end) BlockOf(Layer layer)
	{
		int end = Layers.IndexOf(layer), start = end;
		while (start > 0 && Layers[start - 1].IsIn(layer))
			start--;
		return (start, end);
	}

	/// <summary>The layers directly inside a group (or the top level for null), bottom first.</summary>
	public IEnumerable<Layer> ChildrenOf(GroupLayer? group) => Layers.Where(l => l.Parent == group);

	/// <summary>The parallax origin: when the camera is centred here, parallax layers sit where they are (the map's centre).</summary>
	public (float x, float y) ParallaxOrigin => (PixelWidth / 2f, PixelHeight / 2f);

	public IEnumerable<MapObject> AllObjects => Layers.OfType<ObjectLayer>().SelectMany(l => l.Objects);

	/// <summary>First object with this name in any object layer.</summary>
	public MapObject? FindObject(string name) => AllObjects.FirstOrDefault(o => o.Name == name);

	public ObjectLayer? LayerOf(MapObject obj) => Layers.OfType<ObjectLayer>().FirstOrDefault(l => l.Objects.Contains(obj));

	public TerrainLayer NewTerrainLayer(string name, string terrainSetId) =>
		new() { Name = name, TerrainSetId = terrainSetId, Corners = new byte[CornersW * CornersH] };

	public TileLayer NewTileLayer(string name) => new() { Name = name, Cells = new uint[Width * Height] };

	public MapObject NewObject(ObjectKind kind, float x, float y) => new() { Id = NextObjectId++, Kind = kind, X = x, Y = y };

	// ---- terrain vertices ----

	/// <summary>Maps a vertex coordinate onto the corner grid, wrapping on wrapping axes. False when it lies beyond a hard edge.</summary>
	public bool TryVertexIndex(int vx, int vy, out int index)
	{
		if (WrapX)
			vx = Image32.Mod(vx, Width);
		if (WrapY)
			vy = Image32.Mod(vy, Height);
		if (vx < 0 || vy < 0 || vx >= CornersW || vy >= CornersH)
		{
			index = -1;
			return false;
		}
		index = vy * CornersW + vx;
		return true;
	}

	/// <summary>Terrain at a vertex; wraps on wrapping axes and clamps at hard edges.</summary>
	public byte GetCorner(TerrainLayer layer, int vx, int vy) => GetCorner(layer.Corners, vx, vy);

	byte GetCorner(byte[] corners, int vx, int vy)
	{
		vx = WrapX ? Image32.Mod(vx, Width) : Math.Clamp(vx, 0, Width);
		vy = WrapY ? Image32.Mod(vy, Height) : Math.Clamp(vy, 0, Height);
		return corners[vy * CornersW + vx];
	}

	// ---- tile cells ----

	/// <summary>Maps a cell onto the grid, wrapping on wrapping axes. False beyond a hard edge.</summary>
	public bool TryCellIndex(int cx, int cy, out int index)
	{
		if (WrapX)
			cx = Image32.Mod(cx, Width);
		if (WrapY)
			cy = Image32.Mod(cy, Height);
		if (cx < 0 || cy < 0 || cx >= Width || cy >= Height)
		{
			index = -1;
			return false;
		}
		index = cy * Width + cx;
		return true;
	}

	public uint GetTile(TileLayer layer, int cx, int cy) => TryCellIndex(cx, cy, out int i) ? layer.Cells[i] : 0;

	/// <summary>Is cell (cx, cy) part of the map? Always true along wrapping axes.</summary>
	public bool HasCell(int cx, int cy) =>
		(WrapX || (cx >= 0 && cx < Width)) && (WrapY || (cy >= 0 && cy < Height));

	// ---- structure changes ----

	/// <summary>
	/// Switches wrapping per axis. Terrain corner grids are resampled so the map looks identical
	/// right after the switch: turning wrap off adds a column/row copying the opposite edge,
	/// turning it on drops that extra line.
	/// </summary>
	public void SetWrap(bool wrapX, bool wrapY)
	{
		if (wrapX == WrapX && wrapY == WrapY)
			return;
		foreach (var layer in Layers)
			Plugins.Registry.For(layer).BeforeWrapChange(layer, this, wrapX, wrapY);
		WrapX = wrapX;
		WrapY = wrapY;
	}

	/// <summary>
	/// Changes the map size, keeping content anchored at (offsetX, offsetY) cells into the new grid.
	/// Every layer type moves its own content (objects move along with the offset).
	/// </summary>
	public void Resize(int width, int height, int offsetX = 0, int offsetY = 0)
	{
		if (width <= 0 || height <= 0)
			throw new ArgumentOutOfRangeException(nameof(width), "Map size must be positive");
		int oldW = Width, oldH = Height;
		Width = width;
		Height = height;
		foreach (var layer in Layers)
			Plugins.Registry.For(layer).AfterResize(layer, this, oldW, oldH, offsetX, offsetY);
	}

	/// <summary>Wraps a map-pixel position into [0, size) along the wrapping axes.</summary>
	public (float x, float y) WrapPosition(float x, float y)
	{
		static float M(float v, float n) => ((v % n) + n) % n;
		return (WrapX ? M(x, PixelWidth) : x, WrapY ? M(y, PixelHeight) : y);
	}

	/// <summary>Shortest offset along an axis (wrapping axes take the short way round).</summary>
	public static double Delta(bool wraps, double d, int size)
	{
		if (!wraps)
			return d;
		d %= size;
		if (d > size / 2.0)
			d -= size;
		if (d < -size / 2.0)
			d += size;
		return d;
	}

	public double DeltaX(double d) => Delta(WrapX, d, PixelWidth);
	public double DeltaY(double d) => Delta(WrapY, d, PixelHeight);
}
