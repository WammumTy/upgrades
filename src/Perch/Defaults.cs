using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Perch;

/// <summary>
/// Installed copies only: copies the skins shipped with the app into the user's data folder.
/// After an update, new skins arrive and untouched ones are refreshed; anything the user edited or deleted stays that way.
/// </summary>
static class Defaults
{
    static string Manifest => Path.Combine(Paths.Root, "shipped-skins.json");

    public static void Sync()
    {
        var source = Path.Combine(Paths.App, "Skins");
        if (!Paths.Installed || !Directory.Exists(source) || source.Equals(Paths.Skins, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            // Hash of each file as we last shipped it, so we can tell whether the user changed their copy.
            var before = Directory.Exists(Paths.Skins) ? ReadManifest() : new();
            var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(source, file);
                var hash = Hash(file);
                now[rel] = hash;
                var target = Path.Combine(Paths.Skins, rel);
                bool shippedBefore = before.TryGetValue(rel, out var old);
                bool copy = File.Exists(target) ? shippedBefore && old != hash && Hash(target) == old : !shippedBefore;
                if (!copy) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
            foreach (var (rel, old) in before)
            {
                var target = Path.Combine(Paths.Skins, rel);
                if (!now.ContainsKey(rel) && File.Exists(target) && Hash(target) == old) File.Delete(target);
            }
            Directory.CreateDirectory(Paths.Root);
            File.WriteAllText(Manifest, JsonSerializer.Serialize(now));
        }
        catch (Exception ex) { Log.Error(ex, "copying default skins"); }
    }

    static Dictionary<string, string> ReadManifest()
    {
        try
        {
            if (File.Exists(Manifest) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Manifest)) is { } d)
                return new(d, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { Log.Error(ex, "reading shipped-skins.json"); }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    static string Hash(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }
}
