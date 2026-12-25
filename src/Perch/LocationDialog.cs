using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perch;

/// <summary>Search for a city and save it as the Weather widget's location.</summary>
sealed class LocationDialog : Window
{
    sealed record Place(string Name, string Label, double Latitude, double Longitude)
    {
        public override string ToString() => Label;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    readonly string file;
    readonly TextBox query = new() { MinWidth = 250 };
    readonly Button search = new() { Content = "Search", IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
    readonly ListBox results = new() { Height = 170, Margin = new Thickness(0, 12, 0, 0) };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Opacity = 0.75 };
    readonly RadioButton fahrenheit = new() { Content = "\u00B0F, mph", GroupName = "units", MinWidth = 0 };
    readonly RadioButton celsius = new() { Content = "\u00B0C, km/h", GroupName = "units", MinWidth = 0, Margin = new Thickness(16, 0, 0, 0) };
    readonly Button save = new() { Content = "Save", IsEnabled = false, MinWidth = 80 };

    public LocationDialog(string file)
    {
        this.file = file;
        Title = "Weather location";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
#pragma warning disable WPF0001 // the built-in Windows 11 style
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001

        bool metric = RegionInfo.CurrentRegion.IsMetric;
        if (ReadCurrent() is { } cur && Json.AsString(cur["latitude"]).Length > 0)
            metric = Json.AsString(cur["units"]).StartsWith("c", StringComparison.OrdinalIgnoreCase);
        (metric ? celsius : fahrenheit).IsChecked = true;

        var row = new DockPanel();
        DockPanel.SetDock(search, Dock.Right);
        row.Children.Add(search);
        row.Children.Add(query);

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, cancel } };
        var bottom = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { fahrenheit, celsius } });

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = "City or postal code", Margin = new Thickness(0, 0, 0, 6) },
                row, results, status, bottom,
            },
        };

        search.Click += async (_, _) => await SearchAsync();
        save.Click += (_, _) => Save();
        results.SelectionChanged += (_, _) => save.IsEnabled = results.SelectedItem is Place;
        results.MouseDoubleClick += (_, _) => Save();
        Loaded += (_, _) => query.Focus();
    }

    async Task SearchAsync()
    {
        var text = query.Text.Trim();
        if (text.Length < 2) { status.Text = "Type at least two letters."; return; }
        search.IsEnabled = false;
        results.ItemsSource = null;
        status.Text = "Searching\u2026";
        try
        {
            // Open-Meteo only matches the place name, so "Austin, TX" is searched as "Austin" and narrowed down here.
            var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var found = Parse(await Http.GetStringAsync(
                $"https://geocoding-api.open-meteo.com/v1/search?count=20&language=en&format=json&name={Uri.EscapeDataString(parts.FirstOrDefault() ?? text)}"));
            if (parts.Length > 1)
            {
                var narrowed = found.Where(p => p.Label.Split(',').Skip(1).Any(l => l.Trim().StartsWith(parts[1], StringComparison.OrdinalIgnoreCase))).ToList();
                if (narrowed.Count > 0) found = narrowed;
            }
            results.ItemsSource = found;
            if (found.Count > 0) results.SelectedIndex = 0;
            status.Text = found.Count > 0 ? "Pick your place, then Save." : "Nothing found. Try just the city name.";
        }
        catch (Exception ex)
        {
            Log.Error($"location search failed: {ex.Message}");
            status.Text = "Couldn't search. Check your internet connection and try again.";
        }
        finally { search.IsEnabled = true; }
    }

    static List<Place> Parse(string json)
    {
        var list = new List<Place>();
        if (JsonNode.Parse(json)?["results"] is not JsonArray a) return list;
        foreach (var r in a.OfType<JsonObject>())
        {
            var name = Json.AsString(r["name"]);
            var label = string.Join(", ", new[] { name, Json.AsString(r["admin1"]), Json.AsString(r["country"]) }.Where(s => s.Length > 0));
            list.Add(new Place(name, label, r["latitude"]!.GetValue<double>(), r["longitude"]!.GetValue<double>()));
        }
        return list;
    }

    JsonObject? ReadCurrent()
    {
        try { return File.Exists(file) ? Json.ParseFile(file) as JsonObject : null; }
        catch { return null; }
    }

    void Save()
    {
        if (results.SelectedItem is not Place p) return;
        try
        {
            var o = ReadCurrent() ?? new JsonObject(); // keep any extra variables the user added
            o["place"] = p.Name;
            o["latitude"] = p.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
            o["longitude"] = p.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
            o["units"] = celsius.IsChecked == true ? "celsius" : "fahrenheit";
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Close();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "saving weather location");
            status.Text = $"Couldn't save: {ex.Message}";
        }
    }
}
