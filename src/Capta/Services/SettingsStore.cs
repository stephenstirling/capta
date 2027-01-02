using System.Globalization;
using System.Text;
using System.Text.Json;
using Windows.Storage;

namespace Capta.Services;

/// <summary>Where preferences are kept: simple values (switch, whole number, number, text) by name.</summary>
public interface ISettingsStore
{
    object? Get(string key);

    /// <summary>Null removes the value, so its default applies again.</summary>
    void Set(string key, object? value);
}

/// <summary>The package's own settings store (the Store edition).</summary>
public sealed class PackageSettingsStore : ISettingsStore
{
    public object? Get(string key) => ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out var value) ? value : null;

    public void Set(string key, object? value)
    {
        if (value is null) ApplicationData.Current.LocalSettings.Values.Remove(key);
        else ApplicationData.Current.LocalSettings.Values[key] = value;
    }
}

/// <summary>
/// settings.json (the plain program). Every change is written at once, to a temporary file that then replaces the old
/// one, so a crash or power loss leaves either the old settings or the new ones.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, object> _values;

    public JsonSettingsStore(string path)
    {
        _path = path;
        _values = Load(path);
    }

    public object? Get(string key)
    {
        lock (_lock) return _values.GetValueOrDefault(key);
    }

    public void Set(string key, object? value)
    {
        lock (_lock)
        {
            if (value is null ? !_values.Remove(key) : _values.TryGetValue(key, out var old) && old.Equals(value)) return;
            if (value is not null) _values[key] = value;
            try
            {
                Write(_path, _values);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("Couldn't save the settings", ex); // they still apply until Capta exits
            }
        }
    }

    private static Dictionary<string, object> Load(string path)
    {
        try
        {
            return File.Exists(path) ? Read(path) : [];
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            // Start with the defaults, but keep the file: the next change would otherwise replace it.
            Log.Error("settings.json is damaged; it is kept as settings.damaged.json", ex);
            try { File.Move(path, Path.ChangeExtension(path, ".damaged.json"), overwrite: true); }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException) { Log.Error("Couldn't keep it", move); }
            return [];
        }
    }

    /// <summary>Whether settings.json can hold this value exactly.</summary>
    public static bool CanHold(object? value) => value is bool or int or string || value is double d && double.IsFinite(d);

    public static Dictionary<string, object> Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("settings.json is not a list of settings.");
        var values = new Dictionary<string, object>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            object? value = property.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => property.Value.GetString(),
                // Whole numbers and others are different types to the code that reads them: 240.0 is not 240.
                JsonValueKind.Number when property.Value.TryGetInt32(out var whole) && !property.Value.GetRawText().AsSpan().ContainsAny(".eE") => whole,
                JsonValueKind.Number => property.Value.GetDouble(),
                _ => null,
            };
            if (value is not null) values[property.Name] = value;
        }
        return values;
    }

    public static void Write(string path, IEnumerable<KeyValuePair<string, object>> values)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            foreach (var (key, value) in values.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                json.WritePropertyName(key);
                switch (value)
                {
                    case bool b: json.WriteBooleanValue(b); break;
                    case int i: json.WriteNumberValue(i); break;
                    case string s: json.WriteStringValue(s); break;
                    case double d when double.IsFinite(d):
                        var text = d.ToString("R", CultureInfo.InvariantCulture);
                        json.WriteRawValue(text.AsSpan().ContainsAny(".E") ? text : text + ".0");
                        break;
                    default: throw new NotSupportedException($"The setting {key} is a {value.GetType().Name}.");
                }
            }
            json.WriteEndObject();
        }
        WriteWhole(path, buffer.ToArray());
    }

    /// <summary>Writes a file so that it is either the old one or the complete new one, also after a power loss.</summary>
    public static void WriteWhole(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var file = File.Create(temp))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }
        WhenFree(() => File.Move(temp, path, overwrite: true));
    }

    /// <summary>
    /// Tries again for two seconds: a virus scanner or the search index may have a file open for a moment, and then
    /// Windows refuses to replace, move or delete it.
    /// </summary>
    public static void WhenFree(Action action)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException and not FileNotFoundException and not DirectoryNotFoundException
                && waited.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(50);
            }
        }
    }

    public static void WriteWhole(string path, string content) => WriteWhole(path, Encoding.UTF8.GetBytes(content));
}
