using Avalonia;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Working with selected objects: delete, flip, turn, copy, paste, duplicate, order, align and distribute.</summary>
public partial class MainViewModel
{
	/// <summary>Objects copied in this window (the system clipboard has them too, as text).</summary>
	List<MapObject> _objectClipboard = new();

	/// <summary>The selected objects on layers that aren't locked.</summary>
	List<MapObject> EditableSelection(MapTabViewModel tab) =>
		tab.SelectedObjects.Where(o => tab.Map.LayerOf(o) is { Locked: false }).ToList();

	[RelayCommand]
	void DeleteSelection()
	{
		if (ActiveTab is not { } tab || tab.SelectedObjects.Count == 0)
			return;
		var removable = EditableSelection(tab);
		if (removable.Count == 0)
		{
			Status = "The selected objects are on locked layers.";
			return;
		}
		var steps = removable.GroupBy(o => tab.Map.LayerOf(o)!)
			.Select(g => (IEditCommand)new ObjectBatchCommand(g.Key, g, add: false, removable.Count == 1 ? $"Delete {removable[0].Label}" : $"Delete {removable.Count} objects"))
			.ToList();
		tab.SelectObjects([]);
		tab.Execute(steps.Count == 1 ? steps[0] : new CompositeCommand($"Delete {removable.Count} objects", steps));
	}

	[RelayCommand]
	void FlipSelection()
	{
		if (ActiveTab is not { } tab)
			return;
		if (ObjectArrange.EditAll("Flip", EditableSelection(tab).Where(o => o.IsImage).ToList(), o => o.Flip = !o.Flip) is { } cmd)
		{
			tab.Editor.Record(cmd);
			tab.Editor.NotifyChanged();
			tab.RefreshInspectors();
		}
	}

	/// <summary>Turns the selected objects by some degrees (each round its own anchor).</summary>
	[RelayCommand]
	void RotateSelection(string degrees)
	{
		if (ActiveTab is not { } tab || !float.TryParse(degrees, System.Globalization.CultureInfo.InvariantCulture, out var by))
			return;
		if (ObjectArrange.EditAll("Turn", EditableSelection(tab).Where(o => o.CanRotate).ToList(), o => o.Rotation = ((o.Rotation + by) % 360 + 360) % 360) is { } cmd)
		{
			tab.Editor.Record(cmd);
			tab.Editor.NotifyChanged();
			tab.RefreshInspectors();
		}
	}

	public void CopyObjects(IReadOnlyList<MapObject> objects, bool cut)
	{
		if (ActiveTab is not { } tab || objects.Count == 0)
			return;
		_objectClipboard = objects.Select(o => o.Clone()).ToList();
		var text = ObjectClipboard.Write(_objectClipboard);
		if (Clipboard?.Invoke() is { } cb)
			_ = cb.SetTextAsync(text);
		if (cut)
		{
			tab.SelectObjects(objects);
			DeleteSelection();
		}
		Status = $"{(cut ? "Cut" : "Copied")} {objects.Count} object{(objects.Count == 1 ? "" : "s")}. Ctrl+V pastes them at the pointer, in this or another map.";
	}

	/// <summary>
	/// Pastes copied objects into the active object layer, centred on <paramref name="at"/> (the pointer) or a cell
	/// away from where they were copied. They come from the system clipboard when it holds TileSharp objects.
	/// </summary>
	public async Task PasteObjectsAsync(Point? at)
	{
		if (ActiveTab is not { } tab || Session is not { } s)
			return;
		var objects = _objectClipboard;
		if (Clipboard?.Invoke() is { } cb && ObjectClipboard.Read(await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(cb)) is { Count: > 0 } fromSystem)
			objects = fromSystem;
		if (objects.Count == 0)
		{
			Status = "Nothing to paste: copy objects first (Ctrl+C).";
			return;
		}
		if (tab.ActiveLayer is not ObjectLayer layer || layer.IsLocked)
		{
			Status = "Pick an object layer (that isn't locked) to paste into.";
			return;
		}
		var placed = at is { } p
			? ObjectClipboard.Place(tab.Map, objects, s.SpriteSize, p.X, p.Y)
			: ObjectClipboard.Place(tab.Map, objects.Select(o => Shifted(o, tab.Map.TileSize)).ToList(), s.SpriteSize, null, null);
		tab.Execute(new ObjectBatchCommand(layer, placed, add: true, placed.Count == 1 ? $"Paste {placed[0].Label}" : $"Paste {placed.Count} objects"));
		tab.SelectObjects(placed);
		await s.Assets.EnsureAsync(placed.Select(o => o.Sprite).OfType<string>());
		Status = $"Pasted {placed.Count} object{(placed.Count == 1 ? "" : "s")} into {layer.Name}";
	}

	static MapObject Shifted(MapObject o, int by)
	{
		var c = o.Clone();
		c.X += by;
		c.Y += by;
		return c;
	}

	/// <summary>Copies of the objects half a cell away, in their own layers, selected.</summary>
	public void DuplicateObjects(IReadOnlyList<MapObject> objects)
	{
		if (ActiveTab is not { } tab || objects.Count == 0)
			return;
		int by = Math.Max(1, tab.Map.TileSize / 2);
		var copies = new List<MapObject>();
		var steps = new List<IEditCommand>();
		foreach (var group in objects.GroupBy(o => tab.Map.LayerOf(o)!))
		{
			var placed = ObjectClipboard.Place(tab.Map, group.Select(o => Shifted(o, by)).ToList(), tab.Session.SpriteSize, null, null);
			copies.AddRange(placed);
			steps.Add(new ObjectBatchCommand(group.Key, placed, add: true, "Duplicate"));
		}
		tab.Execute(steps.Count == 1 ? steps[0] : new CompositeCommand("Duplicate", steps));
		tab.SelectObjects(copies);
		Status = $"Duplicated {copies.Count} object{(copies.Count == 1 ? "" : "s")}";
	}

	[RelayCommand]
	void CopySelection()
	{
		if (ActiveTab is { } tab)
			CopyObjects(EditableSelection(tab), cut: false);
	}

	[RelayCommand]
	void DuplicateSelection()
	{
		if (ActiveTab is { } tab)
			DuplicateObjects(EditableSelection(tab));
	}

	/// <summary>"raise", "lower", "front" or "back", within each selected object's layer.</summary>
	[RelayCommand]
	public void ReorderObjects(string how)
	{
		if (ActiveTab is not { } tab)
			return;
		var steps = EditableSelection(tab).GroupBy(o => tab.Map.LayerOf(o)!)
			.Select(g => new ReorderObjectsCommand(g.Key, g.ToHashSet(), how)).Where(c => c.ChangesAnything).Cast<IEditCommand>().ToList();
		if (steps.Count == 0)
			return;
		tab.Execute(steps.Count == 1 ? steps[0] : new CompositeCommand(steps[0].Name, steps));
		if (tab.SelectedObjects.Select(tab.Map.LayerOf).Any(l => l is { DrawOrder: DrawOrder.YSort }) && how is "raise" or "lower" or "front" or "back")
			Status = "The order changed. Sprites in a layer sorted by Y are still drawn by Y; set the layer's draw order to Manual to stack them by this order.";
	}

	[RelayCommand]
	void AlignSelection(string mode)
	{
		if (ActiveTab is not { } tab || !Enum.TryParse<AlignMode>(mode, out var m))
			return;
		if (ObjectArrange.Align(EditableSelection(tab), m, tab.Session.SpriteSize) is { } cmd)
		{
			tab.Editor.Record(cmd);
			tab.Editor.NotifyChanged();
			tab.RefreshInspectors();
		}
	}

	[RelayCommand]
	void DistributeSelection(string direction)
	{
		if (ActiveTab is not { } tab)
			return;
		if (ObjectArrange.Distribute(EditableSelection(tab), direction == "across", tab.Session.SpriteSize) is { } cmd)
		{
			tab.Editor.Record(cmd);
			tab.Editor.NotifyChanged();
			tab.RefreshInspectors();
		}
	}
}
