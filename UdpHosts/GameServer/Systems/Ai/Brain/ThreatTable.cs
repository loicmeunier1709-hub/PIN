#nullable enable
using System;
using System.Collections.Generic;

namespace GameServer.Systems.Ai.Brain;

/// <summary>
///     Per-NPC threat (aggro) table: who the NPC wants to hit and how much. Damage adds threat, being close adds a
///     little, and everything decays over time so old grudges fade. Allocation free once warm.
/// </summary>
public sealed class ThreatTable
{
    // Fraction of the threat lost per second (5 %), plus a flat 1 point/s so tiny entries disappear
    private const float _decayPerSecond = 0.05f;
    private const float _flatDecayPerSecond = 1f;

    private readonly Dictionary<ulong, float> _threat = [];
    private readonly List<ulong> _scratch = [];

    public int Count => _threat.Count;

    public IReadOnlyDictionary<ulong, float> Entries => _threat;

    public bool Contains(ulong id) => _threat.ContainsKey(id);

    public float Get(ulong id) => _threat.GetValueOrDefault(id);

    public void Add(ulong id, float amount)
    {
        if (id == 0 || amount <= 0f)
        {
            return;
        }

        _threat[id] = _threat.GetValueOrDefault(id) + amount;
    }

    /// <summary>Makes sure the entry exists with at least <paramref name="floor" /> threat.</summary>
    public void Ensure(ulong id, float floor)
    {
        if (id != 0 && _threat.GetValueOrDefault(id) < floor)
        {
            _threat[id] = floor;
        }
    }

    public void Remove(ulong id) => _threat.Remove(id);

    public void Clear() => _threat.Clear();

    public void Decay(float dt)
    {
        if (_threat.Count == 0)
        {
            return;
        }

        _scratch.Clear();
        _scratch.AddRange(_threat.Keys);
        var keep = 1f - (_decayPerSecond * dt);
        foreach (var id in _scratch)
        {
            var v = (_threat[id] * keep) - (_flatDecayPerSecond * dt);
            if (v <= 0f)
            {
                _threat.Remove(id);
            }
            else
            {
                _threat[id] = v;
            }
        }
    }

    /// <summary>Removes every entry the predicate rejects.</summary>
    public void RemoveWhere(Func<ulong, bool> reject)
    {
        if (_threat.Count == 0)
        {
            return;
        }

        _scratch.Clear();
        foreach (var id in _threat.Keys)
        {
            if (reject(id))
            {
                _scratch.Add(id);
            }
        }

        foreach (var id in _scratch)
        {
            _threat.Remove(id);
        }
    }

    public ulong Top(out float threat)
    {
        ulong best = 0;
        threat = 0f;
        foreach (var (id, v) in _threat)
        {
            if (v > threat)
            {
                threat = v;
                best = id;
            }
        }

        return best;
    }
}
