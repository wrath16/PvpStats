using System;
using System.Collections.Generic;
using System.IO;

namespace PvpStats.Helpers;

/// <summary>Packs and unpacks replay samples. No game dependencies.</summary>
internal static class ReplayCodec {
    public readonly record struct PlayerSample(float Time, float X, float Z, float Rotation, uint Hp, uint Mp, byte Shield);
    public readonly record struct CrystalSample(float Time, float X, float Z);

    public const int PlayerSampleSize = 11;
    public const int CrystalSampleSize = 6;
    //time is stored in tenths of a second, positions in 1/50 yalm
    private const float TimeScale = 10f;
    private const float PositionScale = 50f;

    private static short Pack(float position) => (short)Math.Clamp(MathF.Round(position * PositionScale), short.MinValue, short.MaxValue);
    public static ushort PackTime(float seconds) => (ushort)Math.Clamp(MathF.Round(seconds * TimeScale), 0, ushort.MaxValue);

    public static void Write(BinaryWriter writer, PlayerSample sample) {
        writer.Write(PackTime(sample.Time));
        writer.Write(Pack(sample.X));
        writer.Write(Pack(sample.Z));
        writer.Write((sbyte)Math.Clamp(MathF.Round(sample.Rotation / MathF.PI * 127f), -127, 127));
        writer.Write((ushort)Math.Min(sample.Hp / 2, ushort.MaxValue));
        writer.Write((byte)Math.Min(sample.Mp / 100, 255));
        writer.Write(sample.Shield);
    }

    public static void Write(BinaryWriter writer, CrystalSample sample) {
        writer.Write(PackTime(sample.Time));
        writer.Write(Pack(sample.X));
        writer.Write(Pack(sample.Z));
    }

    public static List<PlayerSample> ReadPlayer(byte[]? data) {
        List<PlayerSample> samples = [];
        if(data == null) return samples;
        using var reader = new BinaryReader(new MemoryStream(data));
        for(int i = 0; i + PlayerSampleSize <= data.Length; i += PlayerSampleSize) {
            samples.Add(new(
                reader.ReadUInt16() / TimeScale,
                reader.ReadInt16() / PositionScale,
                reader.ReadInt16() / PositionScale,
                reader.ReadSByte() / 127f * MathF.PI,
                reader.ReadUInt16() * 2u,
                reader.ReadByte() * 100u,
                reader.ReadByte()));
        }
        return samples;
    }

    public static List<CrystalSample> ReadCrystal(byte[]? data) {
        List<CrystalSample> samples = [];
        if(data == null) return samples;
        using var reader = new BinaryReader(new MemoryStream(data));
        for(int i = 0; i + CrystalSampleSize <= data.Length; i += CrystalSampleSize) {
            samples.Add(new(reader.ReadUInt16() / TimeScale, reader.ReadInt16() / PositionScale, reader.ReadInt16() / PositionScale));
        }
        return samples;
    }

    /// <summary>Index of the last sample at or before a time, or -1.</summary>
    public static int IndexAt<T>(List<T> samples, float time, Func<T, float> timeOf) {
        int low = 0, high = samples.Count - 1, found = -1;
        while(low <= high) {
            int mid = (low + high) / 2;
            if(timeOf(samples[mid]) <= time) {
                found = mid;
                low = mid + 1;
            } else {
                high = mid - 1;
            }
        }
        return found;
    }
}
