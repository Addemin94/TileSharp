using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;

namespace TileSharp.ViewModels;

/// <summary>Pixel editor tools. Pointer only selects a tile (or does nothing on a plain sprite): it never paints.</summary>
public enum PixelTool { Pencil, Eraser, Fill, Picker, Line, Rect, Ellipse, Select, Pointer }

public sealed record Swatch(Rgba Color, IBrush Brush, string Hex);

/// <summary>Pixel editor tools and colours, shared by all open images.</summary>
public sealed partial class PixelToolsViewModel : ViewModelBase
{
	readonly MainViewModel _main;

	public PixelToolsViewModel(MainViewModel main)
	{
		_main = main;
		foreach (var hex in DefaultPalette)
			Palette.Add(MakeSwatch(Rgba.Parse(hex)));
	}

	/// <summary>"Endesga 32", a popular general-purpose pixel art palette.</summary>
	static readonly string[] DefaultPalette =
	[
		"#be4a2f", "#d77643", "#ead4aa", "#e4a672", "#b86f50", "#733e39", "#3e2731", "#a22633",
		"#e43b44", "#f77622", "#feae34", "#fee761", "#63c74d", "#3e8948", "#265c42", "#193c3e",
		"#124e89", "#0099db", "#2ce8f5", "#ffffff", "#c0cbdc", "#8b9bb4", "#5a6988", "#3a4466",
		"#262b44", "#181425", "#ff0044", "#68386c", "#b55088", "#f6757a", "#e8b796", "#c28569",
	];

	public ObservableCollection<Swatch> Palette { get; } = new();
	/// <summary>Colours used in the active image, most common first.</summary>
	public ObservableCollection<Swatch> ImageColors { get; } = new();

	// the pointer is the default: a click selects a tile and never leaves a stray dot
	PixelTool _tool = PixelTool.Pointer;

	public PixelTool Tool
	{
		get => _tool;
		set
		{
			if (_tool == value)
				return;
			if (_tool == PixelTool.Select)
				_main.ActiveImage?.CommitFloating();
			_tool = value;
			OnPropertyChanged();
			foreach (var n in new[] { nameof(IsPencil), nameof(IsEraser), nameof(IsFill), nameof(IsPicker), nameof(IsLine), nameof(IsRect), nameof(IsEllipse), nameof(IsSelect), nameof(IsPointer), nameof(Hint), nameof(ShowSize), nameof(ShowFillShapes) })
				OnPropertyChanged(n);
			_main.ActiveImage?.NotifyChanged();
		}
	}

	public bool IsPencil => Tool == PixelTool.Pencil;
	public bool IsEraser => Tool == PixelTool.Eraser;
	public bool IsFill => Tool == PixelTool.Fill;
	public bool IsPicker => Tool == PixelTool.Picker;
	public bool IsLine => Tool == PixelTool.Line;
	public bool IsRect => Tool == PixelTool.Rect;
	public bool IsEllipse => Tool == PixelTool.Ellipse;
	public bool IsSelect => Tool == PixelTool.Select;
	public bool IsPointer => Tool == PixelTool.Pointer;
	public bool ShowSize => Tool is PixelTool.Pencil or PixelTool.Eraser or PixelTool.Line;
	public bool ShowFillShapes => Tool is PixelTool.Rect or PixelTool.Ellipse;

	public string Hint => Tool switch
	{
		PixelTool.Pencil => "Left: primary colour, right: secondary. Shift+click draws a line from the last point.",
		PixelTool.Eraser => "Erase to transparent.",
		PixelTool.Fill => "Fill the connected area. Shift fills every pixel of that colour.",
		PixelTool.Picker => "Left picks the primary colour, right the secondary.",
		PixelTool.Line => "Drag to draw a line.",
		PixelTool.Rect => "Drag to draw a rectangle. Shift makes a square.",
		PixelTool.Ellipse => "Drag to draw an ellipse. Shift makes a circle.",
		PixelTool.Select => "Drag to select, drag inside to move. Ctrl+C / X / V, Del clears, Esc deselects.",
		_ => _main.ActiveImage?.Doc.HasTiles == true
			? "Click a tile to select it: tile operations, Seamless and Mirror work on it. Pick a tool on the left to draw."
			: "The pointer never paints. Pick a tool on the left to draw (B pencil).",
	};

	[RelayCommand]
	void SetTool(string name)
	{
		if (Enum.TryParse<PixelTool>(name, out var t))
			Tool = t;
	}

	[ObservableProperty] private int _brushSize = 1;
	/// <summary>Mirrors drawing left to right across the tile's (or image's) centre.</summary>
	[ObservableProperty] private bool _mirrorX;
	/// <summary>Mirrors drawing top to bottom across the tile's (or image's) centre.</summary>
	[ObservableProperty] private bool _mirrorY;
	[ObservableProperty] private bool _fillShapes;
	[ObservableProperty] private Rgba _primary = new(24, 20, 37);
	[ObservableProperty] private Rgba _secondary = Rgba.Transparent;

	partial void OnPrimaryChanged(Rgba value) => RaiseColors();
	partial void OnSecondaryChanged(Rgba value) => RaiseColors();
	partial void OnMirrorXChanged(bool value) => _main.ActiveImage?.NotifyChanged();
	partial void OnMirrorYChanged(bool value) => _main.ActiveImage?.NotifyChanged();
	partial void OnBrushSizeChanged(int value) => _main.ActiveImage?.NotifyChanged();

	void RaiseColors()
	{
		foreach (var n in new[] { nameof(PrimaryBrush), nameof(SecondaryBrush), nameof(PrimaryHex), nameof(SecondaryHex), nameof(PrimaryColor) })
			OnPropertyChanged(n);
	}

	public IBrush PrimaryBrush => ToBrush(Primary);
	public IBrush SecondaryBrush => ToBrush(Secondary);

	public string PrimaryHex
	{
		get => Primary.ToHex();
		set
		{
			try
			{
				Primary = Rgba.Parse(value.Trim());
			}
			catch (Exception)
			{
				RaiseColors();
			}
		}
	}

	public string SecondaryHex
	{
		get => Secondary.ToHex();
		set
		{
			try
			{
				Secondary = Rgba.Parse(value.Trim());
			}
			catch (Exception)
			{
				RaiseColors();
			}
		}
	}

	/// <summary>The primary colour for the colour picker control.</summary>
	public Color PrimaryColor
	{
		get => Color.FromArgb(Primary.A, Primary.R, Primary.G, Primary.B);
		set => Primary = new Rgba(value.R, value.G, value.B, value.A);
	}

	[RelayCommand]
	void SwapColors() => (Primary, Secondary) = (Secondary, Primary);

	[RelayCommand]
	void PickSwatch(Swatch? s)
	{
		if (s != null)
			Primary = s.Color;
	}

	public void ChangeBrush(int delta) => BrushSize = Math.Clamp(BrushSize + delta, 1, 16);

	/// <summary>Re-reads the active image's colours.</summary>
	public void RefreshImageColors()
	{
		ImageColors.Clear();
		if (_main.ActiveImage is { } tab)
			foreach (var c in PixelEditing.UsedColors(tab.Doc.Image, 48))
				ImageColors.Add(MakeSwatch(c));
	}

	static Swatch MakeSwatch(Rgba c) => new(c, ToBrush(c), c.ToHex());

	static IBrush ToBrush(Rgba c) => new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
}
