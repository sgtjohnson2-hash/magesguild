using System.Collections.Generic;
using MagesGuild.Core;

namespace MagesGuild.Mod;

/// <summary>ModConfig/magesguild.json. Written with defaults on first start.</summary>
public sealed class MagesGuildConfig
{
    /// <summary>The Guild's brain: founding numbers (FoundingMages 20 = council 7 + holding staff 3 + 10 in cells), council, law.</summary>
    public GuildConfig Guild { get; set; } = new();

    /// <summary>How far from world spawn the hidden holding is placed (blocks), and how much the spot may vary.</summary>
    public int HoldingDistance { get; set; } = 2500;
    public int HoldingSpread { get; set; } = 800;

    /// <summary>Found the Guild automatically on the first day once the world has settlements (or after FoundAfterDays).</summary>
    public bool AutoFound { get; set; } = true;
    public double FoundAfterDays { get; set; } = 1;

    /// <summary>Read Holy Order realms (the Order, rebel kingdoms, communes) as settlements when that mod is loaded.</summary>
    public bool ReadHolyOrder { get; set; } = true;
    /// <summary>World spawn counts as a settlement (where players gather), with this much inquisition (0..1).</summary>
    public bool SpawnIsSettlement { get; set; } = true;
    public double SpawnInquisition { get; set; } = 0.2;
    public double OrderInquisition { get; set; } = 1.0;
    public double KingdomInquisition { get; set; } = 0.6;
    public double TolerantInquisition { get; set; } = 0.2;
    public double CommuneInquisition { get; set; } = 0.3;

    /// <summary>
    /// The one-time founding pouch every founding mage carries, by faction (item code -> count). Handed out once, at
    /// founding, never again: after that mages only have the runes they carry, share at meetings, or are given.
    /// </summary>
    public Dictionary<string, Dictionary<string, int>> FoundingPouch { get; set; } = new()
    {
        ["Lantern"] = new() { ["runelore:rune-water"] = 24, ["runelore:rune-air"] = 24, ["runelore:rune-alpha"] = 6, ["runelore:rune-balance"] = 16, ["runelore:rune-earth"] = 8, ["runelore:rune-beta"] = 4, ["runelore:rune-epsilon"] = 3 },
        ["Grey"] = new() { ["runelore:rune-water"] = 16, ["runelore:rune-air"] = 22, ["runelore:rune-alpha"] = 4, ["runelore:rune-balance"] = 20, ["runelore:rune-earth"] = 8, ["runelore:rune-beta"] = 4, ["runelore:rune-epsilon"] = 3 },
        ["Ember"] = new() { ["runelore:rune-fire"] = 24, ["runelore:rune-balance"] = 12, ["runelore:rune-rust"] = 10, ["runelore:rune-self"] = 8, ["runelore:rune-beta"] = 4, ["runelore:rune-air"] = 18, ["runelore:rune-epsilon"] = 3 },
    };

    /// <summary>Spells each faction learns, by rank reached (Apprentice=0 ... Councillor=4). Knowledge, not items.</summary>
    public Dictionary<string, List<string>[]> Spellbooks { get; set; } = new()
    {
        ["Lantern"] = new[] { new List<string> { "arcanemissile", "senselife" }, new List<string> { "healother", "ward" }, new List<string> { "cure", "entangle", "teleport", "closeportal", "attune" }, new List<string> { "veil", "frostlance", "portal" }, new List<string>() },
        ["Grey"] = new[] { new List<string> { "arcanemissile", "senselife" }, new List<string> { "ward", "entangle" }, new List<string> { "healother", "frostlance", "teleport", "closeportal", "attune" }, new List<string> { "veil", "cure", "portal" }, new List<string>() },
        ["Ember"] = new[] { new List<string> { "arcanemissile", "firebolt" }, new List<string> { "weaken", "drainlife" }, new List<string> { "bonespear", "ward", "teleport", "closeportal", "attune" }, new List<string> { "wither", "veil", "portal" }, new List<string>() },
    };

    /// <summary>Mages only teleport or open portals when no player is this close (blocks); otherwise they walk.</summary>
    public double UnseenRange { get; set; } = 48;
    /// <summary>Trips longer than this (blocks) are made by teleport or portal when unseen and the runes allow.</summary>
    public double TeleportDistance { get; set; } = 120;
    /// <summary>How far mages hear and are heard in local chat.</summary>
    public double TalkRange { get; set; } = 8;
    /// <summary>Entity code domains that count as the Order's people (targets of evil deeds, hunters of mages).</summary>
    public List<string> OrderDomains { get; set; } = new() { "holyorder" };
    /// <summary>Range at which mages look for someone to heal, curse or strike.</summary>
    public double DeedRange { get; set; } = 24;
    /// <summary>Guild news to all players in chat (off keeps the Guild's business secret; admins read /magesguild log).</summary>
    public bool AnnounceEvents { get; set; } = false;
    public bool Debug { get; set; } = false;

    /// <summary>Rune crafting: a mage tops up each craftable rune to this many, searches this far from home for
    /// stones, branches and reeds, and takes this long per knapping stroke.</summary>
    public bool CraftRunes { get; set; } = true;
    public int RuneTarget { get; set; } = 16;
    public int GatherRadius { get; set; } = 24;
    public float StrokeSeconds { get; set; } = 0.35f;
}
