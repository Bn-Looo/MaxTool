namespace MaxTool.Core.Saves;

using System;
using System.Collections.Generic;
using System.Linq;

// Immutable identity, independent of foreground selection and mutable GameEntry objects.
public sealed class SaveRunEdgeTracker
{
    private readonly List<(string Id, int Pid, long Birth)> _seen = new();
    public IReadOnlyList<(string Id, bool Running)> Observe(string? id, int pid, long birth, Func<int,long,bool> confirmedEnded)
    {
        lock (_seen)
        {
            var before = _seen.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool valid = !string.IsNullOrWhiteSpace(id) && pid > 4 && birth > 0;
            for (int i = _seen.Count - 1; i >= 0; --i)
            {
                var prior = _seen[i];
                if (valid && prior.Pid == pid && prior.Birth == birth) continue;
                if ((valid && prior.Pid == pid && prior.Birth != birth) || confirmedEnded(prior.Pid, prior.Birth))
                    _seen.RemoveAt(i);
            }
            if (valid && !_seen.Exists(x => x.Pid == pid && x.Birth == birth))
                _seen.Add((id!, pid, birth));
            var after = _seen.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return before.Except(after, StringComparer.OrdinalIgnoreCase).Select(x => (x, false))
                .Concat(after.Except(before, StringComparer.OrdinalIgnoreCase).Select(x => (x, true))).ToArray();
        }
    }
}
