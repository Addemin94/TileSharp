using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>A template in the palette: its picture (sprites, tiles) or its shape's icon.</summary>
public sealed partial class TemplateItem(PaletteViewModel palette, ObjectTemplate template, IImage? picture, Geometry? icon, bool selected) : ViewModelBase
{
	public ObjectTemplate Template => template;
	public string Name => template.Name;
	public IImage? Picture => picture;
	public Geometry? Icon => icon;
	public bool HasPicture => picture != null;
	public bool IsSelected => selected;
	/// <summary>The picked template is outlined in the accent colour.</summary>
	public IBrush Border => selected && Avalonia.Application.Current?.TryGetResource("Accent", null, out var accent) == true && accent is IBrush b
		? b
		: Brushes.Transparent;
	public string Tip => $"{template.Name}: click, then click on the map to place it (N)";

	[RelayCommand]
	void Use() => palette.UseTemplate(template);

	[RelayCommand]
	Task Rename() => palette.RenameTemplateAsync(template);

	[RelayCommand]
	void Remove() => palette.RemoveTemplate(template);
}

public sealed partial class PaletteViewModel
{
	public ObservableCollection<TemplateItem> Templates { get; } = new();
	public bool HasTemplates => Templates.Count > 0;

	/// <summary>What the Place template tool places.</summary>
	[ObservableProperty] private ObjectTemplate? _selectedTemplate;

	partial void OnSelectedTemplateChanged(ObjectTemplate? value) => RebuildTemplates();

	public void RebuildTemplates()
	{
		Templates.Clear();
		if (Session is not { } s)
			return;
		if (SelectedTemplate != null && !s.Project.Templates.Contains(SelectedTemplate))
			SelectedTemplate = null;
		foreach (var t in s.Project.Templates)
		{
			IImage? picture = null;
			if (t.Object.IsImage && Core.Rendering.MapRenderer.ImageSource(t.Object, s.Project, s.Assets, 0) is { } source
			    && s.Assets.Bitmap(source.image) is { } bmp)
				picture = new CroppedBitmap(bmp, new Avalonia.PixelRect(source.src.x, source.src.y, Math.Max(1, source.src.w), Math.Max(1, source.src.h)));
			var icon = LayerItemViewModel.Resource(t.Object.Kind switch
			{
				ObjectKind.Point => "I.Point",
				ObjectKind.Circle => "I.Circle",
				ObjectKind.Ellipse => "I.Ellipse",
				ObjectKind.Text => "I.Text",
				ObjectKind.Polygon => "I.Polygon",
				ObjectKind.Polyline => "I.Path",
				_ => "I.Rect",
			});
			Templates.Add(new TemplateItem(this, t, picture, icon, t == SelectedTemplate));
		}
		OnPropertyChanged(nameof(HasTemplates));
	}

	/// <summary>Picks a template and the Place template tool, ready to click it onto the map.</summary>
	internal void UseTemplate(ObjectTemplate t)
	{
		SelectedTemplate = t;
		_main.SetToolCommand.Execute(TileSharp.Plugins.PlaceTemplateTool.ToolId);
		_main.Status = $"Click on the map to place {t.Name}.";
	}

	internal async Task RenameTemplateAsync(ObjectTemplate t)
	{
		var name = await _main.AskText("Rename template", "Name", t.Name);
		if (string.IsNullOrWhiteSpace(name) || Session is not { } s)
			return;
		t.Name = name.Trim();
		s.MarkChanged();
		RebuildTemplates();
	}

	internal void RemoveTemplate(ObjectTemplate t) => _main.RemoveTemplate(t);
}
