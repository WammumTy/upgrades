using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perch;

/// <summary>A measure that has a picture to show in an "image" element.</summary>
interface IPicture { ImageSource? Picture { get; } }

/// <summary>Pictures from a folder, one after another. Nothing is copied or sent anywhere. Actions: photos:next, photos:prev, photos:pick, photos:open.</summary>
sealed class PhotosMeasure : Measure, IPicture
{
    static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".heic", ".tif", ".tiff" };
    string folder = "";
    double seconds;
    List<string> files = new();
    int at = -1;
    bool busy;
    long due, rescan;

    public ImageSource? Picture { get; private set; }
    public string? Shown { get; private set; }
    public override string? SetupAction => folder.Length == 0 ? "photos:pick" : null;

    protected override void Init()
    {
        folder = Environment.ExpandEnvironmentVariables((P.Str("folder") ?? "").Trim());
        if (folder.StartsWith('$')) folder = "";
        seconds = Math.Clamp(P.Num("every", 30), 3, 86400);
        Tell("");
    }

    void Tell(string status)
    {
        Fields["setup"] = folder.Length == 0;
        Fields["loaded"] = Picture != null;
        Fields["status"] = folder.Length == 0 ? "Pick a folder of photos" : Picture != null ? "" : status;
        Fields["name"] = Shown == null ? "" : Path.GetFileNameWithoutExtension(Shown);
        Fields["date"] = Shown == null ? "" : File.GetLastWriteTime(Shown).ToString("MMMM yyyy");
    }

    protected override void Update()
    {
        long now = Environment.TickCount64;
        if (folder.Length == 0 || busy || now < due) return;
        _ = Go(1);
    }

    async Task Go(int step)
    {
        busy = true;
        try
        {
            long now = Environment.TickCount64;
            if (files.Count == 0 || now > rescan)
            {
                rescan = now + 10 * 60_000;
                var found = await Task.Run(Find);
                if (!found.ToHashSet().SetEquals(files)) { files = Shuffle(found); at = Shown == null ? -1 : files.IndexOf(Shown); }
            }
            for (int tries = 0; tries < Math.Min(8, files.Count); tries++) // skip files that can't be shown
            {
                at = ((at + step) % files.Count + files.Count) % files.Count;
                var file = files[at];
                var pic = await Task.Run(() => Load(file));
                if (pic == null) continue;
                Picture = pic;
                Shown = file;
                break;
            }
            Tell(Directory.Exists(folder) ? "No photos in that folder" : "That folder is gone");
        }
        catch (Exception ex) { Log.Error($"photos: {ex.Message}"); Tell("Can\u2019t read that folder"); }
        finally { due = Environment.TickCount64 + (long)(seconds * 1000); busy = false; }
    }

    List<string> Find() => !Directory.Exists(folder) ? new()
        : Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }).Where(f => Types.Contains(Path.GetExtension(f))).Take(5000).ToList();

    static List<string> Shuffle(List<string> l) => l.OrderBy(_ => Random.Shared.Next()).ToList();

    static BitmapSource? Load(string file)
    {
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var info = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            int turn = 0;
            try { if (info.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch { }
            bool wide = info.PixelWidth > info.PixelHeight;
            int small = Math.Min(info.PixelWidth, info.PixelHeight);
            s.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (small > 800) { if (wide) b.DecodePixelHeight = 800; else b.DecodePixelWidth = 800; } // enough for the largest look on a sharp screen
            b.StreamSource = s;
            b.EndInit();
            BitmapSource r = turn == 0 ? b : new TransformedBitmap(b, new RotateTransform(turn));
            r = new FormatConvertedBitmap(r, PixelFormats.Pbgra32, null, 0);
            r.Freeze();
            return r;
        }
        catch (Exception) { return null; }
    }

    public void Command(string cmd)
    {
        if (folder.Length > 0 && !busy) _ = Go(cmd == "prev" ? -1 : 1);
    }
}
