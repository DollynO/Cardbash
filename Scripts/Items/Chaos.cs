using System;
using CardBase.Scripts.GameSettings;

namespace CardBase.Scripts.Items;

internal enum Chaos
{
    GlassCannon,
    OnePunch,
    MachineGun,
    LivingTitan,
    GiantsReach,
    ImmortalFlesh,
    GiantSlayer,
    HardenedSkin,
    Multishot,
    SpellOverload,
    RecursiveAmmunition,
    InfernalCore,
    Flamespit,
    Conductor,
    PetrifiedBlood,
    Frenzy,
    PainToPower,
    BloodNova,
    Overflow,
    ResidualEnergy,
    Aftershock,
    LivingFortress,
    ArcaneConductor,
    ExplosiveHits,
    CriticalCascade,
    Thorns,
    BloodMagic,
    Shotgun,
    EndlessAgony,
    KineticImpact,
    MovementTrails,
    ExecutionPyre,
    Hemomancer,
    Juggernaut,
    UnstablePower,
    ReturningProjectiles,
    AilmentSpread,
    PlagueEngine,
    Deflection,
    Relentless,
    Rage,
    Shockwave,
    PowerAttack,
    HighCaliber,
    Railgun,
    Compression,
    Gravity,
    GhostBullets,
    ReinforcedBullets,

}

internal static class ChaosCatalog
{
    internal static readonly string[] Ids =
    [
        "2F6AC492-94C1-5A06-9A50-483327C3FBFD", // Glass Cannon
        "28A4B3A4-B177-5811-A3A4-189A643E84A9", // One Punch
        "F08CF10C-D8B8-5B14-8E9E-64A19C8E3487", // Machine Gun
        "DAF6FDC2-AE95-5724-B2BF-FF1AA5D6A18F", // Living Titan
        "1FE64022-2A83-574A-9D5B-0E2E22C0CABF", // Giant's Reach
        "39CAE1A8-C47C-5432-BDB0-BE1AEE0B0D31", // Immortal Flesh
        "E384F990-2B0A-5AEC-8896-0096F683F45A", // Giant Slayer
        "417E77FF-2092-5332-9B16-6718673A5E1F", // Hardened Skin
        "E7071429-BEB9-54F3-BD57-B146A95F747E", // Multishot
        "8D7B46B7-30DE-5DBA-A838-23924438C5D3", // Spell Overload
        "5D438228-9F29-5971-9FCA-F6CB8A5F0491", // Recursive Ammunition
        "59C609BC-7151-5395-A2A5-AEA682AC64FA", // Infernal Core
        "409C4DE2-EB2F-5530-9526-B0D47D90DE3A", // Flamespit
        "C13708BE-7B35-54F7-A6C4-3885F42DF8EA", // Conductor
        "E3EA325D-DDBA-53B0-AE0A-1E4B8263141C", // Petrified Blood
        "2B867BC3-9FE8-5050-BB68-1A2160ABF829", // Frenzy
        "5FC764B1-A97C-55B8-980E-81D7846AED83", // Pain to Power
        "D493C3AB-ABE7-5686-9175-18526C4A84B2", // Blood Nova
        "CB0FB4D4-7ED8-55DD-9FAC-EE696CBD26C5", // Overflow
        "C3CB7267-E053-556D-BCDC-A5378748EE50", // Residual Energy
        "27C63A43-1D03-540A-A90B-10A243D35785", // Aftershock
        "B06CCBC4-3C43-5EC3-B31D-003AD8A51248", // Living Fortress
        "7F2E5528-1109-5AFE-88A4-5A5EC89CA375", // Arcane Conductor
        "24FE96F4-AD31-501B-940B-6C0DEB84412B", // Explosive Hits
        "425A6F69-6CF4-5E49-B1A8-45FC05F1FF6F", // Critical Cascade
        "B7C16597-E464-52F2-B130-450617C594D0", // Thorns
        "768F3038-70B0-50B4-AB6D-19C5573F38BF", // Blood Magic
        "AE1DDCE2-8F1F-56D7-B97C-D79DC36A81EF", // Shotgun
        "FC9AC4FD-2B2F-5B24-B9D0-D77A30DFBFE0", // Endless Agony
        "36FEF3F1-4C71-5353-AB1F-3B0B2CC33829", // Kinetic Impact
        "1F01F16F-02EF-5BDB-823B-6EF5ED861714", // Movement Trails
        "F4ECBBC2-7428-5DEF-9436-C62A05AD1432", // Execution Pyre
        "625048F7-3466-510D-B53A-196DE1F0CF49", // Hemomancer
        "E6196527-5BC1-572F-996B-68EE896423F4", // Juggernaut
        "F9C6CB84-B53A-5BB4-A1EB-FE304E4C2BD8", // Unstable Power
        "2E4699AA-C2A9-5629-967C-64A6A33D6A6F", // Returning Projectiles
        "9CECD912-CF1E-5734-B001-6630CA59FA6C", // Ailment Spread
        "363D4D46-A519-555F-8DAB-1FCC019DBCF9", // Plague Engine
        "111F5B16-8FF8-53F7-8381-D1D8AD98CB6B", // Deflection
        "E475B1BA-5991-5CB1-8790-8BA935AABD12", // Relentless
        "DCDBC2D9-FC77-54DA-9E5D-0D95EBAD4764", // Rage
        "66E13CCB-1D0F-5EF4-8EA0-7123D6A150C8", // Shockwave
        "3C4D3896-1652-564D-BC0D-6CF0C75E4690", // Power Attack
        "3A9E1541-CF2B-5AC4-9A18-8137FE740BB5", // High Caliber
        "46F237D3-D089-5E01-9448-4519027375EB", // Railgun
        "A0D4124D-53C8-5F2F-B681-B9BCF4E7D667", // Compression
        "00A64B72-3E25-53F0-8534-5DAC8DF99A00", // Gravity
        "CF2458B1-B765-5463-B0CF-BF89AF7E5B05", // Ghost Bullets
        "A27501E7-0D43-5DA5-A25D-C380F3CF1DF2", // Reinforced Bullets
    ];

    internal static bool Keystone(string id) => (Chaos)Array.IndexOf(Ids, id) is Chaos.GlassCannon or Chaos.OnePunch or Chaos.MachineGun or Chaos.LivingTitan or Chaos.SpellOverload or Chaos.PetrifiedBlood;
    // A guaranteed first repeat, then one more for each complete pair of additional copies.
    internal static int Repeats(int copies) => copies <= 0 ? 0 :
        1 + (int)Math.Floor((copies - 1) * (double)Chaos.SpellOverload.Power());

    internal static float Param(this Chaos card, string key, float fallback) =>
        GameplayConfigManager.GetItemParam(Ids[(int)card], key, fallback);

    internal static float Power(this Chaos card) =>
        card.Param("power", card == Chaos.BloodNova ? card.Param("lifeFraction", .12f) : 1f);

    // Old host overrides priced Blood Nova as a fraction of healing received.
    internal static bool LegacyNova => !float.IsNaN(Chaos.BloodNova.Param("power", float.NaN));
}
