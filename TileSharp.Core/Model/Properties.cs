using System.Globalization;
using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>
/// What a property holds. <see cref="File"/> is a project path, <see cref="Object"/> another object's id (0: none),
/// <see cref="Enum"/> one of a project enum's values (several, comma-separated, for a "many" enum) and
/// <see cref="Class"/> a set of members laid out by a project class.
/// </summary>
public enum PropertyType { String, Int, Float, Bool, Color, File, Object, Enum, Class }

/// <summary>A custom key/value property a game can attach to a map, layer or object.</summary>
public sealed class Property
{
	public string Name { get; set; } = "";
	public PropertyType Type { get; set; } = PropertyType.String;
	/// <summary>The value as text (invariant culture; colors as #rrggbb[aa], bools as true/false).</summary>
	public string Value { get; set; } = "";
	/// <summary>The project enum or class an <see cref="PropertyType.Enum"/> or <see cref="PropertyType.Class"/> property is of.</summary>
	public string TypeName { get; set; } = "";
	/// <summary>A class property's members (only those set here: the rest are the class's defaults).</summary>
	public PropertyBag Members { get; set; } = new();

	public Property Clone() => new() { Name = Name, Type = Type, Value = Value, TypeName = TypeName, Members = Members.Clone() };

	/// <summary>Same type, value and members (names aside).</summary>
	public bool SameValue(Property o) =>
		Type == o.Type && Value == o.Value && TypeName == o.TypeName && Members.SameAs(o.Members);

	public static string DefaultValue(PropertyType t) => t switch
	{
		PropertyType.Int or PropertyType.Float or PropertyType.Object => "0",
		PropertyType.Bool => "false",
		PropertyType.Color => "#ffffff",
		_ => "",
	};

	/// <summary>Coerces text to a valid value for the type (bad input falls back to the default).</summary>
	public static string Normalize(PropertyType t, string text)
	{
		var inv = CultureInfo.InvariantCulture;
		return t switch
		{
			PropertyType.Int => long.TryParse(text, NumberStyles.Integer, inv, out var i) ? i.ToString(inv) : "0",
			PropertyType.Object => int.TryParse(text.Trim().TrimStart('#'), NumberStyles.Integer, inv, out var id) && id > 0 ? id.ToString(inv) : "0",
			PropertyType.File => text.Trim().Replace('\\', '/'),
			PropertyType.Enum => string.Join(",", text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
			PropertyType.Float => double.TryParse(text, NumberStyles.Float, inv, out var f) ? f.ToString("R", inv) : "0",
			PropertyType.Bool => (text.Trim().ToLowerInvariant() is "true" or "1" or "yes") ? "true" : "false",
			PropertyType.Color => TryColor(text) ?? "#ffffff",
			_ => text,
		};
	}

	static string? TryColor(string s)
	{
		try
		{
			return Imaging.Rgba.Parse(s.Trim()).ToHex();
		}
		catch (Exception)
		{
			return null;
		}
	}
}

/// <summary>Ordered list of custom properties with unique names.</summary>
public sealed class PropertyBag : List<Property>
{
	public Property? Find(string name) => this.FirstOrDefault(p => p.Name == name);

	public string? Get(string name) => Find(name)?.Value;

	public void Set(string name, PropertyType type, string value)
	{
		var p = Find(name);
		if (p == null)
			Add(new Property { Name = name, Type = type, Value = Property.Normalize(type, value) });
		else
		{
			p.Type = type;
			p.Value = Property.Normalize(type, value);
		}
	}

	public PropertyBag Clone()
	{
		var b = new PropertyBag();
		b.AddRange(this.Select(p => p.Clone()));
		return b;
	}

	/// <summary>The same properties, in the same order, with the same values.</summary>
	public bool SameAs(PropertyBag o) =>
		Count == o.Count && this.Zip(o).All(x => x.First.Name == x.Second.Name && x.First.SameValue(x.Second));

	/// <summary>
	/// These properties over a class's defaults: the class's properties first (with the value set here, if any), then
	/// the rest. Class-typed properties get their members filled in the same way, at any depth.
	/// </summary>
	public PropertyBag WithDefaults(PropertyBag? defaults, Func<string, PropertyBag?>? classMembers = null, int depth = 0)
	{
		var result = new PropertyBag();
		if (defaults != null)
			foreach (var d in defaults)
				result.Add((Find(d.Name) is { } own && own.Type == d.Type ? own : d).Clone());
		foreach (var p in this)
			if (result.Find(p.Name) == null)
				result.Add(p.Clone());
		// a class that holds itself would go on forever
		if (classMembers != null && depth < 8)
			foreach (var p in result)
				if (p.Type == PropertyType.Class)
					p.Members = p.Members.WithDefaults(classMembers(p.TypeName), classMembers, depth + 1);
		return result;
	}

	/// <summary>Writes {"name": typed value, ...} for exports (numbers and bools as JSON values, classes as objects).</summary>
	public void WriteValues(Utf8JsonWriter w, string propertyName)
	{
		w.WriteStartObject(propertyName);
		WriteValueMembers(w);
		w.WriteEndObject();
	}

	void WriteValueMembers(Utf8JsonWriter w)
	{
		foreach (var p in this)
		{
			var inv = CultureInfo.InvariantCulture;
			switch (p.Type)
			{
				case PropertyType.Int when long.TryParse(p.Value, NumberStyles.Integer, inv, out var i):
					w.WriteNumber(p.Name, i);
					break;
				case PropertyType.Object when int.TryParse(p.Value, NumberStyles.Integer, inv, out var id):
					w.WriteNumber(p.Name, id);
					break;
				case PropertyType.Enum when p.Value.Contains(','):
					w.WriteStartArray(p.Name);
					foreach (var v in p.Value.Split(','))
						w.WriteStringValue(v);
					w.WriteEndArray();
					break;
				case PropertyType.Class:
					w.WriteStartObject(p.Name);
					p.Members.WriteValueMembers(w);
					w.WriteEndObject();
					break;
				case PropertyType.Float when double.TryParse(p.Value, NumberStyles.Float, inv, out var f):
					w.WriteNumber(p.Name, f);
					break;
				case PropertyType.Bool:
					w.WriteBoolean(p.Name, p.Value == "true");
					break;
				default:
					w.WriteString(p.Name, p.Value);
					break;
			}
		}
	}

	/// <summary>Editor file form: [{"name","type","value"}].</summary>
	public void WriteTyped(Utf8JsonWriter w, string propertyName)
	{
		w.WriteStartArray(propertyName);
		foreach (var p in this)
		{
			w.WriteStartObject();
			w.WriteString("name", p.Name);
			w.WriteString("type", p.Type.ToString().ToLowerInvariant());
			if (p.TypeName.Length > 0)
				w.WriteString("propertyType", p.TypeName);
			if (p.Type == PropertyType.Class)
				p.Members.WriteTyped(w, "members");
			else
				w.WriteString("value", p.Value);
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	public static PropertyBag ReadTyped(JsonElement parent, string propertyName)
	{
		var bag = new PropertyBag();
		if (!parent.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
			return bag;
		foreach (var e in arr.EnumerateArray())
		{
			var type = Enum.TryParse<PropertyType>(e.GetProperty("type").GetString(), true, out var t) ? t : PropertyType.String;
			bag.Add(new Property
			{
				Name = e.GetProperty("name").GetString() ?? "",
				Type = type,
				Value = e.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "",
				TypeName = e.TryGetProperty("propertyType", out var pt) ? pt.GetString() ?? "" : "",
				Members = ReadTyped(e, "members"),
			});
		}
		return bag;
	}
}
