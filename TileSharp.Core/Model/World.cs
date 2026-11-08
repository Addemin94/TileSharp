using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>A map placed in a world, at a position in pixels.</summary>
public sealed class WorldMap
{
	/// <summary>Project-relative map path.</summary>
	public string Path { get; set; } = "";
	public int X { get; set; }
	public int Y { get; set; }
}

/// <summary>Maps laid out side by side: a level's rooms, an overworld's regions. Each world is its own file.</summary>
public sealed class World
{
	public string Name { get; set; } = "World";
	public List<WorldMap> Maps { get; } = new();

	public World Clone()
	{
		var w = new World { Name = Name };
		w.Maps.AddRange(Maps.Select(m => new WorldMap { Path = m.Path, X = m.X, Y = m.Y }));
		return w;
	}
}

/// <summary>Reads and writes world files (<c>*.tsworld</c>), and Tiled's <c>.world</c> files for exports.</summary>
public static class WorldFile
{
	public const string Extension = ".tsworld";
	public const string Format = "tilesharp-world";
	/// <summary>Where new worlds go.</summary>
	public const string Folder = "worlds";

	public static byte[] Write(World world)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			w.WriteString("name", world.Name);
			w.WriteStartArray("maps");
			foreach (var m in world.Maps)
			{
				w.WriteStartObject();
				w.WriteString("map", m.Path);
				w.WriteNumber("x", m.X);
				w.WriteNumber("y", m.Y);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	public static World Read(byte[] json)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp world (format '{f}')");
		var world = new World { Name = Json.Str(r, "name") ?? "World" };
		foreach (var m in Json.Array(r, "maps"))
			if (Json.Str(m, "map") is { Length: > 0 } path)
				world.Maps.Add(new WorldMap { Path = path, X = Json.Int(m, "x", 0), Y = Json.Int(m, "y", 0) });
		return world;
	}

	/// <summary>
	/// Tiled's world file: each map's exported file (relative to the world file), position and size.
	/// <paramref name="maps"/> gives each map's exported path and size, or null for maps not exported.
	/// </summary>
	public static byte[] WriteTiled(World world, string worldPath, Func<WorldMap, (string path, int width, int height)?> maps)
	{
		var dir = worldPath.Contains('/') ? worldPath[..worldPath.LastIndexOf('/')] : "";
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("type", "world");
			w.WriteBoolean("onlyShowAdjacentMaps", false);
			w.WriteStartArray("maps");
			foreach (var m in world.Maps)
			{
				if (maps(m) is not var (path, width, height))
					continue;
				w.WriteStartObject();
				w.WriteString("fileName", Export.TiledExport.Relative(dir, path));
				w.WriteNumber("x", m.X);
				w.WriteNumber("y", m.Y);
				w.WriteNumber("width", width);
				w.WriteNumber("height", height);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}
}
