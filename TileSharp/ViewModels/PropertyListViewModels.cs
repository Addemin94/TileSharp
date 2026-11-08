using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>What property editors can offer: the project's enums and classes, the map's objects, a file picker.</summary>
public sealed class PropertyContext
{
	public Project? Project { get; init; }
	public MapDocument? Map { get; init; }
	/// <summary>Opens a picker with a title and the current path; calls back with the chosen one.</summary>
	public Action<string, string, Action<string>>? PickFile { get; init; }

	public static PropertyContext For(MapTabViewModel tab) => new()
	{
		Project = tab.Session.Project,
		Map = tab.Map,
		PickFile = (title, current, picked) => tab.Main.PickAsset(title, current, picked),
	};
}

/// <summary>One choice of the type box: a built-in type, or a project enum or class.</summary>
public sealed record PropertyTypeChoice(string Label, PropertyType Type, string TypeName = "")
{
	public override string ToString() => Label;
}

/// <summary>
/// Editable custom properties of a map, layer, object, tile or class. With <c>defaults</c> (an object's or tile's
/// class), the class's properties show too, dimmed, until one is changed here.
/// </summary>
public sealed partial class PropertyListViewModel : ViewModelBase
{
	readonly string owner;
	readonly Func<PropertyBag> get;
	readonly Action<string, PropertyBag> commit;
	readonly Func<PropertyBag?>? defaults;

	public PropertyContext Context { get; }

	/// <summary>A map's, layer's or object's properties: changes go through the map's undo.</summary>
	public PropertyListViewModel(MapTabViewModel tab, string owner, Func<PropertyBag> get, Action<PropertyBag> set, MapObject? obj = null,
		Func<PropertyBag?>? defaults = null)
		: this(owner, get, (name, bag) =>
		{
			if (obj != null)
				tab.EditObject(obj, name, o => o.Properties = bag);
			else
				tab.Execute(new SetValueCommand<PropertyBag>(name, get, set, bag, affectsRendering: false));
		}, PropertyContext.For(tab), defaults)
	{
	}

	/// <summary>Any properties: <paramref name="commit"/> takes each changed copy (with a name for the change).</summary>
	public PropertyListViewModel(string owner, Func<PropertyBag> get, Action<string, PropertyBag> commit, PropertyContext? context = null,
		Func<PropertyBag?>? defaults = null)
	{
		this.owner = owner;
		this.get = get;
		this.commit = commit;
		this.defaults = defaults;
		Context = context ?? new PropertyContext();
		Refresh();
	}

	public ObservableCollection<PropertyRowViewModel> Rows { get; } = new();
	public bool IsEmpty => Rows.Count == 0;
	/// <summary>A class's members inside a class property: no header, no "none" line.</summary>
	public bool IsMembers => owner == "member";
	public bool ShowHeader => !IsMembers;
	/// <summary>Members sit indented under their class property.</summary>
	public Avalonia.Thickness ListMargin => IsMembers ? new(10, 2, 0, 0) : new(0, 8, 0, 0);

	/// <summary>The type box's choices: the built-in types, then the project's enums and classes.</summary>
	public IReadOnlyList<PropertyTypeChoice> TypeChoices => _choices ??= BuildChoices();
	IReadOnlyList<PropertyTypeChoice>? _choices;

	IReadOnlyList<PropertyTypeChoice> BuildChoices()
	{
		var list = new List<PropertyTypeChoice>
		{
			new("string", PropertyType.String), new("int", PropertyType.Int), new("float", PropertyType.Float),
			new("bool", PropertyType.Bool), new("color", PropertyType.Color), new("file", PropertyType.File),
			new("object", PropertyType.Object),
		};
		if (Context.Project is { } p)
		{
			list.AddRange(p.Enums.Select(e => new PropertyTypeChoice(e.Name, PropertyType.Enum, e.Name)));
			list.AddRange(p.ObjectClasses.Select(c => new PropertyTypeChoice(c.Name, PropertyType.Class, c.Name)));
		}
		return list;
	}

	/// <summary>The properties shown: the class's (with any set here) first, then the rest.</summary>
	internal PropertyBag Effective => get().WithDefaults(defaults?.Invoke());
	internal PropertyBag Own => get();
	internal PropertyBag? Defaults => defaults?.Invoke();

	public void Refresh()
	{
		var names = Effective.Select(p => p.Name).ToList();
		if (!names.SequenceEqual(Rows.Select(r => r.Key)))
		{
			_choices = null;
			Rows.Clear();
			foreach (var n in names)
				Rows.Add(new PropertyRowViewModel(this, n));
			OnPropertyChanged(nameof(IsEmpty));
		}
		else
			foreach (var r in Rows)
				r.Refresh();
	}

	/// <summary>Applies a change to a copy of the bag and swaps it in through undo.</summary>
	internal void Edit(string name, Action<PropertyBag> mutate)
	{
		var bag = get().Clone();
		mutate(bag);
		commit(name, bag);
		Refresh();
	}

	/// <summary>Changes a property, making it this owner's own first when it was the class's default.</summary>
	internal void EditOwn(string key, string name, Action<Property> change) => Edit(name, b =>
	{
		var p = b.Find(key);
		if (p == null)
		{
			if (Defaults?.Find(key) is not { } d)
				return;
			p = d.Clone();
			b.Add(p);
		}
		change(p);
	});

	[RelayCommand]
	void Add()
	{
		var taken = Effective.Select(p => p.Name).ToHashSet();
		var name = "property";
		for (int i = 2; taken.Contains(name); i++)
			name = $"property{i}";
		Edit($"Add {owner} property", b => b.Add(new Property { Name = name }));
	}

	internal void Remove(string key) => Edit($"Remove {owner} property", b => b.RemoveAll(p => p.Name == key));
}

public sealed partial class PropertyRowViewModel : ViewModelBase
{
	readonly PropertyListViewModel list;

	public PropertyRowViewModel(PropertyListViewModel list, string key)
	{
		this.list = list;
		Key = key;
	}

	/// <summary>The property's name when the row was made (rows are rebuilt when names change).</summary>
	public string Key { get; }

	Property? Own => list.Own.Find(Key);
	Property? Default => list.Defaults?.Find(Key);
	Property P => Own ?? Default ?? new Property { Name = Key };

	/// <summary>The class's value, not set here: shown dimmed; changing it sets it here.</summary>
	public bool IsInherited => Own == null;
	public double RowOpacity => IsInherited ? 0.6 : 1;
	/// <summary>Set here over a class default: the reset button puts the default back.</summary>
	public bool CanReset => Own != null && Default != null;
	public bool CanRemove => Own != null && Default == null;
	public bool CanRename => Own != null && Default == null;
	public string Tip => IsInherited ? "The class's default: change it to set it on this one" : CanReset ? "Set here (the class's default differs)" : "";

	public string Name
	{
		get => P.Name;
		set
		{
			var name = value.Trim();
			if (!CanRename || name.Length == 0 || name == P.Name)
				return;
			list.Edit("Rename property", b =>
			{
				if (b.Find(name) == null && b.Find(Key) is { } p)
					p.Name = name;
			});
		}
	}

	public IReadOnlyList<PropertyTypeChoice> TypeChoices => list.TypeChoices;

	public PropertyTypeChoice? TypeChoice
	{
		get => list.TypeChoices.FirstOrDefault(c => c.Type == P.Type && (c.TypeName == P.TypeName || c.TypeName.Length == 0 && P.TypeName.Length == 0))
		       ?? list.TypeChoices.FirstOrDefault(c => c.Type == P.Type);
		set
		{
			if (value == null || (value.Type == P.Type && value.TypeName == P.TypeName))
				return;
			list.EditOwn(Key, "Change property type", p =>
			{
				p.Type = value.Type;
				p.TypeName = value.TypeName;
				p.Members = new PropertyBag();
				p.Value = value.Type == PropertyType.Enum && list.Context.Project?.Enum(value.TypeName) is { Values.Count: > 0 } e && !e.Multiple
					? e.Values[0]
					: Property.Normalize(value.Type, p.Value);
			});
		}
	}

	public string Value
	{
		get => P.Value;
		set
		{
			var v = Property.Normalize(P.Type, value);
			if (v != P.Value)
				list.EditOwn(Key, "Change property", p => p.Value = v);
		}
	}

	public bool BoolValue
	{
		get => P.Value == "true";
		set => Value = value ? "true" : "false";
	}

	public bool IsBool => P.Type == PropertyType.Bool;
	public bool IsColor => P.Type == PropertyType.Color;
	public bool IsFile => P.Type == PropertyType.File;
	public bool IsObject => P.Type == PropertyType.Object;
	public bool IsClass => P.Type == PropertyType.Class;
	CustomEnum? Enum => P.Type == PropertyType.Enum ? list.Context.Project?.Enum(P.TypeName) : null;
	public bool IsEnum => Enum is { Multiple: false };
	public bool IsFlags => Enum is { Multiple: true };
	/// <summary>Typed in: text, numbers, colours, files, and enums or objects there's nothing to pick from.</summary>
	public bool IsText => P.Type is PropertyType.String or PropertyType.Int or PropertyType.Float or PropertyType.Color or PropertyType.File
	                      || (P.Type == PropertyType.Enum && Enum == null) || (IsObject && list.Context.Map == null);

	public IBrush Swatch
	{
		get
		{
			if (P.Type != PropertyType.Color)
				return Brushes.Transparent;
			var c = Rgba.Parse(P.Value);
			return new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
		}
	}

	// ---- enums

	public IReadOnlyList<string> EnumValues => Enum?.Values ?? [];

	public string? EnumValue
	{
		get => EnumValues.Contains(P.Value) ? P.Value : null;
		set
		{
			if (value != null)
				Value = value;
		}
	}

	/// <summary>A "many" enum: a toggle per value.</summary>
	public IReadOnlyList<FlagViewModel> Flags => Enum is { } e
		? e.Values.Select(v => new FlagViewModel(v, P.Value.Split(',').Contains(v), on =>
		{
			var set = P.Value.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
			if (on && !set.Contains(v))
				set.Add(v);
			else if (!on)
				set.Remove(v);
			// keep the enum's order
			Value = string.Join(",", e.Values.Where(set.Contains));
		})).ToList()
		: [];

	// ---- objects

	/// <summary>The map's objects to point at (none first).</summary>
	public IReadOnlyList<ObjectChoice> ObjectChoices => list.Context.Map is { } map
		? [ObjectChoice.None, ..map.AllObjects.OrderBy(o => o.Id).Select(o => new ObjectChoice(o.Id, $"#{o.Id}  {o.Label}"))]
		: [];

	public ObjectChoice? ObjectValue
	{
		get => ObjectChoices.FirstOrDefault(c => c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == P.Value) ?? ObjectChoice.None;
		set
		{
			if (value != null)
				Value = value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
		}
	}

	// ---- files

	[RelayCommand]
	void BrowseFile() => list.Context.PickFile?.Invoke($"Choose the file for {P.Name}", P.Value, path => Value = path);

	public bool CanBrowse => list.Context.PickFile != null;

	// ---- classes

	/// <summary>A class property's members, with the class's defaults dimmed.</summary>
	public PropertyListViewModel? Members => _members ??= IsClass ? MakeMembers() : null;
	PropertyListViewModel? _members;

	PropertyListViewModel MakeMembers()
	{
		var members = new PropertyListViewModel("member", () => P.Members,
			(name, bag) => list.EditOwn(Key, name, p => p.Members = bag), list.Context,
			() => list.Context.Project?.ClassMembers(P.TypeName));
		members.Refresh();
		return members;
	}

	[RelayCommand]
	void Remove() => list.Remove(Key);

	[RelayCommand]
	void Reset() => list.Remove(Key);

	public void Refresh()
	{
		if (_members != null && !IsClass)
			_members = null;
		_members?.Refresh();
		OnPropertyChanged(string.Empty);
	}
}

/// <summary>One value of a "many" enum, on or off.</summary>
public sealed partial class FlagViewModel(string name, bool on, Action<bool> set) : ViewModelBase
{
	public string Name => name;

	public bool On
	{
		get => on;
		set => set(value);
	}
}

/// <summary>An object a property can point at.</summary>
public sealed record ObjectChoice(int Id, string Label)
{
	public static readonly ObjectChoice None = new(0, "none");
	public override string ToString() => Label;
}
