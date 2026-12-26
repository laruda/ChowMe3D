using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Chowme.Rendering;

/// <summary>Disk cache for expensive CPU work: BC7 texture encoding and height-map tessellation.</summary>
public static class RenderCache
{
    public static string CacheDirectory =>
        Path.Combine(ChowmePaths.LocalDataRoot, "cache");

    public static int Bc7Hits { get; private set; }
    public static int Bc7Misses { get; private set; }
    public static int TessHits { get; private set; }
    public static int TessMisses { get; private set; }

    public static void ResetStats()
    {
        Bc7Hits = Bc7Misses = TessHits = TessMisses = 0;
    }

    public static void RecordBc7(bool hit) { if (hit) Bc7Hits++; else Bc7Misses++; }
    public static void RecordTess(bool hit) { if (hit) TessHits++; else TessMisses++; }

    public static string Subdirectory(string name)
    {
        string dir = Path.Combine(CacheDirectory, name);
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }

    public static string HashBytes(string prefix, IEnumerable<byte[]> parts, params object[] extra)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(prefix));
        foreach (var part in parts)
        {
            hash.AppendData(BitConverter.GetBytes(part.Length));
            hash.AppendData(part);
        }
        foreach (var value in extra) hash.AppendData(Encoding.UTF8.GetBytes("|" + value));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static string HashFloats(string prefix, IEnumerable<float[]> parts, params object[] extra)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(prefix));
        foreach (var part in parts)
        {
            hash.AppendData(BitConverter.GetBytes(part.Length));
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(part.AsSpan()));
        }
        foreach (var value in extra) hash.AppendData(Encoding.UTF8.GetBytes("|" + value));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static byte[]? TryLoad(string subdir, string key)
    {
        try
        {
            string path = Path.Combine(CacheDirectory, subdir, key + ".bin");
            if (!File.Exists(path)) return null;
            return File.ReadAllBytes(path);
        }
        catch { return null; }
    }

    public static void Save(string subdir, string key, byte[] payload)
    {
        try
        {
            string dir = Subdirectory(subdir);
            // Keep the cache bounded: drop oldest files when there are too many entries.
            try
            {
                var files = new DirectoryInfo(dir).GetFiles("*.bin");
                if (files.Length > 240)
                {
                    Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                    for (int i = 0; i < files.Length - 200; i++)
                    {
                        try { files[i].Delete(); } catch { }
                    }
                }
            }
            catch { }
            string path = Path.Combine(dir, key + ".bin");
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, payload);
            File.Move(tmp, path, overwrite: true);
        }
        catch { /* cache is best effort */ }
    }
}
