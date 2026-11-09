using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>
/// A reference picture behind the pixels (a sketch, a photo, concept art) to draw over: fitted to the image (or the
/// frame in frame view), zoomed, moved and faded as you like, never part of the image. Remembered per image in the project
/// (<see cref="PixelReferenceFile"/>).
/// </summary>
public sealed partial class ImageTabViewModel
{
	[ObservableProperty] private Bitmap? _reference;
	/// <summary>The reference's colours, for the colour picker.</summary>
	public Core.Imaging.Image32? ReferencePixels { get; private set; }
	[ObservableProperty] private string _referenceName = "";
	[ObservableProperty] private bool _showReference = true;
	/// <summary>How strongly the reference shows, in percent.</summary>
	[ObservableProperty] private double _referencePercent = 50;
	/// <summary>The reference's size in percent of its fitted size, round its centre.</summary>
	[ObservableProperty] private double _referenceScale = 100;
	/// <summary>How far the reference is moved from its fitted place, in image pixels.</summary>
	[ObservableProperty] private double _referenceX;
	[ObservableProperty] private double _referenceY;

	/// <summary>The copy of the picture in the project's reference folder.</summary>
	string? _referenceFile;
	bool _restoringReference;
	DispatcherTimer? _referenceSave;

	public bool HasReference => Reference != null;

	partial void OnReferenceChanged(Bitmap? value)
	{
		OnPropertyChanged(nameof(HasReference));
		Changed?.Invoke();
	}

	partial void OnShowReferenceChanged(bool value) => ReferenceEdited();
	partial void OnReferencePercentChanged(double value) => ReferenceEdited();
	partial void OnReferenceScaleChanged(double value) => ReferenceEdited();
	partial void OnReferenceXChanged(double value) => ReferenceEdited();
	partial void OnReferenceYChanged(double value) => ReferenceEdited();

	void ReferenceEdited()
	{
		Changed?.Invoke();
		if (_restoringReference || Reference == null)
			return;
		// saved a moment after the last change, so dragging the slider writes once
		if (_referenceSave == null)
		{
			_referenceSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
			_referenceSave.Tick += (_, _) =>
			{
				_referenceSave.Stop();
				_ = SaveReferenceAsync();
			};
		}
		_referenceSave.Stop();
		_referenceSave.Start();
	}

	/// <summary>Shows this image's remembered reference, if it has one.</summary>
	public async Task LoadReferenceAsync()
	{
		if (!(await ReferenceStore.LoadAsync(Session.Workspace)).TryGetValue(_path, out var r))
			return;
		Bitmap bmp;
		Core.Imaging.Image32 pixels;
		try
		{
			if (await Session.Workspace.ReadAsync($"{PixelReferenceFile.Folder}/{r.File}") is not { } bytes)
				return;
			bmp = new Bitmap(new MemoryStream(bytes));
			pixels = MainViewModel.DecodeImage(bytes);
		}
		catch (Exception)
		{
			return; // the copy is gone or unreadable: no reference
		}
		_restoringReference = true;
		try
		{
			ReferenceName = r.Name;
			ShowReference = r.Show;
			ReferencePercent = r.Opacity;
			ReferenceScale = r.Scale;
			ReferenceX = r.X;
			ReferenceY = r.Y;
			ReferencePixels = pixels;
			Reference = bmp;
			_referenceFile = r.File;
		}
		finally
		{
			_restoringReference = false;
		}
	}

	/// <summary>Uses a picture (PNG, JPEG, GIF, BMP or WebP) as the reference, in its fitted place, and remembers it.</summary>
	public async Task SetReferenceAsync(string name, byte[] bytes)
	{
		var bmp = new Bitmap(new MemoryStream(bytes));
		var pixels = MainViewModel.DecodeImage(bytes);
		var old = _referenceFile;
		var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
		var file = $"{System.IO.Path.GetFileNameWithoutExtension(_path)}-{Guid.NewGuid().ToString("N")[..8]}{(ext.Length > 0 ? ext : ".png")}";
		_restoringReference = true;
		try
		{
			ReferenceName = name;
			ShowReference = true;
			ReferenceScale = 100;
			ReferenceX = 0;
			ReferenceY = 0;
			ReferencePixels = pixels;
			Reference = bmp;
			_referenceFile = file;
		}
		finally
		{
			_restoringReference = false;
		}
		try
		{
			await Session.Workspace.WriteAsync($"{PixelReferenceFile.Folder}/{file}", bytes);
			await SaveReferenceAsync();
			if (old != null)
				await Session.Workspace.DeleteAsync($"{PixelReferenceFile.Folder}/{old}");
		}
		catch (Exception ex)
		{
			Main.Status = $"Could not keep the reference with the project: {ex.Message}";
		}
	}

	/// <summary>Writes this image's reference settings (or its removal) to the project's reference index.</summary>
	public async Task SaveReferenceAsync()
	{
		try
		{
			var all = await ReferenceStore.LoadAsync(Session.Workspace);
			if (Reference != null && _referenceFile != null)
				all[_path] = new PixelReference
				{
					File = _referenceFile, Name = ReferenceName, Opacity = (float)ReferencePercent, Show = ShowReference,
					Scale = (float)ReferenceScale, X = (float)ReferenceX, Y = (float)ReferenceY,
				};
			else if (!all.Remove(_path))
				return;
			await ReferenceStore.SaveAsync(Session.Workspace, all);
		}
		catch (Exception ex)
		{
			Main.Status = $"Could not save the reference settings: {ex.Message}";
		}
	}

	[RelayCommand]
	async Task ChooseReference()
	{
		if (Main.StorageProvider?.Invoke() is not { } sp)
			return;
		var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Reference picture",
			AllowMultiple = false,
			FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.gif", "*.bmp", "*.jpg", "*.jpeg", "*.webp"] }],
		});
		if (files.Count == 0)
			return;
		try
		{
			await using var stream = await files[0].OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			await SetReferenceAsync(files[0].Name, ms.ToArray());
		}
		catch (Exception ex)
		{
			Main.Status = $"Could not open {files[0].Name}: {ex.Message}";
		}
	}

	/// <summary>Back to its fitted place and size.</summary>
	[RelayCommand]
	void ResetReferencePlacement()
	{
		ReferenceScale = 100;
		ReferenceX = 0;
		ReferenceY = 0;
	}

	[RelayCommand]
	async Task ClearReference()
	{
		var file = _referenceFile;
		_referenceFile = null;
		ReferencePixels = null;
		Reference = null;
		ReferenceName = "";
		await SaveReferenceAsync();
		if (file != null)
			await Session.Workspace.DeleteAsync($"{PixelReferenceFile.Folder}/{file}");
	}
}
