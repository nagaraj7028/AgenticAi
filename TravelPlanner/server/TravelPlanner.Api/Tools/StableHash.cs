namespace TravelPlanner.Api.Tools;

// Stable across processes, unlike string.GetHashCode(), so demo data doesn't change between runs.
internal static class StableHash
{
    public static uint Of(string value)
    {
        var hash = 2166136261u;
        foreach (var c in value.Trim().ToLowerInvariant())
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    public static int Pick(uint hash, int salt, int min, int max) => min + (int)((hash ^ (uint)(salt * 2654435761u)) % (uint)(max - min + 1));
}
