// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text.Json;
using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.Executors;

/// <summary>
/// Remembers how long actions took in previous builds, so scheduling can start the longest chains first.
/// Actions are identified by type and primary output (or description when they have no output), relative to
/// the project root, which stays stable when action ids are renumbered. Thread-safe.
/// </summary>
public sealed class ActionDurationHistory
{
    private const double NewSampleWeight = 0.5;
    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly string _path;
    private readonly string? _projectRoot;
    private readonly ConcurrentDictionary<string, double> _milliseconds;
    private readonly object _saveLock = new();
    private int _dirty;

    /// <summary>
    /// Loads the history stored at <paramref name="path"/>, if any. A missing or unreadable file starts empty.
    /// </summary>
    public ActionDurationHistory(string path, string? projectRoot = null)
    {
        _path = Path.GetFullPath(path);
        _projectRoot = projectRoot == null ? null : Path.GetFullPath(projectRoot);
        _milliseconds = new ConcurrentDictionary<string, double>(Load(_path), KeyComparer);
    }

    /// <summary>
    /// Number of actions with a recorded duration.
    /// </summary>
    public int Count => _milliseconds.Count;

    /// <summary>
    /// Returns the learned duration of <paramref name="action"/>, or its static estimate when it never ran.
    /// </summary>
    public TimeSpan Estimate(BuildAction action) =>
        _milliseconds.TryGetValue(KeyFor(action), out var milliseconds)
            ? TimeSpan.FromMilliseconds(milliseconds)
            : action.EstimatedDuration;

    /// <summary>
    /// Records a measured duration. Repeated measurements are blended so one slow run does not dominate.
    /// </summary>
    public void Record(BuildAction action, TimeSpan duration)
    {
        var sample = Math.Max(0, duration.TotalMilliseconds);
        _milliseconds.AddOrUpdate(
            KeyFor(action),
            sample,
            (_, previous) => previous + (sample - previous) * NewSampleWeight);
        Interlocked.Exchange(ref _dirty, 1);
    }

    /// <summary>
    /// Writes the history if it changed. The file is replaced atomically, so readers never see a partial file.
    /// Failures are ignored: the history only affects scheduling order.
    /// </summary>
    public void Save()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0)
            return;

        lock (_saveLock)
        {
            var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var snapshot = _milliseconds.ToDictionary(pair => pair.Key, pair => Math.Round(pair.Value, 1));
                File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot));
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Interlocked.Exchange(ref _dirty, 1);
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private string KeyFor(BuildAction action)
    {
        var identity = action.Outputs.Count > 0 ? Relative(action.Outputs[0].Path) : action.Description;
        return $"{action.Type}|{identity}";
    }

    private string Relative(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (_projectRoot == null)
            return fullPath;
        var relative = Path.GetRelativePath(_projectRoot, fullPath);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? fullPath
            : relative.Replace('\\', '/');
    }

    private static Dictionary<string, double> Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged history only costs scheduling quality; start again.
        }

        return [];
    }
}
