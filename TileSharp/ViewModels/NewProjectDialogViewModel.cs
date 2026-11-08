using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Templates;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>New Project: a name, where to put it, and an empty or starter template.</summary>
public sealed partial class NewProjectDialogViewModel : DialogViewModel
{
	public NewProjectDialogViewModel(MainViewModel main) : base(main)
	{
		Templates = Core.Plugins.Registry.Templates.Select(t => new TemplateCard(this, t)).ToList();
		_selectedTemplate = Templates.FirstOrDefault();
		// next to the most recent project, else in Documents (desktop); the browser always asks
		if (!OperatingSystem.IsBrowser())
		{
			var recent = main.RecentProjects.FirstOrDefault(Directory.Exists);
			_parentPath = recent != null ? Path.GetDirectoryName(recent) ?? "" : DefaultFolder();
		}
	}

	public override string Title => "New project";
	public override double DialogWidth => 600;
	public bool IsBrowser => OperatingSystem.IsBrowser();
	public bool IsDesktop => !IsBrowser;

	[ObservableProperty] private string _name = "My Game";
	[ObservableProperty] private string _parentPath = "";
	/// <summary>Every template (built-in and from plugins).</summary>
	public IReadOnlyList<TemplateCard> Templates { get; private set; } = [];
	[ObservableProperty] private TemplateCard? _selectedTemplate;
	[ObservableProperty] private string? _error;
	IStorageFolder? _pickedFolder;
	[ObservableProperty] private string _pickedFolderName = "No folder chosen";

	public bool IsStarter
	{
		get => SelectedTemplate?.Template.Id == ProjectTemplate.Starter;
		set
		{
			if (value)
				Select(ProjectTemplate.Starter);
		}
	}

	public bool IsEmpty
	{
		get => SelectedTemplate?.Template.Id == ProjectTemplate.Empty;
		set
		{
			if (value)
				Select(ProjectTemplate.Empty);
		}
	}

	public void Select(string id) => SelectedTemplate = Templates.FirstOrDefault(t => t.Template.Id == id) ?? SelectedTemplate;

	partial void OnSelectedTemplateChanged(TemplateCard? value)
	{
		foreach (var t in Templates)
			t.Refresh();
		OnPropertyChanged(nameof(IsStarter));
		OnPropertyChanged(nameof(IsEmpty));
	}
	partial void OnNameChanged(string value) => OnPropertyChanged(nameof(FolderPreview));
	partial void OnParentPathChanged(string value) => OnPropertyChanged(nameof(FolderPreview));
	partial void OnPickedFolderNameChanged(string value) => OnPropertyChanged(nameof(FolderPreview));

	public string FolderName => Workspace.FolderName(Name);
	public string FolderPreview => IsBrowser ? $"{PickedFolderName}/{FolderName}" : Path.Combine(ParentPath, FolderName);
	public string Template => SelectedTemplate?.Template.Id ?? ProjectTemplate.Empty;

	static string DefaultFolder()
	{
		var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
		return Directory.Exists(docs) ? docs : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
	}

	[RelayCommand]
	async Task Browse()
	{
		var sp = Main.StorageProvider?.Invoke();
		if (sp == null || !sp.CanPickFolder)
		{
			Error = "This browser can't pick folders. Use Chrome or Edge.";
			return;
		}
		var picked = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Where should the project go?", AllowMultiple = false });
		if (picked.Count == 0)
			return;
		_pickedFolder = picked[0];
		if (picked[0].TryGetLocalPath() is { } local)
			ParentPath = local;
		PickedFolderName = picked[0].Name;
	}

	[RelayCommand]
	async Task Create()
	{
		if (Name.Trim().Length == 0)
		{
			Error = "Give the project a name.";
			return;
		}
		try
		{
			var ws = await Workspace.CreateNewAsync(IsDesktop ? ParentPath : null, _pickedFolder, FolderName);
			Close();
			await Main.CreateProjectAsync(ws, Name.Trim(), Template);
		}
		catch (Exception ex)
		{
			Error = ex.Message;
		}
	}

	[RelayCommand]
	void Cancel() => Close();
}

/// <summary>A template card in the New Project dialog.</summary>
public sealed partial class TemplateCard(NewProjectDialogViewModel owner, Core.Plugins.IProjectTemplate template) : ViewModelBase
{
	public Core.Plugins.IProjectTemplate Template => template;
	public string Name => template.DisplayName;
	public string Description => template.Description;
	public Avalonia.Media.Geometry? Icon => Plugins.Icons.Resolve(template.Icon);

	public bool IsSelected
	{
		get => owner.SelectedTemplate == this;
		set
		{
			if (value)
				owner.SelectedTemplate = this;
			else
				OnPropertyChanged();
		}
	}

	public void Refresh() => OnPropertyChanged(nameof(IsSelected));
}
