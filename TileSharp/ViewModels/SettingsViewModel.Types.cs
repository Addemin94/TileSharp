using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>A class or an enum in the Classes &amp; enums page.</summary>
public sealed class TypeItem(ObjectClass? cls, CustomEnum? en)
{
	public ObjectClass? Class => cls;
	public CustomEnum? Enum => en;
	public string Name => cls?.Name ?? en!.Name;
	public string Kind => cls != null ? "class" : en!.Multiple ? "enum · many" : "enum";
	public IBrush Swatch => cls != null ? new SolidColorBrush(Color.FromRgb(cls.Color.R, cls.Color.G, cls.Color.B)) : Brushes.Transparent;
	public bool IsClass => cls != null;
}

/// <summary>Classes (what objects and tiles are, and the layout of class properties) and enums.</summary>
public sealed partial class SettingsViewModel
{
	public ObservableCollection<TypeItem> Types { get; } = new();
	[ObservableProperty] private TypeItem? _selectedType;

	void RebuildTypes()
	{
		var selected = SelectedType;
		Types.Clear();
		foreach (var c in Project.ObjectClasses)
			Types.Add(new TypeItem(c, null));
		foreach (var e in Project.Enums)
			Types.Add(new TypeItem(null, e));
		SelectedType = Types.FirstOrDefault(t => t.Class == selected?.Class && t.Enum == selected?.Enum) ?? Types.FirstOrDefault();
	}

	partial void OnSelectedTypeChanged(TypeItem? value)
	{
		ClassProperties = value?.Class is { } c
			? new PropertyListViewModel("class", () => c.Properties, (_, bag) =>
			{
				c.Properties = bag;
				TypesChanged();
			}, new PropertyContext { Project = Project, PickFile = (title, current, picked) => Main.PickAsset(title, current, picked) })
			: null;
		ClassProperties?.Refresh();
		foreach (var n in new[] { nameof(HasClass), nameof(HasEnum), nameof(TypeName), nameof(ClassColor), nameof(EnumValues), nameof(EnumMultiple), nameof(ClassUse) })
			OnPropertyChanged(n);
	}

	public bool HasClass => SelectedType?.Class != null;
	public bool HasEnum => SelectedType?.Enum != null;
	[ObservableProperty] private PropertyListViewModel? _classProperties;

	/// <summary>Saved with the project; open maps redraw (class colours) and their inspectors show the new defaults.</summary>
	void TypesChanged()
	{
		Changed();
		Main.OnTypesChanged();
	}

	public string TypeName
	{
		get => SelectedType?.Name ?? "";
		set
		{
			var name = value.Trim();
			if (SelectedType is not { } t || name.Length == 0 || name == t.Name)
				return;
			if (Project.ObjectClasses.Any(c => c.Name == name) || Project.Enums.Any(e => e.Name == name))
			{
				Main.Status = $"There is a class or enum called {name} already.";
				OnPropertyChanged();
				return;
			}
			RenameType(t.Name, name);
			if (t.Class != null)
				t.Class.Name = name;
			else
				t.Enum!.Name = name;
			RebuildTypes();
			TypesChanged();
		}
	}

	/// <summary>Points the project's uses of a type at its new name: class and enum properties, tiles' classes.</summary>
	void RenameType(string from, string to)
	{
		void Bag(PropertyBag bag)
		{
			foreach (var p in bag)
			{
				if (p.TypeName == from)
					p.TypeName = to;
				Bag(p.Members);
			}
		}
		foreach (var c in Project.ObjectClasses)
			Bag(c.Properties);
		foreach (var set in Project.Tilesets)
			foreach (var info in set.TileInfos.Values)
			{
				if (info.Class == from)
					info.Class = to;
				Bag(info.Properties);
			}
		foreach (var t in Project.Templates)
		{
			if (t.Object.Class == from)
				t.Object.Class = to;
			Bag(t.Object.Properties);
		}
	}

	public Color ClassColor
	{
		get => SelectedType?.Class is { } c ? Color.FromRgb(c.Color.R, c.Color.G, c.Color.B) : Colors.Transparent;
		set
		{
			if (SelectedType?.Class is not { } c)
				return;
			c.Color = new Rgba(value.R, value.G, value.B);
			TypesChanged();
			RebuildTypes();
		}
	}

	public string ClassUse => SelectedType?.Class is { } c
		? $"Objects and tiles of class {c.Name} get these properties with these values, until you change them on one. A property of type {c.Name} has them as its members. Shapes of the class show in its colour."
		: "";

	/// <summary>The enum's values, one per line.</summary>
	public string EnumValues
	{
		get => SelectedType?.Enum is { } e ? string.Join("\n", e.Values) : "";
		set
		{
			if (SelectedType?.Enum is not { } e)
				return;
			// commas separate the values of a "many" enum, so they can't be in a value
			var values = value.Split('\n').Select(v => v.Trim().Replace(",", "")).Where(v => v.Length > 0).Distinct().ToList();
			if (values.SequenceEqual(e.Values))
				return;
			e.Values = values;
			TypesChanged();
		}
	}

	public bool EnumMultiple
	{
		get => SelectedType?.Enum?.Multiple ?? false;
		set
		{
			if (SelectedType?.Enum is not { } e || e.Multiple == value)
				return;
			e.Multiple = value;
			TypesChanged();
			RebuildTypes();
		}
	}

	[RelayCommand]
	void AddClass()
	{
		var name = UniqueTypeName("Class");
		var c = new ObjectClass { Name = name, Color = Palette[Project.ObjectClasses.Count % Palette.Length] };
		Project.ObjectClasses.Add(c);
		RebuildTypes();
		SelectedType = Types.First(t => t.Class == c);
		TypesChanged();
	}

	[RelayCommand]
	void AddEnum()
	{
		var e = new CustomEnum { Name = UniqueTypeName("Enum"), Values = ["A", "B"] };
		Project.Enums.Add(e);
		RebuildTypes();
		SelectedType = Types.First(t => t.Enum == e);
		TypesChanged();
	}

	[RelayCommand]
	void RemoveType()
	{
		if (SelectedType is not { } t)
			return;
		if (t.Class != null)
			Project.ObjectClasses.Remove(t.Class);
		else
			Project.Enums.Remove(t.Enum!);
		RebuildTypes();
		TypesChanged();
	}

	string UniqueTypeName(string baseName)
	{
		var name = baseName;
		for (int i = 2; Project.ObjectClasses.Any(c => c.Name == name) || Project.Enums.Any(e => e.Name == name); i++)
			name = $"{baseName} {i}";
		return name;
	}

	static readonly Rgba[] Palette = [new(160, 120, 240), new(240, 140, 80), new(90, 190, 120), new(80, 160, 230), new(230, 90, 120), new(220, 200, 80)];
}
