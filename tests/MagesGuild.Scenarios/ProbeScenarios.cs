using Atlas.XUnit;
using Vintagestory.GameContent;
using Vintagestory.API.Common;

namespace MagesGuild.Scenarios;

/// <summary>Temporary: logs where balance and epsilon rune reagents come from in vanilla 1.22.7.</summary>
[AtlasWorld]
public class ProbeScenarios : AtlasScenarioBase
{
    [AtlasScenario]
    public Task Where_reagents_come_from()
    {
        var w = World.Api.World;
        var log = World.Api.Logger;
        string[] want = { "beeswax", "clearquartz", "crushed-quartz", "glass-plain", "nugget-nativegold", "nugget-nativesilver", "metalbit-electrum", "honeycomb" };
        bool W(ItemStack s) => s?.Collectible?.Code != null && want.Any(x => s.Collectible.Code.Path.StartsWith(x));
        int n = 0;
        foreach (var b in w.Blocks)
        {
            if (b?.Code == null) continue;
            var ds = b.Drops?.Where(d => d?.ResolvedItemstack != null && W(d.ResolvedItemstack)).ToList();
            if (ds != null && ds.Count > 0 && n++ < 60)
                log.Notification("[PROBE] block {0} tier {1} resist {2} drops {3}", b.Code, b.RequiredMiningTier, b.Resistance,
                    string.Join("; ", ds.Select(d => $"{d.ResolvedItemstack.Collectible.Code} avg {d.Quantity?.avg} tool {d.Tool}")));
            if (b.Code.Path.StartsWith("pan-") || b.Code.Path.StartsWith("wildbeehive") || b.Code.Path.StartsWith("skep"))
                log.Notification("[PROBE] block {0} class {1} attrs {2}", b.Code, b.Class, b.Attributes?.ToString()?.Substring(0, Math.Min(3000, b.Attributes.ToString().Length)));
        }
        foreach (var c in w.Collectibles)
        {
            if (c?.Code == null) continue;
            if (W(c.CombustibleProps?.SmeltedStack?.ResolvedItemstack)) log.Notification("[PROBE] smelt {0} -> {1} temp {2}", c.Code, c.CombustibleProps.SmeltedStack.ResolvedItemstack.Collectible.Code, c.CombustibleProps.MeltingPoint);
            if (W(c.GrindingProps?.GroundStack?.ResolvedItemstack)) log.Notification("[PROBE] grind {0} -> {1}", c.Code, c.GrindingProps.GroundStack.ResolvedItemstack.Collectible.Code);
            if (W(c.CrushingProps?.CrushedStack?.ResolvedItemstack)) log.Notification("[PROBE] crush {0} -> {1}", c.Code, c.CrushingProps.CrushedStack.ResolvedItemstack.Collectible.Code);
            if (c.Code.Path is "honeycomb" or "beeswax" || c.Code.Path.StartsWith("pan")) log.Notification("[PROBE] item {0} attrs {1}", c.Code, c.Attributes?.ToString());
        }
        foreach (var r in w.GridRecipes.Where(r => W(r.Output?.ResolvedItemStack) || r.Output?.ResolvedItemStack?.Collectible?.Code?.Path?.StartsWith("pan-") == true))
            log.Notification("[PROBE] grid {0} <- {1}", r.Output.ResolvedItemStack.Collectible.Code, string.Join(", ", r.ResolvedIngredients.Where(i => i != null).Select(i => $"{i.Code} x{i.Quantity}")));
        foreach (var r in World.Api.GetBarrelRecipes().Where(r => W(r.Output?.ResolvedItemstack)))
            log.Notification("[PROBE] barrel {0} <- {1}", r.Output.ResolvedItemstack.Collectible.Code, string.Join(", ", r.Ingredients.Select(i => $"{i.Code} x{i.Quantity}")));
        return Task.CompletedTask;
    }
}
