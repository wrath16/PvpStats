using PvpStats.Types.Action;
using System.Collections.Generic;

namespace PvpStats.Helpers;

//actions that leave a circle on the ground. Status is what the caster has while it's up
public static class PersistentAreaEffectData {
    //max duration, from combat logs (Dec 2026). moving Mesotes doesn't reset it
    public readonly record struct Circle(string Name, float Radius, float Seconds, uint Status, string Tip);

    public const uint SummonSeraph = 29237;
    public const uint BishopAutoturret = 29412;
    public const uint Doton = 29514;
    public const uint SaltedEarth = 29094;

    private static readonly Circle Mesotes = new("Mesotes", 5f, 15.1f, 3118, "Mesotes: the sage's party takes no damage inside, except from enemies with Lype. Enemies inside get Lype, damage over time. The sage can move it once.");

    public static readonly Dictionary<uint, Circle> Circles = new() {
        { (uint)LimitBreak.Mesotes, Mesotes },
        { (uint)LimitBreak.Mesotes2, Mesotes },
        { (uint)LimitBreak.AdventOfChocobastion, new("Chocobastion", 8f, 15.1f, 4116, "Chocobastion: the pictomancer's party takes 25% less damage and gets 25% more from healing inside.") },
        { SummonSeraph, new("Seraph", 15f, 18.9f, 3095, "Seraph: the scholar's party gets 10% more from healing actions inside. Seraph also casts Seraphic Veil on party members within 30 yalms.") },
        { BishopAutoturret, new("Bishop", 5f, 9.45f, 3155, "Bishop Autoturret: about every 2 seconds it hits enemies inside and gives the machinist's party members inside a barrier.") },
        { Doton, new("Doton", 5f, 10.1f, 3187, "Doton: damages enemies who enter. The ninja takes 15% less damage inside.") },
        { SaltedEarth, new("Salted Earth", 5f, 10.1f, 3036, "Salted Earth: damage over time to enemies inside. The dark knight recovers HP and takes 20% less damage inside. Salt and Darkness hits and binds enemies in it.") },
    };
}
