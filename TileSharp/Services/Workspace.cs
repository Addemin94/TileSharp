using System.IO;
using Avalonia.Platform.Storage;

namespace TileSharp.Services;

/// <summary>
/// The project folder being edited (e.g. the game's root folder). Map documents, textures
/// and sprites are addressed by paths relative to it, using '/' separators.
/// On desktop it uses the file system directly; in the browser it goes through the
/// File System Access API via Avalonia's storage provider.
/// </summary>
public sealed class Workspace
{
	readonly IStorageFolder? _folder;
	readonly string? _localPath;

	public string Name { get; }

	Workspace(IStorageFolder? folder, string? localPath, string name)
	{
		_folder = folder;
		_localPath = localPath;
		Name = name;
	}

	public static Workspace FromFolder(IStorageFolder folder) =>
		folder.TryGetLocalPath() is { } local ? FromPath(local) : new Workspace(folder, null, folder.Name);

	public static Workspace FromPath(string path) =>
		new(null, Path.GetFullPath(path), Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))));

	public string? LocalPath => _localPath;

	// ---------------- changes made outside the editor (another program saved a file) ----------------

	FileSystemWatcher? _watcher;
	readonly Dictionary<string, long> _ownWrites = new();
	readonly HashSet<string> _pending = new();
	Avalonia.Threading.DispatcherTimer? _settle;

	/// <summary>A file in the project changed on disk, not through the editor (project-relative path, on the UI thread).</summary>
	public event Action<string>? ChangedOutside;

	/// <summary>Watches the project folder (desktop only) for files changed by other programs: an image saved in a paint program.</summary>
	public void StartWatching()
	{
		if (_localPath == null || _watcher != null)
			return;
		try
		{
			_watcher = new FileSystemWatcher(_localPath)
			{
				IncludeSubdirectories = true,
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
			};
			_watcher.Changed += (_, e) => Noticed(e.FullPath);
			_watcher.Created += (_, e) => Noticed(e.FullPath);
			_watcher.Renamed += (_, e) => Noticed(e.FullPath);
			_watcher.EnableRaisingEvents = true;
		}
		catch (Exception)
		{
			_watcher = null; // watching isn't essential
		}
	}

	public void StopWatching()
	{
		_watcher?.Dispose();
		_watcher = null;
		_settle?.Stop();
	}

	void Noticed(string fullPath)
	{
		if (_localPath == null || fullPath.EndsWith(".tmp", StringComparison.Ordinal) || Directory.Exists(fullPath))
			return;
		var rel = Path.GetRelativePath(_localPath, fullPath).Replace('\\', '/');
		if (rel.StartsWith("..", StringComparison.Ordinal))
			return;
		lock (_pending)
			_pending.Add(rel);
		// programs often write a file in several goes: wait until it settles
		Avalonia.Threading.Dispatcher.UIThread.Post(() =>
		{
			_settle ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(350), Avalonia.Threading.DispatcherPriority.Background, (_, _) => Flush());
			_settle.Stop();
			_settle.Start();
		});
	}

	void Flush()
	{
		_settle?.Stop();
		List<string> paths;
		lock (_pending)
		{
			paths = _pending.ToList();
			_pending.Clear();
		}
		long now = Environment.TickCount64;
		foreach (var rel in paths)
		{
			// our own saves come back as changes too
			lock (_ownWrites)
				if (_ownWrites.TryGetValue(rel, out var at) && now - at < 3000)
					continue;
			ChangedOutside?.Invoke(rel);
		}
	}

	/// <summary>Turns a project name into a safe folder name.</summary>
	public static string FolderName(string projectName)
	{
		var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
		var name = new string(projectName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
		return name.Length > 0 ? name : "New project";
	}

	/// <summary>
	/// Creates the folder for a new project inside a parent folder (desktop: a path; browser: a picked folder).
	/// Refuses folders that already exist with something in them.
	/// </summary>
	public static async Task<Workspace> CreateNewAsync(string? parentPath, IStorageFolder? parentFolder, string folderName)
	{
		if (parentFolder?.TryGetLocalPath() is { } local)
			parentPath = local;
		if (parentPath != null)
		{
			var dir = Path.Combine(parentPath, folderName);
			if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
				throw new IOException($"{dir} already exists and isn't empty.");
			Directory.CreateDirectory(dir);
			return FromPath(dir);
		}
		if (parentFolder == null)
			throw new IOException("Choose where to create the project.");
		var existing = await parentFolder.GetFolderAsync(folderName);
		if (existing != null)
		{
			await foreach (var _ in existing.GetItemsAsync())
				throw new IOException($"{folderName} already exists and isn't empty.");
			return FromFolder(existing);
		}
		var created = await parentFolder.CreateFolderAsync(folderName) ?? throw new IOException($"Could not create {folderName}.");
		return FromFolder(created);
	}


	string Local(string rel) => Path.Combine(_localPath!, rel.Replace('/', Path.DirectorySeparatorChar));

	public async Task<byte[]?> ReadAsync(string relPath)
	{
		if (_localPath != null)
		{
			var p = Local(relPath);
			return File.Exists(p) ? await File.ReadAllBytesAsync(p) : null;
		}
		var file = await ResolveFile(relPath, create: false);
		if (file == null)
			return null;
		await using var s = await file.OpenReadAsync();
		using var ms = new MemoryStream();
		await s.CopyToAsync(ms);
		return ms.ToArray();
	}

	public async Task WriteAsync(string relPath, byte[] data)
	{
		lock (_ownWrites)
			_ownWrites[relPath.Replace('\\', '/').TrimStart('/')] = Environment.TickCount64;
		if (_localPath != null)
		{
			var p = Local(relPath);
			Directory.CreateDirectory(Path.GetDirectoryName(p)!);
			// write to a temp file first so a crash never leaves a half-written map
			var tmp = p + ".tmp";
			await File.WriteAllBytesAsync(tmp, data);
			File.Move(tmp, p, overwrite: true);
			return;
		}
		var file = await ResolveFile(relPath, create: true) ?? throw new IOException($"Cannot create {relPath}");
		await using var s = await file.OpenWriteAsync();
		s.SetLength(0);
		await s.WriteAsync(data);
	}

	/// <summary>File names (not paths) with the given extension in a folder, sorted.</summary>
	public async Task<List<string>> ListAsync(string relDir, string extension)
	{
		if (_localPath != null)
		{
			var d = Local(relDir);
			return Directory.Exists(d)
				? Directory.GetFiles(d, "*" + extension).Select(Path.GetFileName).OfType<string>().OrderBy(n => n).ToList()
				: new List<string>();
		}
		var folder = await ResolveFolder(relDir, create: false);
		var names = new List<string>();
		if (folder == null)
			return names;
		await foreach (var item in folder.GetItemsAsync())
			if (item is IStorageFile && item.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
				names.Add(item.Name);
		names.Sort();
		return names;
	}

	static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
		{ "bin", "obj", "node_modules", "build", "export", "exports" };

	/// <summary>
	/// Project-relative paths of all files with the given extension, recursively (skipping hidden
	/// folders and build output), sorted. Stops after <paramref name="max"/> files.
	/// </summary>
	public async Task<List<string>> FindFilesAsync(string extension, int max = 5000)
	{
		var found = new List<string>();
		if (_localPath != null)
		{
			var stack = new Stack<string>();
			stack.Push(_localPath);
			while (stack.Count > 0 && found.Count < max)
			{
				var dir = stack.Pop();
				try
				{
					foreach (var f in Directory.EnumerateFiles(dir, "*" + extension))
						if (found.Count < max)
							found.Add(Path.GetRelativePath(_localPath, f).Replace(Path.DirectorySeparatorChar, '/'));
					foreach (var d in Directory.EnumerateDirectories(dir))
					{
						var name = Path.GetFileName(d);
						if (!name.StartsWith('.') && !SkippedFolders.Contains(name))
							stack.Push(d);
					}
				}
				catch (UnauthorizedAccessException)
				{
				}
			}
		}
		else if (_folder != null)
			await FindIn(_folder, "", extension, found, max);
		found.Sort(StringComparer.OrdinalIgnoreCase);
		return found;
	}

	static async Task FindIn(IStorageFolder folder, string prefix, string extension, List<string> found, int max)
	{
		await foreach (var item in folder.GetItemsAsync())
		{
			if (found.Count >= max)
				return;
			if (item is IStorageFile && item.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
				found.Add(prefix + item.Name);
			else if (item is IStorageFolder sub && !item.Name.StartsWith('.') && !SkippedFolders.Contains(item.Name))
				await FindIn(sub, prefix + item.Name + "/", extension, found, max);
		}
	}

	/// <summary>Deletes a file (no-op when it doesn't exist).</summary>
	public async Task DeleteAsync(string relPath)
	{
		if (_localPath != null)
		{
			var p = Local(relPath);
			if (File.Exists(p))
				File.Delete(p);
			return;
		}
		if (await ResolveFile(relPath, create: false) is { } file)
			await file.DeleteAsync();
	}

	public async Task CopyAsync(string fromRel, string toRel)
	{
		var bytes = await ReadAsync(fromRel) ?? throw new FileNotFoundException(fromRel);
		await WriteAsync(toRel, bytes);
	}

	/// <summary>Moves or renames a file; refuses to overwrite.</summary>
	public async Task MoveAsync(string fromRel, string toRel)
	{
		if (await ExistsAsync(toRel))
			throw new IOException($"{toRel} already exists");
		if (_localPath != null)
		{
			var to = Local(toRel);
			Directory.CreateDirectory(Path.GetDirectoryName(to)!);
			File.Move(Local(fromRel), to);
			return;
		}
		await CopyAsync(fromRel, toRel);
		await DeleteAsync(fromRel);
	}

	/// <summary>A path like folder/name.ext that doesn't exist yet (name_copy, name_copy2...).</summary>
	public async Task<string> UniquePathAsync(string folder, string stem, string extension)
	{
		folder = folder.Trim('/');
		string Make(string s) => (folder.Length > 0 ? folder + "/" : "") + s + extension;
		var path = Make(stem);
		for (int i = 2; await ExistsAsync(path); i++)
			path = Make($"{stem}{i}");
		return path;
	}

	/// <summary>Absolute folder on disk (desktop only), for "show in file manager".</summary>
	public string? LocalFolderOf(string relPath)
	{
		if (_localPath == null)
			return null;
		var dir = Path.GetDirectoryName(Local(relPath));
		return dir != null && Directory.Exists(dir) ? dir : _localPath;
	}

	public async Task<bool> ExistsAsync(string relPath) =>
		_localPath != null ? File.Exists(Local(relPath)) : await ResolveFile(relPath, create: false) != null;

	async Task<IStorageFolder?> ResolveFolder(string relDir, bool create)
	{
		IStorageFolder? cur = _folder;
		foreach (var part in relDir.Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			if (cur == null)
				return null;
			var next = await cur.GetFolderAsync(part);
			if (next == null && create)
				next = await cur.CreateFolderAsync(part);
			cur = next;
		}
		return cur;
	}

	async Task<IStorageFile?> ResolveFile(string relPath, bool create)
	{
		int slash = relPath.LastIndexOf('/');
		var folder = await ResolveFolder(slash < 0 ? "" : relPath[..slash], create);
		if (folder == null)
			return null;
		var name = relPath[(slash + 1)..];
		var file = await folder.GetFileAsync(name);
		if (file == null && create)
			file = await folder.CreateFileAsync(name);
		return file;
	}
}
