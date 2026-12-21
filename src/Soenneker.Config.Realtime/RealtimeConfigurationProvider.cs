using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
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
                OnReload();
                return;
            }

            // race: someone added; loop and TryUpdate
        }
    }

    public void Remove(string key)
    {
        if (_data.TryRemove(key, out _))
            OnReload();
    }

    public override IEnumerable<string> GetChildKeys(IEnumerable<string> earlierKeys, string? parentPath)
    {
        int parentLength = parentPath?.Length ?? 0;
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
            return first is null ? Array.Empty<string>() : new[] { first };

        var result = new List<string>(earlierCount + (children?.Count ?? (first is null ? 0 : 1)));
        result.AddRange(earlierKeys);
        if (children is not null)
            result.AddRange(children);
        else if (first is not null)
            result.Add(first);

        result.Sort(ConfigurationKeyComparer.Instance);
        return result;
    }
}
