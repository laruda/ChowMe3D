using System.IO;

namespace Chowme.Services;

/// <summary>Persistent error log shown in the Error log window and opened as a plain text file.</summary>
public static class ErrorLog
{
    private static readonly object Gate = new();

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Chowme", "logs", "chowme-errors.txt");

    public static void Write(string context, string detail)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{Environment.NewLine}{detail}{Environment.NewLine}{Environment.NewLine}";
                File.AppendAllText(LogPath, entry);
            }
        }
        catch
        {
            // Logging must never break the app.
        }
    }

    public static void Write(string context, Exception ex) => Write(context, ex.ToString());

    public static string Read()
    {
        try
        {
            lock (Gate) return File.Exists(LogPath) ? File.ReadAllText(LogPath) : "";
        }
        catch
        {
            return "";
        }
    }

    public static void EnsureFile()
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                if (!File.Exists(LogPath)) File.WriteAllText(LogPath, "");
            }
        }
        catch
        {
            // Best effort only.
        }
    }
}
