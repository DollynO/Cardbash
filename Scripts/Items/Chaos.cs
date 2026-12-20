using System;
using CardBase.Scripts.GameSettings;

namespace CardBase.Scripts.Items;

internal enum Chaos
{
    GlassCannon,
    OnePunch,
    MachineGun,
    LivingTitan,
    TitanicStrength,
    GiantsReach,
    ImmortalFlesh,
    ThornKing,
    GiantSlayer,
    HardenedSkin,
    Multishot,
    SpellOverload,
    RecursiveAmmunition,
    Combustion,
    InfernalCore,
    Flamespit,
    Conductor,
    PetrifiedBlood,
    Frenzy,
    PainToPower,
    Bloodlust,
    BloodNova,
    Overflow,
    ResidualEnergy,
    Aftershock,
}

internal static class ChaosCatalog
{
    internal static readonly string[] Ids =
    [
        "2F6AC492-94C1-5A06-9A50-483327C3FBFD", // Glass Cannon
        "28A4B3A4-B177-5811-A3A4-189A643E84A9", // One Punch
        "F08CF10C-D8B8-5B14-8E9E-64A19C8E3487", // Machine Gun
        "DAF6FDC2-AE95-5724-B2BF-FF1AA5D6A18F", // Living Titan
        "B33C50D8-631B-5E0D-8631-35556239D885", // Titanic Strength
        "1FE64022-2A83-574A-9D5B-0E2E22C0CABF", // Giant's Reach
        "39CAE1A8-C47C-5432-BDB0-BE1AEE0B0D31", // Immortal Flesh
        "23AB3A2A-A5B3-5DF8-912A-3FC759474163", // Thorn King
        "E384F990-2B0A-5AEC-8896-0096F683F45A", // Giant Slayer
        "417E77FF-2092-5332-9B16-6718673A5E1F", // Hardened Skin
        "E7071429-BEB9-54F3-BD57-B146A95F747E", // Multishot
        "8D7B46B7-30DE-5DBA-A838-23924438C5D3", // Spell Overload
        "5D438228-9F29-5971-9FCA-F6CB8A5F0491", // Recursive Ammunition
        "C0A0FFAF-F886-511F-B87A-5BEC4AB91A43", // Combustion
        "59C609BC-7151-5395-A2A5-AEA682AC64FA", // Infernal Core
        "409C4DE2-EB2F-5530-9526-B0D47D90DE3A", // Flamespit
        "C13708BE-7B35-54F7-A6C4-3885F42DF8EA", // Conductor
        "E3EA325D-DDBA-53B0-AE0A-1E4B8263141C", // Petrified Blood
        "2B867BC3-9FE8-5050-BB68-1A2160ABF829", // Frenzy
        "5FC764B1-A97C-55B8-980E-81D7846AED83", // Pain to Power
        "1571BAF1-D1B5-5243-B7AE-1A1C86B16F6A", // Bloodlust
        "D493C3AB-ABE7-5686-9175-18526C4A84B2", // Blood Nova
        "CB0FB4D4-7ED8-55DD-9FAC-EE696CBD26C5", // Overflow
        "C3CB7267-E053-556D-BCDC-A5378748EE50", // Residual Energy
        "27C63A43-1D03-540A-A90B-10A243D35785", // Aftershock
    ];

    internal static bool Keystone(string id) => (Chaos)Array.IndexOf(Ids, id) is Chaos.GlassCannon or Chaos.OnePunch or Chaos.MachineGun or Chaos.LivingTitan or Chaos.SpellOverload or Chaos.PetrifiedBlood;
    // A guaranteed first repeat, then one more for each complete pair of additional copies.
    internal static int Repeats(int copies) => copies <= 0 ? 0 :
        1 + (int)Math.Floor((copies - 1) * (double)Chaos.SpellOverload.Power());

    internal static float Power(this Chaos card) =>
        GameplayConfigManager.GetItemParam(Ids[(int)card], "power", 1f);
}
