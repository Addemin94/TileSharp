using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>The animated terrain style (once "liquid") and animated textures: frames drawn in the pixel editor.</summary>
public class AnimatedTerrainTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Red = new(200, 30, 30), Blue = new(30, 30, 200);

	[Fact]
	public void Old_liquid_terrains_load_as_animated_and_animations_have_sidecars()
	{
		var old = """
		          { "id": "s", "name": "S", "terrains": [ { "name": "Water", "style": "liquid", "color": "#3366aa", "animated": false } ] }
		          """;
		var water = TerrainSetFile.Read(System.Text.Encoding.UTF8.GetBytes(old)).Terrains[0];
		Assert.Equal(TerrainStyle.Animated, water.Style);
		Assert.False(water.Waves);

		var set = new TerrainSet { Id = "s", Name = "S" };
		set.Terrains.Add(new TerrainDef { Name = "Lava", Style = TerrainStyle.Animated, Texture = "lava.png" });
		var text = System.Text.Encoding.UTF8.GetString(TerrainSetFile.Write(set));
		Assert.Contains("\"style\": \"animated\"", text);
		Assert.DoesNotContain("waves", text); // only written when off

		// an image's animation is its sidecar: lava.png -> lava.anim.json
		var sheet = new SpriteSheet { Path = "art/lava.png", FrameWidth = 16, FrameHeight = 8, Durations = [100, 150, 200] };
		Assert.Equal("art/lava.anim.json", AnimationFile.PathFor(sheet.Path));
		Assert.Equal("art/lava.png", AnimationFile.ImageFor("art/lava.anim.json"));
		var back = AnimationFile.Read(AnimationFile.Write(sheet), "art/lava.png");
		Assert.Equal([100, 150, 200], back.Durations);
		Assert.Equal((16, 8), (back.FrameWidth, back.FrameHeight));
		Assert.True(back.InOwnFile);

		// a project's files: the project file no longer lists animations, each has its sidecar
		var project = Project.CreateDefault("P");
		project.SpriteSheets.Add(sheet);
		var files = ProjectFile.Files(project);
		Assert.Contains(files, f => f.Path == "art/lava.anim.json");
		Assert.Empty(ProjectFile.Read(files[0].Data).SpriteSheets);
	}

	[Fact]
	public async Task Sidecars_are_read_written_moved_and_old_project_animations_move_out()
	{
		var root = Path.Combine(Path.GetTempPath(), "tilesharp-sidecar-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(root);
		// an older project: the animation lives in the project file
		var old = Project.CreateDefault("Old");
		old.SpriteSheets.Add(new SpriteSheet { Path = "art/fire.png", FrameWidth = 8, FrameHeight = 8, Durations = [100, 100] });
		await File.WriteAllBytesAsync(Path.Combine(root, Project.FileName), ProjectFile.Write(old));
		var session = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.True(session.IsDirty);
		await session.SaveAsync();
		Assert.True(File.Exists(Path.Combine(root, "art", "fire.anim.json")));
		Assert.DoesNotContain("fire", await File.ReadAllTextAsync(Path.Combine(root, Project.FileName)));

		// reopened: it comes from the sidecar; the assets know it (that's how maps animate it)
		var again = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.False(again.IsDirty);
		Assert.Equal([100, 100], again.Project.SpriteSheet("art/fire.png")!.Durations);
		Assert.Same(again.Project.SpriteSheet("art/fire.png"), again.Assets.Animation("art/fire.png"));

		// changed, moved and removed: the sidecars follow with the next save
		var fire = again.Project.SpriteSheet("art/fire.png")!;
		fire.Durations = [50, 60, 70];
		fire.Path = "art/flame.png";
		again.MarkChanged();
		await again.SaveAsync();
		Assert.False(File.Exists(Path.Combine(root, "art", "fire.anim.json")));
		Assert.Equal([50, 60, 70], AnimationFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, "art", "flame.anim.json")), "art/flame.png").Durations);
		again.Project.SpriteSheets.Clear();
		again.MarkChanged();
		await again.SaveAsync();
		Assert.False(File.Exists(Path.Combine(root, "art", "flame.anim.json")));
	}

	/// <summary>A 3 x 3 map of one terrain, whose 32 x 16 texture is a red frame then a blue one.</summary>
	static (MapDocument map, Project project, AssetCache assets, TerrainDef def) Field(TerrainStyle style)
	{
		var project = new Project();
		var def = new TerrainDef { Name = "T", Style = style, Texture = "anim.png", Color = new Rgba(0, 0, 0) };
		project.SpriteSheets.Add(new SpriteSheet { Path = "anim.png", FrameWidth = 16, FrameHeight = 16, Durations = [100, 100] });
		var set = new TerrainSet { Id = "s" };
		set.Terrains.Add(def);
		project.TerrainSets.Add(set);
		var map = new MapDocument(3, 3) { TileSize = 16 };
		var layer = map.NewTerrainLayer("Ground", "s");
		Array.Fill(layer.Corners, (byte)1);
		map.Layers.Add(layer);
		var tex = new Image32(32, 16);
		for (int y = 0; y < 16; y++)
			for (int x = 0; x < 32; x++)
				tex.Set(x, y, x < 16 ? Red : Blue);
		var assets = new AssetCache();
		assets.Set("anim.png", tex);
		return (map, project, assets, def);
	}

	[Fact]
	public void Texture_frames_play_over_time()
	{
		var (map, project, assets, def) = Field(TerrainStyle.Texture);
		var seen = new List<(object key, int frame)>();
		var first = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Time = 0, Animated = (k, f) => seen.Add((k, f)) });
		var second = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Time = 150 });
		Assert.Equal(Red, first.Get(20, 20));
		Assert.Equal(Blue, second.Get(20, 20));
		Assert.Contains(seen, s => s.key == project.SpriteSheet("anim.png") && s.frame == 0); // the editor knows to redraw when the frame changes
		// without frames the whole image repeats
		project.SpriteSheets.Clear();
		var still = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Time = 150 });
		Assert.Equal(Red, still.Get(4, 4));
		Assert.Equal(Blue, still.Get(20, 4));
	}

	[Fact]
	public void Animated_terrains_use_their_texture_as_the_body_and_waves_can_be_off()
	{
		var (map, project, assets, def) = Field(TerrainStyle.Animated);
		def.Waves = false;
		def.Edge = TerrainEdge.Default with { Glints = 0 };
		var img = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Time = 150 });
		Assert.Equal(Blue, img.Get(24, 24)); // deep water is the texture's current frame

		// plain colours, no texture: all deep without waves; strokes drift across it with them
		def.Texture = null;
		def.Deep = new Rgba(10, 20, 90);
		int Deep(Image32 i)
		{
			int n = 0;
			for (int y = 16; y < 32; y++)
				for (int x = 16; x < 32; x++)
					n += i.Get(x, y) == def.Deep ? 1 : 0;
			return n;
		}
		Assert.Equal(256, Deep(new MapRenderer(map, project, assets).RenderMap()));
		def.Waves = true;
		Assert.True(Deep(new MapRenderer(map, project, assets).RenderMap()) < 256);
	}

	[AvaloniaFact]
	public async Task A_texture_is_animated_from_the_terrain_set_editor_and_drawn_in_the_pixel_editor()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-anim-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		var root = Path.Combine(parent, "Village");
		async Task Settle()
		{
			for (int i = 0; i < 10; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		var set = vm.Session!.Project.TerrainSets[0];
		var tab = (await vm.OpenTerrainSetAsync(set))!;
		await Settle();
		Assert.Equal(["Texture", "Animated"], TerrainSetTabViewModel.Styles.Select(s => s.ToString()));
		Assert.Equal(TerrainStyle.Animated, set.Terrains.Single(t => t.Name == "Water").Style);

		// grass: animate its texture, which opens it in the pixel editor at its first frame
		var grass = tab.Terrains.Single(t => t.Name == "Grass");
		tab.SelectedTerrain = grass;
		await grass.AnimateTextureCommand.ExecuteAsync(null);
		await Settle();
		var image = Assert.IsType<ImageTabViewModel>(vm.ActiveDocument);
		Assert.Equal("art/terrain/grass.png", image.Path);
		Assert.True(image.IsSheet);
		Assert.Single(image.Frames);
		const string grassPng = "art/terrain/grass.png";
		SpriteSheet? Frames() => vm.Session.Project.SpriteSheet(grassPng);
		Assert.NotNull(Frames());
		Assert.True(vm.Session.IsDirty);

		// the timeline: a second frame, then a different duration for it
		image.AddFrameCommand.Execute(null);
		image.SetFrameDuration(1, 300);
		await Settle();
		Assert.Equal([150, 300], Frames()!.Durations);
		Assert.Equal(128, image.Width);
		Assert.Contains("2 frames", grass.FramesText);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "150_texture_frames.png"));
		// undo in the pixel editor takes the frame back out of the terrain too
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		Assert.Single(Frames()!.Durations);
		vm.RedoCommand.Execute(null);
		vm.RedoCommand.Execute(null);
		Assert.Equal([150, 300], Frames()!.Durations);

		// one duration for all of them, from the terrain set editor
		vm.ActiveDocument = tab;
		await Settle();
		Assert.Same(grass, tab.SelectedTerrain); // still the same row after the pixel editor changed it
		grass.FrameDuration = 200;
		Assert.Equal([200, 200], Frames()!.Durations);
		await Settle();
		Assert.Contains("400 ms", grass.FramesText);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "151_animated_terrain.png"));

		// saving keeps both: the image with its frames, the set file with their timing
		await vm.SaveAllCommand.ExecuteAsync(null);
		Assert.Equal(128, Png.Decode(await File.ReadAllBytesAsync(Path.Combine(root, "art/terrain/grass.png"))).Width);
		var saved = AnimationFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, "art/terrain/grass.anim.json")), grassPng);
		Assert.Equal([200, 200], saved.Durations);
		Assert.False(vm.Session.IsDirty);

		// back to still
		grass.StopAnimatingCommand.Execute(null);
		Assert.Null(Frames());
		vm.UndoCommand.Execute(null);
		Assert.NotNull(Frames());
	}
}
