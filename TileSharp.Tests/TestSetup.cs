using System.Runtime.CompilerServices;

namespace TileSharp.Tests;

static class TestSetup
{
	/// <summary>The tests never read or write the user's real settings (remembered panel widths, plugins...).</summary>
	[ModuleInitializer]
	internal static void UseTemporaryConfig()
	{
		if (Environment.GetEnvironmentVariable("TILESHARP_CONFIG") is not { Length: > 0 })
			Environment.SetEnvironmentVariable("TILESHARP_CONFIG", Path.Combine(Path.GetTempPath(), "tilesharp-test-config-" + Guid.NewGuid().ToString("N")[..8]));
	}
}
