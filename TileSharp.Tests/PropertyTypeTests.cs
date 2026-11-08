using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Properties: files, object links, enums and classes; class defaults; object templates.</summary>
public class PropertyTypeTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	static Project TypedProject()
	{
		var project = new Project();
		project.Enums.Add(new CustomEnum { Name = "Direction", Values = ["North", "East", "South", "West"] });
		project.Enums.Add(new CustomEnum { Name = "Element", Values = ["Fire", "Ice", "Poison"], Multiple = true });
		var stats = new ObjectClass { Name = "Stats" };
		stats.Properties.Set("hp", PropertyType.Int, "10");
		stats.Properties.Set("speed", PropertyType.Float, "1.5");
		project.ObjectClasses.Add(stats);
		var enemy = new ObjectClass { Name = "Enemy", Color = new Rgba(230, 90, 120) };
		enemy.Properties.Set("aggressive", PropertyType.Bool, "true");
		enemy.Properties.Add(new Property { Name = "stats", Type = PropertyType.Class, TypeName = "Stats" });
		project.ObjectClasses.Add(enemy);
		return project;
	}

	[Fact]
	public void New_property_types_are_saved_and_class_defaults_fill_in()
	{
		var project = TypedProject();
		var bag = new PropertyBag
		{
			new() { Name = "portrait", Type = PropertyType.File, Value = "art\\faces\\bob.png" },
			new() { Name = "target", Type = PropertyType.Object, Value = "#7" },
			new() { Name = "facing", Type = PropertyType.Enum, TypeName = "Direction", Value = "West" },
			new() { Name = "weak", Type = PropertyType.Enum, TypeName = "Element", Value = "Fire, Poison" },
		};
		foreach (var p in bag)
			p.Value = Property.Normalize(p.Type, p.Value);
		Assert.Equal(["art/faces/bob.png", "7", "West", "Fire,Poison"], bag.Select(p => p.Value));
		var stats = new Property { Name = "stats", Type = PropertyType.Class, TypeName = "Stats" };
		stats.Members.Set("hp", PropertyType.Int, "40"); // only hp set here: speed is the class's
		bag.Add(stats);

		var back = ProjectFile.Read(ProjectFile.Write(project));
		Assert.Equal(["North", "East", "South", "West"], back.Enum("Direction")!.Values);
		Assert.True(back.Enum("Element")!.Multiple);
		Assert.Equal("Stats", back.ObjectClass("Enemy")!.Properties.Find("stats")!.TypeName);

		// an Enemy object with the bag above: the class's "aggressive" and the members' defaults fill in
		var map = new MapDocument(4, 4);
		var layer = new ObjectLayer { Name = "O" };
		var o = map.NewObject(ObjectKind.Point, 8, 8);
		o.Class = "Enemy";
		o.Properties = bag;
		layer.Objects.Add(o);
		map.Layers.Add(layer);
		var reread = MapFile.Read(MapFile.Write(map)).AllObjects.Single();
		Assert.True(reread.Properties.SameAs(bag));
		var effective = project.Effective(reread.Properties, "Enemy");
		Assert.Equal(["aggressive", "stats", "portrait", "target", "facing", "weak"], effective.Select(p => p.Name));
		Assert.Equal(["40", "1.5"], effective.Find("stats")!.Members.Select(m => m.Value));

		var json = Encoding.UTF8.GetString(Exporter.WriteJson(map, project, new AssetCache()));
		Assert.Contains("\"aggressive\": true", json);
		Assert.Contains("\"target\": 7", json);
		Assert.Contains("\"weak\": [", json);
		Assert.Contains("\"stats\": {", json);
		Assert.Contains("\"speed\": 1.5", json);
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("e/m.tmj", map, project, new AssetCache(), new MapRenderer(map, project, new AssetCache())).First().Data);
		Assert.Contains("\"type\": \"class\"", tiled);
		Assert.Contains("\"propertytype\": \"Stats\"", tiled);
		Assert.Contains("\"type\": \"object\"", tiled);
		Assert.Contains("\"type\": \"file\"", tiled);
		Assert.Contains("\"propertytype\": \"Direction\"", tiled);
	}

	[Fact]
	public void Template_instances_follow_their_template_except_where_changed()
	{
		var project = new Project();
		var chest = new MapObject { Kind = ObjectKind.Rect, Name = "Chest", Width = 16, Height = 12, Class = "Loot" };
		chest.Properties.Set("gold", PropertyType.Int, "5");
		var template = new ObjectTemplate { Id = "chest", Name = "Chest", Object = ObjectTemplates.TemplateOf(chest) };
		project.Templates.Add(template);
		var map = new MapDocument(8, 8);
		var layer = new ObjectLayer { Name = "O" };
		map.Layers.Add(layer);
		var a = ObjectTemplates.Instantiate(template, map, 10, 10);
		var b = ObjectTemplates.Instantiate(template, map, 50, 10);
		layer.Objects.AddRange([a, b]);
		Assert.Empty(ObjectTemplates.Differences(a, template.Object));
		b.Name = "Big chest";
		b.Properties.Set("gold", PropertyType.Int, "100");
		Assert.Equal(["name", "prop:gold"], ObjectTemplates.Differences(b, template.Object).Order());

		// saved with what b changed; the template then grows and gets a trap
		ObjectTemplates.RefreshOverrides(map, project);
		var saved = MapFile.Write(map);
		var project2 = ProjectFile.Read(ProjectFile.Write(project));
		var t2 = project2.Template("chest")!;
		Assert.Equal("Chest", t2.Name);
		t2.Object.Width = 24;
		t2.Object.Properties.Set("gold", PropertyType.Int, "7");
		t2.Object.Properties.Set("trap", PropertyType.Bool, "true");
		var reopened = MapFile.Read(saved);
		Assert.Equal(2, ObjectTemplates.Sync(reopened, project2).Count);
		var (ra, rb) = (reopened.AllObjects.First(), reopened.AllObjects.Last());
		Assert.Equal((24f, "7", "true"), (ra.Width, ra.Properties.Get("gold"), ra.Properties.Get("trap")));
		Assert.Equal(("Big chest", 24f, "100", "true"), (rb.Name, rb.Width, rb.Properties.Get("gold"), rb.Properties.Get("trap")));
		Assert.Equal((50f, 10f), (rb.X, rb.Y)); // never the template's place

		// a deleted template leaves plain objects
		project2.Templates.Clear();
		ObjectTemplates.Sync(reopened, project2);
		Assert.All(reopened.AllObjects, o => Assert.Null(o.Template));
	}

	[AvaloniaFact]
	public async Task Classes_enums_and_templates_in_the_editor()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-types-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		async Task Settle()
		{
			for (int i = 0; i < 8; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var tab = vm.ActiveTab!;
		var project = vm.Session!.Project;
		var canvas = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TileSharp.Controls.MapCanvas>().First();

		// Project Settings › Classes & enums: an Enemy class with hp, and a Direction enum
		vm.ShowSettingsCommand.Execute("Classes & enums");
		var settings = vm.Dialogs.OfType<SettingsViewModel>().Single();
		Assert.True(settings.IsTypes);
		settings.AddClassCommand.Execute(null);
		settings.TypeName = "Enemy";
		settings.ClassProperties!.AddCommand.Execute(null);
		settings.ClassProperties.Rows[0].Name = "hp";
		settings.ClassProperties.Rows[0].TypeChoice = settings.ClassProperties.TypeChoices.First(c => c.Type == PropertyType.Int);
		settings.ClassProperties.Rows[0].Value = "10";
		settings.AddEnumCommand.Execute(null);
		settings.TypeName = "Direction";
		settings.EnumValues = "North\nEast\nSouth\nWest";
		Assert.Equal("10", project.ObjectClass("Enemy")!.Properties.Get("hp"));
		Assert.Equal(4, project.Enum("Direction")!.Values.Count);
		settings.SelectedType = settings.Types.First(t => t.Name == "Enemy");
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "210_classes_and_enums.png"));
		await settings.DoneCommand.ExecuteAsync(null);

		// a point of class Enemy: hp shows from the class until it's changed here
		var markers = tab.Map.LayersOf<ObjectLayer>().First(l => l.Name == "Markers");
		tab.SelectLayer(markers);
		var guard = tab.Map.NewObject(ObjectKind.Point, 300, 200);
		tab.Execute(new AddObjectCommand(markers, guard));
		tab.SelectedObject = guard;
		tab.ObjectInspector!.Class = "Enemy";
		var props = tab.ObjectInspector.Properties;
		props.Refresh();
		var hp = props.Rows.Single(r => r.Name == "hp");
		Assert.True(hp.IsInherited);
		Assert.Empty(guard.Properties);
		hp.Value = "25";
		Assert.Equal("25", guard.Properties.Get("hp"));
		hp = props.Rows.Single(r => r.Name == "hp");
		Assert.True(hp.CanReset);
		hp.ResetCommand.Execute(null);
		Assert.Empty(guard.Properties);
		// an enum property, picked from its values
		props.AddCommand.Execute(null);
		var facing = props.Rows.Last();
		facing.Name = "facing";
		facing = props.Rows.Single(r => r.Name == "facing");
		facing.TypeChoice = props.TypeChoices.Single(c => c.TypeName == "Direction");
		facing = props.Rows.Single(r => r.Name == "facing");
		Assert.Equal("North", guard.Properties.Get("facing"));
		Assert.True(facing.IsEnum);
		facing.EnumValue = "West";
		Assert.Equal("West", guard.Properties.Get("facing"));

		// save it as a template, place another, change one, update the template from the other
		var saving = tab.ObjectInspector.SaveAsTemplateCommand.ExecuteAsync(null);
		await Settle();
		var ask = vm.Dialogs.OfType<InputDialogViewModel>().Single();
		ask.Text = "Guard";
		await ask.OkCommand.ExecuteAsync(null);
		await saving;
		var template = project.Templates.Single();
		Assert.Equal(("Guard", "guard"), (template.Name, guard.Template));
		Assert.Single(vm.Palette.Templates);
		vm.Palette.Templates[0].UseCommand.Execute(null);
		Assert.Equal(TileSharp.Plugins.PlaceTemplateTool.ToolId, vm.Tool!.Id);
		canvas.SetView(new Point(400, 240), 1);
		await Settle();
		var spot = canvas.TranslatePoint(canvas.WorldToScreen(new Point(420, 260)), window)!.Value;
		window.MouseMove(spot);
		window.MouseDown(spot, MouseButton.Left);
		window.MouseUp(spot, MouseButton.Left);
		var second = markers.Objects[^1];
		Assert.Equal(("guard", "Enemy", "West"), (second.Template, second.Class, second.Properties.Get("facing")));
		Assert.Equal((420f, 260f), (second.X, second.Y));
		tab.SelectedObject = second;
		tab.ObjectInspector!.Name = "Captain";
		tab.SelectedObject = guard;
		tab.ObjectInspector!.Properties.Rows.Single(r => r.Name == "facing").EnumValue = "South";
		tab.ObjectInspector.UpdateTemplateCommand.Execute(null);
		Assert.Equal("South", template.Object.Properties.Get("facing"));
		Assert.Equal(("Captain", "South"), (second.Name, second.Properties.Get("facing")));
		tab.SelectedObject = second;
		Assert.Contains("name", tab.ObjectInspector!.OverridesText);
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "211_templates.png"));
		vm.UndoCommand.Execute(null); // the update, in this map
		Assert.Equal("West", second.Properties.Get("facing"));
		vm.RedoCommand.Execute(null);

		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = ProjectFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", Project.FileName)));
		Assert.Equal("Guard", saved.Templates.Single().Name);
		Assert.Equal("Direction", saved.Enums.Single().Name);
		var savedMap = MapFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", tab.Editor.Path)));
		Assert.Contains("name", savedMap.AllObjects.Single(o => o.Id == second.Id).Overrides);
	}
}
