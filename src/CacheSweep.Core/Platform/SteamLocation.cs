using Microsoft.Win32;

namespace CacheSweep.Core.Platform;

/// <summary>Steam can be installed on any drive, so rule paths refer to it as %STEAMPATH%.</summary>
internal static class SteamLocation
{
    public const string Variable = "STEAMPATH";

    /// <summary>The folder the Steam client recorded for the current user, or null without Steam.</summary>
    public static string? Find()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string path && Path.IsPathFullyQualified(path)
                ? Path.GetFullPath(path)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
