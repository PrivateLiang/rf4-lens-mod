namespace RF4Lens;

// Versioned, deliberately value-only boundary; no object handles, file paths or raw addresses.
public sealed record Entry(string Name, string Kind, string ValueType, bool Static, int Arity);
public sealed record Excerpt(int Schema, string Source, DateTimeOffset Captured, string Query,
    string? Scene, string[] Matches, bool MoreMatches, string? Type, string? Assembly,
    Entry[] Members, bool MoreMembers)
{
    public const int MaxMatches = 24, MaxMembers = 240;
    public static string LocalFile => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "RF4Lens", "latest.lens.json");
}
