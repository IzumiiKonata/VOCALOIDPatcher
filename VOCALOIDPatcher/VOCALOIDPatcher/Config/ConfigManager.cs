using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VOCALOIDPatcher.Config;

public class ConfigManager
{
    private readonly string filePath;

    private readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true
    };

    private Dictionary<string, object> data = new();

    private readonly Dictionary<string, object?> cache = new();

    public ConfigManager(string filePath)
    {
        this.filePath = filePath;
        Load();
    }

    private void Load()
    {
        if (TryLoad(filePath))
            return;

        var backup = filePath + ".bak";
        TryLoad(backup);
        if (File.Exists(filePath))
            File.Move(filePath, filePath + ".corrupt." + Guid.NewGuid().ToString("N"));
        Save();
    }

    private bool TryLoad(string path)
    {
        if (!File.Exists(path))
            return false;

        try
        {
            var loaded = JsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(path), options);
            if (loaded == null)
                return false;

            data = loaded;
            cache.Clear();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void Save()
    {
        var json = JsonSerializer.Serialize(data, options);
        var temporary = filePath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, json);
            if (File.Exists(filePath))
                File.Replace(temporary, filePath, filePath + ".bak");
            else
                File.Move(temporary, filePath);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public void Set<T>(string key, T value)
    {
        data[key] = value!;
        cache[key] = value;
        Save();
    }

    public T Get<T>(string key, T defaultValue = default!)
    {
        if (cache.TryGetValue(key, out var cached))
            return cached is T typed ? typed : defaultValue;

        if (!data.TryGetValue(key, out var value))
        {
            cache[key] = defaultValue;
            return defaultValue;
        }

        try
        {
            T result;
            if (value is JsonElement element)
                result = JsonSerializer.Deserialize<T>(element.GetRawText(), options)!;
            else
                result = (T)Convert.ChangeType(value, typeof(T));

            cache[key] = result;
            return result;
        }
        catch
        {
            return defaultValue;
        }
    }

    public bool Contains(string key)
    {
        return data.ContainsKey(key);
    }

    public void Remove(string key)
    {
        data.Remove(key);
        cache.Remove(key);
        Save();
    }
}
