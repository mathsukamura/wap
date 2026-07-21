using System.Text.Json;
using Wap.Crypto;
using Wap.Types;

namespace Wap.Store;

public class FileAuthState : IDisposable
{
    private readonly string _folder;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AuthenticationCreds Creds { get; private set; } = null!;

    public FileAuthState(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
    }

    public async Task<AuthenticationCreds> LoadCreds()
    {
        await _lock.WaitAsync();
        try
        {
            var path = Path.Combine(_folder, "creds.json");

            if (File.Exists(path))
            {
                var json = await File.ReadAllTextAsync(path);
                Creds = Deserialize<AuthenticationCreds>(json);
            }
            else
            {
                Creds = AuthUtils.InitAuthCreds();
                await SaveCredsInternal();
            }

            return Creds;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveCreds()
    {
        await _lock.WaitAsync();
        try
        {
            await SaveCredsInternal();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task SaveCredsInternal()
    {
        var path = Path.Combine(_folder, "creds.json");
        var json = Serialize(Creds);
        await File.WriteAllTextAsync(path, json);
    }

    public async Task<T?> LoadKey<T>(string category, string id) where T : class
    {
        var path = BuildKeyPath(category, id);
        if (!File.Exists(path)) return null;

        var json = await File.ReadAllTextAsync(path);
        return Deserialize<T>(json);
    }

    public async Task StoreKey<T>(string category, string id, T value)
    {
        await _lock.WaitAsync();
        try
        {
            var path = BuildKeyPath(category, id);
            var json = Serialize(value);
            await File.WriteAllTextAsync(path, json);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveKey(string category, string id)
    {
        await _lock.WaitAsync();
        try
        {
            var path = BuildKeyPath(category, id);
            if (File.Exists(path))
                File.Delete(path);
        }
        finally
        {
            _lock.Release();
        }
    }

    private string BuildKeyPath(string category, string id)
    {
        var sanitized = id.Replace("/", "__").Replace(":", "-");
        return Path.Combine(_folder, $"{category}-{sanitized}.json");
    }

    public void Dispose() => _lock.Dispose();

    private static string Serialize<T>(T obj) =>
        JsonSerializer.Serialize(obj, JsonOptions);

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, JsonOptions)!;
}
