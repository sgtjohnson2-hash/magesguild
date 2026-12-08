using Atlas.XUnit;
using MagesGuild.Core;
using MagesGuild.Mod;
using runelore;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.API.Common;

namespace MagesGuild.Scenarios;

/// <summary>The Guild on a real server: founding, bodies, casting with real runes, pass-phrases, death.</summary>
/// <summary>Rune crafting from the land, on a real server. Its own world: it takes minutes and changes the terrain.</summary>
[AtlasWorld]
public class CraftScenarios : AtlasScenarioBase
{
    IWorldAccessor W => World.Api.World;
    Vintagestory.API.Server.IServerWorldAccessor SW => (Vintagestory.API.Server.IServerWorldAccessor)World.Api.World;
    static MagesGuildSystem Sys => MagesGuildSystem.Instance!;

    async Task<EntityMage> SomeBody()
    {
        if (!Sys.Brain!.S.Founded) Sys.Found(null);
        bool InCell(EntityMage e) => e.Alive && Sys.RecordOf(e) is Mage m && m.CellId != null && m.Status == MageStatus.Hidden;
        await World.Until(() => SW.LoadedEntities.Values.OfType<EntityMage>().Any(InCell), 900);
        return SW.LoadedEntities.Values.OfType<EntityMage>().First(InCell);
    }

    [AtlasScenario(TimeoutMs = 800000)]
    public async Task A_mage_makes_runes_from_stones_branches_and_a_log_at_an_altar_it_built()
    {
        var player = await World.JoinPlayer("crafter");
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        var cfg = Sys.Config;
        cfg.Debug = true;
        cfg.StrokeSeconds = 0.01f; // knapping strokes as fast as the server ticks; the work is the same
        cfg.RuneTarget = 16;
        // Water, air and alpha already stocked, so the earth rune is the one it lacks
        var kit = new Dictionary<string, int> { ["runelore:rune-water"] = 16, ["runelore:rune-air"] = 16, ["runelore:rune-alpha"] = 16 };
        m.Pouch = new Dictionary<string, int>(kit);
        body.LoadPouch(kit);
        m.LastDeed = Deed.Live;
        // Only this mage crafts here: its cellmates would otherwise pick up the same stones first
        foreach (var other in SW.LoadedEntities.Values.OfType<EntityMage>()) other.MayCraft = other == body;
        await World.ExecuteCommand("/time set day");

        // The land beside the mage: loose stones, a tree trunk, branchy leaves
        var ba = W.BlockAccessor;
        Block B(string code) => W.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);
        // Loose stones of a rock blank runes can be knapped from
        var blankRecipe = World.Api.GetKnappingRecipes().First(r => r.Output?.ResolvedItemStack?.Collectible.Code.ToString() == "runelore:rune-blank");
        var stones = W.Blocks.First(b => b.Code?.Path.StartsWith("loosestones-") == true && b.Code.Domain == "game" && b.Drops?.Any(d => d.ResolvedItemstack != null && d.Tool == null && blankRecipe.Ingredient.SatisfiesAsIngredient(d.ResolvedItemstack, false)) == true);
        var log = W.Blocks.First(b => b.Code?.Path.StartsWith("log-grown-") == true && b.Code.Domain == "game");
        var leaves = W.Blocks.First(b => b.Code?.Path.StartsWith("leavesbranchy-grown-") == true && b.Code.Domain == "game");
        var at = body.Pos.AsBlockPos;
        BlockPos Ground(int dx, int dz) { var p = at.AddCopy(dx, 0, dz); p.Y = ba.GetTerrainMapheightAt(p) + 1; return p; }
        for (int i = 0; i < 16; i++) ba.SetBlock(stones.BlockId, Ground(3 + i % 4, -3 + i / 4));
        var trunk = Ground(-4, 2);
        ba.SetBlock(log.BlockId, trunk);
        for (int i = 0; i < 24; i++) ba.SetBlock(leaves.BlockId, Ground(-6 - i % 4, -2 + i / 4));
        await player.TeleportTo(at.AddCopy(0, 0, 12));

        try { await World.Until(() => body.Count("runelore:rune-earth") > 0, 9000); }
        catch (Atlas.Api.ScenarioTimeoutException) { Assert.Fail($"no earth rune; crafting: {body.CraftState}; pouch: {string.Join(", ", body.CountPouch().Select(kv => kv.Key + " " + kv.Value))}"); }
        Assert.True(body.Count("runelore:runewand-*") > 0, "no wand");

        // Teleport and Portal runes: loose quartz and native gold on the surface, and more stones for blanks
        Block Loose(string drop) => W.Blocks.First(b => b.Code?.Path.StartsWith("looseores-") == true && b.Code.Domain == "game"
            && b.Drops?.Any(d => d.ResolvedItemstack?.Collectible.Code.ToString() == drop && d.Tool == null) == true);
        var quartz = Loose("game:clearquartz");
        var gold = Loose("game:nugget-nativegold");
        for (int i = 0; i < 20; i++) ba.SetBlock(quartz.BlockId, Ground(-3 - i % 5, -8 - i / 5));
        for (int i = 0; i < 3; i++) ba.SetBlock(gold.BlockId, Ground(6 + i, 6));
        for (int i = 0; i < 12; i++) ba.SetBlock(stones.BlockId, Ground(3 + i % 4, 2 + i / 4));
        try { await World.Until(() => body.Count("runelore:rune-balance") > 0 && body.Count("runelore:rune-epsilon") > 0, 9000); }
        catch (Atlas.Api.ScenarioTimeoutException) { Assert.Fail($"balance {body.Count("runelore:rune-balance")}, epsilon {body.Count("runelore:rune-epsilon")}; crafting: {body.CraftState}; pouch: {string.Join(", ", body.CountPouch().Select(kv => kv.Key + " " + kv.Value))}"); }
    }
}
