using PvpStats.Types.Action;
using System.Collections.Generic;

namespace PvpStats.Helpers;

/// <summary>
/// The limit breaks that leave a circle on the ground. Radius and length are the game's own
/// for each action. Status is what its user has for as long as the circle is there.
/// </summary>
public static class LimitCircleData {
    public readonly record struct Circle(string Name, float Radius, uint Status, string Tip);

    /// <summary>
    /// Both last at most this long from when they take effect, read from combat logs of December 2026.
    /// Moving Mesotes does not start it over.
    /// </summary>
    public const float Seconds = 15.1f;

    private static readonly Circle Mesotes = new("Mesotes", 5f, 3118, "Mesotes: the sage's party takes no damage inside, except from enemies with Lype. Enemies inside get Lype, damage over time. The sage can move it once.");

    public static readonly Dictionary<uint, Circle> Circles = new() {
        { (uint)LimitBreak.Mesotes, Mesotes },
        { (uint)LimitBreak.Mesotes2, Mesotes },
        { (uint)LimitBreak.AdventOfChocobastion, new("Chocobastion", 8f, 4116, "Chocobastion: the pictomancer's party takes 25% less damage and gets 25% more from healing inside.") },
    };
}
