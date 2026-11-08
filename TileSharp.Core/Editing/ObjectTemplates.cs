using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

/// <summary>
/// Template instances: placing them, telling which of their fields were changed on the map (overrides) and bringing
/// the rest in line when a template changes. Position is never part of a template.
/// </summary>
public static class ObjectTemplates
{
	sealed record Field(string Name, Func<MapObject, MapObject, bool> Same, Action<MapObject, MapObject> Copy);

	// what a template holds; "look" fields that only make sense together (an image, a size) are separate so a
	// resized instance keeps its size but still follows a new sprite
	static readonly Field[] Fields =
	[
		new("name", (a, b) => a.Name == b.Name, (f, t) => t.Name = f.Name),
		new("kind", (a, b) => a.Kind == b.Kind, (f, t) => t.Kind = f.Kind),
		new("sprite", (a, b) => a.Sprite == b.Sprite, (f, t) => t.Sprite = f.Sprite),
		new("tile", (a, b) => a.Tileset == b.Tileset && a.Tile == b.Tile && a.TilesWide == b.TilesWide && a.TilesHigh == b.TilesHigh,
			(f, t) => (t.Tileset, t.Tile, t.TilesWide, t.TilesHigh) = (f.Tileset, f.Tile, f.TilesWide, f.TilesHigh)),
		new("flip", (a, b) => a.Flip == b.Flip, (f, t) => t.Flip = f.Flip),
		new("radius", (a, b) => a.Radius == b.Radius, (f, t) => t.Radius = f.Radius),
		new("width", (a, b) => a.Width == b.Width, (f, t) => t.Width = f.Width),
		new("height", (a, b) => a.Height == b.Height, (f, t) => t.Height = f.Height),
		new("class", (a, b) => a.Class == b.Class, (f, t) => t.Class = f.Class),
		new("rotation", (a, b) => a.Rotation == b.Rotation, (f, t) => t.Rotation = f.Rotation),
		new("text", (a, b) => a.Text == b.Text, (f, t) => t.Text = f.Text),
		new("font", (a, b) => a.FontSize == b.FontSize && a.Bold == b.Bold && a.Align == b.Align,
			(f, t) => (t.FontSize, t.Bold, t.Align) = (f.FontSize, f.Bold, f.Align)),
		new("color", (a, b) => a.TextColor == b.TextColor, (f, t) => t.TextColor = f.TextColor),
		new("points", (a, b) => a.Points.SequenceEqual(b.Points), (f, t) => t.Points = [..f.Points]),
	];

	/// <summary>The instance's fields (and properties, as "prop:name") that differ from the template.</summary>
	public static HashSet<string> Differences(MapObject instance, MapObject template)
	{
		var result = Fields.Where(f => !f.Same(instance, template)).Select(f => f.Name).ToHashSet();
		foreach (var p in instance.Properties)
			if (template.Properties.Find(p.Name) is not { } tp || !tp.SameValue(p))
				result.Add("prop:" + p.Name);
		foreach (var tp in template.Properties)
			if (instance.Properties.Find(tp.Name) == null)
				result.Add("prop:" + tp.Name);
		return result;
	}

	/// <summary>Sets every field and property not in <paramref name="overrides"/> to the template's.</summary>
	public static void Apply(MapObject instance, MapObject template, IReadOnlySet<string> overrides)
	{
		foreach (var f in Fields)
			if (!overrides.Contains(f.Name))
				f.Copy(template, instance);
		var props = new PropertyBag();
		// the template's properties in its order, then the instance's own extras
		foreach (var tp in template.Properties)
		{
			if (!overrides.Contains("prop:" + tp.Name))
				props.Add(tp.Clone());
			else if (instance.Properties.Find(tp.Name) is { } mine)
				props.Add(mine.Clone());
		}
		foreach (var p in instance.Properties)
			if (props.Find(p.Name) == null && template.Properties.Find(p.Name) == null && overrides.Contains("prop:" + p.Name))
				props.Add(p.Clone());
		instance.Properties = props;
		instance.Overrides = [..overrides];
	}

	/// <summary>A new instance of the template at (x, y), with the map's next id.</summary>
	public static MapObject Instantiate(ObjectTemplate template, MapDocument map, float x, float y)
	{
		var o = template.Object.Clone();
		o.Id = map.NextObjectId++;
		o.X = x;
		o.Y = y;
		o.Template = template.Id;
		o.Overrides = [];
		return o;
	}

	/// <summary>What a template keeps of an object: everything but its id, place and own template link.</summary>
	public static MapObject TemplateOf(MapObject o)
	{
		var t = o.Clone();
		t.Id = 0;
		t.X = t.Y = 0;
		t.Template = null;
		t.Overrides = [];
		return t;
	}

	/// <summary>
	/// Brings a map's instances in line with their templates (after opening it): fields not overridden take the
	/// template's values; instances of templates that are gone become plain objects. Returns the objects changed.
	/// </summary>
	public static List<MapObject> Sync(MapDocument map, Project project)
	{
		var changed = new List<MapObject>();
		foreach (var o in map.AllObjects.Where(o => o.Template != null).ToList())
		{
			var before = o.Clone();
			if (project.Template(o.Template) is { } t)
				Apply(o, t.Object, o.Overrides);
			else
			{
				o.Template = null;
				o.Overrides = [];
			}
			if (!o.SameAs(before) || o.Template != before.Template)
				changed.Add(o);
		}
		return changed;
	}

	/// <summary>Records what each instance overrides now (before saving, so a later template change knows).</summary>
	public static void RefreshOverrides(MapDocument map, Project project)
	{
		foreach (var o in map.AllObjects)
			if (o.Template != null && project.Template(o.Template) is { } t)
				o.Overrides = Differences(o, t.Object);
	}
}
