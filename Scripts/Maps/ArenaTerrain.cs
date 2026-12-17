using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public sealed class ArenaTerrainRule
{
    public int Tile { get; set; }
    public int Connected { get; set; }
    public int Empty { get; set; }
}

// Cells store the brush ID. Artwork and collision are resolved from the layer each time it changes.
public sealed class ArenaTerrain
{
    public const int FirstId = 256, Limit = 64, RuleLimit = 256;
    public string Name { get; set; }
    public string PaletteGroup { get; set; } = "";
    public int Fallback { get; set; }
    public List<ArenaTerrainRule> Rules { get; set; } = new();
    private int[] variants;

    internal bool UsesRuins => ArenaTiles.IsRuinsVariant(Fallback) || Rules.Any(rule => ArenaTiles.IsRuinsVariant(rule.Tile));

    public bool Uses(int tile) => tile == Fallback || Rules.Any(rule => rule.Tile == tile);

    public void Validate(ArenaMap map)
    {
        if (PaletteGroup == null || PaletteGroup.Length > 48) throw new InvalidDataException("Palette group names can have up to 48 characters.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 48 || !map.IsTerrainTile(Fallback))
            throw new InvalidDataException("Choose a terrain name and a default tile.");
        if (Rules == null || Rules.Count > RuleLimit)
            throw new InvalidDataException($"A terrain can have up to {RuleLimit} connection rules.");
        var patterns = new HashSet<(int, int)>();
        foreach (var rule in Rules)
        {
            if (rule == null || !map.IsTerrainTile(rule.Tile) ||
                (uint)(rule.Connected | rule.Empty) > 255 || (rule.Connected & rule.Empty) != 0)
                throw new InvalidDataException("Invalid tile or connection pattern.");
            if ((rule.Connected | rule.Empty) == 0)
                throw new InvalidDataException("Mark at least one neighbor for each rule, or remove the rule.");
            if (!patterns.Add((rule.Connected, rule.Empty)))
                throw new InvalidDataException("Two rules use the same neighbor pattern. Give each rule its own pattern.");
        }
        variants = null;
    }

    public int Variant(int neighbors)
    {
        if (variants != null) return variants[neighbors];
        // Stable ordering also makes equally specific matches identical on all peers.
        var ordered = Rules.OrderByDescending(rule => System.Numerics.BitOperations.PopCount((uint)(rule.Connected | rule.Empty))).ToArray();
        variants = new int[256];
        for (int mask = 0; mask < variants.Length; mask++)
        {
            var match = Array.Find(ordered, rule => (mask & rule.Connected) == rule.Connected && (mask & rule.Empty) == 0);
            variants[mask] = match?.Tile ?? Fallback;
        }
        return variants[neighbors];
    }
}
