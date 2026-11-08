using CommunityToolkit.Mvvm.Input;

namespace TileSharp.ViewModels;

/// <summary>
/// Getting around: the current map (what the Layers panel, palette, map switcher and Export work on, whatever
/// tab is open), back and forward through the tabs visited, and cycling through tabs.
/// </summary>
public partial class MainViewModel
{
	MapTabViewModel? _currentMap;

	/// <summary>
	/// The map being worked on: the active map tab, or, while an image, Extract or Generate tab is open, the map
	/// you came from. The Layers panel always shows its layers.
	/// </summary>
	public MapTabViewModel? CurrentMap
	{
		get => _currentMap;
		private set
		{
			if (!SetProperty(ref _currentMap, value))
				return;
			foreach (var n in new[] { nameof(HasCurrentMap), nameof(IsAwayFromMap), nameof(CurrentMapName), nameof(MapWidgetText) })
				OnPropertyChanged(n);
		}
	}

	public bool HasCurrentMap => CurrentMap != null;
	/// <summary>Another tab is open: the panels still show the current map, and clicking a layer goes back to it.</summary>
	public bool IsAwayFromMap => CurrentMap != null && ActiveDocument != CurrentMap;
	public string CurrentMapName => CurrentMap?.Map.Name is { Length: > 0 } name ? name : CurrentMap?.Title ?? "";

	/// <summary>Back to the current map's tab.</summary>
	[RelayCommand]
	void GoToCurrentMap()
	{
		if (CurrentMap != null)
			ActiveDocument = CurrentMap;
	}

	// ---------------------------------------------------------------- back / forward

	readonly List<DocumentViewModel> _history = new();
	int _historyAt = -1;
	bool _navigating;

	void Remember(DocumentViewModel? doc)
	{
		if (doc == null || _navigating)
			return;
		if (_historyAt >= 0 && _historyAt < _history.Count && _history[_historyAt] == doc)
			return;
		// a new step forgets the way forward, like a browser
		if (_historyAt < _history.Count - 1)
			_history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
		_history.Add(doc);
		if (_history.Count > 50)
			_history.RemoveAt(0);
		_historyAt = _history.Count - 1;
		NotifyHistory();
	}

	/// <summary>A closed tab leaves the history.</summary>
	void Forget(DocumentViewModel doc)
	{
		for (int i = _history.Count - 1; i >= 0; i--)
			if (_history[i] == doc)
			{
				_history.RemoveAt(i);
				if (i <= _historyAt)
					_historyAt--;
			}
		// no two of the same tab in a row
		for (int i = _history.Count - 1; i > 0; i--)
			if (_history[i] == _history[i - 1])
			{
				_history.RemoveAt(i);
				if (i <= _historyAt)
					_historyAt--;
			}
		_historyAt = Math.Clamp(_historyAt, -1, _history.Count - 1);
		NotifyHistory();
	}

	public bool CanGoBack => _historyAt > 0;
	public bool CanGoForward => _historyAt < _history.Count - 1;

	void NotifyHistory()
	{
		OnPropertyChanged(nameof(CanGoBack));
		OnPropertyChanged(nameof(CanGoForward));
	}

	/// <summary>The tab you were on before (Alt+Left).</summary>
	[RelayCommand]
	void GoBack() => Step(-1);

	/// <summary>Forward again (Alt+Right).</summary>
	[RelayCommand]
	void GoForward() => Step(1);

	void Step(int delta)
	{
		int at = _historyAt + delta;
		if (at < 0 || at >= _history.Count)
			return;
		_historyAt = at;
		_navigating = true;
		try
		{
			ActiveDocument = _history[at];
		}
		finally
		{
			_navigating = false;
		}
		NotifyHistory();
	}

	/// <summary>The next or previous tab in the tab strip, wrapping round (Ctrl+Tab, Ctrl+Shift+Tab).</summary>
	[RelayCommand]
	void CycleTab(string direction)
	{
		if (Documents.Count < 2)
			return;
		int i = ActiveDocument != null ? Documents.IndexOf(ActiveDocument) : -1;
		int step = direction == "previous" ? -1 : 1;
		ActiveDocument = Documents[((i + step) % Documents.Count + Documents.Count) % Documents.Count];
	}
}
