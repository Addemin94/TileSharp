using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TileSharp.ViewModels;

/// <summary>Something Search Everywhere can find: a command, a tool, a map, a layer or a project file.</summary>
public sealed record SearchEntry(string Name, string Kind, string? Shortcut, string Icon, Action Run)
{
	public Geometry? IconGeometry => LayerItemViewModel.Resource(Icon);
	public bool HasShortcut => Shortcut != null;
}

/// <summary>
/// Search Everywhere (Shift twice, or Ctrl+Shift+P): type a few letters of anything (a command, a tool, a map, a
/// layer, a terrain set...), Enter does it. Letters match in order, so "nwm" finds New World… and New Map.
/// </summary>
public sealed partial class SearchViewModel : DialogViewModel
{
	readonly List<SearchEntry> _all;

	public SearchViewModel(MainViewModel main, List<SearchEntry> entries) : base(main)
	{
		_all = entries;
		Filter();
	}

	public override string Title => "Search everywhere";
	public override double DialogWidth => 560;

	[ObservableProperty] private string _query = "";
	public ObservableCollection<SearchEntry> Results { get; } = new();
	[ObservableProperty] private SearchEntry? _selected;
	public bool HasNothing => Results.Count == 0;

	partial void OnQueryChanged(string value) => Filter();

	void Filter()
	{
		Results.Clear();
		var q = Query.Trim();
		var ranked = _all
			.Select(e => (e, score: Score(e.Name, q) is var s && s < 0 ? Score($"{e.Kind} {e.Name}", q) : s))
			.Where(x => x.score >= 0)
			.OrderByDescending(x => x.score).ThenBy(x => x.e.Kind).ThenBy(x => x.e.Name, StringComparer.OrdinalIgnoreCase)
			.Take(40);
		foreach (var (e, _) in ranked)
			Results.Add(e);
		Selected = Results.FirstOrDefault();
		OnPropertyChanged(nameof(HasNothing));
	}

	/// <summary>
	/// How well the query's letters appear in order in the text (-1: not at all). Matches at word starts and runs of
	/// letters count more, so "gl" ranks Group Layer above "toggle".
	/// </summary>
	public static int Score(string text, string query)
	{
		if (query.Length == 0)
			return 0;
		int score = 0, ti = 0, run = 0;
		foreach (char qc in query.ToLowerInvariant())
		{
			if (qc == ' ')
				continue;
			int found = -1;
			for (int i = ti; i < text.Length; i++)
				if (char.ToLowerInvariant(text[i]) == qc)
				{
					found = i;
					break;
				}
			if (found < 0)
				return -1;
			bool wordStart = found == 0 || !char.IsLetterOrDigit(text[found - 1]);
			run = found == ti && ti > 0 ? run + 1 : 0;
			score += 1 + (wordStart ? 8 : 0) + run * 3 - Math.Min(5, found - ti);
			ti = found + 1;
		}
		return Math.Max(0, score + (text.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 20 : 0));
	}

	/// <summary>Moves the highlight (arrow keys).</summary>
	public void Move(int by)
	{
		if (Results.Count == 0)
			return;
		int i = Selected != null ? Results.IndexOf(Selected) : -1;
		Selected = Results[Math.Clamp(i + by, 0, Results.Count - 1)];
	}

	[RelayCommand]
	void Run(SearchEntry? entry)
	{
		if ((entry ?? Selected) is not { } e)
			return;
		Close();
		e.Run();
	}
}
