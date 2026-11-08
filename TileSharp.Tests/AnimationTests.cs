using System.Collections.Concurrent;
using System.Text.Json;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Tests;

public class AnimationTests
{
	static readonly Rgba Red = new(255, 0, 0), Blue = new(0, 0, 255), Green = new(0, 255, 0);

	/// <summary>A 3-tile tileset (red, blue, green) where tile 0 animates red → blue, and a 2-frame sprite sheet.</summary>
	static (Project project, AssetCache assets) Setup()
	{
		var project = new Project();
		var tiles = new Tileset { Id = "t", Image = "t.png", TileWidth = 4, TileHeight = 4 };
		var anim = new TileAnimation();
		anim.Frames.Add(new AnimationFrame(0, 100));
		anim.Frames.Add(new AnimationFrame(1, 300));
		tiles.Animations[0] = anim;
		project.Tilesets.Add(tiles);
		project.SpriteSheets.Add(new SpriteSheet { Path = "s.png", FrameWidth = 2, FrameHeight = 3, Durations = [50, 50] });

		var assets = new AssetCache();
		var img = new Image32(12, 4);
		for (int y = 0; y < 4; y++)
			for (int x = 0; x < 12; x++)
				img.Set(x, y, x < 4 ? Red : x < 8 ? Blue : Green);
		assets.Set("t.png", img);
		var sheet = new Image32(4, 3);
		for (int y = 0; y < 3; y++)
			for (int x = 0; x < 4; x++)
				sheet.Set(x, y, x < 2 ? Red : Green);
		assets.Set("s.png", sheet);
		return (project, assets);
	}

	[Fact]
	public void Frame_index_loops_over_durations()
	{
		int[] d = [100, 300];
		Assert.Equal(0, Animation.FrameIndex(d, 0));
		Assert.Equal(0, Animation.FrameIndex(d, 99));
		Assert.Equal(1, Animation.FrameIndex(d, 100));
		Assert.Equal(1, Animation.FrameIndex(d, 399));
		Assert.Equal(0, Animation.FrameIndex(d, 400));
		Assert.Equal(0, Animation.FrameIndex([], 1234));
	}

	[Fact]
	public void Animated_tiles_and_sprites_render_the_frame_for_the_time_and_report_it()
	{
		var (project, assets) = Setup();
		var map = new MapDocument(2, 2) { TileSize = 4 };
		var tiles = map.NewTileLayer("Tiles");
		tiles.Cells[0] = TileLayer.Make(tiles.LocalIndex("t"), 0);
		map.Layers.Add(tiles);
		var objects = new ObjectLayer();
		var o = map.NewObject(ObjectKind.Sprite, 6, 8);
		o.Sprite = "s.png";
		objects.Objects.Add(o);
		map.Layers.Add(objects);
		var r = new MapRenderer(map, project, assets);

		var seen = new ConcurrentDictionary<object, int>();
		var img = r.RenderMap(new RenderOptions { IncludeObjects = true, Time = 0, Animated = (k, f) => seen[k] = f });
		Assert.Equal(Red, img.Get(1, 1));
		Assert.Equal(Red, img.Get(6, 6));   // sprite frame 0, 2 x 3 px anchored bottom-centre at (6, 8)
		Assert.Equal(0, img.Get(4, 6).A);   // only one frame wide
		Assert.Equal(2, seen.Count);

		img = r.RenderMap(new RenderOptions { IncludeObjects = true, Time = 150 });
		Assert.Equal(Blue, img.Get(1, 1));
		Assert.Equal(Green, img.Get(6, 6));
		Assert.Equal((2, 3), project.SpriteSize("s.png", _ => (99, 99)));
	}

	[Fact]
	public void Animations_round_trip_and_export()
	{
		var (project, assets) = Setup();
		var back = ProjectFile.Read(ProjectFile.Write(project));
		Assert.Equal(ProjectFile.Write(project), ProjectFile.Write(back));
		Assert.Equal(300, back.Tileset("t")!.Animations[0].Frames[1].Duration);
		Assert.Equal([50, 50], back.SpriteSheet("s.png")!.Durations);

		var map = new MapDocument(2, 2) { TileSize = 4, Id = "m" };
		var tiles = map.NewTileLayer("Tiles");
		tiles.Cells[0] = TileLayer.Make(tiles.LocalIndex("t"), 0);
		map.Layers.Add(tiles);
		var objects = new ObjectLayer();
		var o = map.NewObject(ObjectKind.Sprite, 6, 8);
		o.Sprite = "s.png";
		objects.Objects.Add(o);
		map.Layers.Add(objects);

		using var json = JsonDocument.Parse(Exporter.WriteJson(map, project, assets));
		var anim = json.RootElement.GetProperty("tilesets")[0].GetProperty("animations")[0];
		Assert.Equal(1, anim.GetProperty("frames")[1].GetProperty("tileId").GetInt32());
		Assert.Equal(2, json.RootElement.GetProperty("spriteSheets")[0].GetProperty("frameWidth").GetInt32());

		var profile = new ExportProfile();
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Tiled, Path = "m.tmj" });
		var tmj = Exporter.Run(profile, map, project, assets).First(f => f.Path == "m.tmj");
		using var tiled = JsonDocument.Parse(tmj.Data);
		var tile = tiled.RootElement.GetProperty("tilesets")[0].GetProperty("tiles")[0];
		Assert.Equal(300, tile.GetProperty("animation")[1].GetProperty("duration").GetInt32());
		var obj = tiled.RootElement.GetProperty("layers")[1].GetProperty("objects")[0];
		Assert.Equal((2, 3), (obj.GetProperty("width").GetInt32(), obj.GetProperty("height").GetInt32()));
	}
}
