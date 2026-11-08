using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>The Extract view and what it builds on: PNGs of every kind, grids, sprite detection, strips.</summary>
public class ExtractTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "png");

	static void Shot(Window w, string name)
	{
		Directory.CreateDirectory(Shots);
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		w.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
	}

	static async Task Settle()
	{
		for (int i = 0; i < 6; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	// ------------------------------------------------------------------ PNG decoding

	[Theory]
	[InlineData("interlaced_rgba.png", "ref_rgba.png")]
	[InlineData("palette4.png", "ref_palette4.png")]
	[InlineData("gray1.png", "ref_gray1.png")]
	[InlineData("gray16.png", "ref_gray16.png")]
	[InlineData("rgb_trns.png", "ref_rgb_trns.png")]
	public void Pngs_of_every_kind_decode_like_their_reference(string file, string reference)
	{
		var img = Png.Decode(File.ReadAllBytes(Path.Combine(Fixtures, file)));
		var expected = Png.Decode(File.ReadAllBytes(Path.Combine(Fixtures, reference)));
		Assert.Equal((expected.Width, expected.Height), (img.Width, img.Height));
		for (int y = 0; y < img.Height; y++)
			for (int x = 0; x < img.Width; x++)
				Assert.True(expected.Get(x, y) == img.Get(x, y), $"{file} pixel {x},{y}: {img.Get(x, y)} != {expected.Get(x, y)}");
	}

	// ------------------------------------------------------------------ extraction maths

	/// <summary>A magenta sheet with three blobs: a 6x6 one, a 4x8 one with a detached 1px glint, and a 5x3 one on a second row.</summary>
	static Image32 Sheet()
	{
		var magenta = new Rgba(255, 0, 255);
		var img = new Image32(40, 30);
		img.Fill(magenta);
		void Box(int x0, int y0, int w, int h, Rgba c)
		{
			for (int y = y0; y < y0 + h; y++)
				for (int x = x0; x < x0 + w; x++)
					img.Set(x, y, c);
		}
		Box(2, 2, 6, 6, new Rgba(200, 40, 40));
		Box(14, 1, 4, 8, new Rgba(40, 200, 40));
		img.Set(19, 1, new Rgba(255, 255, 255)); // glint 1px away from the green blob
		Box(5, 20, 5, 3, new Rgba(40, 40, 200));
		return img;
	}

	[Fact]
	public void Sprites_are_found_trimmed_strip_packed_and_gridded()
	{
		var sheet = Sheet();
		Assert.Equal(new Rgba(255, 0, 255), Extraction.GuessBackground(sheet));
		var keyed = Extraction.KeyOut(sheet, new Rgba(255, 0, 255));
		Assert.Equal(0, keyed.Get(0, 0).A);
		Assert.Null(Extraction.GuessBackground(keyed)); // has transparency already

		var found = Extraction.DetectSprites(keyed, gap: 2);
		Assert.Equal([new PixelArea(2, 2, 6, 6), new PixelArea(14, 1, 6, 8), new PixelArea(5, 20, 5, 3)], found);
		Assert.Equal(4, Extraction.DetectSprites(keyed, gap: 0, minSize: 1).Count); // the glint on its own
		Assert.Equal(3, Extraction.DetectSprites(keyed, gap: 0).Count);         // ...too small to count

		Assert.Equal(new PixelArea(2, 2, 6, 6), Extraction.Trim(keyed, new PixelArea(0, 0, 10, 10)));
		Assert.True(Extraction.Trim(keyed, new PixelArea(30, 20, 5, 5)).IsEmpty);
		Assert.True(Extraction.IsEmpty(keyed, new PixelArea(30, 20, 5, 5)));

		// frames of different sizes: equal cells, bottom-centred
		var strip = Extraction.Strip(keyed, [new PixelArea(2, 2, 6, 6), new PixelArea(5, 20, 5, 3)], out int fw, out int fh);
		Assert.Equal((6, 6, 12, 6), (fw, fh, strip.Width, strip.Height));
		Assert.Equal(new Rgba(40, 40, 200), strip.Get(6 + 0 + 0, 5)); // second frame, bottom row
		Assert.Equal(0, strip.Get(6, 0).A);                             // above it is empty

		var grid = new ImageGrid(8, 8, 1, 1, 2, 2);
		Assert.Equal(4, grid.Columns(40));   // 1 + 4 * 10 - 2 = 39 <= 40
		Assert.Equal(new PixelArea(11, 1, 8, 8), grid.Cell(1, 0));
		Assert.Equal((1, 0), grid.CellAt(12, 3, 40, 30));
		Assert.Null(grid.CellAt(19, 3, 40, 30)); // in the gap
		var packed = Extraction.Pack(keyed, [grid.Cell(0, 0), grid.Cell(1, 0), grid.Cell(0, 2)], 2, 8, 8);
		Assert.Equal((16, 16), (packed.Width, packed.Height));
	}

	// ------------------------------------------------------------------ the view

	[AvaloniaFact]
	public async Task The_extract_view_makes_sprites_animations_textures_and_tilesets()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-extract-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var root = Path.Combine(parent, "Village");
		var project = vm.Session!.Project;

		// ---- open the village tileset from the Project window's menu
		var item = vm.ProjectItems.First(i => i.Kind == ProjectItemKind.Tileset);
		Assert.True(item.IsImage);
		await vm.ExtractItemCommand.ExecuteAsync(item);
		await Settle();
		var x = vm.ActiveExtract!;
		Assert.True(vm.HasExtract);
		Assert.True(vm.ShowMapPalette);  // the map's palette stays (Extract has its settings on its own right)
		Assert.True(vm.IsAwayFromMap);
		Assert.Equal((16, 16), (x.CellWidth, x.CellHeight)); // the tileset's grid
		var canvas = window.GetVisualDescendants().OfType<ExtractCanvas>().Single();
		canvas.SetView(new Point(64, 32), 4);
		await Settle();
		Point Cell(int c, int r) => canvas.TranslatePoint(canvas.ImageToScreen(new Point(c * 16 + 8, r * 16 + 8)), window)!.Value;
		void Drag(Point a, Point b, RawInputModifiers mods = RawInputModifiers.None)
		{
			window.MouseMove(a, mods);
			window.MouseDown(a, MouseButton.Left, mods);
			window.MouseMove(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), mods);
			window.MouseMove(b, mods);
			window.MouseUp(b, MouseButton.Left, mods);
		}

		// ---- sprites: one 2x2 area, then two separate cells with Ctrl
		Drag(Cell(0, 0), Cell(1, 1));
		Assert.Equal([new PixelArea(0, 0, 32, 32)], x.AreaList);
		x.Trim = false;
		x.Name = "roof";
		await x.ExtractCommand.ExecuteAsync(null);
		Assert.True(File.Exists(Path.Combine(root, "art/props/roof.png")));
		Assert.Equal((32, 32), Size(Path.Combine(root, "art/props/roof.png")));
		Assert.Contains(vm.Palette.Sprites, s => s.Path == "art/props/roof.png");

		window.MouseMove(Cell(2, 0));
		window.MouseDown(Cell(2, 0), MouseButton.Left, RawInputModifiers.Control);
		window.MouseUp(Cell(2, 0), MouseButton.Left, RawInputModifiers.Control);
		Assert.Equal(2, x.AreaList.Count);
		vm.UndoCommand.Execute(null); // selections are undoable
		Assert.Single(x.AreaList);
		vm.RedoCommand.Execute(null);
		x.Name = "bits";
		await x.ExtractCommand.ExecuteAsync(null);
		Assert.True(File.Exists(Path.Combine(root, "art/props/bits_1.png")));
		Assert.True(File.Exists(Path.Combine(root, "art/props/bits_2.png")));

		// ---- animation: a drag over a row selects each cell as a frame
		x.SetModeCommand.Execute("Animation");
		Assert.True(x.SplitCells);
		Drag(Cell(0, 2), Cell(3, 2));
		Assert.Equal(4, x.AreaList.Count);
		Assert.Equal(4, x.PreviewFrames!.Count);
		x.Name = "flicker";
		x.FrameDuration = 90;
		Shot(window, "95_extract_animation");
		await x.ExtractCommand.ExecuteAsync(null);
		var sheet = project.SpriteSheet("art/props/flicker.png");
		Assert.NotNull(sheet);
		Assert.Equal((16, 16, 4), (sheet!.FrameWidth, sheet.FrameHeight, sheet.FrameCount));
		Assert.All(sheet.Durations, d => Assert.Equal(90, d));
		Assert.Equal((64, 16), Size(Path.Combine(root, "art/props/flicker.png")));
		Assert.Equal([90, 90, 90, 90], AnimationFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, "art/props/flicker.anim.json")), "art/props/flicker.png").Durations);

		// ---- texture: a 2x2 block, added to the terrain set
		x.SetModeCommand.Execute("Texture");
		Assert.False(x.SplitCells);
		Drag(Cell(4, 0), Cell(5, 1));
		x.Name = "Planks";
		var set = x.TerrainSet!;
		int terrains = set.Terrains.Count;
		await x.ExtractCommand.ExecuteAsync(null);
		Assert.Equal(terrains + 1, set.Terrains.Count);
		Assert.Equal("textures/Planks.png", set.Terrains[^1].Texture);
		Assert.Equal((32, 32), Size(Path.Combine(root, "textures/Planks.png")));

		// ---- tileset: the cells in a 3x2 block, repacked
		x.SetModeCommand.Execute("Tileset");
		Drag(Cell(0, 0), Cell(2, 1));
		x.Name = "Roofs";
		await x.ExtractCommand.ExecuteAsync(null);
		var roofs = project.Tilesets.Single(t => t.Name == "Roofs");
		Assert.Equal((16, 16), (roofs.TileWidth, roofs.TileHeight));
		var packed = Size(Path.Combine(root, roofs.Image));
		Assert.Equal(0, packed.h % 16);
		Assert.True(packed.w <= 48 && packed.h <= 32);

		// ---- an image from outside the project: magenta background keyed out, sprites detected and trimmed
		var outside = vm.OpenExtract("loose_sheet.png", Sheet(), external: true)!;
		await Settle();
		Assert.True(outside.KeyBackground);
		outside.DetectSpritesCommand.Execute(null);
		Assert.Equal(3, outside.AreaList.Count);
		Assert.False(outside.SnapToGrid);
		outside.Name = "blob";
		Shot(window, "96_extract_detect");
		await outside.ExtractCommand.ExecuteAsync(null);
		Assert.Equal((6, 8), Size(Path.Combine(root, "art/props/blob_2.png")));
		var blob = Png.Decode(await File.ReadAllBytesAsync(Path.Combine(root, "art/props/blob_2.png")));
		Assert.Equal(0, blob.Get(4, 0).A); // magenta became transparent
		Assert.Equal(3, outside.Results.Count);
		Assert.Contains(vm.ProjectItems, i => i.Path == "art/props/blob_3.png");
	}

	static (int w, int h) Size(string file)
	{
		var img = Png.Decode(File.ReadAllBytes(file));
		return (img.Width, img.Height);
	}
}
