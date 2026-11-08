namespace TileSharp.Core.Editing;

public interface IEditCommand
{
	string Name { get; }
	void Do();
	void Undo();
}

/// <summary>A command built from a pair of actions.</summary>
public sealed class ActionCommand(string name, Action @do, Action undo) : IEditCommand
{
	public string Name => name;
	public void Do() => @do();
	public void Undo() => undo();
}

/// <summary>Undo/redo history with a "saved" marker for unsaved-changes tracking.</summary>
public sealed class UndoStack
{
	readonly List<IEditCommand> _done = new();
	readonly Stack<IEditCommand> _undone = new();
	int _savedAt;

	/// <summary>Raised after anything changes the document through this stack.</summary>
	public event Action? Changed;

	/// <summary>Raised when a command's effect is (re)applied or reverted through the stack (not for <see cref="Record"/>).</summary>
	public event Action<IEditCommand>? Applied;

	public bool CanUndo => _done.Count > 0;
	public bool CanRedo => _undone.Count > 0;
	public bool IsDirty => _savedAt != _done.Count || (_savedAt < 0);
	public string? UndoName => CanUndo ? _done[^1].Name : null;
	/// <summary>The command Undo would revert (e.g. to merge a slider's steps into it).</summary>
	public IEditCommand? Last => CanUndo ? _done[^1] : null;
	public string? RedoName => CanRedo ? _undone.Peek().Name : null;

	/// <summary>Steps done, oldest first (the last one is what Undo takes back).</summary>
	public IReadOnlyList<IEditCommand> Done => _done;
	/// <summary>Steps undone, the next to redo first.</summary>
	public IReadOnlyList<IEditCommand> Undone => _undone.ToList();

	/// <summary>Undoes or redoes until <paramref name="count"/> steps are done.</summary>
	public void GoTo(int count)
	{
		while (_done.Count > count && CanUndo)
			Undo();
		while (_done.Count < count && CanRedo)
			Redo();
	}

	/// <summary>Runs a command and records it.</summary>
	public void Execute(IEditCommand command)
	{
		command.Do();
		Applied?.Invoke(command);
		Record(command);
	}

	/// <summary>Records a command whose effect has already been applied (e.g. a finished brush stroke).</summary>
	public void Record(IEditCommand command)
	{
		if (_savedAt > _done.Count)
			_savedAt = -1; // the saved state was in the redo branch we're discarding
		_done.Add(command);
		_undone.Clear();
		Changed?.Invoke();
	}

	public void Undo()
	{
		if (!CanUndo)
			return;
		var c = _done[^1];
		_done.RemoveAt(_done.Count - 1);
		c.Undo();
		_undone.Push(c);
		Applied?.Invoke(c);
		Changed?.Invoke();
	}

	public void Redo()
	{
		if (!CanRedo)
			return;
		var c = _undone.Pop();
		c.Do();
		_done.Add(c);
		Applied?.Invoke(c);
		Changed?.Invoke();
	}

	public void MarkSaved()
	{
		_savedAt = _done.Count;
		Changed?.Invoke();
	}

	public void Clear()
	{
		_done.Clear();
		_undone.Clear();
		_savedAt = 0;
		Changed?.Invoke();
	}
}

/// <summary>Undoable per-axis wrap switch (restores every layer's exact previous state on undo).</summary>
public sealed class WrapCommand(Model.MapDocument doc, bool wrapX, bool wrapY) : IEditCommand
{
	readonly bool _oldX = doc.WrapX, _oldY = doc.WrapY;
	List<(Model.Layer layer, object state)>? _old;

	public string Name => $"Wrap {(wrapX ? "on" : "off")} X, {(wrapY ? "on" : "off")} Y";

	public void Do()
	{
		_old = Snapshot(doc);
		doc.SetWrap(wrapX, wrapY);
	}

	public void Undo()
	{
		doc.SetWrap(_oldX, _oldY);
		Restore(_old!); // exact data, including anything the resample dropped
	}

	internal static List<(Model.Layer, object)> Snapshot(Model.MapDocument doc) =>
		doc.Layers.Select(l => (l, Plugins.Registry.For(l).SaveState(l))).Where(x => x.Item2 != null).Select(x => (x.l, x.Item2!)).ToList();

	internal static void Restore(List<(Model.Layer layer, object state)> states)
	{
		foreach (var (layer, state) in states)
			Plugins.Registry.For(layer).RestoreState(layer, state);
	}
}

/// <summary>Undoable map resize (restores every layer's state on undo).</summary>
public sealed class ResizeCommand(Model.MapDocument doc, int width, int height, int offsetX, int offsetY) : IEditCommand
{
	readonly int _oldW = doc.Width, _oldH = doc.Height;
	List<(Model.Layer layer, object state)>? _old;

	public string Name => $"Resize to {width} x {height}";

	public void Do()
	{
		_old = WrapCommand.Snapshot(doc);
		doc.Resize(width, height, offsetX, offsetY);
	}

	public void Undo()
	{
		doc.Resize(_oldW, _oldH);
		WrapCommand.Restore(_old!);
	}
}
