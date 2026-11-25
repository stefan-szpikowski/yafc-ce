using System;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// A state of the chests of the range analysis: each chest is full (its desired product has its minimum amount) or requests.
/// Immutable; two states with the same chests are equal.
/// </summary>
internal sealed class ChestState : IEquatable<ChestState> {
    private readonly bool[] requesting;
    private string? cachedKey;

    /// <param name="requesting">For each chest, <see langword="true"/> if it requests. The array is copied.</param>
    public ChestState(bool[] requesting) => this.requesting = [.. requesting];

    /// <summary>Returns the state in which every one of <paramref name="count"/> chests requests (the nominal state).</summary>
    public static ChestState AllRequesting(int count) => new([.. Enumerable.Repeat(true, count)]);

    /// <summary>Returns the state in which every one of <paramref name="count"/> chests is full.</summary>
    public static ChestState AllFull(int count) => new(new bool[count]);

    /// <summary>The number of chests.</summary>
    public int count => requesting.Length;

    /// <summary>The number of requesting chests.</summary>
    public int requestingCount => requesting.Count(r => r);

    /// <summary>Returns <see langword="true"/> if the chest requests, <see langword="false"/> if it is full.</summary>
    public bool IsRequesting(int chest) => requesting[chest];

    /// <summary>Returns, for each chest, <see langword="true"/> if it requests.</summary>
    public bool[] ToArray() => [.. requesting];

    /// <summary>Returns this state with the chest full or requesting.</summary>
    public ChestState With(int chest, bool requests) {
        if (requesting[chest] == requests) {
            return this;
        }

        bool[] changed = [.. requesting];
        changed[chest] = requests;

        return new ChestState(changed);
    }

    /// <summary>A short text that identifies the state ('1' for a requesting chest, '0' for a full one), for sets and logs.</summary>
    public string key => cachedKey ??= new string([.. requesting.Select(r => r ? '1' : '0')]);

    public bool Equals(ChestState? other) => other != null && key == other.key;

    public override bool Equals(object? obj) => Equals(obj as ChestState);

    public override int GetHashCode() => key.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => key;
}
