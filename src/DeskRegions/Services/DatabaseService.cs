using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskRegions.Models;
using Microsoft.Data.Sqlite;
namespace DeskRegions.Services;

public sealed class DatabaseService
{
    private readonly string _connectionString;
    private readonly string _databasePath;
    public DatabaseService()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskRegions");
        Directory.CreateDirectory(root);
        _databasePath = Path.Combine(root, "deskregions.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await ValidateOrBackupAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        PRAGMA foreign_keys = ON;
        CREATE TABLE IF NOT EXISTS regions (
            id TEXT PRIMARY KEY, display_name TEXT NULL, display_mode INTEGER NOT NULL, layer_mode INTEGER NOT NULL,
            locked INTEGER NOT NULL, region_type INTEGER NOT NULL, background_color TEXT NOT NULL, background_opacity REAL NOT NULL,
            grid_columns INTEGER NOT NULL, grid_rows INTEGER NOT NULL, monitor_id TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL,
            width REAL NOT NULL, height REAL NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS region_items (
            id TEXT PRIMARY KEY, region_id TEXT NOT NULL REFERENCES regions(id) ON DELETE CASCADE,
            source_type INTEGER NOT NULL, source_path TEXT NOT NULL, shell_identifier TEXT NULL,
            display_name_override TEXT NULL, grid_x INTEGER NOT NULL, grid_y INTEGER NOT NULL,
            sort_order INTEGER NOT NULL, is_broken INTEGER NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL,
            UNIQUE(region_id, source_type, source_path)
        );
        CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS file_operations (
            id TEXT PRIMARY KEY, operation_type TEXT NOT NULL, source_path TEXT NOT NULL,
            target_path TEXT NULL, status TEXT NOT NULL, created_at TEXT NOT NULL
        );
        """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<Region>> LoadRegionsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<Region>();
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, display_name, display_mode, layer_mode, locked, region_type, background_color, background_opacity, grid_columns, grid_rows, monitor_id, x, y, width, height, created_at, updated_at FROM regions ORDER BY created_at";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadRegion(reader));
        return result;
    }

    public async Task<List<RegionItem>> LoadItemsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<RegionItem>();
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, region_id, source_type, source_path, shell_identifier, display_name_override, grid_x, grid_y, sort_order, is_broken, created_at, updated_at FROM region_items ORDER BY region_id, sort_order";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadItem(reader));
        return result;
    }

    public async Task SaveRegionAsync(Region region, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        INSERT INTO regions (id, display_name, display_mode, layer_mode, locked, region_type, background_color, background_opacity, grid_columns, grid_rows, monitor_id, x, y, width, height, created_at, updated_at)
        VALUES ($id, $name, $display, $layer, $locked, $type, $color, $opacity, $cols, $rows, $monitor, $x, $y, $width, $height, $created, $updated)
        ON CONFLICT(id) DO UPDATE SET display_name=$name, display_mode=$display, layer_mode=$layer, locked=$locked, region_type=$type, background_color=$color, background_opacity=$opacity, grid_columns=$cols, grid_rows=$rows, monitor_id=$monitor, x=$x, y=$y, width=$width, height=$height, updated_at=$updated;
        """;
        BindRegion(command, region);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteRegionAsync(Guid regionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM regions WHERE id=$id";
        command.Parameters.AddWithValue("$id", regionId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveItemAsync(RegionItem item, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        INSERT INTO region_items (id, region_id, source_type, source_path, shell_identifier, display_name_override, grid_x, grid_y, sort_order, is_broken, created_at, updated_at)
        VALUES ($id, $region, $type, $path, $shell, $override, $x, $y, $order, $broken, $created, $updated)
        ON CONFLICT(id) DO UPDATE SET region_id=$region, source_type=$type, source_path=$path, shell_identifier=$shell, display_name_override=$override, grid_x=$x, grid_y=$y, sort_order=$order, is_broken=$broken, updated_at=$updated;
        """;
        command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
        command.Parameters.AddWithValue("$region", item.RegionId.ToString("D"));
        command.Parameters.AddWithValue("$type", (int)item.SourceType);
        command.Parameters.AddWithValue("$path", item.SourcePath);
        command.Parameters.AddWithValue("$shell", (object?)item.ShellIdentifier ?? DBNull.Value);
        command.Parameters.AddWithValue("$override", (object?)item.DisplayNameOverride ?? DBNull.Value);
        command.Parameters.AddWithValue("$x", item.GridX);
        command.Parameters.AddWithValue("$y", item.GridY);
        command.Parameters.AddWithValue("$order", item.SortOrder);
        command.Parameters.AddWithValue("$broken", item.IsBroken ? 1 : 0);
        command.Parameters.AddWithValue("$created", item.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", item.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM region_items WHERE id=$id";
        command.Parameters.AddWithValue("$id", itemId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = new AppSettings();
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value FROM settings";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(cancellationToken)) values[reader.GetString(0)] = reader.GetString(1);
        if (values.TryGetValue("fileManagementMode", out var mode) && Enum.TryParse<FileManagementMode>(mode, true, out var parsed)) settings.FileManagementMode = parsed;
        if (values.TryGetValue("startWithWindows", out var startup)) settings.StartWithWindows = bool.TryParse(startup, out var b) && b;
        if (values.TryGetValue("showSystemIcons", out var shell)) settings.ShowSystemIcons = !bool.TryParse(shell, out var s) || s;
        if (values.TryGetValue("desktopCaptureEnabled", out var capture)) settings.DesktopCaptureEnabled = bool.TryParse(capture, out var c) && c;
        if (values.TryGetValue("desktopCaptureAcknowledged", out var acknowledged)) settings.DesktopCaptureAcknowledged = bool.TryParse(acknowledged, out var a) && a;
        if (values.TryGetValue("longPressMilliseconds", out var press) && int.TryParse(press, out var ms)) settings.LongPressMilliseconds = Math.Clamp(ms, 300, 2000);
        if (values.TryGetValue("showBrokenReferenceWarnings", out var broken) && bool.TryParse(broken, out var showBroken)) settings.ShowBrokenReferenceWarnings = showBroken;
        if (values.TryGetValue("folderRegionConversionNoticeShown", out var notice) && bool.TryParse(notice, out var shown)) settings.FolderRegionConversionNoticeShown = shown;
        if (values.TryGetValue("defaultGridColumns", out var cols) && int.TryParse(cols, out var defaultCols)) settings.DefaultGridColumns = Math.Clamp(defaultCols, 1, 16);
        if (values.TryGetValue("defaultGridRows", out var rows) && int.TryParse(rows, out var defaultRows)) settings.DefaultGridRows = Math.Clamp(defaultRows, 1, 16);
        if (values.TryGetValue("fullyExpandedScale", out var scale) && double.TryParse(scale, out var expandedScale)) settings.FullyExpandedScale = Math.Clamp(expandedScale, 1.1, 3);
        if (values.TryGetValue("themeColor", out var theme)) settings.ThemeColor = theme;
        if (values.TryGetValue("createRegionHotkey", out var createKey)) settings.CreateRegionHotkey = createKey;
        if (values.TryGetValue("toggleRegionHotkey", out var toggleKey)) settings.ToggleRegionHotkey = toggleKey;
        if (values.TryGetValue("toggleLayerHotkey", out var layerKey)) settings.ToggleLayerHotkey = layerKey;
        return settings;
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var values = new Dictionary<string, string> {
            ["fileManagementMode"] = settings.FileManagementMode.ToString(), ["startWithWindows"] = settings.StartWithWindows.ToString(),
            ["showSystemIcons"] = settings.ShowSystemIcons.ToString(), ["desktopCaptureEnabled"] = settings.DesktopCaptureEnabled.ToString(),
            ["desktopCaptureAcknowledged"] = settings.DesktopCaptureAcknowledged.ToString(),
            ["longPressMilliseconds"] = settings.LongPressMilliseconds.ToString(),
            ["showBrokenReferenceWarnings"] = settings.ShowBrokenReferenceWarnings.ToString(), ["folderRegionConversionNoticeShown"] = settings.FolderRegionConversionNoticeShown.ToString(), ["defaultGridColumns"] = settings.DefaultGridColumns.ToString(),
            ["defaultGridRows"] = settings.DefaultGridRows.ToString(), ["fullyExpandedScale"] = settings.FullyExpandedScale.ToString(),
            ["themeColor"] = settings.ThemeColor, ["createRegionHotkey"] = settings.CreateRegionHotkey,
            ["toggleRegionHotkey"] = settings.ToggleRegionHotkey, ["toggleLayerHotkey"] = settings.ToggleLayerHotkey
        };
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var pair in values)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT INTO settings(key,value,updated_at) VALUES($key,$value,$updated) ON CONFLICT(key) DO UPDATE SET value=$value, updated_at=$updated";
            command.Parameters.AddWithValue("$key", pair.Key); command.Parameters.AddWithValue("$value", pair.Value); command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }


    public async Task RecordFileOperationAsync(string operationType, string sourcePath, string? targetPath, string status, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO file_operations(id, operation_type, source_path, target_path, status, created_at) VALUES($id,$type,$source,$target,$status,$created)";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$type", operationType);
        command.Parameters.AddWithValue("$source", sourcePath);
        command.Parameters.AddWithValue("$target", (object?)targetPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task ValidateOrBackupAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_databasePath)) return;
        try
        {
            await using var connection = await OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check";
            var result = (await command.ExecuteScalarAsync(cancellationToken))?.ToString();
            if (string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)) return;
        }
        catch
        {
            // The safe-copy path below handles unreadable databases too.
        }

        var backup = _databasePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
        File.Copy(_databasePath, backup, true);
        File.Delete(_databasePath);
    }
    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(token);
        return connection;
    }

    private static void BindRegion(SqliteCommand command, Region region)
    {
        command.Parameters.AddWithValue("$id", region.Id.ToString("D")); command.Parameters.AddWithValue("$name", (object?)region.DisplayName ?? DBNull.Value);
        command.Parameters.AddWithValue("$display", (int)region.DisplayMode); command.Parameters.AddWithValue("$layer", (int)region.LayerMode);
        command.Parameters.AddWithValue("$locked", region.Locked ? 1 : 0); command.Parameters.AddWithValue("$type", (int)region.RegionType);
        command.Parameters.AddWithValue("$color", region.BackgroundColor); command.Parameters.AddWithValue("$opacity", region.BackgroundOpacity);
        command.Parameters.AddWithValue("$cols", region.GridColumns); command.Parameters.AddWithValue("$rows", region.GridRows); command.Parameters.AddWithValue("$monitor", region.MonitorId);
        command.Parameters.AddWithValue("$x", region.X); command.Parameters.AddWithValue("$y", region.Y); command.Parameters.AddWithValue("$width", region.Width); command.Parameters.AddWithValue("$height", region.Height);
        command.Parameters.AddWithValue("$created", region.CreatedAtUtc.ToString("O")); command.Parameters.AddWithValue("$updated", region.UpdatedAtUtc.ToString("O"));
    }

    private static Region ReadRegion(SqliteDataReader r) => new()
    {
        Id = Guid.Parse(r.GetString(0)), DisplayName = r.IsDBNull(1) ? null : r.GetString(1), DisplayMode = (RegionDisplayMode)r.GetInt32(2), LayerMode = (RegionLayerMode)r.GetInt32(3), Locked = r.GetInt32(4) != 0, RegionType = (RegionType)r.GetInt32(5), BackgroundColor = r.GetString(6), BackgroundOpacity = r.GetDouble(7), GridColumns = r.GetInt32(8), GridRows = r.GetInt32(9), MonitorId = r.GetString(10), X = r.GetDouble(11), Y = r.GetDouble(12), Width = r.GetDouble(13), Height = r.GetDouble(14), CreatedAtUtc = DateTime.Parse(r.GetString(15)), UpdatedAtUtc = DateTime.Parse(r.GetString(16))
    };

    private static RegionItem ReadItem(SqliteDataReader r) => new()
    {
        Id = Guid.Parse(r.GetString(0)), RegionId = Guid.Parse(r.GetString(1)), SourceType = (ItemSourceType)r.GetInt32(2), SourcePath = r.GetString(3), ShellIdentifier = r.IsDBNull(4) ? null : r.GetString(4), DisplayNameOverride = r.IsDBNull(5) ? null : r.GetString(5), GridX = r.GetInt32(6), GridY = r.GetInt32(7), SortOrder = r.GetInt32(8), IsBroken = r.GetInt32(9) != 0, CreatedAtUtc = DateTime.Parse(r.GetString(10)), UpdatedAtUtc = DateTime.Parse(r.GetString(11))
    };
}








