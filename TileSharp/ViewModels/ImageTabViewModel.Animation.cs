using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>A frame in the pixel editor's timeline (a sprite sheet frame or a tile animation frame).</summary>
public sealed partial class FrameItem(ImageTabViewModel tab, int index, Rect area, int duration, bool current) : ViewModelBase
{
	public int Index => index;
	public int Number => index + 1;
	public Rect Area => area;
	public bool IsCurrent => current;
	public ImageTabViewModel Tab => tab;

	public int Duration
	{
		get => duration;
		set
		{
			if (value != duration && value > 0)
				tab.SetFrameDuration(index, Math.Clamp(value, 1, 60000));
		}
	}

	[RelayCommand]
	void Select() => tab.SelectFrame(index);
}

/// <summary>
/// Animation editing. Sprites can be turned into sprite sheets (frames in a row, each with a duration);
/// tileset tiles can get an animation made of other tiles. Both show up as a frame timeline.
/// </summary>
public sealed partial class ImageTabViewModel
{
	public ObservableCollection<FrameItem> Frames { get; } = new();

	/// <summary>Show only the focused frame of a sprite sheet (with the previous one as onion skin).</summary>
	[ObservableProperty] private bool _frameView;
	[ObservableProperty] private bool _onionSkin = true;
	[ObservableProperty] private int _newFrameCount = 4;
	[ObservableProperty] private int _newFrameDuration = 120;
	[ObservableProperty] private int _sheetFrameWidth;
	[ObservableProperty] private int _sheetFrameHeight;

	/// <summary>The base tile whose animation the timeline shows (tilesets).</summary>
	[ObservableProperty] private int _animationTileId;

	partial void OnFrameViewChanged(bool value) => Changed?.Invoke();
	partial void OnOnionSkinChanged(bool value) => Changed?.Invoke();

	/// <summary>The image's animation (kept in its sidecar): sprites, library tiles and terrain textures alike.</summary>
	public SpriteSheet? Sheet => Tileset == null ? Session.Project.SpriteSheet(Path) : null;
	public bool IsSheet => Sheet != null;
	public bool CanMakeSheet => Tileset == null && Sheet == null;
	public TileAnimation? TileAnimation => Tileset != null && Tileset.Animations.TryGetValue(AnimationTileId, out var a) ? a : null;
	public bool HasTileAnimation => TileAnimation != null;
	public bool CanMakeTileAnimation => Tileset != null && TileAnimation == null;
	public bool HasTimeline => Frames.Count > 0;
	public int CurrentFrame => Frames.FirstOrDefault(f => f.IsCurrent)?.Index ?? -1;
	public string TimelineTitle => IsSheet ? $"Frame {CurrentFrame + 1} of {Frames.Count}" : $"Tile {AnimationTileId} animation";
	public string AnimationHeader => Tileset != null ? $"Tile {AnimationTileId} animation" : "Animation";

	/// <summary>Frame areas and durations for the animated preview.</summary>
	public IReadOnlyList<Rect> PreviewFrames => Frames.Select(f => f.Area).ToList();
	public IReadOnlyList<int> PreviewDurations => Frames.Select(f => f.Duration).ToList();

	void InitAnimation()
	{
		if (Sheet is { } sheet)
		{
			Doc.TileWidth = sheet.FrameWidth;
			Doc.TileHeight = sheet.FrameHeight;
			FrameView = true;
		}
		// a strip like 64 x 16 is probably 4 frames of 16 x 16
		int h = Doc.Image.Height;
		SheetFrameHeight = h;
		SheetFrameWidth = Doc.Image.Width % h == 0 ? h : Doc.Image.Width;
		AnimationTileId = FocusTileId;
		RebuildFrames();
	}

	/// <summary>Called when the focused tile moves: keeps the timeline on the animation being edited.</summary>
	void FocusMovedForAnimation()
	{
		if (Tileset != null)
		{
			int id = FocusTileId;
			// stay on the current animation while visiting its frames
			bool isFrameOfCurrent = TileAnimation?.Frames.Any(f => f.TileId == id) == true;
			if (Tileset.Animations.ContainsKey(id) || !isFrameOfCurrent)
				AnimationTileId = id;
		}
		RebuildFrames();
	}

	partial void OnAnimationTileIdChanged(int value) => RaiseAnimation();

	public void RebuildFrames()
	{
		Frames.Clear();
		if (Sheet is { } sheet)
		{
			int current = FocusTileId;
			for (int i = 0; i < sheet.FrameCount; i++)
			{
				var (x, y, w, h) = sheet.FrameRect(i, Doc.Image.Width);
				Frames.Add(new FrameItem(this, i, new Rect(x, y, w, h), sheet.Durations[i], i == current));
			}
		}
		else if (TileAnimation is { } anim)
		{
			bool marked = false;
			for (int i = 0; i < anim.Frames.Count; i++)
			{
				var f = anim.Frames[i];
				var a = TileArea(f.TileId);
				bool current = !marked && f.TileId == FocusTileId;
				marked |= current;
				Frames.Add(new FrameItem(this, i, new Rect(a.X, a.Y, a.Width, a.Height), f.Duration, current));
			}
		}
		RaiseAnimation();
	}

	void RaiseAnimation()
	{
		foreach (var n in new[] { nameof(Sheet), nameof(IsSheet), nameof(CanMakeSheet), nameof(TileAnimation), nameof(HasTileAnimation), nameof(CanMakeTileAnimation),
			         nameof(HasTimeline), nameof(CurrentFrame), nameof(TimelineTitle), nameof(AnimationHeader), nameof(PreviewFrames), nameof(PreviewDurations), nameof(FocusText) })
			OnPropertyChanged(n);
		Changed?.Invoke();
	}

	PixelArea TileArea(int tileId) => Doc.TileRect(tileId % Doc.Columns, tileId / Doc.Columns);

	/// <summary>The frame before the focused one (for onion skinning), if the focus is on a frame.</summary>
	public PixelArea? PreviousFrameArea
	{
		get
		{
			int i = CurrentFrame;
			if (i < 0 || Frames.Count < 2)
				return null;
			var a = Frames[(i - 1 + Frames.Count) % Frames.Count].Area;
			return new PixelArea((int)a.X, (int)a.Y, (int)a.Width, (int)a.Height);
		}
	}

	public void SelectFrame(int index)
	{
		if (index < 0 || index >= Frames.Count)
			return;
		CommitFloating();
		var a = Frames[index].Area;
		var (c, r) = Doc.TileAt((int)a.X, (int)a.Y);
		FocusColumn = c;
		FocusRow = r;
		if (Tileset != null)
			RebuildFrames(); // focus on a frame tile keeps the same animation
	}

	[RelayCommand]
	void NextFrame() => SelectFrame(Frames.Count == 0 ? -1 : (CurrentFrame + 1) % Frames.Count);

	[RelayCommand]
	void PreviousFrame() => SelectFrame(Frames.Count == 0 ? -1 : (CurrentFrame - 1 + Frames.Count) % Frames.Count);

	/// <summary>Records an animation change together with what must be refreshed when it is undone or redone.</summary>
	void AnimationEdit(string name, Action apply, Action revert)
	{
		var cmd = new ActionCommand(name, () =>
		{
			apply();
			AnimationChanged();
		}, () =>
		{
			revert();
			AnimationChanged();
		});
		CommitFloating();
		Execute(cmd);
	}

	void AnimationChanged()
	{
		if (Sheet is { } sheet)
		{
			Doc.TileWidth = sheet.FrameWidth;
			Doc.TileHeight = sheet.FrameHeight;
		}
		else if (Tileset == null)
			Doc.TileWidth = Doc.TileHeight = 0;
		Session.MarkChanged(); // saved in the image's sidecar (tile animations: the project); maps re-render
		RebuildFrames();
		RefreshBitmap();
	}

	// ---------------- sprite sheets ----------------

	[RelayCommand]
	void MakeSheet()
	{
		int fw = Math.Clamp(SheetFrameWidth, 1, Width), fh = Math.Clamp(SheetFrameHeight, 1, Height);
		var sheet = new SpriteSheet { Path = Path, FrameWidth = fw, FrameHeight = fh };
		int count = Width / fw * (Height / fh);
		sheet.Durations = Enumerable.Repeat(NewFrameDuration, Math.Max(1, count)).ToList();
		AnimationEdit("Make animated", () => Session.Project.SpriteSheets.Add(sheet), () => Session.Project.SpriteSheets.Remove(sheet));
		FrameView = true;
		SelectFrame(0);
	}

	[RelayCommand]
	void RemoveSheet()
	{
		if (Sheet is not { } sheet)
			return;
		AnimationEdit("Remove animation", () => Session.Project.SpriteSheets.Remove(sheet), () => Session.Project.SpriteSheets.Add(sheet));
		FrameView = false;
	}

	/// <summary>Every frame as its own image, in order.</summary>
	List<Image32> SheetFrames(SpriteSheet sheet) =>
		Enumerable.Range(0, sheet.FrameCount).Select(i =>
		{
			var (x, y, w, h) = sheet.FrameRect(i, Doc.Image.Width);
			return PixelEditing.Copy(Doc.Image, new PixelArea(x, y, w, h));
		}).ToList();

	/// <summary>Lays frames out in one row (the layout used after adding, removing or moving frames).</summary>
	static Image32 PackRow(List<Image32> frames, int fw, int fh)
	{
		var img = new Image32(Math.Max(1, frames.Count) * fw, fh);
		var stroke = new PixelStroke(img);
		for (int i = 0; i < frames.Count; i++)
			PixelEditing.Paste(stroke, frames[i], i * fw, 0);
		return img;
	}

	/// <summary>Replaces the sheet's pixels and durations in one undo step.</summary>
	void EditSheet(string name, Func<List<Image32>, List<int>, int> change)
	{
		if (Sheet is not { } sheet)
			return;
		CommitFloating();
		Selection = null;
		var frames = SheetFrames(sheet);
		var durations = sheet.Durations.ToList();
		int select = change(frames, durations);
		var oldImage = Doc.Image;
		var newImage = PackRow(frames, sheet.FrameWidth, sheet.FrameHeight);
		var oldDurations = sheet.Durations;
		Execute(new ActionCommand(name, () =>
		{
			Doc.Image = newImage;
			sheet.Durations = durations;
			AnimationChanged();
		}, () =>
		{
			Doc.Image = oldImage;
			sheet.Durations = oldDurations;
			AnimationChanged();
		}));
		SelectFrame(select);
	}

	[RelayCommand]
	void AddFrame()
	{
		if (Sheet is { } sheet)
			EditSheet("Add frame", (frames, durations) =>
			{
				int at = CurrentFrame + 1;
				frames.Insert(at, new Image32(sheet.FrameWidth, sheet.FrameHeight));
				durations.Insert(at, durations.Count > 0 ? durations[Math.Max(0, at - 1)] : NewFrameDuration);
				return at;
			});
		else if (TileAnimation is { } anim)
		{
			// the tile after the last frame
			int next = Math.Min(anim.Frames[^1].TileId + 1, Doc.Columns * Doc.Rows - 1);
			var frame = new AnimationFrame(next, anim.Frames[^1].Duration);
			AnimationEdit("Add frame", () => anim.Frames.Add(frame), () => anim.Frames.RemoveAt(anim.Frames.Count - 1));
		}
	}

	[RelayCommand]
	void DuplicateFrame()
	{
		if (Sheet == null)
		{
			AddFrame();
			return;
		}
		EditSheet("Duplicate frame", (frames, durations) =>
		{
			int i = Math.Max(0, CurrentFrame);
			frames.Insert(i + 1, frames[i]);
			durations.Insert(i + 1, durations[i]);
			return i + 1;
		});
	}

	[RelayCommand]
	void DeleteFrame()
	{
		int i = CurrentFrame;
		if (i < 0 || Frames.Count <= 1)
			return;
		if (Sheet != null)
			EditSheet("Delete frame", (frames, durations) =>
			{
				frames.RemoveAt(i);
				durations.RemoveAt(i);
				return Math.Min(i, frames.Count - 1);
			});
		else if (TileAnimation is { } anim)
		{
			var frame = anim.Frames[i];
			AnimationEdit("Delete frame", () => anim.Frames.RemoveAt(i), () => anim.Frames.Insert(i, frame));
		}
	}

	[RelayCommand]
	void MoveFrame(string direction)
	{
		int i = CurrentFrame, j = direction == "left" ? i - 1 : i + 1;
		if (i < 0 || j < 0 || j >= Frames.Count)
			return;
		if (Sheet != null)
			EditSheet("Move frame", (frames, durations) =>
			{
				(frames[i], frames[j]) = (frames[j], frames[i]);
				(durations[i], durations[j]) = (durations[j], durations[i]);
				return j;
			});
		else if (TileAnimation is { } anim)
			AnimationEdit("Move frame", () => (anim.Frames[i], anim.Frames[j]) = (anim.Frames[j], anim.Frames[i]),
				() => (anim.Frames[i], anim.Frames[j]) = (anim.Frames[j], anim.Frames[i]));
	}

	public void SetFrameDuration(int index, int ms)
	{
		if (Sheet is { } sheet)
		{
			int old = sheet.Durations[index];
			AnimationEdit("Change frame duration", () => sheet.Durations[index] = ms, () => sheet.Durations[index] = old);
		}
		else if (TileAnimation is { } anim)
		{
			var old = anim.Frames[index];
			AnimationEdit("Change frame duration", () => anim.Frames[index] = old with { Duration = ms }, () => anim.Frames[index] = old);
		}
	}

	/// <summary>Sets every frame to the same duration.</summary>
	[RelayCommand]
	void SetAllDurations()
	{
		int ms = Math.Clamp(NewFrameDuration, 1, 60000);
		if (Sheet is { } sheet)
		{
			var old = sheet.Durations;
			AnimationEdit("Change frame durations", () => sheet.Durations = old.Select(_ => ms).ToList(), () => sheet.Durations = old);
		}
		else if (TileAnimation is { } anim)
		{
			var old = anim.Frames.ToList();
			AnimationEdit("Change frame durations", () =>
			{
				anim.Frames.Clear();
				anim.Frames.AddRange(old.Select(f => f with { Duration = ms }));
			}, () =>
			{
				anim.Frames.Clear();
				anim.Frames.AddRange(old);
			});
		}
	}

	// ---------------- tile animations ----------------

	/// <summary>Animates the focused tile through it and the tiles after it.</summary>
	[RelayCommand]
	void MakeTileAnimation()
	{
		if (Tileset is not { } ts)
			return;
		int baseId = AnimationTileId, total = Doc.Columns * Doc.Rows;
		var anim = new TileAnimation();
		for (int i = 0; i < Math.Clamp(NewFrameCount, 1, 64) && baseId + i < total; i++)
			anim.Frames.Add(new AnimationFrame(baseId + i, Math.Clamp(NewFrameDuration, 1, 60000)));
		AnimationEdit("Animate tile", () => ts.Animations[baseId] = anim, () => ts.Animations.Remove(baseId));
	}

	[RelayCommand]
	void RemoveTileAnimation()
	{
		if (Tileset is not { } ts || TileAnimation is not { } anim)
			return;
		int id = AnimationTileId;
		AnimationEdit("Remove tile animation", () => ts.Animations.Remove(id), () => ts.Animations[id] = anim);
	}
}
