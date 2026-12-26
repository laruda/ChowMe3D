using System;

namespace Chowme.Rendering;

/// <summary>Resolves per-user data folders and falls back to the home directory when the OS returns an empty special folder.</summary>
public static class ChowmePaths
{
    public static string AppDataRoot
    {
        get
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(dir)) return Path.Combine(dir, "Chowme");
            return Fallback(Path.Combine(".config", "Chowme"));
        }
    }

    public static string LocalDataRoot
    {
        get
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(dir)) return Path.Combine(dir, "Chowme");
            return Fallback(Path.Combine(".local", "share", "Chowme"));
        }
    }

    private static string Fallback(string relative)
    {
        string home = Environment.GetEnvironmentVariable("HOME") ?? "";
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Path.GetTempPath();
        return Path.Combine(home, relative);
    }
}
