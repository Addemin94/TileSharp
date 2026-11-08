using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;

namespace TileSharp.Controls;

/// <summary>
/// A terrain shown the way maps draw it: a blob, a curving path, a thin strip and a lone corner of it over
/// another terrain of the set, so every kind of edge shows. Drawn by the real terrain renderer, at a whole-number
/// zoom; animated terrains move. Bump <see cref="Revision"/> after changing the terrain.
/// </summary>
public sealed class TerrainPreview : Control
{
	public static readonly StyledProperty<TerrainSet?> SetProperty = AvaloniaProperty.Register<TerrainPreview, TerrainSet?>(nameof(Set));
	public static readonly StyledProperty<byte> TerrainProperty = AvaloniaProperty.Register<TerrainPreview, byte>(nameof(Terrain));
	public static readonly StyledProperty<byte> BackgroundTerrainProperty = AvaloniaProperty.Register<TerrainPreview, byte>(nameof(BackgroundTerrain));
	public static readonly StyledProperty<IMapAssets?> AssetsProperty = AvaloniaProperty.Register<TerrainPreview, IMapAssets?>(nameof(Assets));
	public static readonly StyledProperty<int> RevisionProperty = AvaloniaProperty.Register<TerrainPreview, int>(nameof(Revision));

	const int Cells = 14, Rows = 8, Cell = 16;
	readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
	DispatcherTimer? _timer;
	WriteableBitmap? _bitmap;
	bool _dirty = true;
	/// <summary>The animations in the last picture (waves, texture frames) and the frame each showed.</summary>
	readonly List<(IFrameClock clock, int frame)> _clocks = new();

	static TerrainPreview()
	{
		AffectsRender<TerrainPreview>(SetProperty, TerrainProperty, BackgroundTerrainProperty, AssetsProperty, RevisionProperty);
	}

	public TerrainPreview() => Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

	public TerrainSet? Set { get => GetValue(SetProperty); set => SetValue(SetProperty, value); }
	/// <summary>The terrain to show (its value: index + 1).</summary>
	public byte Terrain { get => GetValue(TerrainProperty); set => SetValue(TerrainProperty, value); }
	/// <summary>The terrain around it (0: nothing).</summary>
	public byte BackgroundTerrain { get => GetValue(BackgroundTerrainProperty); set => SetValue(BackgroundTerrainProperty, value); }
	public IMapAssets? Assets { get => GetValue(AssetsProperty); set => SetValue(AssetsProperty, value); }
	public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

	/// <summary>The rendered sample (tests).</summary>
	public Image32? Picture { get; private set; }

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == SetProperty || change.Property == TerrainProperty || change.Property == BackgroundTerrainProperty
		    || change.Property == AssetsProperty || change.Property == RevisionProperty)
			_dirty = true;
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		_timer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Render, (_, _) =>
		{
			long now = _clock.ElapsedMilliseconds;
			if (IsEffectivelyVisible && _clocks.Any(c => c.clock.FrameAt(now) != c.frame))
			{
				_dirty = true;
				InvalidateVisual();
			}
		});
		_timer.Start();
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		_timer?.Stop();
	}

	/// <summary>The sample's corners: the background everywhere, the terrain in a blob, a path, a strip and one corner.</summary>
	static MapDocument Sample(TerrainSet set, byte terrain, byte background)
	{
		var map = new MapDocument(Cells, Rows) { TileSize = Cell };
		var layer = map.NewTerrainLayer("Preview", set.Id);
		// edge and blob sets show the terrain on its own: its cells' tiles don't blend with others
		Array.Fill(layer.Corners, set.IsCellBased ? (byte)0 : background);
		void Set(int x, int y)
		{
			if (map.TryVertexIndex(x, y, out int i))
				layer.Corners[i] = terrain;
		}
		// a blob
		for (int y = 0; y <= Rows; y++)
			for (int x = 0; x <= Cells; x++)
			{
				double dx = (x - 3.6) / 2.9, dy = (y - 4) / 2.6;
				if (dx * dx + dy * dy <= 1)
					Set(x, y);
			}
		// a curving path, one corner wide
		for (int x = 7; x <= 13; x++)
			Set(x, (int)Math.Round(2 + Math.Sin(x * 0.9) * 0.8));
		// a two-wide strip
		for (int x = 8; x <= 12; x++)
		{
			Set(x, 5);
			Set(x, 6);
		}
		// a lone corner
		Set(13, 7);
		map.Layers.Add(layer);
		return map;
	}

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(new SolidColorBrush(Color.Parse("#1E1F22")), new Rect(Bounds.Size), 6);
		if (Set is not { } set || Terrain == 0 || Terrain > set.Terrains.Count || Assets is not { } assets)
			return;
		if (_dirty || _bitmap == null)
		{
			_dirty = false;
			long time = _clock.ElapsedMilliseconds;
			_clocks.Clear();
			var project = new Project();
			project.TerrainSets.Add(set);
			var map = Sample(set, Terrain, BackgroundTerrain);
			var img = new MapRenderer(map, project, assets).RenderMap(new Core.Rendering.RenderOptions
			{
				Time = time,
				Animated = (key, frame) =>
				{
					if (key is IFrameClock c && _clocks.All(x => x.clock != c))
						_clocks.Add((c, frame));
				},
			});
			Picture = img;
			_bitmap = AssetStore.ToBitmap(img);
		}
		// whole-number zoom when it's at least 2, else whatever fits (1x would be tiny)
		double fit = Math.Min((Bounds.Width - 12) / (Cells * Cell), (Bounds.Height - 12) / (Rows * Cell));
		double scale = fit >= 2 ? Math.Floor(fit) : Math.Max(0.25, fit);
		double w = Cells * Cell * scale, h = Rows * Cell * scale;
		var dst = new Rect(Math.Round((Bounds.Width - w) / 2), Math.Round((Bounds.Height - h) / 2), w, h);
		ctx.FillRectangle(PixelCanvas.Checker(), dst);
		ctx.DrawImage(_bitmap, new Rect(0, 0, Cells * Cell, Rows * Cell), dst);
	}
}
