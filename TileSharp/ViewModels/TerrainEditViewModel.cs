using System.Runtime.CompilerServices;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>A choice in a terrain's surface picker (null: the terrain's own look).</summary>
public sealed record SurfaceChoice(Surface? Surface, string Name);

/// <summary>What a <see cref="TerrainEditViewModel"/> reports its changes to.</summary>
public interface ITerrainOwner
{
	/// <summary>A terrain changed (<paramref name="what"/>: the property, for undo).</summary>
	void TerrainChanged(TerrainEditViewModel terrain, string what);
	void PickTexture(TerrainEditViewModel terrain);
	/// <summary>Gives the terrain's texture frames and opens it in the pixel editor to draw them.</summary>
	Task AnimateTextureAsync(TerrainEditViewModel terrain);
	/// <summary>Opens the terrain's texture in the pixel editor.</summary>
	Task EditTextureAsync(TerrainEditViewModel terrain);
	/// <summary>The terrain texture's animation, if it is an animated image.</summary>
	SpriteSheet? FramesOf(TerrainEditViewModel terrain);
	void SetFrameDurations(TerrainEditViewModel terrain, int ms);
	/// <summary>Makes the terrain's texture a still image again (its pixels stay).</summary>
	void StopAnimating(TerrainEditViewModel terrain);
	/// <summary>The surface picker's choices: "Own look", then the surfaces; the same list until they change.</summary>
	IReadOnlyList<SurfaceChoice> SurfaceChoices { get; }
	/// <summary>Draws the terrain with a surface (null: with its own look).</summary>
	void SetSurface(TerrainEditViewModel terrain, Surface? surface);
	Task EditSurfaceAsync(TerrainEditViewModel terrain);
	Task NewSurfaceAsync(TerrainEditViewModel terrain);
}

/// <summary>One terrain of a set, for the terrain set editor: look, edges, behaviour, drawing order.</summary>
public sealed partial class TerrainEditViewModel(ITerrainOwner owner, TerrainDef def, int index) : ViewModelBase
{
	public TerrainDef Def => def;

	/// <summary>The terrain was changed from elsewhere (e.g. its frames in the pixel editor).</summary>
	internal void Refresh() => OnPropertyChanged(string.Empty);

	// ---- surface: your own drawn layers instead of the look settings

	/// <summary>
	/// "Own look", then every surface of the project. One list for all terrains (rebuilt only when the surfaces
	/// change): a picker given a new list when it switches terrains would carry its old choice over to the new one.
	/// </summary>
	public IReadOnlyList<SurfaceChoice> SurfaceChoices => owner.SurfaceChoices;

	public SurfaceChoice? SurfaceChoice
	{
		get => SurfaceChoices.FirstOrDefault(c => c.Surface?.Id == def.Surface) ?? SurfaceChoices.FirstOrDefault();
		set
		{
			if (value == null || value.Surface?.Id == def.Surface)
				return;
			owner.SetSurface(this, value.Surface);
			OnPropertyChanged(string.Empty);
		}
	}

	public bool HasSurface => def.Surface != null;
	/// <summary>The look settings apply (no surface draws it).</summary>
	public bool OwnLook => def.Surface == null;
	public string SurfaceText => def.SurfaceLook is { } s
		? $"Drawn with the surface {s.Name}: its layers, in this terrain's edge shape (below)."
		: def.Surface != null ? $"The surface '{def.Surface}' is missing: drawn with its own look." : "";

	[RelayCommand]
	async Task EditSurface() => await owner.EditSurfaceAsync(this);

	/// <summary>A new surface for this terrain (its texture, if it has one, as the first layer), opened to draw.</summary>
	[RelayCommand]
	async Task NewSurface() => await owner.NewSurfaceAsync(this);
	public int Number => index + 1;
	public byte Value => (byte)(index + 1);

	/// <summary>Something changed: <paramref name="what"/> names it for undo (and merges a slider's steps).</summary>
	void Changed([CallerMemberName] string what = "")
	{
		owner.TerrainChanged(this, what);
		OnPropertyChanged(string.Empty);
	}

	public string Name
	{
		get => def.Name;
		set
		{
			def.Name = value.Trim().Length > 0 ? value.Trim() : def.Name;
			Changed();
		}
	}

	public TerrainStyle Style
	{
		get => def.Style;
		set
		{
			def.Style = value;
			Changed();
		}
	}

	public bool IsAnimated => def.Style == TerrainStyle.Animated;
	public bool IsTexture => def.Style == TerrainStyle.Texture;

	public string Texture
	{
		get => def.Texture ?? "";
		set
		{
			def.Texture = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
			Changed();
		}
	}

	// ---- colours, as hex text and as colours for the pickers

	public string Color { get => def.Color.ToHex(); set => SetColor(value, c => def.Color = c); }
	public string Rim
	{
		get => def.Rim?.ToHex() ?? "";
		set
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				def.Rim = null;
				Changed();
			}
			else
				SetColor(value, c => def.Rim = c);
		}
	}
	public string Deep { get => def.Deep.ToHex(); set => SetColor(value, c => def.Deep = c); }
	public string Shallow { get => def.Shallow.ToHex(); set => SetColor(value, c => def.Shallow = c); }
	public string Shore { get => def.Shore.ToHex(); set => SetColor(value, c => def.Shore = c); }
	public string Glint { get => def.Glint.ToHex(); set => SetColor(value, c => def.Glint = c); }

	public Color ColorValue { get => ToColor(def.Color); set => SetPicked(value, c => def.Color = c); }
	public Color RimValue { get => ToColor(def.Rim ?? def.Color); set => SetPicked(value, c => def.Rim = c); }
	public Color DeepValue { get => ToColor(def.Deep); set => SetPicked(value, c => def.Deep = c); }
	public Color ShallowValue { get => ToColor(def.Shallow); set => SetPicked(value, c => def.Shallow = c); }
	public Color ShoreValue { get => ToColor(def.Shore); set => SetPicked(value, c => def.Shore = c); }
	public Color GlintValue { get => ToColor(def.Glint); set => SetPicked(value, c => def.Glint = c); }

	/// <summary>A rim colour along the edge (texture terrains).</summary>
	public bool HasRim
	{
		get => def.Rim != null;
		set
		{
			if (value == HasRim)
				return;
			def.Rim = value ? Darker(def.Color) : null;
			Changed();
		}
	}

	public IBrush ColorSwatch => Brush(def.Color);
	public IBrush RimSwatch => def.Rim is { } r ? Brush(r) : Brushes.Transparent;
	public IBrush DeepSwatch => Brush(def.Deep);
	public IBrush ShallowSwatch => Brush(def.Shallow);
	public IBrush ShoreSwatch => Brush(def.Shore);
	public IBrush GlintSwatch => Brush(def.Glint);

	// ---- edges: sliders work in whole numbers (percent of a cell)

	public static EdgeShape[] Shapes { get; } = Enum.GetValues<EdgeShape>();
	public EdgeShape Shape { get => def.Edge.Shape; set => SetEdge(def.Edge with { Shape = value }); }
	public bool IsOrganic => def.Edge.Shape == EdgeShape.Organic;
	public bool IsSmooth => def.Edge.Shape == EdgeShape.Smooth;
	public bool IsBlocky => def.Edge.Shape == EdgeShape.Blocky;
	public bool CanSpread => def.Edge.Shape != EdgeShape.Blocky;

	[RelayCommand]
	void SetShape(string shape)
	{
		if (Enum.TryParse<EdgeShape>(shape, out var s))
			SetEdge(def.Edge with { Shape = s }, nameof(Shape));
	}

	public int Roughness { get => Pct(def.Edge.Roughness); set => SetEdge(def.Edge with { Roughness = value / 100f }); }
	public int Grain { get => def.Edge.Grain; set => SetEdge(def.Edge with { Grain = Math.Clamp(value, 1, 8) }); }
	public int Spread { get => Pct(def.Edge.Spread); set => SetEdge(def.Edge with { Spread = value / 100f }); }
	public int RimWidth { get => Pct(def.Edge.RimWidth); set => SetEdge(def.Edge with { RimWidth = value / 100f }); }
	public int ShadowWidth { get => Pct(def.Edge.ShadowWidth); set => SetEdge(def.Edge with { ShadowWidth = value / 100f }); }
	public int ShadowOpacity { get => Pct(def.Edge.ShadowOpacity); set => SetEdge(def.Edge with { ShadowOpacity = value / 100f }); }
	public int ShoreWidth { get => Pct(def.Edge.ShoreWidth); set => SetEdge(def.Edge with { ShoreWidth = value / 100f }); }
	public int ShallowWidth { get => Pct(def.Edge.ShallowWidth); set => SetEdge(def.Edge with { ShallowWidth = value / 100f }); }
	public int Glints { get => Pct(def.Edge.Glints); set => SetEdge(def.Edge with { Glints = value / 100f }); }
	public bool IsDefaultEdge => def.Edge == TerrainEdge.Default;

	/// <summary>Back to TileSharp's original look for the edges.</summary>
	[RelayCommand]
	void ResetEdge() => SetEdge(TerrainEdge.Default, "Reset edges");

	static int Pct(float v) => (int)MathF.Round(v * 100);

	void SetEdge(TerrainEdge edge, [CallerMemberName] string what = "")
	{
		if (edge == def.Edge)
			return;
		def.Edge = edge;
		Changed(what);
	}

	// ---- behaviour

	/// <summary>Animated style: wave strokes drift across it and glints twinkle.</summary>
	public bool Waves
	{
		get => def.Waves;
		set
		{
			def.Waves = value;
			Changed();
		}
	}

	// ---- an animated texture: frames in the image, drawn in the pixel editor

	/// <summary>The texture's animation: the image's own (its sidecar), shared with everything using the image.</summary>
	SpriteSheet? Frames => owner.FramesOf(this);
	public bool HasTexture => def.Texture != null;
	public bool HasFrames => Frames != null;
	public bool CanAnimateTexture => def.Texture != null && Frames == null;
	public string FramesText => def.Texture == null ? "Choose a texture to animate it."
		: Frames is not { } f ? "Still: the whole image repeats."
		: f.FrameCount <= 1 ? $"1 frame of {f.FrameWidth} × {f.FrameHeight}: add frames in the pixel editor."
		: $"{f.FrameCount} frames of {f.FrameWidth} × {f.FrameHeight}, {f.Durations.Sum()} ms a loop";

	/// <summary>Every frame's duration (ms); the first one's when they differ.</summary>
	public int FrameDuration
	{
		get => Frames?.Durations.FirstOrDefault() ?? 150;
		set
		{
			if (Frames is not { } f || value <= 0 || f.Durations.All(d => d == value))
				return;
			owner.SetFrameDurations(this, Math.Clamp(value, 1, 60000));
			OnPropertyChanged(string.Empty);
		}
	}

	/// <summary>Makes the texture an animation (its frames are then drawn in the pixel editor).</summary>
	[RelayCommand]
	async Task AnimateTexture() => await owner.AnimateTextureAsync(this);

	/// <summary>Back to a still texture: the whole image repeats.</summary>
	[RelayCommand]
	void StopAnimating()
	{
		owner.StopAnimating(this);
		OnPropertyChanged(string.Empty);
	}

	[RelayCommand]
	async Task EditTexture() => await owner.EditTextureAsync(this);

	/// <summary>Blocks movement in the collision map.</summary>
	public bool Solid
	{
		get => def.Solid;
		set
		{
			def.Solid = value;
			Changed();
		}
	}

	// ---- drawing order

	/// <summary>"Over Grass, Dirt · under Water", from the drawing order.</summary>
	public string OrderText { get; private set; } = "";

	internal void RefreshOrder(IList<TerrainEditViewModel> order)
	{
		int i = order.IndexOf(this);
		var below = order.Take(i).Select(t => t.Name).ToList();
		var above = order.Skip(i + 1).Select(t => t.Name).ToList();
		OrderText = (below.Count > 0 ? "Draws over " + string.Join(", ", below) : "Drawn under everything")
		            + (above.Count > 0 ? " · under " + string.Join(", ", above) : " · on top");
		OnPropertyChanged(nameof(OrderText));
	}

	void SetColor(string text, Action<Rgba> set, [CallerMemberName] string what = "")
	{
		try
		{
			set(Rgba.Parse(text.Trim()));
		}
		catch (Exception)
		{
			// ignore malformed input; the field shows the old value again
		}
		Changed(what);
	}

	void SetPicked(Color c, Action<Rgba> set, [CallerMemberName] string what = "")
	{
		set(new Rgba(c.R, c.G, c.B, c.A));
		Changed(what.Replace("Value", ""));
	}

	static Color ToColor(Rgba c) => Avalonia.Media.Color.FromArgb(c.A, c.R, c.G, c.B);
	static Rgba Darker(Rgba c) => new((byte)(c.R * 0.7), (byte)(c.G * 0.7), (byte)(c.B * 0.7), c.A);

	[RelayCommand]
	void BrowseTexture() => owner.PickTexture(this);

	static IBrush Brush(Rgba c) => new SolidColorBrush(Avalonia.Media.Color.FromArgb(c.A, c.R, c.G, c.B));
}
