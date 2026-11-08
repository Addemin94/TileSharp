using System.Text.Json;

namespace TileSharp.Services;

/// <summary>Recently opened project folders (desktop only), in the user's app-data folder.</summary>
public static class RecentProjectsStore
{
	static string? FilePath
	{
		get
		{
			if (OperatingSystem.IsBrowser() || Environment.GetEnvironmentVariable("TILESHARP_NO_RECENT") != null)
				return null;
			var dir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
			return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "TileSharp", "recent.json");
		}
	}

	public static List<string> Load()
	{
		try
		{
			if (FilePath is { } p && File.Exists(p))
			{
				using var doc = JsonDocument.Parse(File.ReadAllBytes(p));
				return doc.RootElement.EnumerateArray().Select(e => e.GetString()).OfType<string>().ToList();
			}
		}
		catch (Exception)
		{
			// a broken recent list is not worth an error
		}
		return new List<string>();
	}

	public static void Save(IEnumerable<string> paths)
	{
		try
		{
			if (FilePath is not { } p)
				return;
			Directory.CreateDirectory(Path.GetDirectoryName(p)!);
			using var ms = new MemoryStream();
			using (var w = new Utf8JsonWriter(ms))
			{
				w.WriteStartArray();
				foreach (var path in paths)
					w.WriteStringValue(path);
				w.WriteEndArray();
			}
			File.WriteAllBytes(p, ms.ToArray());
		}
		catch (Exception)
		{
		}
	}
}
