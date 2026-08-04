using System.Threading;
using System.Threading.Tasks;using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class AppSettingsService
{
    private readonly DatabaseService _database;
    public AppSettings Settings { get; private set; } = new();
    public AppSettingsService(DatabaseService database) => _database = database;
    public async Task InitializeAsync(CancellationToken token = default) => Settings = await _database.LoadSettingsAsync(token);
    public async Task SaveAsync(CancellationToken token = default) => await _database.SaveSettingsAsync(Settings, token);
}

