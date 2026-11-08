using CommunityToolkit.Mvvm.Input;

namespace TileSharp.ViewModels;

/// <summary>A step in the history list: done (above the line) or undone (greyed, redo goes back to it).</summary>
public sealed partial class HistoryStepViewModel(MainViewModel main, string name, int count, bool done, bool current) : ViewModelBase
{
	public string Name => name;
	public bool IsDone => done;
	public bool IsCurrent => current;
	public double Opacity => done ? 1 : 0.45;
	public string Tip => current ? "Where you are now" : done ? "Undo back to here" : "Redo up to here";

	[RelayCommand]
	void Go() => main.GoToHistory(count);
}

/// <summary>The current document's undo history, newest first, from the arrow beside Undo.</summary>
public sealed partial class MainViewModel
{
	public IReadOnlyList<HistoryStepViewModel> History
	{
		get
		{
			if (ActiveDocument?.Undo is not { } undo)
				return [];
			var steps = new List<HistoryStepViewModel>();
			// undone steps on top (the furthest first), then what's done, newest first, then the start
			var undone = undo.Undone;
			for (int i = undone.Count - 1; i >= 0; i--)
				steps.Add(new HistoryStepViewModel(this, undone[i].Name, undo.Done.Count + i + 1, false, false));
			for (int i = undo.Done.Count - 1; i >= 0; i--)
				steps.Add(new HistoryStepViewModel(this, undo.Done[i].Name, i + 1, true, i == undo.Done.Count - 1));
			steps.Add(new HistoryStepViewModel(this, "Opened", 0, true, undo.Done.Count == 0));
			return steps;
		}
	}

	/// <summary>Undoes or redoes to the state after <paramref name="count"/> steps.</summary>
	internal void GoToHistory(int count)
	{
		ActiveDocument?.Undo.GoTo(count);
		Redraw?.Invoke();
		OnPropertyChanged(nameof(History));
	}

	[RelayCommand]
	void RefreshHistory() => OnPropertyChanged(nameof(History));
}
