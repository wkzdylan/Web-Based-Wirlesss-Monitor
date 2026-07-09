using System.Threading;
using WebMonitor.Core;

namespace WebMonitor.Server;

public sealed class AppConfigProvider : IDisposable
{
    private readonly ConfigStore _store;
    private readonly FileSystemWatcher _watcher;
    private readonly object _gate = new();
    private AppConfig _current;
    private int? _runtimeTargetWidth;
    private int? _runtimeTargetHeight;
    private int _reloadScheduled;

    public AppConfigProvider(ConfigStore store)
    {
        _store = store;
        _current = _store.LoadOrCreateDefault();

        var dir = Path.GetDirectoryName(_store.Path) ?? ".";
        var file = Path.GetFileName(_store.Path);

        _watcher = new FileSystemWatcher(dir, file)
        {
            EnableRaisingEvents = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime
        };

        _watcher.Changed += (_, _) => ScheduleReload();
        _watcher.Created += (_, _) => ScheduleReload();
        _watcher.Renamed += (_, _) => ScheduleReload();
    }

    public AppConfig Current
    {
        get
        {
            lock (_gate)
            {
                if (!_current.UseClientNativeResolution)
                    return _current;

                return _current with
                {
                    TargetWidth = _runtimeTargetWidth,
                    TargetHeight = _runtimeTargetHeight
                };
            }
        }
    }

    public void SetRuntimeTargetSize(int? width, int? height)
    {
        lock (_gate)
        {
            _runtimeTargetWidth = width;
            _runtimeTargetHeight = height;
        }
    }

    public void UpdateAndSave(Func<AppConfig, AppConfig> updater)
    {
        AppConfig updated;
        lock (_gate)
        {
            updated = updater(_current);
            _current = updated;
        }
        _store.Save(updated);
    }

    private void ScheduleReload()
    {
        if (Interlocked.Exchange(ref _reloadScheduled, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(150);
                var loaded = _store.LoadOrCreateDefault();
                lock (_gate)
                    _current = loaded;
            }
            catch
            {
            }
            finally
            {
                Interlocked.Exchange(ref _reloadScheduled, 0);
            }
        });
    }

    public void Dispose()
    {
        _watcher.Dispose();
    }
}
