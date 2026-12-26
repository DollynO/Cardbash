using System.Collections.Generic;
using CardBase.Scripts.Abilities;

namespace CardBase.Scripts;

public partial class ItemManagerComponent
{
    internal sealed class CastRecord
    {
        public string Ability { get; init; }
        public int Strikes { get; set; }
        public int Clears { get; set; }
        public int Deflections { get; set; }
        public int Interceptions { get; set; }
        public float Damage { get; set; }
    }

    private readonly Dictionary<long, CastRecord> casts = new();
    internal float BeforeMelee;
    internal bool MeleeContact, DiedBeforeMelee;
    internal IReadOnlyDictionary<long, CastRecord> Casts => casts;

    internal CastRecord RecordCast(Branch path)
    {
        var root = path.Root;
        if (!casts.TryGetValue(root.Id, out var record))
            casts[root.Id] = record = new CastRecord { Ability = root.Origin };
        return record;
    }
}
