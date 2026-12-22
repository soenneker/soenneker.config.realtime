using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using System.Threading;
using Soenneker.Config.Realtime.Abstract;

namespace Soenneker.Config.Realtime;

/// <inheritdoc cref="IRealtimeConfigurationProvider"/>
public sealed class RealtimeConfigurationProvider : ConfigurationProvider, IRealtimeConfigurationProvider
{
    // Configuration keys are typically case-insensitive.
    private static readonly StringComparer _comparer = StringComparer.OrdinalIgnoreCase;

    // ":" currently, but treat as a single char for faster IndexOf and checks.
    private const char _delimiter = ':';

    private readonly ConcurrentDictionary<string, string?> _data = new(_comparer);

    // A value update leaves the child names unchanged. A scan that races an
    // insertion or removal retains its old version and cannot serve later reads.
    private long _keyVersion;
    private volatile Tuple<long, string, string[]>? _lastChildren;
    private long _previousVersion;
    private volatile string? _previousParent;

    public override bool TryGet(string key, out string? value) => _data.TryGetValue(key, out value);

    public override void Set(string key, string? value)
    {
        if (value is null)
        {
            Remove(key);
            return;
        }

        // Avoid AddOrUpdate delegate allocations and avoid OnReload() if unchanged.
        while (true)
        {
            if (_data.TryGetValue(key, out string? existing))
            {
                if (string.Equals(existing, value, StringComparison.Ordinal))
                    return; // no change

                if (_data.TryUpdate(key, value, existing))
                {
                    OnReload();
                    return;
                }

                // race: try again
                continue;
            }

            if (_data.TryAdd(key, value))
            {
                Interlocked.Increment(ref _keyVersion);
                OnReload();
                return;
            }

            // race: someone added; loop and TryUpdate
        }
    }

    public void Remove(string key)
    {
        if (_data.TryRemove(key, out _))
        {
            Interlocked.Increment(ref _keyVersion);
            _lastChildren = null;
            OnReload();
        }
    }

    public override IEnumerable<string> GetChildKeys(IEnumerable<string> earlierKeys, string? parentPath)
    {
        string parent = parentPath ?? string.Empty;
        long? version = null;
        if (earlierKeys is ICollection<string> { Count: 0 })
        {
            long current = Volatile.Read(ref _keyVersion);
            // Before the first insertion every path has an empty result.
            if (current == 0)
                return Array.Empty<string>();

            if (_lastChildren is { } cached && cached.Item1 == current && _comparer.Equals(cached.Item2, parent))
            {
                string[] keys = cached.Item3;
                return keys.Length switch
                {
                    0 => Array.Empty<string>(),
                    1 => new[] { keys[0] },
                    _ => new List<string>(keys)
                };
            }

            // Avoid copying results for one-off paths. These hints only decide
            // whether to cache a fresh scan, never whether to trust a cached one.
            long previous = Volatile.Read(ref _previousVersion);
            if (previous == current && _comparer.Equals(_previousParent, parent))
                version = current;
            else
            {
                if (previous != current)
                    Volatile.Write(ref _previousVersion, current);
                _previousParent = parent;
            }
        }

        int parentLength = parent.Length;
        int start = parentLength == 0 ? 0 : parentLength + 1;
        string? first = null;
        HashSet<string>? children = null;
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = default;
        foreach (var pair in _data)
        {
            string key = pair.Key;
            if (key.Length <= start)
                continue;
            if (parentLength != 0 && (key[parentLength] != _delimiter ||
                !key.StartsWith(parentPath!, StringComparison.OrdinalIgnoreCase)))
                continue;

            ReadOnlySpan<char> child = key.AsSpan(start);
            int delimiter = child.IndexOf(_delimiter);
            if (delimiter == 0)
                continue;
            if (delimiter > 0)
                child = child[..delimiter];

            if (children is null)
            {
                if (first is null)
                {
                    first = start == 0 && delimiter < 0 ? key : child.ToString();
                    continue;
                }

                if (child.Equals(first, StringComparison.OrdinalIgnoreCase))
                    continue;

                children = new HashSet<string>(_comparer) { first };
                lookup = children.GetAlternateLookup<ReadOnlySpan<char>>();
            }

            if (delimiter < 0 && start == 0)
                children.Add(key);
            else
                lookup.Add(child);
        }

        int earlierCount = earlierKeys is ICollection<string> collection ? collection.Count : 0;
        if (children is null && earlierCount == 0 && earlierKeys is ICollection<string>)
        {
            if (version is not null)
                _lastChildren = Tuple.Create(version.Value, parent, first is null ? Array.Empty<string>() : new[] { first });

            return first is null ? Array.Empty<string>() : new[] { first };
        }

        var result = new List<string>(earlierCount + (children?.Count ?? (first is null ? 0 : 1)));
        result.AddRange(earlierKeys);
        if (children is not null)
            result.AddRange(children);
        else if (first is not null)
            result.Add(first);

        result.Sort(ConfigurationKeyComparer.Instance);
        if (version is not null && earlierCount == 0)
            _lastChildren = Tuple.Create(version.Value, parent, result.ToArray());

        return result;
    }
}
