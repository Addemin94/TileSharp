using TileSharp.Core.Editing;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Object templates: saving one from an object, placing it, and its instances following it.</summary>
public sealed partial class MainViewModel
{
	/// <summary>Makes a template of the object; the object becomes its first instance.</summary>
	public async Task SaveAsTemplateAsync(MapObject o)
	{
		if (Session is not { } s || CurrentMap is not { } tab)
			return;
		var name = await AskText("Save as template", "Name", o.Name.Length > 0 ? o.Name : o.Class.Length > 0 ? o.Class : o.Label);
		if (string.IsNullOrWhiteSpace(name))
			return;
		var template = new ObjectTemplate
		{
			Id = Project.MakeId(name, s.Project.Templates.Select(t => t.Id)),
			Name = name.Trim(),
			Object = ObjectTemplates.TemplateOf(o),
		};
		s.Project.Templates.Add(template);
		s.MarkChanged();
		tab.EditObject(o, "Make template instance", x =>
		{
			x.Template = template.Id;
			x.Overrides = [];
		});
		Palette.RebuildTemplates();
		tab.RefreshInspectors();
		Status = $"Saved the template {template.Name}: place it from Templates in the palette. Its instances follow it when you update it.";
	}

	/// <summary>
	/// Makes the template what this instance is now; every instance in the open maps follows, except in what it had
	/// changed itself. Maps not open follow when they're opened.
	/// </summary>
	public void UpdateTemplate(MapObject from)
	{
		if (Session is not { } s || s.Project.Template(from.Template) is not { } template)
			return;
		var old = template.Object;
		// what each instance had changed, measured against the template as it was
		var instances = Documents.OfType<MapTabViewModel>()
			.SelectMany(tab => tab.Map.AllObjects.Where(o => o.Template == template.Id).Select(o => (tab, o, overrides: o == from ? new HashSet<string>() : ObjectTemplates.Differences(o, old))))
			.ToList();
		template.Object = ObjectTemplates.TemplateOf(from);
		s.MarkChanged();
		int changed = 0;
		foreach (var group in instances.GroupBy(i => i.tab))
		{
			var steps = new List<IEditCommand>();
			foreach (var (_, o, overrides) in group)
			{
				var before = o.Clone();
				ObjectTemplates.Apply(o, template.Object, overrides);
				var step = new ObjectEditCommand($"Update {template.Name}", o, before);
				if (step.ChangesAnything || !o.Overrides.SetEquals(before.Overrides))
				{
					steps.Add(step);
					if (o != from)
						changed++;
				}
			}
			if (steps.Count > 0)
			{
				group.Key.Editor.Record(new CompositeCommand($"Update template {template.Name}", steps));
				group.Key.Editor.InvalidateAll();
				group.Key.RefreshInspectors();
			}
		}
		Palette.RebuildTemplates();
		Status = changed switch
		{
			0 => $"Updated {template.Name}.",
			1 => $"Updated {template.Name}: 1 other instance follows (what it changed itself stays).",
			_ => $"Updated {template.Name}: {changed} other instances follow (what they changed themselves stays).",
		};
	}

	/// <summary>Puts an instance back to its template: every change made on the map goes.</summary>
	public void ResetToTemplate(MapObject o)
	{
		if (Session?.Project.Template(o.Template) is not { } template || CurrentMap is not { } tab)
			return;
		tab.EditObject(o, $"Reset to {template.Name}", x => ObjectTemplates.Apply(x, template.Object, new HashSet<string>()));
		tab.RefreshInspectors();
	}

	/// <summary>Cuts the link: the object stays as it is and stops following the template.</summary>
	public void DetachTemplate(MapObject o)
	{
		if (CurrentMap is not { } tab || o.Template == null)
			return;
		tab.EditObject(o, "Detach from template", x =>
		{
			x.Template = null;
			x.Overrides = [];
		});
		tab.RefreshInspectors();
	}

	/// <summary>Deletes a template: its instances (in open maps now, the others when opened) become plain objects.</summary>
	public void RemoveTemplate(ObjectTemplate template)
	{
		if (Session is not { } s)
			return;
		s.Project.Templates.Remove(template);
		s.MarkChanged();
		foreach (var tab in Documents.OfType<MapTabViewModel>())
		{
			var steps = new List<IEditCommand>();
			foreach (var o in tab.Map.AllObjects.Where(o => o.Template == template.Id))
			{
				var before = o.Clone();
				o.Template = null;
				o.Overrides = [];
				steps.Add(new ObjectEditCommand("Detach from template", o, before));
			}
			if (steps.Count > 0)
			{
				tab.Editor.Record(new CompositeCommand($"Delete template {template.Name}", steps));
				tab.RefreshInspectors();
			}
		}
		Palette.RebuildTemplates();
		Status = $"Deleted the template {template.Name}; its instances are plain objects now.";
	}

	/// <summary>Classes or enums changed (Project Settings): inspectors show the new types and defaults, maps the new colours.</summary>
	internal void OnTypesChanged()
	{
		foreach (var tab in Documents.OfType<MapTabViewModel>())
		{
			tab.RebuildInspectors();
			tab.Editor.NotifyChanged();
		}
		Palette.RefreshTileInspector();
		Redraw?.Invoke();
	}
}
