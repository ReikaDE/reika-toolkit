// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Fingerprints;

/// <summary>A finger, as fprintd names them.</summary>
public enum Finger
{
    /// <summary>The left thumb.</summary>
    LeftThumb,
    /// <summary>The left index finger.</summary>
    LeftIndex,
    /// <summary>The left middle finger.</summary>
    LeftMiddle,
    /// <summary>The left ring finger.</summary>
    LeftRing,
    /// <summary>The left little finger.</summary>
    LeftLittle,
    /// <summary>The right thumb.</summary>
    RightThumb,
    /// <summary>The right index finger.</summary>
    RightIndex,
    /// <summary>The right middle finger.</summary>
    RightMiddle,
    /// <summary>The right ring finger.</summary>
    RightRing,
    /// <summary>The right little finger.</summary>
    RightLittle,
}

/// <summary>The fingerprint reader and your fingers, at one moment.</summary>
/// <param name="HasReader">There is a reader that works.</param>
/// <param name="Swipe">A finger is drawn over the reader, not laid on it.</param>
/// <param name="Fingers">Your fingers that it knows.</param>
public sealed record FingerprintState(bool HasReader, bool Swipe, IReadOnlyList<Finger> Fingers)
{
    /// <summary>No reader, or no fprintd.</summary>
    public static FingerprintState None { get; } = new(false, false, []);

    /// <inheritdoc/>
    public bool Equals(FingerprintState? other) => other is not null && HasReader == other.HasReader && Swipe == other.Swipe && Fingers.SequenceEqual(other.Fingers);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(HasReader, Swipe, Fingers.Count);
}

/// <summary>What the reader says while it learns a finger.</summary>
public enum EnrollStep
{
    /// <summary>It waits for the finger the first time.</summary>
    Ready,
    /// <summary>One touch was good; lift the finger and touch again.</summary>
    Passed,
    /// <summary>Not read: try again.</summary>
    Again,
    /// <summary>Not read: too short or too fast.</summary>
    TooShort,
    /// <summary>Not read: the finger was not in the middle.</summary>
    NotCentered,
    /// <summary>Not read: lift the finger first.</summary>
    Lift,
}

/// <summary>How far learning a finger is.</summary>
/// <param name="Step">What the reader says.</param>
/// <param name="Passed">Good touches so far.</param>
/// <param name="Needed">Good touches it takes; 0 if not known.</param>
public sealed record EnrollProgress(EnrollStep Step, int Passed, int Needed);

/// <summary>How adding or deleting a finger ended.</summary>
public enum FingerprintResult
{
    /// <summary>Done.</summary>
    Done,
    /// <summary>It was canceled.</summary>
    Canceled,
    /// <summary>The password was not given, or this session may not.</summary>
    NotAllowed,
    /// <summary>Something else uses the reader.</summary>
    InUse,
    /// <summary>The reader knows this finger already, perhaps for another user.</summary>
    Duplicate,
    /// <summary>The reader can keep no more fingers.</summary>
    Full,
    /// <summary>There is no reader, or it went.</summary>
    NoReader,
    /// <summary>Anything else; the log says more.</summary>
    Failed,
}
