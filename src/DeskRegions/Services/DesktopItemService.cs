using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class DesktopItemService : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _debounce;
    private readonly Action _onChanged;

    public DesktopItemService(Dispatcher dispatcher, Action onChanged)
    {
        _onChanged = onChanged;
        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, OnDebounced, dispatcher);
        _debounce.Stop();
    }

    public IReadOnlyList<DesktopItem> Load(bool includeSystemIcons)
    {
        var result = new List<DesktopItem>();
        foreach (var root in DesktopRoots())
        {
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(root).OrderBy(Path.GetFileName).Take(1000))
                {
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(path); } catch { continue; }
                    if ((attributes & FileAttributes.Hidden) != 0) continue;
                    var type = Directory.Exists(path) ? ItemSourceType.Folder : Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase) ? ItemSourceType.Shortcut : ItemSourceType.File;
                    result.Add(new DesktopItem { Path = path, DisplayName = Path.GetFileNameWithoutExtension(path), SourceType = type });
                }
            }
            catch { }
        }

        if (includeSystemIcons)
        {
            result.InsertRange(0,
            [
                new DesktopItem { DisplayName = "此电脑", Path = "shell:MyComputerFolder", ShellIdentifier = "shell:MyComputerFolder", SourceType = ItemSourceType.ThisPc },
                new DesktopItem { DisplayName = "回收站", Path = "shell:RecycleBinFolder", ShellIdentifier = "shell:RecycleBinFolder", SourceType = ItemSourceType.RecycleBin },
                new DesktopItem { DisplayName = "用户文件夹", Path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ShellIdentifier = "shell:UsersFilesFolder", SourceType = ItemSourceType.UserFolder },
                new DesktopItem { DisplayName = "网络", Path = "shell:NetworkPlacesFolder", ShellIdentifier = "shell:NetworkPlacesFolder", SourceType = ItemSourceType.Network }
            ]);
        }

        return result.GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
    }

    public void StartWatching()
    {
        DisposeWatchers();
        foreach (var root in DesktopRoots())
        {
            try
            {
                var watcher = new FileSystemWatcher(root) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite, IncludeSubdirectories = false, EnableRaisingEvents = true };
                watcher.Created += OnFileChanged; watcher.Deleted += OnFileChanged; watcher.Changed += OnFileChanged; watcher.Renamed += OnFileChanged;
                _watchers.Add(watcher);
            }
            catch { }
        }
    }

    private static IEnumerable<string> DesktopRoots() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
    }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        _debounce.Dispatcher.BeginInvoke(() => { _debounce.Stop(); _debounce.Start(); });
    }

    private void OnDebounced(object? sender, EventArgs e) { _debounce.Stop(); _onChanged(); }
    private void DisposeWatchers() { foreach (var watcher in _watchers) watcher.Dispose(); _watchers.Clear(); }
    public void Dispose() { _debounce.Stop(); DisposeWatchers(); }
}
