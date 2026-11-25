using System;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// A state of the chests of the range analysis: each chest is full (its desired product has its minimum amount) or requests (its
/// full-load amount); or one chest is at its maximum while all other chests are full. Immutable; two states with the same chests are equal.
/// </summary>
internal sealed class ChestState : IEquatable<ChestState> {
    private readonly bool[] requesting;
    private string? cachedKey;

    /// <param name="requesting">For each chest, <see langword="true"/> if it requests. The array is copied.</param>
    /// <param name="atMax">The chest that is at its maximum, or -1. It must be the only requesting chest.</param>
    public ChestState(bool[] requesting, int atMax = -1) {
        if (atMax >= 0 && requesting.Where((r, i) => r != (i == atMax)).Any()) {
            throw new ArgumentException("The chest at its maximum must be the only requesting chest.", nameof(atMax));
        }

        this.requesting = [.. requesting];
        this.atMax = atMax;
    }

    /// <summary>Returns the state in which every one of <paramref name="count"/> chests requests (the nominal state).</summary>
    public static ChestState AllRequesting(int count) => new([.. Enumerable.Repeat(true, count)]);

    /// <summary>Returns the state in which every one of <paramref name="count"/> chests is full.</summary>
    public static ChestState AllFull(int count) => new(new bool[count]);

    /// <summary>The number of chests.</summary>
    public int count => requesting.Length;

    /// <summary>The chest that is at its maximum (the only requesting chest), or -1 if every requesting chest is at its full-load amount.</summary>
    public int atMax { get; }

    /// <summary>The number of requesting chests.</summary>
    public int requestingCount => requesting.Count(r => r);

    /// <summary>Returns <see langword="true"/> if the chest requests (also at its maximum), <see langword="false"/> if it is full.</summary>
    public bool IsRequesting(int chest) => requesting[chest];

    /// <summary>Returns, for each chest, <see langword="true"/> if it requests.</summary>
    public bool[] ToArray() => [.. requesting];

    /// <summary>
    /// Returns this state with the chest full or requesting. The chest at its maximum stays there only while it is the only requesting chest:
    /// if another chest starts to request, it goes back to its full-load amount.
    /// </summary>
    public ChestState With(int chest, bool requests) {
        if (requesting[chest] == requests) {
            return this;
        }

        bool[] changed = [.. requesting];
        changed[chest] = requests;

        return new ChestState(changed, atMax >= 0 && changed.Count(r => r) == 1 && changed[atMax] ? atMax : -1);
    }

    /// <summary>
    /// Returns the state in which <paramref name="chest"/> is at its maximum and every other chest is full. -1 puts the chest at its maximum back
    /// to its full-load amount.
    /// </summary>
    public ChestState WithAtMax(int chest) {
        if (chest == atMax) {
            return this;
        }

        if (chest < 0) {
            return new ChestState(requesting);
        }

        bool[] alone = new bool[requesting.Length];
        alone[chest] = true;

        return new ChestState(alone, chest);
    }

    /// <summary>
    /// A short text that identifies the state, for sets and logs: '0' for a full chest, '1' for a requesting one, '2' for the chest at its
    /// maximum.
    /// </summary>
    public string key => cachedKey ??= new string([.. requesting.Select((r, i) => i == atMax ? '2' : r ? '1' : '0')]);

    public bool Equals(ChestState? other) => other != null && key == other.key;

    public override bool Equals(object? obj) => Equals(obj as ChestState);

    public override int GetHashCode() => key.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => key;
}
