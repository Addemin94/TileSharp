using Avalonia.Media;
using TileSharp.Core.Editing;

namespace TileSharp.ViewModels;

/// <summary>An open editor tab: a map or an image.</summary>
public abstract class DocumentViewModel : ViewModelBase
{
	/// <summary>Project-relative path of the file.</summary>
	public abstract string Path { get; }
	public string FileName => System.IO.Path.GetFileName(Path);
	public abstract string Title { get; }
	public abstract bool IsDirty { get; }
	public abstract UndoStack Undo { get; }
	public abstract Geometry? Icon { get; }
	public virtual string Breadcrumb => Path;

	public abstract Task SaveAsync();
	public abstract void Close();
}
